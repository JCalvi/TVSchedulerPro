using System.Runtime.InteropServices;

// The service and each interactive tray run in different Windows sessions.
// Keep a kernel object alive only during playback. Service exit also releases it.
static class RemotePlaybackPower
{
    const string Name=@"Global\TVSPWindows-RemotePlayback";
    const int Grace=90000;
    static readonly object gate=new();
    static long until;
    static EventWaitHandle? marker;

    [DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint flags);

    internal static bool Active
    {
        get { lock(gate)return marker!=null && Environment.TickCount64<until; }
    }

    public static void Playing()
    {
        if(!OperatingSystem.IsWindows())return;
        lock(gate)
        {
            until=Environment.TickCount64+Grace;
            if(marker!=null)return;
            marker=new EventWaitHandle(true,EventResetMode.ManualReset,Name);
            try { new Thread(Hold){IsBackground=true,Name="Remote playback power"}.Start(); }
            catch { marker.Dispose(); marker=null; throw; }
        }
    }

    // Execution state belongs to a thread, not an async request. Do not keep
    // the display on. All viewers renew the same deadline so one leaving
    // cannot clear another viewer's protection.
    static void Hold()
    {
        const uint continuous=0x80000000, systemRequired=1;
        SetThreadExecutionState(continuous|systemRequired);
        while(true)
        {
            long remaining;
            lock(gate)
            {
                remaining=until-Environment.TickCount64;
                if(remaining<=0)
                {
                    SetThreadExecutionState(continuous);
                    marker!.Dispose();
                    marker=null;
                    return;
                }
            }
            Thread.Sleep((int)remaining);
        }
    }
}
