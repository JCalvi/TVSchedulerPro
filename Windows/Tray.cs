#if NATIVE_PREVIEW
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

static class Tray
{
    const string StatusPipe="TVSPWindows-Status";
    [DllImport("NativeServices")] static extern int RunTray();
    [DllImport("NativeServices")] static extern void SetTrayStatus(int port,int count,int minutes,int failures);
    [DllImport("NativeServices")] static extern IntPtr ChoosePath(Picker kind);

    // Only the playback pipe accepts requests from the recording service.
    internal static NamedPipeServerStream Server(string name,bool status,bool playback=false)
    {
        using var identity=WindowsIdentity.GetCurrent();
        var acl=new PipeSecurity();
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.FullControl,AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(identity.User!,PipeAccessRights.FullControl,AccessControlType.Allow));
        var reader=new SecurityIdentifier(status?WellKnownSidType.InteractiveSid:WellKnownSidType.LocalSystemSid,null);
        acl.AddAccessRule(new PipeAccessRule(reader,playback?PipeAccessRights.ReadWrite:PipeAccessRights.Read,AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name,playback?PipeDirection.InOut:PipeDirection.Out,1,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,0,32768,acl);
    }
    public static async Task Broadcast(Store db,int port,CancellationToken stop)
    {
        while(!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe=Server(StatusPipe,true);
                await pipe.WaitForConnectionAsync(stop);
                var jobs=db.Current.Jobs;
                int count=jobs.Count(j=>j.Status is "Recording" or "Starting");
                var next=jobs.Where(j=>j.Pending && j.Status is not ("Recording" or "Starting")).Min(j=>(DateTimeOffset?)j.Start);
                int minutes=next==null?-1:Math.Max(0,(int)Math.Ceiling((next.Value-DateTimeOffset.Now).TotalMinutes));
                int failures=jobs.Count(j=>j.Status is "Failed" or "Missed" or "Partial" or "Conflict");
                var data=new byte[16];
                Buffer.BlockCopy(new[]{port,count,minutes,failures},0,data,0,data.Length);
                await pipe.WriteAsync(data,stop);
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            { await Task.Delay(1000,stop); }
        }
    }

    internal static async Task<byte[]> ReadStatus(CancellationToken stop)
    {
        using var client=new NamedPipeClientStream(".",StatusPipe,PipeDirection.In,PipeOptions.Asynchronous,TokenImpersonationLevel.Anonymous);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(2000);
        await client.ConnectAsync(800,timeout.Token);
        var data=new byte[16];
        await client.ReadExactlyAsync(data,timeout.Token);
        var current=BitConverter.ToInt32(data);
        if(current<1||current>65535)throw new IOException();
        return data;
    }

    [DllImport("NativeServices")] static extern int TrayShortcut(int port,int config);
    public static async Task<int> Shortcut(bool config)
    {
        int port=0;
        try { port=BitConverter.ToInt32(await ReadStatus(CancellationToken.None)); }
        catch(Exception e) when(e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException) { }
        return TrayShortcut(port,config?1:0);
    }

