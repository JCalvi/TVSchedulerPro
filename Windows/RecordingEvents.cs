// A persistent authenticated recording-change stream. No periodic catalogue scan.
sealed class RecordingEvents(Store store,ILogger<RecordingEvents> log,IHostApplicationLifetime lifetime):BackgroundService
{
    internal PvrCatalogue.WebIndex Index {get;}=new(store.DataDirectory);
    readonly System.Threading.Channels.Channel<bool> changes=System.Threading.Channels.Channel.CreateBounded<bool>(
        new System.Threading.Channels.BoundedChannelOptions(1){FullMode=System.Threading.Channels.BoundedChannelFullMode.DropOldest,SingleReader=true});
    readonly object gate=new();
    TaskCompletionSource pulse=new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly List<FileSystemWatcher> watchers=[];
    System.Threading.Timer? quiet;
    string configuration="";
    int rebuildNeeded,pendingFlags;
    readonly HashSet<string> changedPaths=new(StringComparer.OrdinalIgnoreCase);
    bool resetMetadata;
    const int Recordings=1,Timers=2;
    long recordingVersion,timerVersion;
    readonly string generation=Guid.NewGuid().ToString("N");
    internal string Version(bool timers){lock(gate)return generation+":"+(timers?timerVersion:recordingVersion);}
    void Queue(int flags,bool rebuild=false)
    {
        Interlocked.Or(ref pendingFlags,flags);
        if(rebuild)Interlocked.Exchange(ref rebuildNeeded,1);
        changes.Writer.TryWrite(rebuild);
    }
    // A one-shot settling period for external files; no timer is armed while idle.
    void FileChanged(object sender,FileSystemEventArgs e)
    {
        if(PvrCatalogue.Writing(store.Current,e.FullPath))return;
        if(PvrCatalogue.RelevantFile(e.FullPath)||e is RenamedEventArgs old&&PvrCatalogue.RelevantFile(old.OldFullPath)||
            e.ChangeType!=WatcherChangeTypes.Changed)
            lock(gate)
            {
                if(!resetMetadata)
                {
                    changedPaths.Add(e.FullPath);
                    if(e is RenamedEventArgs renamed)changedPaths.Add(renamed.OldFullPath);
                    if(changedPaths.Count>4096){changedPaths.Clear();resetMetadata=true;}
                }
                quiet?.Change(TimeSpan.FromSeconds(11),Timeout.InfiniteTimeSpan);
            }
    }
    void WatchError(object sender,ErrorEventArgs e)
    {
        log.LogWarning(e.GetException(),"Recording folder notification was interrupted");
        Queue(Recordings,true);
    }
    internal static bool FinishedHistoryChanged(State before,State after)
        => (!ReferenceEquals(before.Jobs,after.Jobs)||!ReferenceEquals(before.Archive,after.Archive)) &&
            !before.Jobs.Concat(before.Archive).Where(j=>j.Status=="Finished"&&j.File!="")
                .SequenceEqual(after.Jobs.Concat(after.Archive).Where(j=>j.Status=="Finished"&&j.File!=""));

