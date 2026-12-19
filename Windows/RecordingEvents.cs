// A persistent authenticated recording-change stream. No periodic catalogue scan.
sealed class RecordingEvents(Store store,ILogger<RecordingEvents> log,IHostApplicationLifetime lifetime):BackgroundService
{
    readonly System.Threading.Channels.Channel<bool> changes=System.Threading.Channels.Channel.CreateBounded<bool>(
        new System.Threading.Channels.BoundedChannelOptions(1){FullMode=System.Threading.Channels.BoundedChannelFullMode.DropOldest,SingleReader=true});
    readonly object gate=new();
    TaskCompletionSource pulse=new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly List<FileSystemWatcher> watchers=[];
    System.Threading.Timer? quiet;
    string configuration="";
    int rebuildNeeded;
    // A one-shot settling period for external files; no timer is armed while idle.
    void FileChanged(object sender,FileSystemEventArgs e)
    {
        if(PvrCatalogue.Writing(store.Current,e.FullPath))return;
        if(PvrCatalogue.RelevantFile(e.FullPath)||e is RenamedEventArgs old&&PvrCatalogue.RelevantFile(old.OldFullPath)||
            e.ChangeType!=WatcherChangeTypes.Changed)
            lock(gate)quiet?.Change(TimeSpan.FromSeconds(11),Timeout.InfiniteTimeSpan);
    }
    void WatchError(object sender,ErrorEventArgs e)
    {
        log.LogWarning(e.GetException(),"Recording folder notification was interrupted");
        Interlocked.Exchange(ref rebuildNeeded,1);
        changes.Writer.TryWrite(true);
    }
    void StateChanged(State before,State after)
    {
        if(PvrCatalogue.Configuration(before)!=PvrCatalogue.Configuration(after)||
            (!ReferenceEquals(before.Managed,after.Managed)&&!before.Managed.SequenceEqual(after.Managed))||
            (!ReferenceEquals(before.Jobs,after.Jobs)&&before.Jobs.Any(j=>j.Pending&&j.File!=""&&!after.Jobs.Any(k=>k.Id==j.Id&&k.Pending&&k.File==j.File)))||
            !ReferenceEquals(before.Channels,after.Channels))
            changes.Writer.TryWrite(false);
    }
    void Configure(State state,bool force=false)
    {
        var key=PvrCatalogue.Configuration(state);
        var roots=PvrCatalogue.WatchRoots(state).Where(Directory.Exists).ToArray();
        if(!force&&configuration==key&&watchers.Select(w=>w.Path).SequenceEqual(roots,StringComparer.OrdinalIgnoreCase))return;
        foreach(var watcher in watchers)watcher.Dispose();
        watchers.Clear();configuration=key;
        foreach(var root in roots)
        {
            try
            {
                if(!Directory.Exists(root))continue;
                var watcher=new FileSystemWatcher(root){IncludeSubdirectories=true,
                    NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.LastWrite,
                    InternalBufferSize=32768};
                watcher.Changed+=FileChanged;watcher.Created+=FileChanged;watcher.Deleted+=FileChanged;
                watcher.Renamed+=FileChanged;watcher.Error+=WatchError;
                watcher.EnableRaisingEvents=true;watchers.Add(watcher);
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException)
            {log.LogWarning(ex,"Unable to watch a recording folder");}
        }
    }
    void Notify()
    {
        PvrCatalogue.Invalidate();
        lock(gate){var previous=pulse;pulse=new(TaskCreationOptions.RunContinuationsAsynchronously);previous.TrySetResult();}
    }
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        lock(gate)quiet=new(_=>changes.Writer.TryWrite(false),null,Timeout.Infinite,Timeout.Infinite);
        store.Changed+=StateChanged;
        try
        {
            Configure(store.Current,true);Notify();
            await foreach(var rebuild in changes.Reader.ReadAllAsync(stop))
            {
                var force=Interlocked.Exchange(ref rebuildNeeded,0)!=0;
                Configure(store.Current,rebuild||force);
                Notify();
            }
        }
        catch(OperationCanceledException) when(stop.IsCancellationRequested){}
        finally
        {
            store.Changed-=StateChanged;
            lock(gate){quiet?.Dispose();quiet=null;}
            foreach(var watcher in watchers)watcher.Dispose();
            watchers.Clear();
        }
    }
    internal async Task Stream(HttpContext ctx)
    {
        ctx.Response.ContentType="text/plain; charset=utf-8";
        ctx.Response.Headers.CacheControl="no-store";
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted,lifetime.ApplicationStopping);
        var stop=linked.Token;
        try
        {
            while(!stop.IsCancellationRequested)
            {
                Task next;
                lock(gate)next=pulse.Task;
                await ctx.Response.WriteAsync("recordings\n",stop);
                await ctx.Response.Body.FlushAsync(stop);
                await next.WaitAsync(stop);
            }
        }
        catch(OperationCanceledException) when(stop.IsCancellationRequested){}
        catch(IOException){}
    }
}
