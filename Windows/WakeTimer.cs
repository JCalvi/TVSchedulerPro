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
    internal DateTimeOffset? Armed {get;private set;}
    public string Status {get;private set;}="Checking";
    internal static DateTimeOffset? NextWake(State state,DateTimeOffset now)
    {
        int seconds=Math.Clamp(state.Int("schedule.wake.system",45),0,3600);
        if(seconds==0)return null;
        var next=state.Jobs.Where(j=>j.Pending && j.End>now && !(j.Status=="Waiting" && j.RetryAt>=j.End))
            .Select(j=>j.Status=="Waiting" && j.RetryAt is {} retry && retry>j.Start ? retry : j.Start)
            .Where(t=>t>now).Min(t=>(DateTimeOffset?)t);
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
        if(handle.IsInvalid)
        {
            Status="Could not create the Windows timer";
            return;
        }
        if(next==Armed && next!=null)return;
        if(next==null)
        {
            if(Armed!=null && !CancelWaitableTimer(handle))
            {
                Status=$"Could not cancel the Windows timer ({Marshal.GetLastWin32Error()})";
                return;
            }
            Status=state.Int("schedule.wake.system",45)<=0?"Disabled":"No upcoming wake";
        }
        else
        {
            var due=next.Value.UtcDateTime.ToFileTimeUtc();
            if(!SetWaitableTimer(handle,ref due,0,IntPtr.Zero,IntPtr.Zero,true))
            {
                int error=Marshal.GetLastWin32Error();
                Status=$"Could not set the Windows timer ({error})";
                logger.LogWarning("Could not arm Windows wake timer ({Error})",error);
                return;
            }
            // The call can succeed with ERROR_NOT_SUPPORTED when the OS
            // can signal a timer but cannot resume this machine.
            bool unsupported=Marshal.GetLastWin32Error()==50;
            if(unsupported)logger.LogWarning("Windows reports wake from sleep is unsupported");
            Status=unsupported?"Windows reports wake from sleep is unsupported":$"Timer set for {next.Value.LocalDateTime:ddd d MMM h:mm:ss tt}";
        }
        Armed=next;
    }
    public void Dispose()=>handle.Dispose();
}
