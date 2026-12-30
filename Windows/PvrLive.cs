using System.Diagnostics;
using System.IO.MemoryMappedFiles;

// Live viewing uses the producer's existing RAM ring, not a recording consumer.
// All tuner ownership changes occur under Recorder.access.
partial class Recorder
{
    sealed record LiveCapture(Feed Feed,Channel Channel,CancellationTokenSource Stop)
    {
        public Primed? Startup;
        public int Transport=-1;
        public long Floor;
        public int Reject=-1;
    }
    int warmTransport=-1,warmReject=-1;
    long warmFloor;
    static async Task<LiveRing> OpenRing(Graph producer,CancellationToken ct)
    {
        long deadline=Environment.TickCount64+5000;
        while(true)
        {
            ct.ThrowIfCancellationRequested();
            try {return new LiveRing(producer.Share);}
            catch(FileNotFoundException) when(!producer.Exited&&Environment.TickCount64<deadline)
            {await Task.Delay(10,ct);}
        }
    }

    // Probe only new bytes after the driver's acknowledgement. The previous
    // multiplex may still be buffered upstream and can have identical AV PIDs.
    sealed record Primed(long Floor,long Cursor,LiveProgramme Filter,byte[] Bytes);
    async Task<Primed> RetuneLocked(Feed source,Channel channel,Stopwatch elapsed,CancellationToken ct)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(1800);
        var token=timeout.Token;
        using var ring=new LiveRing(source.Producer.Share);
        await source.Producer.Retune(channel.Frequency,channel.Bandwidth,token);
        log.LogInformation("PVR live {Channel}: retune acknowledged at {Ms} ms",channel.Name,elapsed.ElapsedMilliseconds);
        long floor=ring.StartAtHead();
        using var startup=new MemoryStream();
        var probe=new LiveProgramme(channel,warmTransport);
        byte[] input=new byte[64*1024];
        var timing=new LiveTiming();
        while(true)
        {
            token.ThrowIfCancellationRequested();
            int count=ring.Read(input);
            if(count==0){await Task.Delay(10,token);continue;}
            startup.Write(probe.Filter(input.AsSpan(0,count)));
            if(startup.Length>1024*1024)throw new IOException("Excess startup data");
            timing.Observe(probe,elapsed.ElapsedMilliseconds);
            if(probe.Payload)
            {
                log.LogInformation("PVR live {Channel}: retune confirmed {Timing}",channel.Name,timing);
                return new(floor,ring.Cursor,probe,startup.ToArray());
            }
        }
    }
    sealed class LiveTiming
    {
        long sync=-1,pat=-1,pmt=-1,av=-1;
        public void Observe(LiveProgramme filter,long ms)
        {
            if(sync<0&&filter.Synced)sync=ms;
            if(pat<0&&filter.Transport>=0)pat=ms;
            if(pmt<0&&filter.SelectedService>=0)pmt=ms;
            if(av<0&&filter.Payload)av=ms;
        }
        public override string ToString()=>$"sync={sync} PAT={pat} PMT={pmt} payload={av} ms";
    }
    LiveCapture? live;
    Feed? warmFeed;
    long warmUntil;
    bool shuttingDown;

    async Task DropWarmLocked()
    {
        warmFeed=null;
        await ReleaseUnused();
    }
    async Task StopLiveLocked()
    {
        var s=live;
        live=null;
        s?.Stop.Cancel();
        warmFeed=null;
        await ReleaseUnused();
    }
    async Task ReapLiveLocked()
    {
        if(warmFeed!=null&&(warmFeed.Producer.Exited||Environment.TickCount64>=warmUntil))
            await DropWarmLocked();
        var s=live;
        if(s==null)return;
        bool stop=s.Feed.Producer.Exited;
        if(!stop&&Free()==null&&!active.Values.Any(x=>x.Feed==s.Feed))
        {
            var now=DateTimeOffset.UtcNow;
            stop=store.Current.Jobs.Any(j=>j.Pending&&!active.ContainsKey(j.Id)&&
                j.Start<=now.AddSeconds(30)&&j.End>now&&
                store.Current.Channels.TryGetValue(j.Show.Channel,out var c)&&!feeds.ContainsKey(c.Mux));
        }
        if(stop)await StopLiveLocked();
    }

    async Task<LiveCapture> StartLive(int id,Stopwatch elapsed,CancellationToken request)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(request);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var ct=timeout.Token;
        // Kodi closes the previous HTTP connection before opening another.
        // Allow its cleanup to complete; never steal another active viewer.
        long deadline=Environment.TickCount64+1500;
        while(true)
        {
            await access.WaitAsync(ct);
            if(live==null)break;
            access.Release();
            if(Environment.TickCount64>=deadline)throw new InvalidDataException("Live tuner busy");
            await Task.Delay(40,ct);
        }
        try
        {
            if(shuttingDown)throw new InvalidDataException("Service stopping");
            var config=store.Current;
            var c=PvrApi.ChannelFor(config,id);
            var now=DateTimeOffset.UtcNow;
            if(opening.ContainsKey(c.Mux)||config.Jobs.Any(j=>j.Pending&&!active.ContainsKey(j.Id)&&j.Start<=now.AddSeconds(90)&&j.End>now))
                throw new InvalidDataException("Scheduled recording has priority");
            bool reused=feeds.TryGetValue(c.Mux,out var feed);
            Primed? startup=null;
            long floor=0;
            int reject=-1;
            string mode=reused?"reused":"new";
            if(warmFeed is {} warm)
            {
                if(warm==feed&&!warm.Producer.Exited)
                {
                    floor=warmFloor;
                    reject=warmReject;
                }
                else
                {
                    if(!reused&&warmTransport>=0&&Environment.TickCount64<warmUntil&&
                        warm.Producer.CanRetune&&!Reserved(warm.Tuner)&&!active.Values.Any(x=>x.Feed==warm)&&
                        config.Tuners.Contains(warm.Tuner))
                    {
                        try
                        {
                            startup=await RetuneLocked(warm,c,elapsed,ct);
                            floor=startup.Floor;
                            reject=warmTransport;
                            var old=feeds.Single(pair=>pair.Value==warm).Key;
                            feeds.Remove(old);
                            feeds[c.Mux]=feed=warm;
                            reused=true;
                            mode="retuned";
                        }
                        catch(Exception ex) when(ex is IOException or OperationCanceledException or InvalidOperationException or UnauthorizedAccessException)
                        {
                            log.LogWarning("PVR live retune failed after {Ms} ms, rebuilding: {Reason}",elapsed.ElapsedMilliseconds,ex.Message);
                        }
                    }
                    if(startup==null)await DropWarmLocked();
                    ct.ThrowIfCancellationRequested();
                }
            }
            if(!reused)
            {
                var tuner=Free()??throw new InvalidDataException("No free tuner");
                var producer=await Graph.Producer(config,ct,true,c.Frequency,c.Bandwidth,tuner);
                feeds[c.Mux]=feed=new(tuner,producer);
            }
            if(feed==null||feed.Producer.Exited)throw new IOException("Producer unavailable");
            warmFeed=null;
            live=new(feed,c,new CancellationTokenSource()){Floor=floor,Reject=reject,Startup=startup};
            log.LogInformation("PVR live {Channel}: {Mode} multiplex {Frequency}",c.Name,mode,c.Frequency);
            return live;
        }
        catch {await ReleaseUnused();throw;}
        finally {access.Release();}
    }

    internal async Task StreamLive(HttpContext ctx,int id)
    {
        LiveCapture? s=null;
        bool sent=false;
        var elapsed=Stopwatch.StartNew();
        try
        {
            s=await StartLive(id,elapsed,ctx.RequestAborted);
            using var stop=CancellationTokenSource.CreateLinkedTokenSource(s.Stop.Token,ctx.RequestAborted);
            var ct=stop.Token;
            using var ring=await OpenRing(s.Feed.Producer,ct);
            ring.Minimum=s.Floor;
            var startup=s.Startup;
            if(startup!=null)ring.Cursor=startup.Cursor;
            var filter=startup?.Filter??new LiveProgramme(s.Channel,s.Reject);
            var timing=new LiveTiming();
            bool reported=false;
            string? lastOverride=null;
            var input=new byte[64*1024];
            long progress=Environment.TickCount64;
            ctx.Response.ContentType="video/mp2t";
            ctx.Response.Headers["Cache-Control"]="no-store";
            while(!ct.IsCancellationRequested)
            {
                int count=startup?.Bytes.Length??ring.Read(input);
                if(count>0)
                {
                    var output=startup?.Bytes??filter.Filter(input.AsSpan(0,count));
                    startup=s.Startup=null;
                    if(filter.PidOverride!=lastOverride)
                    {
                        lastOverride=filter.PidOverride;
                        if(lastOverride!=null)
                            log.LogInformation("PVR live {Channel} service {Service}: using PMT {Pids} instead of saved video {Video}, audio {Audio}",
                                s.Channel.Name,filter.SelectedService,lastOverride,s.Channel.Video,s.Channel.Audio);
                    }
                    if(!reported)
                    {
                        timing.Observe(filter,elapsed.ElapsedMilliseconds);
                        if(filter.Payload)
                        {
                            s.Transport=filter.Transport;
                            log.LogInformation("PVR live {Channel}: {Timing}",s.Channel.Name,timing);
                            reported=true;
                        }
                    }
                    if(output.Length>0)
                    {
                        using var write=CancellationTokenSource.CreateLinkedTokenSource(ct);
                        write.CancelAfter(TimeSpan.FromSeconds(5));
                        await ctx.Response.Body.WriteAsync(output,write.Token);
                        await ctx.Response.Body.FlushAsync(write.Token);
                        if(!sent)log.LogInformation("PVR live {Channel}: first TS bytes after {Ms} ms (service {Service})",s.Channel.Name,elapsed.ElapsedMilliseconds,filter.SelectedService);
                        sent=true;
                        progress=Environment.TickCount64;
                    }
                }
                if(Environment.TickCount64-progress>10000)
                    throw new IOException("No selected programme data");
                if(count==0)await Task.Delay(15,ct);
            }
        }
        catch(OperationCanceledException) when(ctx.RequestAborted.IsCancellationRequested||s!=null)
        {if(ctx.Response.HasStarted)ctx.Abort();}
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            log.LogWarning("PVR live failed: {Reason}",e.Message);
            if(ctx.Response.HasStarted)ctx.Abort();
            else ctx.Response.StatusCode=503;
        }
        finally
        {
            if(s!=null)
            {
                await access.WaitAsync();
                try
                {
                    if(ReferenceEquals(live,s))
                    {
                        live=null;
                        // Only an intentional client disconnect from a working
                        // stream earns a short warm lease. Recording/scan can reclaim it.
                        if(sent&&ctx.RequestAborted.IsCancellationRequested&&!s.Stop.IsCancellationRequested&&!s.Feed.Producer.Exited&&!shuttingDown)
                        {
                            warmFeed=s.Feed;
                            warmTransport=s.Transport;
                            warmFloor=s.Floor;
                            warmReject=s.Reject;
                            warmUntil=Environment.TickCount64+12000;
                        }
                        await ReleaseUnused();
                    }
                }
                finally {access.Release();s.Stop.Dispose();}
            }
            log.LogInformation("PVR live ended after {Ms} ms",elapsed.ElapsedMilliseconds);
        }
    }
}