    public static async Task<int> ActivePort()=>BitConverter.ToInt32(await ReadStatus(CancellationToken.None));
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern int MessageBoxW(IntPtr owner,string message,string title,uint style);
    public static int LaunchError()
    {
        MessageBoxW(IntPtr.Zero,"Could not open TV Scheduler Pro. Check that the recorder service is running, the browser is installed and Windows approval was accepted.","TV Scheduler Pro",16);
        return 1;
    }
    public static bool StartAtLogin => Registry.GetValue(@"HKEY_CURRENT_USER\Software\TVSPWindows\Tray","SkipStartup",0) is not 1;
    public static int Register(bool enabled)
    {
        using var run=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        var common=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),"TV Scheduler Pro Windows.lnk");
        if(enabled && !File.Exists(common))
            run.SetValue("TVSPWindows",$"\"{Environment.ProcessPath}\" --tray --startup");
        else run.DeleteValue("TVSPWindows",false);
        Registry.SetValue(@"HKEY_CURRENT_USER\Software\TVSPWindows\Tray","SkipStartup",enabled?0:1);
        return 0;
    }

    static async Task Monitor(CancellationToken stop)
    {
        _=UserPlayback.Listen(stop);
        int port=8420;
        var folders=CancellationTokenSource.CreateLinkedTokenSource(stop);
        StartPickers(port,folders.Token);
        while(!stop.IsCancellationRequested)
        {
            try
            {
                var data=await ReadStatus(stop);
                int current=BitConverter.ToInt32(data);
                if(port!=current)
                {
                    port=current;
                    folders.Cancel();
                    folders.Dispose();
                    folders=CancellationTokenSource.CreateLinkedTokenSource(stop);
                    StartPickers(port,folders.Token);
                }
                if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true")Console.WriteLine("Tray connected");
                SetTrayStatus(port,BitConverter.ToInt32(data,4),BitConverter.ToInt32(data,8),BitConverter.ToInt32(data,12));
            }
            catch(Exception e) when(e is IOException or TimeoutException or UnauthorizedAccessException or OperationCanceledException)
            { SetTrayStatus(port,-1,-1,0); }
            await Task.Delay(2500,stop);
        }
    }
    static void StartPickers(int port,CancellationToken stop)
    {
        _=AcceptPlayback(port,stop);
        foreach(var kind in Enum.GetValues<Picker>())_=AcceptPicker(port,kind,stop);
    }
    static async Task AcceptPlayback(int port,CancellationToken stop)
    {
        while(!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe=Server($"TVSP-Play-{port}",false,true);
                await pipe.WaitForConnectionAsync(stop);
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                var header=new byte[4];
                await pipe.ReadExactlyAsync(header,timeout.Token);
                int length=BitConverter.ToInt32(header);
                if(length is <1 or >131072)continue;
                var bytes=new byte[length];
                await pipe.ReadExactlyAsync(bytes,timeout.Token);
                bool opened=OpenRecording(Encoding.UTF8.GetString(bytes));
                await pipe.WriteAsync(new byte[]{opened?(byte)1:(byte)0},timeout.Token);
            }
            catch(OperationCanceledException) when(!stop.IsCancellationRequested) { }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            { await Task.Delay(500,stop); }
        }
    }
    static bool OpenRecording(string path)
    {
        try
        {
            if(!State.Local(path))return false;
            var file=new FileInfo(path);
            if(!Classic.Media(file)||!file.Exists||file.LinkTarget!=null)return false;
            for(var d=file.Directory;d!=null;d=d.Parent)
                if((d.Attributes & FileAttributes.ReparsePoint)!=0)return false;
            if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true" &&
                Environment.GetEnvironmentVariable("TVSP_TEST_PLAY")=="1")
            {
                Console.WriteLine("Play recording: "+file.FullName);
                return true;
            }
            using var player=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file.FullName)
                {UseShellExecute=true,Verb="open",ErrorDialog=false});
            return true; // An existing player may accept the file without creating a new process.
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        { return false; }
    }
    static async Task AcceptPicker(int port,Picker kind,CancellationToken stop)
    {
        while(!stop.IsCancellationRequested)
        {
            try
            {
                using var server=Server($"TVSP-{kind}-{port}",false);
                if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true")Console.WriteLine($"{kind} picker ready");
                await server.WaitForConnectionAsync(stop);
                // CI substitutes only the dialog selection on the disposable runner.
                var fixture=Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true"
                    ?Environment.GetEnvironmentVariable(kind==Picker.FFmpeg?"TVSP_TEST_FFMPEG":kind==Picker.XmlFile?"TVSP_TEST_XML":"TVSP_TEST_FOLDER"):null;
                var selection=fixture==null?ChoosePath(kind):Marshal.StringToCoTaskMemUni(fixture);
                string folder;
                try {folder=Marshal.PtrToStringUni(selection)??"-";}
                finally {Marshal.FreeCoTaskMem(selection);}
                await server.WriteAsync(Encoding.UTF8.GetBytes(folder),stop);
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            { await Task.Delay(1000,stop); }
        }
    }
    [DllImport("NativeServices",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int CopyKey(string key);
    public static int CopyAccessKey()
    {
        try { return CopyKey(File.ReadAllText(Path.Combine(Store.Root,"access.txt")).Trim()); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { return CopyKey(""); }
    }
    public static int Run()
    {
        using var mutex=new Mutex(true,@"Local\TVSPWindows-Tray",out bool started);
        if(!started)return 0;
        using var stop=new CancellationTokenSource();
        _=Task.Run(()=>Monitor(stop.Token));
        try {int result=RunTray();return result==2?Register(false):result;}
        finally {stop.Cancel();mutex.ReleaseMutex();}
    }
}
#endif
