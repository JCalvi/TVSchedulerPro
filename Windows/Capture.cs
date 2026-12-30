using System.Diagnostics;
using System.Xml.Linq;
using System.Text.RegularExpressions;

sealed class Graph : IAsyncDisposable
{
    readonly Process process;
    string stop = "";
    public string Share {get;private set;} = "";
    public int Id=>process.Id;
    public bool Exited => process.HasExited;
    public bool Clean {get;private set;}
    public Guid? RecordingId;
    public readonly CaptureMetrics Metrics=new();
    public int BufferMiB {get;private set;}=50;
    public long LastProgress=Environment.TickCount64;
    public volatile string Failure="";
    public volatile string BufferStatus="";
    public string Signal {get;private set;} = "";
    Graph(Process p) => process=p;

    static Process Launch(string name,object[] args,int bufferMiB=50)
    {
        var info = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"win",name+".exe")) {
            WorkingDirectory=AppContext.BaseDirectory, UseShellExecute=false,
            RedirectStandardInput=name=="StreamProducer" && args.Length==4 && args[3] is "-live",
            CreateNoWindow=true, RedirectStandardOutput=true };
        if(name=="StreamProducer")info.Environment["TVSP_RING_MIB"]=bufferMiB.ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach(var arg in args) info.ArgumentList.Add(arg.ToString()!);
        return Process.Start(info) ?? throw new IOException("Cannot start "+name);
    }
    public static async Task<XElement[]> Query(string name,params object[] args)
    {
        using var p=Launch(name,args);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try
        {
            var output=await p.StandardOutput.ReadToEndAsync(timeout.Token);
            await p.WaitForExitAsync(timeout.Token);
            var i=output.IndexOf("<items>",StringComparison.Ordinal);
            if(p.ExitCode!=0 || i<0) throw new IOException($"{name} returned {p.ExitCode}. {output}");
            return XElement.Parse(output[i..]).Elements("item").ToArray();
        }
        finally { if (!p.HasExited) p.Kill(true); }
    }
    readonly TaskCompletionSource<bool> ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
    public async Task WaitReady(CancellationToken ct)
    {
        if(!await ready.Task.WaitAsync(ct))throw new IOException("Producer failed signal validation");
    }
    public static Task<Graph> Start(string name,CancellationToken ct,params object[] args)=>StartCore(name,ct,false,args);
    public static Task<Graph> Producer(State config,CancellationToken ct,bool live,params object[] args)=>
        StartCore("StreamProducer",ct,live,live ? [..args,"-live"] : args,config.BufferMiB);
    public static Task<Graph> Consumer(Guid id,CancellationToken ct,object[] args)=>StartCore("StreamConsumer",ct,false,args,50,id);
    // One outstanding request under Recorder.access. Discard the graph on any timeout.
    volatile TaskCompletionSource<bool>? reply;
    public bool CanRetune=>process.StartInfo.RedirectStandardInput&&!Exited&&ready.Task.IsCompletedSuccessfully&&ready.Task.Result;
    public bool Retuned {get;private set;}
    public async Task Retune(int frequency,int bandwidth,CancellationToken ct)
    {
        var ack=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        reply=ack;
        var command=new byte[8];
        BitConverter.TryWriteBytes(command.AsSpan(),frequency);
        BitConverter.TryWriteBytes(command.AsSpan(4),bandwidth);
        await process.StandardInput.BaseStream.WriteAsync(command,ct);
        if(!await ack.Task.WaitAsync(ct))throw new IOException("Retune rejected");
        Retuned=true;
    }
    static async Task<Graph> StartCore(string name,CancellationToken ct,bool early,object[] args,int bufferMiB=50,Guid? recordingId=null)
    {
        var g=new Graph(Launch(name,args,bufferMiB)){RecordingId=recordingId,BufferMiB=bufferMiB};
        string stage="before graph build",detail="";
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            while(await g.process.StandardOutput.ReadLineAsync(timeout.Token) is string line)
            {
                line=line.Trim();
                g.Observe(line);
                if(line=="GRAPH_BUILT")stage="during graph run";
                if(line.StartsWith("LOG:")||line.StartsWith("ERROR:")||line.StartsWith("WARNING:"))
                    detail=(detail+" "+line).Trim();
                if(detail.Length>500)detail=detail[^500..];
                if(line.StartsWith("STOP_EVENT:")) g.stop=line[11..].Trim();
                if(line.StartsWith("SHARE_NAME:")) g.Share=line[11..].Trim();
                if(line=="GRAPH_RUNNING")g.ready.TrySetResult(true);
                if((line=="GRAPH_RUNNING" || (early&&(line=="LIVE_RING_WAIT"||line=="LIVE_DATA_START"))) && g.stop!="" && (name!="StreamProducer" || g.Share!=""))
                {
                    g.drain=g.Drain();
                    return g;
                }
            }
            await g.process.WaitForExitAsync(timeout.Token);
            throw new IOException($"{name} exited {stage} (exit {g.process.ExitCode}). {detail}".TrimEnd());
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested)
        {
            await g.DisposeAsync();
            throw new IOException($"{name} startup timed out {stage}. {detail}".TrimEnd());
        }
        catch { await g.DisposeAsync(); throw; }
    }
    void Observe(string line)
    {
        if(line=="WRITER_PROGRESS")Interlocked.Exchange(ref LastProgress,Environment.TickCount64);
        if(RecordingId is not Guid id)return;
        if(line.StartsWith("DISK:") || line.StartsWith("BUFFER:") || line.StartsWith("WARNING:") || line.StartsWith("SIGNAL_DATA:") || line.StartsWith("ERROR:"))
        {
            Metrics.Observe(line);
            CaptureHistory.Write(id,line);
        }
    }
    Task drain=Task.CompletedTask;
    async Task Drain()
    {
        try
        {
        while(await process.StandardOutput.ReadLineAsync() is string line)
        {
            if(line.StartsWith("ERROR:") && Failure=="")Failure=line[6..].Trim();
            if(line.StartsWith("BUFFER:") || line.StartsWith("WARNING:Buffer "))
                BufferStatus=line[(line.IndexOf(':')+1)..].Trim();
            if(line=="RETUNE_OK"||line=="RETUNE_FAILED")reply?.TrySetResult(line=="RETUNE_OK");
            if(line.Trim()=="GRAPH_RUNNING")ready.TrySetResult(true);
            Observe(line);
            if(line.StartsWith("SIGNAL_DATA:")) Signal=line[12..].Trim();
            else if(line.StartsWith("WARNING:")) Console.Error.WriteLine(line);
        }
        }
        finally {ready.TrySetResult(false);reply?.TrySetResult(false);}
    }
    public async ValueTask DisposeAsync()
    {
        try
        {
            if(!Exited && stop!="")
            {
                using var ev=EventWaitHandle.OpenExisting(stop);
                ev.Set();
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
                Clean=process.ExitCode==0;
            }
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); }
        finally
        {
            try
            {
                if(!Exited) process.Kill(true);
                await drain.WaitAsync(TimeSpan.FromSeconds(2));
            }
            catch(Exception ex) { Clean=false;Console.Error.WriteLine(ex); }
            if(Failure!="")Clean=false;
            process.Dispose();
        }
    }
}

