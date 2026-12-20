using System.IO.Pipes;
using System.Security.Principal;

enum Picker { Folder, XmlFile, XmlFolder, FFmpeg }

sealed partial class Classic
{
    static string CaptureSpace(string path)
    {
        try
        {
            var drive=new DriveInfo(Path.GetPathRoot(path)!);
            return $"Free: {drive.AvailableFreeSpace/1048576:N0} MB";
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return "(No details available)";
        }
    }

    static bool CaptureDrive(DriveInfo drive)=>drive.DriveType is DriveType.Fixed or DriveType.Removable && drive.IsReady;

    static DirectoryInfo CaptureDirectory(string path)
    {
        if(!State.Local(path)) throw new InvalidDataException("Select a local drive or folder.");
        var folder=new DirectoryInfo(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));
        if(!CaptureDrive(new DriveInfo(folder.Root.FullName))) throw new InvalidDataException("Choose a ready local drive.");
        var parents=new Stack<DirectoryInfo>();
        for(var d=folder;d!=null;d=d.Parent) parents.Push(d);
        foreach(var d in parents)
            if(!d.Exists || (d.Attributes&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("Choose an existing local folder without links or junctions.");
        return folder;
    }

    string CaptureBrowser()
    {
        string Link(string path,string text)=>$"<a class='noUnder' href='?action=31&amp;dir={U(path)}'>{H(text)}</a>";
        var dir=Q("dir");
        string rows;
        if(dir=="")
            rows=string.Concat(DriveInfo.GetDrives().Where(CaptureDrive).Select(d=>Row(Link(d.Name,d.Name),H(CaptureSpace(d.Name)))));
        else
        {
            var folder=CaptureDirectory(dir);
            dir=folder.FullName;
            rows=Row(Link(folder.Parent?.FullName??"",".."),H(CaptureSpace(dir)));
            try
            {
                rows+=string.Concat(folder.GetDirectories().Where(d=>(d.Attributes&(FileAttributes.Hidden|FileAttributes.System|FileAttributes.ReparsePoint))==0 && !d.Name.Contains(';'))
                    .OrderBy(d=>d.Name,StringComparer.OrdinalIgnoreCase).Select(d=>Row(Link(d.FullName,d.Name),"")));
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            {
                rows+=Row("Cannot list this folder. Choose another location.");
            }
        }
        return Page("Available Capture Paths",$$"""
            <center><table width="700"><tr><td colspan="2">
            <a class="noUnder" href="?action=27"><img src="/images/back.png" width="24" height="24" align="absmiddle" alt=""> Paths and Names Settings</a>
            <p>Current Path</p>
            <form method="post" action="?action=31">
            <input aria-label="Current Path" name="path" id="capturePath" size="55" required value="{{H(dir)}}">
            <button type="button" id="browse">Browse...</button> <button type="submit">Add Path</button>
            </form>
            <div id="pickerStatus" role="status">Choose a drive or folder below, or use Browse with the Windows tray app.</div>
            </td></tr><tr><td class="itemheading" colspan="2">Local drives and folders</td></tr>
            {{rows}}</table></center>
            <script>
            const browse=document.getElementById('browse'), message=document.getElementById('pickerStatus');
            browse.onclick=async()=>{
              browse.disabled=true;
              message.textContent='Opening Windows folder picker...';
              try {
                const response=await fetch('/capture-folder',{method:'POST'});
                if(!response.ok)throw Error();
                const result=await response.json();
                if(!result.available)throw Error();
                if(result.path)document.getElementById('capturePath').value=result.path;
                message.textContent=result.path?'Select Add Path to save this folder.':'Selection cancelled.';
              } catch {
                message.textContent='Windows picker unavailable. Select a drive or folder below, or start the TV Scheduler Pro tray app.';
              } finally {browse.disabled=false}
            };
            </script>
            """);
    }

    // The LocalSystem service has no desktop. Only receive a suggestion from
    // the tray, without sending credentials or granting impersonation rights.
    internal static async Task<IResult> PickPath(HttpContext context,Picker kind)
    {
        using var pipe=new NamedPipeClientStream(".", $"TVSP-{kind}-{context.Connection.LocalPort}",
            PipeDirection.In,PipeOptions.Asynchronous,TokenImpersonationLevel.Anonymous);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        try
        {
            await pipe.ConnectAsync(500,timeout.Token);
            var data=new byte[32768];
            int count=0;
            while(count<data.Length)
            {
                int n=await pipe.ReadAsync(data.AsMemory(count),timeout.Token);
                if(n==0) break;
                count+=n;
            }
            if(count>0 && count<data.Length)
            {
                var path=System.Text.Encoding.UTF8.GetString(data,0,count);
                if(path=="-" || State.Local(path))
                    return Results.Json(new PickerResponse(true,path=="-"?"":path),Contracts.Web.PickerResponse);
            }
        }
        catch(Exception e) when(e is IOException or TimeoutException or UnauthorizedAccessException or OperationCanceledException) { }
        return Results.Json(new PickerResponse(false),Contracts.Web.PickerResponse);
    }
}
