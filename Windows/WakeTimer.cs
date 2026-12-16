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
    internal static DateTimeOffset? NextWake(State state,DateTimeOffset now)
    {
        int seconds=Math.Clamp(state.Int("schedule.wake.system",45),0,3600);
        if(seconds==0)return null;
        var next=state.Jobs.Where(j=>j.Pending && j.Start>now).Min(j=>(DateTimeOffset?)j.Start);
        if(Listings.ImportTime(state) is TimeSpan import)
        {
            var local=now.LocalDateTime;
            var guide=local.Date+import;
            if(guide<=local)guide=guide.AddDays(1);
            // On a spring-forward day run at the first valid local minute.
            while(TimeZoneInfo.Local.IsInvalidTime(guide))guide=guide.AddMinutes(1);
            var scheduled=new DateTimeOffset(guide);
            if(next==null || scheduled<next)next=scheduled;
        }
        if(next==null)return null;
        var wake=next.Value.AddSeconds(-seconds);
        return wake>now?wake:next;
    }
    public void Refresh(State state)
    {
        var next=NextWake(state,DateTimeOffset.UtcNow);
        if(handle.IsInvalid || next==armed)return;
        if(next==null) CancelWaitableTimer(handle);
        else
        {
            var due=next.Value.UtcDateTime.ToFileTimeUtc();
            if(!SetWaitableTimer(handle,ref due,0,IntPtr.Zero,IntPtr.Zero,true))
            {
                logger.LogWarning("Could not arm Windows wake timer ({Error})",Marshal.GetLastWin32Error());
                return;
            }
        }
        armed=next;
    }
    public void Dispose()=>handle.Dispose();
}
