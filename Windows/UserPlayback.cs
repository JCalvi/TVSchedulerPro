using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

// The service sends a random rendezvous ID to the profile's tray. Only the
// matching Windows user can open the per-request channels. The tray gets
// recording bytes, never a recording filename, a URL or command-line switches.
internal sealed class UserPlayback : IAsyncDisposable
{
    internal static string Channel(SecurityIdentifier user)=>"TVSP-FFmpeg-"+user.Value;
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern bool WaitNamedPipeW(string name,uint milliseconds);
    internal static bool Available(SecurityIdentifier user)=>WaitNamedPipeW(@"\\.\pipe\"+Channel(user),1);

    internal NamedPipeServerStream Input {get;}
    internal NamedPipeServerStream Output {get;}

    UserPlayback(string id,SecurityIdentifier user)
    {
        var acl=new PipeSecurity();
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
            PipeAccessRights.FullControl,AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(user,PipeAccessRights.ReadWrite,AccessControlType.Allow));
        NamedPipeServerStream Open(string suffix,PipeDirection direction)=>
            NamedPipeServerStreamAcl.Create(id+suffix,direction,1,PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,65536,65536,acl);
        Input=Open("-in",PipeDirection.Out);
        try { Output=Open("-out",PipeDirection.In); }
        catch { Input.Dispose();throw; }
    }

    public async ValueTask DisposeAsync()
    {
        await Input.DisposeAsync();
        await Output.DisposeAsync();
    }

    static NamedPipeClientStream Client(string name,PipeDirection direction)=>
        new(".",name,direction,PipeOptions.Asynchronous,TokenImpersonationLevel.Anonymous);

    internal static async Task<UserPlayback> Connect(PlaybackHelper.Target target,byte mode,CancellationToken token)
    {
        var sid=target.Profile!;
        var request=Guid.NewGuid();
        var link=new UserPlayback("TVSP-"+request.ToString("N"),sid);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            using var notify=Client(Channel(sid),PipeDirection.Out);
            await notify.ConnectAsync(1500,timeout.Token);
            await notify.WriteAsync(request.ToByteArray(),timeout.Token);
            await Task.WhenAll(link.Input.WaitForConnectionAsync(timeout.Token),link.Output.WaitForConnectionAsync(timeout.Token));
            var name=Encoding.UTF8.GetBytes(target.File);
            await link.Input.WriteAsync(new byte[]{mode},timeout.Token);
            await link.Input.WriteAsync(BitConverter.GetBytes(name.Length),timeout.Token);
            await link.Input.WriteAsync(name,timeout.Token);
            return link;
        }
        catch(Exception e)
        {
            await link.DisposeAsync();
            if(e is TimeoutException or OperationCanceledException or IOException or UnauthorizedAccessException)
                throw new InvalidDataException("Start the TV Scheduler Pro tray app normally in the Windows account that owns this folder.",e);
            throw;
        }
    }

    internal static async Task<string> Version(PlaybackHelper.Target target,CancellationToken token)
    {
        await using var link=await Connect(target,0,token);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        var data=new byte[1024];
        int size=await link.Output.ReadAtLeastAsync(data,data.Length,false,timeout.Token);
        if(size==0 || size==data.Length)
            throw new InvalidDataException("Cannot run FFmpeg in the tray. Check that the executable and DLLs are available offline.");
        return PlaybackHelper.ParseVersion(Encoding.UTF8.GetString(data,0,size),0);
    }

#if NATIVE_PREVIEW
    internal static async Task Listen(CancellationToken stop)
    {
        using var identity=WindowsIdentity.GetCurrent();
        if(identity.IsSystem || new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))return;
        var limit=new SemaphoreSlim(5,5); // Four players plus a version check.
        while(!stop.IsCancellationRequested)
        {
            try
            {
                using var notification=Tray.Server(Channel(identity.User!),false,true);
                await notification.WaitForConnectionAsync(stop);
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(3000);
                var id=new byte[16];
                await notification.ReadExactlyAsync(id,timeout.Token);
                if(limit.Wait(0))_=Serve("TVSP-"+new Guid(id).ToString("N"),limit,stop);
            }
            catch(OperationCanceledException) when(!stop.IsCancellationRequested) {}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            { await Task.Delay(500,stop); }
        }
    }

    static async Task Serve(string id,SemaphoreSlim limit,CancellationToken token)
    {
        try
        {
            using var input=Client(id+"-in",PipeDirection.In);
            using var output=Client(id+"-out",PipeDirection.Out);
            using var stop=CancellationTokenSource.CreateLinkedTokenSource(token);
            stop.CancelAfter(5000);
            await Task.WhenAll(input.ConnectAsync(stop.Token),output.ConnectAsync(stop.Token));
            await Handle(input,output,stop);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException
            or OperationCanceledException or TimeoutException or ArgumentException or InvalidOperationException
            or System.ComponentModel.Win32Exception or NotSupportedException) { /* Close both pipes on failure. */ }
        finally { limit.Release(); }
    }
#endif

    internal static async Task Handle(Stream input,Stream output,CancellationTokenSource stop)
    {
        var header=new byte[5];
        await input.ReadExactlyAsync(header,stop.Token);
        int length=BitConverter.ToInt32(header,1);
        if(header[0]>2 || length is <1 or >131072)return;
        var data=new byte[length];
        await input.ReadExactlyAsync(data,stop.Token);
        string file=new UTF8Encoding(false,true).GetString(data);
        if(!PlaybackHelper.InProfile(file,Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)))return;
        if(new DriveInfo(file[..3]).DriveType!=DriveType.Fixed)return;
        var binary=new FileInfo(file);
        if(!binary.Exists || binary.LinkTarget!=null)return;
        for(var dir=binary.Directory;dir!=null;dir=dir.Parent)
            if(dir.LinkTarget!=null)return;
        if(header[0]==0)
        {
            string version=await PlaybackHelper.Probe(file,stop.Token);
            await output.WriteAsync(Encoding.UTF8.GetBytes("ffmpeg version "+version),stop.Token);
            return;
        }
        stop.CancelAfter(TimeSpan.FromSeconds(25));
        await RecordingStream.ConvertStream(file,header[0]==2,input,output,stop,true);
    }
}
