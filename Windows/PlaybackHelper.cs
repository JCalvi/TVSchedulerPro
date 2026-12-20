using System.Diagnostics;
using Microsoft.Win32;
using System.Security.AccessControl;
using System.Security.Principal;

static class PlaybackHelper
{
    static readonly SemaphoreSlim Probes=new(1,1);
    static string? EnvironmentPath =>
        Environment.GetEnvironmentVariable("TVSP_FFMPEG",EnvironmentVariableTarget.Machine)
        ?? Environment.GetEnvironmentVariable("TVSP_FFMPEG");
    internal static string DefaultPath => EnvironmentPath ?? StandardPath;
    static string StandardPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"FFmpeg","bin","ffmpeg.exe");

    internal static bool ValidPath(string path) =>
        path.Length is >3 and <32768 && char.IsAsciiLetter(path[0]) && path[1]==':' && path[2]=='\\' &&
        !path[2..].Contains(':') && !path.Contains('/') && !path.Any(char.IsControl) &&
        path.EndsWith(@"\ffmpeg.exe",StringComparison.OrdinalIgnoreCase) &&
        path[3..].Split('\\').All(p=>p.Length>0 && !p.EndsWith('.') && !p.EndsWith(' ') &&
            p.IndexOfAny(['"','<','>','|','?','*'])<0);

    // LocalSystem must not execute a user-replaceable file. Check the binary,
    // its DLL directory and every ancestor that could redirect the path.
    static bool Privileged(SecurityIdentifier? sid)=>sid?.Value is "S-1-5-18" or "S-1-5-32-544"
        or "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"; // TrustedInstaller

    static void RequireProtected(FileSystemInfo item,bool parent)
    {
        if((item.Attributes & FileAttributes.ReparsePoint)!=0)
            throw new InvalidDataException("Choose the real FFmpeg location without links or junctions.");
        FileSystemSecurity acl=item is DirectoryInfo folder ? folder.GetAccessControl() : ((FileInfo)item).GetAccessControl();
        const FileSystemRights replace=FileSystemRights.Delete|FileSystemRights.DeleteSubdirectoriesAndFiles|
            FileSystemRights.ChangePermissions|FileSystemRights.TakeOwnership;
        var unsafeRights=parent?replace:replace|FileSystemRights.Write;
        var bytes=acl.GetSecurityDescriptorBinaryForm();
        if(Privileged(acl.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier) &&
            new RawSecurityDescriptor(bytes,0).DiscretionaryAcl!=null &&
            !acl.GetAccessRules(true,true,typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(rule=>
                rule.AccessControlType==AccessControlType.Allow &&
                (rule.PropagationFlags & PropagationFlags.InheritOnly)==0 &&
                (rule.FileSystemRights & unsafeRights)!=0 && !Privileged(rule.IdentityReference as SecurityIdentifier)))return;
        throw new InvalidDataException("Choose an administrator-owned installation protected from ordinary user changes. Check permissions on "+item.FullName);
    }

    internal sealed record Target(string File,SecurityIdentifier? Profile=null);

    internal static bool InProfile(string path,string home) =>
        ValidPath(path) && !string.IsNullOrEmpty(home) && home.Length>3 &&
        path.StartsWith(home.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase);

    // Resolve the profile from Windows' machine-owned registry, never a web
    // parameter. Only the user's own non-elevated tray may launch this file.
    static Target? UserTarget(string path)
    {
        using var profiles=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList");
        if(profiles==null)return null;
        foreach(var id in profiles.GetSubKeyNames())
        {
            if(!id.StartsWith("S-1-5-21-",StringComparison.Ordinal) || id.Contains('.'))continue;
            using var key=profiles.OpenSubKey(id);
            if(key?.GetValue("ProfileImagePath") is string home && InProfile(path,home))
                return new Target(path,new SecurityIdentifier(id));
        }
        return null;
    }

    internal static Target Resolve(string? selected)
    {
        string? configured=EnvironmentPath;
        string path=string.IsNullOrEmpty(selected)?(configured??StandardPath):selected;
        if(!ValidPath(path) || new DriveInfo(path[..3]).DriveType!=DriveType.Fixed)
            throw new InvalidDataException(@"Enter a full local path to ffmpeg.exe on a fixed drive.");
        if(UserTarget(path) is Target user)return user;
        var file=new FileInfo(path);
        // The pre-existing service environment is configured by the administrator.
        var dirs=new Stack<DirectoryInfo>();
        for(var dir=file.Directory;dir!=null;dir=dir.Parent)dirs.Push(dir);
        while(dirs.TryPop(out var dir))
        {
            if(!dir.Exists)throw new InvalidDataException("FFmpeg folder not found. Browse to ffmpeg.exe.");
            if(dir.LinkTarget!=null)
            {
                var target=dir.ResolveLinkTarget(false);
                if(target!=null)
                {
                    string real=Path.GetFullPath(Path.Combine(target.FullName,Path.GetRelativePath(dir.FullName,path)));
                    if(ValidPath(real) && new DriveInfo(real[..3]).DriveType==DriveType.Fixed && UserTarget(real) is Target alias)
                        return alias;
                }
                throw new InvalidDataException("Select the local FFmpeg executable directly.");
            }
            if(path!=configured)RequireProtected(dir,dirs.Count!=0);
        }
        if(!file.Exists)throw new InvalidDataException("FFmpeg not found. Browse to ffmpeg.exe.");
        if(path!=configured)RequireProtected(file,false);
        return new Target(file.FullName);
    }

    static bool Unavailable(Exception e)=>e is IOException or UnauthorizedAccessException or InvalidDataException
        or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception
        or NotSupportedException or System.Security.SecurityException;
    internal static Target? Find(string? selected)
    {
        try
        {
            var target=Resolve(selected);
            return target.Profile==null || UserPlayback.Available(target.Profile)?target:null;
        }
        catch(Exception e) when(Unavailable(e)) { return null; }
    }

    internal static async Task<(bool Valid,string Message)> Check(string path,CancellationToken stop)
    {
        if(!await Probes.WaitAsync(TimeSpan.FromSeconds(1),stop))return (false,"A version check is in progress. Try again shortly.");
        try
        {
            var target=Resolve(path);
            if(target.Profile!=null)return (true,"FFmpeg "+await UserPlayback.Version(target,stop)+" (Windows tray)");
            var version=await Probe(target.File,stop);
            return (true,"FFmpeg "+version);
        }
        catch(InvalidDataException e){return (false,e.Message);}
        catch(OperationCanceledException){return (false,"FFmpeg version check timed out.");}
        catch(Exception e) when(Unavailable(e)){return (false,"Cannot start FFmpeg. Check the file and recorder service permissions.");}
        finally { Probes.Release(); }
    }

    internal static async Task<string> Probe(string file,CancellationToken stop)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        using var process=new Process { StartInfo=new ProcessStartInfo(file,"-version"){
            UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=Path.GetDirectoryName(file)!,
            RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true
        }};
        process.StartInfo.Environment.Remove("FFREPORT");
        if(!process.Start())throw new InvalidDataException("Could not start FFmpeg.");
        try
        {
            process.StandardInput.Close();
            var token=timeout.Token;
            using var kill=token.Register(()=>{
                try { if(!process.HasExited)process.Kill(); }
                catch(Exception e) when(Unavailable(e)) {}
            });
            var errors=process.StandardError.BaseStream.CopyToAsync(Stream.Null,token);
            var output=process.StandardOutput;
            char[] buffer=new char[512];
            int length=await output.ReadBlockAsync(buffer.AsMemory(),token);
            await Task.WhenAll(output.BaseStream.CopyToAsync(Stream.Null,token),errors,process.WaitForExitAsync(token));
            token.ThrowIfCancellationRequested();
            return ParseVersion(new string(buffer,0,length),process.ExitCode);
        }
        finally
        {
            if(!process.HasExited)process.Kill();
        }
    }

    internal static string ParseVersion(string banner,int exitCode)
    {
        string[] parts=banner.Split(['\r','\n'],2)[0].Split(' ',StringSplitOptions.RemoveEmptyEntries);
        if(exitCode!=0 || parts.Length<3 || parts[0]!="ffmpeg" || parts[1]!="version" ||
            parts[2].Length>160 || !parts[2].Any(char.IsAsciiDigit) || parts[2].Any(char.IsControl))
            throw new InvalidDataException("The selected executable did not report a valid FFmpeg version.");
        return parts[2];
    }
}