partial class Recorder(Store store,ILogger<Recorder> log) : BackgroundService
{
    record Feed(string Tuner,Graph Producer);
    record Session(Feed Feed,Graph Consumer,int Mode)
    {
        readonly ProgressWatch watch=new(Environment.TickCount64);
        public bool Stalled(string path)
        {
            if(Mode==1)return false; // DVR-MS uses a different writer.
            long now=Environment.TickCount64;
            if(!watch.Due(now))return false;
            long? position=null;
            try
            {
                // Support older filters too. Preallocated length alone is not progress.
                if(File.Exists(path+".info"))
                {
                    using var stream=File.Open(path+".info",FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                    if(stream.Length>=8)position=new BinaryReader(stream).ReadInt64();
                }
                else if(File.Exists(path))position=new FileInfo(path).Length;
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException) {}
            return watch.Stalled(now,Interlocked.Read(ref Consumer.LastProgress),position);
        }
    }
    readonly Dictionary<(int,int),Feed> feeds=new();
    readonly Dictionary<Guid,Session> active=new();
    // Only the scheduler touches these reservations, under access. Graph construction
    // runs independently and returns ownership of both handles to the scheduler.
    record Opening(Job Job,string Tuner,Task<Session?> Work);
    readonly Dictionary<(int,int),Opening> opening=new();
    bool Reserved(string tuner)=>opening.Values.Any(o=>StringComparer.OrdinalIgnoreCase.Equals(o.Tuner,tuner));
    readonly SemaphoreSlim access=new(1);
    internal record ProducerInfo(int Id,string Device,int Frequency,int Bandwidth,string Status,string[] Recordings);
    internal async Task<ProducerInfo[]> Producers()
    {
        await access.WaitAsync();
        try
        {
            var jobs=store.Current.Jobs.ToDictionary(j=>j.Id);
            return feeds.Select(pair=>{
                var feed=pair.Value;
                var titles=active.Where(x=>x.Value.Feed==feed).Select(x=>
                    jobs.TryGetValue(x.Key,out var j)?j.Show.Channel+" · "+j.Show.Title+
                    (x.Value.Consumer.BufferStatus is {Length:>0} buffer?" · "+buffer:""):x.Key.ToString()).ToArray();
                return new ProducerInfo(feed.Producer.Id,feed.Tuner,pair.Key.Item1,pair.Key.Item2,
                    feed.Producer.Exited?"Stopped":$"Running · {feed.Producer.BufferMiB} MiB",titles);
            }).ToArray();
        }
        finally { access.Release(); }
    }
    public async Task<Channel[]> Scan(int frequency,int bandwidth)
    {
        if(frequency<=0 || bandwidth<=0) throw new InvalidDataException("Invalid tuning parameters");
        await access.WaitAsync();
        try
        {
            if(Free()==null)await DropWarmLocked();
            var tuner=Free() ?? throw new InvalidDataException("No free tuner");
            var items=await Graph.Query("scan",frequency,bandwidth,tuner);
            return items.Select(e=>Import.Scan(e,frequency,bandwidth)).ToArray();
        }
        finally { access.Release(); }
    }
    bool Available(string t)=>!Reserved(t) && !guideTuners.ContainsKey(t) && !feeds.Values.Any(f=>string.Equals(f.Tuner,t,StringComparison.OrdinalIgnoreCase));
    string? Free() => store.Current.Tuners.FirstOrDefault(Available);
    async Task ReleaseUnused()
    {
        foreach(var pair in feeds.ToArray())
            if(!opening.ContainsKey(pair.Key)&&!active.Values.Any(s=>s.Feed==pair.Value)&&live?.Feed!=pair.Value&&warmFeed!=pair.Value)
            {
                feeds.Remove(pair.Key);
                await pair.Value.Producer.DisposeAsync();
            }
    }
    static async Task<(Channel Channel,string? Map)> RecordingChannel(Graph producer,Channel saved,CancellationToken ct)
    {
        if(saved.Mode==0)return (saved,null); // Full transport capture is unfiltered.
        using var ring=new LiveRing(producer.Share);
        var probe=new LiveProgramme(saved,recording:true);
        var input=new byte[64*1024];
        long deadline=Environment.TickCount64+2000;
        do
        {
            ct.ThrowIfCancellationRequested();
            int count=ring.Read(input);
            if(count==0){await Task.Delay(10,ct);continue;}
            probe.Filter(input.AsSpan(0,count));
            if(probe.RecordingSelection() is {} selected)
                return (selected,selected.Mode==2?probe.MuxArgument(selected):null);
        }while(Environment.TickCount64<deadline&&!producer.Exited);
        throw new IOException($"No verified PMT for {saved.Name} (service {saved.ProgramId}). Check signal and channel settings.");
    }

