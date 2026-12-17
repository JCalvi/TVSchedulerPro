using System.Diagnostics;
using System.IO.MemoryMappedFiles;

// Live viewing uses the producer's existing RAM ring, not a recording consumer.
// All tuner ownership changes occur under Recorder.access.
partial class Recorder
{
    sealed record LiveCapture(Feed Feed,Channel Channel,CancellationTokenSource Stop);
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

    async Task<LiveCapture> StartLive(int id,CancellationToken request)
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
            if(config.Jobs.Any(j=>j.Pending&&!active.ContainsKey(j.Id)&&j.Start<=now.AddSeconds(90)&&j.End>now))
                throw new InvalidDataException("Scheduled recording has priority");
            if(warmFeed!=null&&(!feeds.TryGetValue(c.Mux,out var candidate)||candidate!=warmFeed||warmFeed.Producer.Exited))
                await DropWarmLocked();
            bool reused=feeds.TryGetValue(c.Mux,out var feed);
            if(!reused)
            {
                var tuner=Free()??throw new InvalidDataException("No free tuner");
                var producer=await Graph.StartLiveProducer(ct,c.Frequency,c.Bandwidth,tuner);
                feeds[c.Mux]=feed=new(tuner,producer);
            }
            if(feed==null||feed.Producer.Exited)throw new IOException("Producer unavailable");
            warmFeed=null;
            live=new(feed,c,new CancellationTokenSource());
            log.LogInformation("PVR live {Channel}: {Mode} multiplex {Frequency}",c.Name,reused?"reused":"new",c.Frequency);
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
            s=await StartLive(id,ctx.RequestAborted);
            using var stop=CancellationTokenSource.CreateLinkedTokenSource(s.Stop.Token,ctx.RequestAborted);
            var ct=stop.Token;
            using var ring=new LiveRing(s.Feed.Producer.Share);
            var filter=new LiveProgramme(s.Channel);
            var input=new byte[64*1024];
            long progress=Environment.TickCount64;
            ctx.Response.ContentType="video/mp2t";
            ctx.Response.Headers["Cache-Control"]="no-store";
            while(!ct.IsCancellationRequested)
            {
                int count=ring.Read(input);
                if(count>0)
                {
                    var output=filter.Filter(input.AsSpan(0,count));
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
    internal const int Capacity=52428800, Header=20;
    readonly MemoryMappedFile map;
    readonly MemoryMappedViewAccessor view;
    long lastHead=-1,cursor=-1;
    public LiveRing(string name)
    {
        map=MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.Read);
        try {view=map.CreateViewAccessor(0,Header+Capacity,MemoryMappedFileAccess.Read);}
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
    public int Read(byte[] buffer)
    {
        long head=Head();
        if(head<0)return 0;
        if(cursor<0)cursor=Math.Max(0,head-256*1024);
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
