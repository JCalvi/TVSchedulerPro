using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

// A positive FILETIME arms an absolute UTC timer. The existing producer
// requests ES_SYSTEM_REQUIRED while it is recording.
sealed class WakeTimer(ILogger logger) : IDisposable
{
    [DllImport("kernel32.dll",EntryPoint="CreateWaitableTimerW",SetLastError=true)]
    static extern SafeWaitHandle CreateTimer(IntPtr security,bool manual,IntPtr name);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetWaitableTimer(SafeWaitHandle timer,ref long due,int period,IntPtr callback,IntPtr arg,bool resume);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool CancelWaitableTimer(SafeWaitHandle timer);
    readonly SafeWaitHandle handle=CreateTimer(IntPtr.Zero,false,IntPtr.Zero);
    DateTimeOffset? armed;
    int lead;
    public void Refresh(State state)
    {
        var now=DateTimeOffset.UtcNow;
        var next=state.Jobs.Where(j=>j.Pending && j.Start>now).Select(j=>(DateTimeOffset?)j.Start).Min();
        int seconds=Math.Clamp(state.Int("schedule.wake.system",120),0,3600);
        if(handle.IsInvalid || next==armed&&seconds==lead) return;
        if(next==null) CancelWaitableTimer(handle);
        else
        {
            var wake=next.Value.AddSeconds(-seconds);
            var due=(wake>now?wake:next.Value).UtcDateTime.ToFileTimeUtc();
            if(!SetWaitableTimer(handle,ref due,0,IntPtr.Zero,IntPtr.Zero,true))
            {
                logger.LogWarning("Could not arm Windows wake timer ({Error})",Marshal.GetLastWin32Error());
                return;
            }
        }
        lead=seconds;
        armed=next;
    }
    public void Dispose()=>handle.Dispose();
}