// Mirrors SHARED_DATA in tools/TSMemoryShare/src/SharedMem.h. The legacy
// writer publishes pointer then wrap count; tolerate transient wrap snapshots.
// Do not modify the producer or the ring and never read unwritten bytes.
sealed class LiveRing : IDisposable
{
    internal const int Header=20;
    readonly int Capacity;
    readonly MemoryMappedFile map;
    readonly MemoryMappedViewAccessor view;
    long lastHead=-1,cursor=-1;
    public LiveRing(string name)
    {
        map=MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.Read);
        try
        {
            using var header=map.CreateViewAccessor(0,Header,MemoryMappedFileAccess.Read);
            Capacity=header.ReadInt32(8);
            if(Capacity<16*1024*1024 || Capacity>256*1024*1024 || Capacity%(1024*1024)!=0)
                throw new IOException("Invalid tuner buffer size. Update both capture filters.");
            view=map.CreateViewAccessor(0,Header+Capacity,MemoryMappedFileAccess.Read);
        }
        catch {map.Dispose();throw;}
    }
    long Head()
    {
        for(int i=0;i<4;i++)
        {
            int lap=view.ReadInt32(4),pos=view.ReadInt32(0);
            Thread.MemoryBarrier();
            int lap2=view.ReadInt32(4),pos2=view.ReadInt32(0);
            if(lap!=lap2||pos!=pos2||lap<0||pos<0||pos>=Capacity)continue;
            long head=(long)lap*Capacity+pos;
            // A partially published wrap looks like a backwards cursor.
            if(head<lastHead)continue;
            lastHead=head;return head;
        }
        return -1;
    }
    public long Cursor {get=>cursor;set=>cursor=value;}
    public long Minimum {get;set;}
    public long StartAtHead()
    {
        cursor=Head();
        if(cursor<0)throw new IOException("Unstable ring head");
        return cursor;
    }
    public int Read(byte[] buffer)
    {
        long head=Head();
        if(head<0)return 0;
        if(cursor<0)cursor=Math.Max(Minimum,head-256*1024);
        // Do not read a region about to be overwritten by a stalled reader.
        if(head-cursor>Capacity-1024*1024)throw new IOException("Live reader overrun");
        int count=(int)Math.Min(buffer.Length,head-cursor);
        if(count<=0)return 0;
        int offset=(int)(cursor%Capacity),first=Math.Min(count,Capacity-offset);
        view.ReadArray(Header+offset,buffer,0,first);
        if(first<count)view.ReadArray(Header,buffer,first,count-first);
        long after=Head();
        if(after<0)return 0;
        if(after-cursor>Capacity-1024*1024)throw new IOException("Live reader overrun during copy");
        cursor+=count;
        return count;
    }
    public void Dispose(){view.Dispose();map.Dispose();}
}