    readonly RetentionWarnings retentionWarnings=new();
    void RetentionUnavailable(string drive,Exception error)
    {
        if(retentionWarnings.Due(drive,Environment.TickCount64))
            log.LogWarning(new EventId(1105,"RetentionDeferred"),error,
                "Could not clean up recordings on {Drive}. Retaining entries for retry.",drive);
    }
    async Task Start(Job j,CancellationToken ct)
    {
        var config=store.Current;
        var c=config.Channels[j.Show.Channel];
        if(opening.ContainsKey(c.Mux))return;
        string? tuner=null;
        // Never use a previous frequency's GRAPH_RUNNING for a recording.
        if(feeds.TryGetValue(c.Mux,out var previous)&&previous.Producer.Retuned)
        {
            if(live?.Feed==previous)await StopLiveLocked();
            else await DropWarmLocked();
        }
        if(!feeds.TryGetValue(c.Mux,out var feed))
        {
            if(Free()==null)await DropWarmLocked();
            tuner=Free();
            if(tuner==null && guideTuners.Count>0)
            {
                var victim=guideTuners.Last();
                victim.Value.Cancel.Cancel();
                try {await victim.Value.Scan;}
                catch(Exception ex){log.LogDebug(ex,"Guide tuner yielded to recording");}
                guideTuners.Remove(victim.Key);
                tuner=Free();
            }
            if(tuner==null && live!=null && !Reserved(live.Feed.Tuner) && !active.Values.Any(s=>s.Feed==live.Feed))
            {
                await StopLiveLocked();
                tuner=Free();
            }
            if(tuner==null)
            {
                store.Set(j.Id,x=>x.Pending ? x with {Status="Conflict"} : x);
                return;
            }
        }
        var assigned=feed?.Tuner??tuner!;
        BeginOpening(j,c.Mux,assigned,()=>OpenRecording(config,j,c,assigned,feed,ct));
    }
    void BeginOpening(Job job,(int,int) mux,string tuner,Func<Task<Session?>> launch)
    {
        opening.Add(mux,new(job,tuner,Task.Run(launch)));
    }
    async Task<Session?> OpenRecording(State config,Job j,Channel channel,string tuner,Feed? shared,CancellationToken ct)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(70));
        var feed=shared??new Feed(tuner,await Graph.Producer(config,limit.Token,false,channel.Frequency,channel.Bandwidth,tuner));
        Session? result=null;
        try
        {
            result=await Connect(config,j,channel,feed,limit.Token);
            return result;
        }
        finally
        {
            if(result==null&&shared==null)await feed.Producer.DisposeAsync();
        }
    }
    async Task<Session?> Connect(State config,Job j,Channel c,Feed feed,CancellationToken ct)
    {
        await feed.Producer.WaitReady(ct);
        if(!store.Current.Jobs.Contains(j))return null;
        var savedChannel=c;
        if(j.Mode is >=0 and <=3) c=c with {Mode=j.Mode};
        else if(c.Mode<0) c=c with {Mode=Math.Clamp(config.Int("capture.deftype",2),0,3)};
        var saved=c;
        var selection=await RecordingChannel(feed.Producer,saved,ct);
        c=selection.Channel;
        if(!store.Current.Jobs.Contains(j)||j.End<=DateTimeOffset.UtcNow)return null;
        if(c!=saved)
            CaptureHistory.Write(j.Id,$"PMT override {saved.Name}: service {saved.ProgramId} -> {c.ProgramId}, video {saved.Video} -> {c.Video}, audio {saved.Audio}/{saved.AudioType} -> {c.Audio}/{c.AudioType}");
        var ext=c.Mode switch {1=>"dvr-ms",3=>"mpg",_=>"ts"};
        var path=config.RecordingPath(store,j,ext,RetentionUnavailable);
        Graph consumer;
        try
        {
            if(path.Length>=260) throw new IOException("Recording path exceeds DirectShow limit");
            bool claimed=false;
            store.Set(j.Id,x=>{
                if(x!=j||!x.Pending||x.End<=DateTimeOffset.UtcNow||store.Current.Channels.GetValueOrDefault(j.Show.Channel)!=savedChannel)return x;
                claimed=true;return x with {Status="Starting",File=path,RetryAt=null,CaptureStarted=DateTimeOffset.Now};
            });
            if(!claimed){File.Delete(path);return null;}
            _=TaskQueue.Start(store,config.Get("tasks.pretask"),path,feed.Tuner,c.Mode);
            CaptureHistory.Write(j.Id,$"Starting {c.Name} {c.Frequency} kHz service {c.ProgramId} video {c.Video} audio {c.Audio}/{c.AudioType} mode {c.Mode} buffer {feed.Producer.BufferMiB} MiB {selection.Map} signal {feed.Producer.Signal}");
            object[] args=[feed.Producer.Share,c.ProgramId,c.Video,c.Audio,c.AudioType,c.Mode,path];
            if(selection.Map!=null)args=[..args,selection.Map];
            consumer=await Graph.Consumer(j.Id,ct,args);
        }
        catch
        {
            // Keep any partial stream but release an unused reservation for retries.
            try
            {
                var empty=new FileInfo(path);
                if(empty.Exists && empty.Length==0 && empty.LinkTarget==null)empty.Delete();
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            { log.LogWarning(e,"Could not release empty capture file"); }
            throw;
        }
        try
        {
            store.Set(j.Id,x=>x.Status=="Starting"&&x.File==path ? x with {Status="Recording",Error="",CaptureStarted=DateTimeOffset.Now} : x);
            return new(feed,consumer,c.Mode);
        }
        catch { await consumer.DisposeAsync(); throw; }
    }
    void FailedStart(Job j,Exception error)
    {
        if(!store.Current.Jobs.Any(x=>x.Id==j.Id&&x.Pending&&(x==j||x.Status=="Starting")))return;
        CaptureHistory.Write(j.Id,"Start failed "+error.Message);
        log.LogError(error,"Cannot record {Title}",j.Show.Title);
        var retry=DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(store.Current.Int("capture.capturefailedtimeout",60),60,240));
        store.Set(j.Id,x=>x.Pending&&(x==j||x.Status=="Starting") ? CaptureHistory.Retry(x,retry,error.Message) : x);
        if(store.Current.Jobs.FirstOrDefault(x=>x.Id==j.Id) is {Status:"Partial"} partialJob)ReportPartial(partialJob);
        else Mail.Notify(store.Current,"onwarning",error.Message);
        _=TaskQueue.Start(store,store.Current.Get("tasks.starterrortask"));
    }
    async Task CollectStarts(bool shutdown)
    {
        foreach(var (mux,pending) in opening.ToArray())
        {
            if(!shutdown&&!pending.Work.IsCompleted)continue;
            opening.Remove(mux);
            var j=pending.Job;
            try
            {
                Session? session;
                try { session=await pending.Work; }
                catch(Exception e)
                {
                    if(!shutdown)FailedStart(j,e);
                    continue;
                }
                if(session==null)continue;
                feeds[mux]=session.Feed;
                active.Add(j.Id,session);
                if(shutdown)continue;
                var current=store.Current;
                if(current.Jobs.FirstOrDefault(x=>x.Id==j.Id) is not {Status:"Recording"} started)continue;
                CaptureHistory.Write(j.Id,$"Started {j.Show.Channel} on {pending.Tuner} → {started.File}");
                _=TaskQueue.Start(store,current.Get("tasks.capturedetailstask"),started.File,pending.Tuner,session.Mode);
            }
            catch(Exception e) { log.LogError(e,"Could not process capture startup for {Id}",j.Id); }
        }
    }
    DateTimeOffset nextCleanup;
    void ReportPartial(Job job)
    {
        string warning=$"Partial recording: {job.Show.Title} — {job.Error}";
        CaptureHistory.Write(job.Id,warning);
        log.LogWarning(new EventId(1104,"PartialRecording"),"{Warning}",warning);
        Mail.Notify(store.Current,"onwarning",warning+"\n"+string.Join("\n",CaptureHistory.Timeline(job)));
    }
    async Task Tick(CancellationToken ct)
    {
        await CollectStarts(false);
        foreach(var (id,s) in active.ToArray())
        try
        {
            var j=store.Current.Jobs.FirstOrDefault(x=>x.Id==id);
            if(j==null)
            {
                active.Remove(id);
                await s.Consumer.DisposeAsync();
                log.LogWarning("Released orphaned capture {Id}",id);
                continue;
            }
            var stalled=j.Pending && j.End>DateTimeOffset.Now && s.Stalled(j.File);
            var consumerExited=s.Consumer.Exited;
            var failed=stalled || consumerExited || s.Consumer.Failure!="" ||
                s.Feed.Producer.Exited || s.Feed.Producer.Failure!="";
            if(!failed && j.Pending && j.End>DateTimeOffset.UtcNow) continue;
            active.Remove(id);
            await s.Consumer.DisposeAsync();
            var ok=!failed && s.Consumer.Clean && File.Exists(j.File) && new FileInfo(j.File).Length>0;
            var reason=s.Consumer.Failure!=""?s.Consumer.Failure:
                s.Feed.Producer.Failure!=""?s.Feed.Producer.Failure:
                s.Feed.Producer.Exited?"Tuner producer stopped":
                stalled?"No FileWriter progress for 60 seconds":
                consumerExited?"Recording consumer exited unexpectedly":
                !s.Consumer.Clean?"Recording consumer failed to close cleanly":"No usable output";
            var stoppedEmpty=j.StopAt.HasValue&&!failed&&s.Consumer.Clean&&!ok;
            store.Set(id,x=>!x.Pending?x:ok?CaptureHistory.Completed(x,DateTimeOffset.Now):
                stoppedEmpty?CaptureHistory.Terminal(x,x.Repeat is >=1 and <=4?"Skipped":"Cancelled",""):CaptureHistory.Interrupted(x,DateTimeOffset.Now,reason));
            var closed=store.Current.Jobs.FirstOrDefault(x=>x.Id==id);
            if(closed?.Status=="Partial")
            {
                ReportPartial(closed);
                continue;
            }
            if(stoppedEmpty)
            {
                CaptureHistory.Write(id,"Stopped before recording data arrived");
                continue;
            }
            CaptureHistory.Write(id,ok?"Closed "+j.File:reason+" "+j.File);
            var quality=s.Consumer.Metrics.Summary;
            bool analyse=ok && j.File.EndsWith(".ts",StringComparison.OrdinalIgnoreCase);
            CaptureHistory.Write(id,"Quality: "+quality+(analyse?" · TS analysis pending":" · TS not analysed"));
            if(!ok && j.Pending)
            {
                Mail.Notify(store.Current,"onwarning",reason);
                _=TaskQueue.Start(store,store.Current.Get("tasks.nodataerrortask"),j.File,s.Feed.Tuner,s.Mode);
                continue;
            }
            if(analyse)_=TransportCheck.Analyse(j,ct,quality);
            if(j.Status!="Recording") continue;
            var state=store.Current;
            if(ok)
            {
                try { if(j.End>=j.Show.End)Classic.RememberEpisode(store.DataDirectory,j.Show); }
                catch(Exception ex){log.LogWarning(ex,"Could not save recording to repeat history");}
                try { state.SaveDetails(j,log); }
                catch(Exception ex){log.LogWarning(ex,"Could not save recording metadata");}
            }
            if(ok)
            {
                var file=new FileInfo(j.File);
                store.Update(x=>x with {Managed=[..x.Managed.Where(old=>!old.File.Equals(j.File,StringComparison.OrdinalIgnoreCase)),new(j.File,j.KeepDays is >0 and <=999?DateTimeOffset.Now.AddDays(j.KeepDays):DateTimeOffset.MaxValue,file.Length,file.LastWriteTimeUtc)]});
            }
            if(ok) Mail.Notify(state,"capfinished",Mail.CaptureFinishedBody(j.Show.Title,j.File));
            else Mail.Notify(state,"onwarning",j.Show.Title+" "+j.File);
            _=TaskQueue.Start(store,ok?(j.TaskName==""&&j.Repeat==5?state.Get("tasks.deftask"):j.TaskName):state.Get("tasks.nodataerrortask"),j.File,s.Feed.Tuner,s.Mode);
        }
        catch(Exception e) when(!ct.IsCancellationRequested) { log.LogError(e,"Capture processing failed for {Id}",id); }
        try { await ReapLiveLocked(); await ReleaseUnused(); }
        catch(Exception e) when(!ct.IsCancellationRequested) { log.LogError(e,"Tuner cleanup failed"); }
        try { store.Update(s=>s.Advance(DateTimeOffset.Now)); }
        catch(Exception e) { log.LogError(e,"Could not advance recurring recordings"); }
        foreach(var j in store.Current.Jobs.Where(j=>j.Pending && j.Start<=DateTimeOffset.UtcNow).OrderBy(j=>j.Start))
        try
        {
            if(active.ContainsKey(j.Id)||opening.Values.Any(o=>o.Job.Id==j.Id))continue;
            if(j.End<=DateTimeOffset.UtcNow)
            {
                store.Set(j.Id,x=>x.Pending ? CaptureHistory.Terminal(x,"Missed",x.Error) : x);
                if(store.Current.Jobs.FirstOrDefault(x=>x.Id==j.Id) is {Status:"Partial"} expired)ReportPartial(expired);
                continue;
            }
            if(j.RetryAt>DateTimeOffset.UtcNow) continue;
            try { await Start(j,ct); }
            catch(Exception e) when(!ct.IsCancellationRequested) { FailedStart(j,e); }
        }
        catch(Exception e) when(!ct.IsCancellationRequested) { log.LogError(e,"Schedule processing failed for {Id}",j.Id); }
        if(DateTimeOffset.UtcNow>=nextCleanup)
        {
            nextCleanup=DateTimeOffset.UtcNow.AddMinutes(1);
            try { store.Update(s=>s.Purge(warning:RetentionUnavailable)); }
            catch(Exception e) { log.LogError(e,"Recording expiry failed"); }
            try { store.Update(s=>s.HistoryHours>0?s.Cleanup(s.HistoryHours*60,s.DeleteHistory,-1):s); }
            catch(Exception e) { log.LogError(e,"Schedule history cleanup failed"); }
        }
    }
    internal volatile string WakeStatus="Checking";
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try
        {
            using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1));
            using var wake=new WakeTimer(log);
            using var indicators=new CaptureIndicators(log);
            do
            {
                await access.WaitAsync(ct);
                try
                {
                    await Tick(ct);
                    wake.Refresh(store.Current);
                    WakeStatus=wake.Status;
                    indicators.Update(store.Current.On("server.kbled"),active.Count);
                }
                catch(Exception e) when(!ct.IsCancellationRequested) { log.LogError(e,"Scheduler tick failed"); }
                finally { access.Release(); }
            } while(await timer.WaitForNextTickAsync(ct));
        }
        finally
        {
            await access.WaitAsync();
            try
            {
                shuttingDown=true;
                await CollectStarts(true);
                await StopLiveLocked();
                await DropWarmLocked();
                await Task.WhenAll(active.Values.Select(s=>s.Consumer.DisposeAsync().AsTask()));
                await Task.WhenAll(feeds.Values.Select(f=>f.Producer.DisposeAsync().AsTask()));
            }
            finally { access.Release(); }
        }
    }
}