    void StateChanged(State before,State after)
    {
        bool jobsChanged=!ReferenceEquals(before.Jobs,after.Jobs);
        bool timerChanged=(jobsChanged&&!before.Jobs.Where(j=>j.Pending).SequenceEqual(after.Jobs.Where(j=>j.Pending)))||!ReferenceEquals(before.Channels,after.Channels);
        bool recordingsChanged=PvrCatalogue.Configuration(before)!=PvrCatalogue.Configuration(after)||
            (!ReferenceEquals(before.Managed,after.Managed)&&!before.Managed.SequenceEqual(after.Managed))||
            FinishedHistoryChanged(before,after)||
            (jobsChanged&&before.Jobs.Any(j=>j.Pending&&j.File!=""&&!after.Jobs.Any(k=>k.Id==j.Id&&k.Pending&&k.File==j.File)))||
            !ReferenceEquals(before.Channels,after.Channels);
        int flags=(recordingsChanged?Recordings:0)|(timerChanged?Timers:0);
        if(flags!=0)Queue(flags);
        // The catalogue excludes files changed in the previous ten seconds.
        // Recheck once after a capture finishes, even if no sidecar is written.
        if(jobsChanged&&before.Jobs.Any(j=>j.Pending&&j.File!=""&&!after.Jobs.Any(k=>k.Id==j.Id&&k.Pending&&k.File==j.File)))
            lock(gate)quiet?.Change(TimeSpan.FromSeconds(11),Timeout.InfiniteTimeSpan);
    }
    void FilesChanged()=>Queue(Recordings);
    bool Configure(State state,bool force=false)
    {
        var key=PvrCatalogue.Configuration(state);
        var roots=PvrCatalogue.WatchRoots(state).Where(Directory.Exists).ToArray();
        if(!force&&configuration==key&&watchers.Select(w=>w.Path).SequenceEqual(roots,StringComparer.OrdinalIgnoreCase))return false;
        foreach(var watcher in watchers)watcher.Dispose();
        watchers.Clear();configuration=key;
        foreach(var root in roots)
        {
            try
            {
                if(!Directory.Exists(root))continue;
                var watcher=new FileSystemWatcher(root){IncludeSubdirectories=true,
                    NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.LastWrite|NotifyFilters.Attributes,
                    InternalBufferSize=32768};
                watcher.Changed+=FileChanged;watcher.Created+=FileChanged;watcher.Deleted+=FileChanged;
                watcher.Renamed+=FileChanged;watcher.Error+=WatchError;
                watcher.EnableRaisingEvents=true;watchers.Add(watcher);
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException)
            {log.LogWarning(ex,"Unable to watch a recording folder");}
        }
        return true;
    }
    void Notify(int flags,bool force=false)
    {
        if((flags&Recordings)!=0)
        {
            string[] paths;
            bool reset;
            lock(gate)
            {
                paths=changedPaths.ToArray();changedPaths.Clear();
                reset=force||resetMetadata;resetMetadata=false;
            }
            PvrCatalogue.Invalidate(paths,reset);
            try
            {
                var scan=Index.Refresh(store.Current,paths,reset);
                if(scan.TotalMs>1000)
                    log.LogInformation("Background recordings refresh took {Elapsed:F1} ms, parsed {Parsed}, reused {Reused}, media opens {Opens}",
                        scan.TotalMs,scan.Parsed,scan.Reused,scan.OpenChecks);
            }
            catch(Exception ex){log.LogWarning(ex,"Unable to refresh the recordings display cache");}
        }
        lock(gate){
            if((flags&Recordings)!=0)recordingVersion++;
            if((flags&Timers)!=0)timerVersion++;
            var previous=pulse;pulse=new(TaskCreationOptions.RunContinuationsAsynchronously);previous.TrySetResult();
        }
    }
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        lock(gate)quiet=new(_=>Queue(Recordings),null,Timeout.Infinite,Timeout.Infinite);
        store.Changed+=StateChanged;
        store.RecordingFilesChanged+=FilesChanged;
        try
        {
            Configure(store.Current,true);Notify(Recordings|Timers);
            await foreach(var rebuild in changes.Reader.ReadAllAsync(stop))
            {
                var force=Interlocked.Exchange(ref rebuildNeeded,0)!=0;
                var flags=Interlocked.Exchange(ref pendingFlags,0);
                bool reconfigured=((flags&Recordings)!=0||rebuild||force)&&Configure(store.Current,rebuild||force);
                if(flags!=0)Notify(flags,force||rebuild||reconfigured);
            }
        }
        catch(OperationCanceledException) when(stop.IsCancellationRequested){}
        finally
        {
            store.Changed-=StateChanged;
            store.RecordingFilesChanged-=FilesChanged;
            lock(gate){quiet?.Dispose();quiet=null;}
            foreach(var watcher in watchers)watcher.Dispose();
            watchers.Clear();
        }
    }
    internal async Task WebStream(HttpContext ctx,bool timers,string previous)
    {
        ctx.Response.ContentType="text/event-stream";
        ctx.Response.Headers.CacheControl="no-store";
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted,lifetime.ApplicationStopping);
        var stop=linked.Token;
        try
        {
            await ctx.Response.StartAsync(stop);
            await ctx.Response.Body.FlushAsync(stop);
            while(!stop.IsCancellationRequested)
            {
                Task next;string version;
                lock(gate){next=pulse.Task;version=generation+":"+(timers?timerVersion:recordingVersion);}
                if(version!=previous)
                {
                    await ctx.Response.WriteAsync("data: "+version+"\n\n",stop);
                    await ctx.Response.Body.FlushAsync(stop);
                    previous=version;
                }
                await next.WaitAsync(stop);
            }
        }
        catch(OperationCanceledException) when(stop.IsCancellationRequested){}
        catch(IOException){}
    }
    internal async Task Stream(HttpContext ctx)
    {
        ctx.Response.ContentType="text/plain; charset=utf-8";
        ctx.Response.Headers.CacheControl="no-store";
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted,lifetime.ApplicationStopping);
        var stop=linked.Token;
        try
        {
            long lastRecordings=-1,lastTimers=-1;
            while(!stop.IsCancellationRequested)
            {
                Task next;long recordings,timers;
                lock(gate){next=pulse.Task;recordings=recordingVersion;timers=timerVersion;}
                if(recordings!=lastRecordings)await ctx.Response.WriteAsync("recordings\n",stop);
                if(timers!=lastTimers)await ctx.Response.WriteAsync("timers\n",stop);
                lastRecordings=recordings;lastTimers=timers;
                await ctx.Response.Body.FlushAsync(stop);
                await next.WaitAsync(stop);
            }
        }
        catch(OperationCanceledException) when(stop.IsCancellationRequested){}
        catch(IOException){}
    }
}
