using System.Diagnostics;
using System.Buffers.Binary;

// A live viewer must never become a persistent recording job. Keep its
// temporary capture separate from recording folders and scheduling state.
partial class Recorder
{
    const long LiveLimit=4L*1024*1024*1024;
    const long LiveDiskReserve=5L*1024*1024*1024;
    sealed record LiveCapture(Feed Feed,Graph Consumer,string Path,CancellationTokenSource Stop,long Started);
    LiveCapture? live;
    bool shuttingDown;
    static bool HasReserve(string path)=>new DriveInfo(Path.GetPathRoot(path)!).AvailableFreeSpace>=LiveDiskReserve;

    async Task<LiveCapture> StartLive(int id,CancellationToken request)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(request);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        await access.WaitAsync(timeout.Token);
        try
        {
            if(shuttingDown||live!=null)throw new InvalidDataException("Live tuner busy");
            var config=store.Current;
            var c=PvrApi.ChannelFor(config,id);
            var now=DateTimeOffset.UtcNow;
            if(config.Jobs.Any(j=>j.Pending&&!active.ContainsKey(j.Id)&&j.Start<=now.AddSeconds(90)&&j.End>now))
                throw new InvalidDataException("Scheduled recording has priority");
            var folder=Path.Combine(store.DataDirectory,"LivePreview");
            var d=Directory.CreateDirectory(folder);
            if((d.Attributes&FileAttributes.ReparsePoint)!=0||!HasReserve(folder))
                throw new IOException("Unsafe live buffer folder or insufficient disk space");
            var path=Path.Combine(folder,Guid.NewGuid().ToString("N")+".ts");
            if(path.Length>=250)throw new IOException("Live buffer path too long");
            try
            {
                if(!feeds.TryGetValue(c.Mux,out var feed))
                {
                    var tuner=Free()??throw new InvalidDataException("No free tuner");
                    var producer=await Graph.Start("StreamProducer",timeout.Token,c.Frequency,c.Bandwidth,tuner);
                    feeds[c.Mux]=feed=new(tuner,producer);
                }
                var consumer=await Graph.Start("StreamConsumer",timeout.Token,feed.Producer.Share,
                    c.ProgramId,c.Video,c.Audio,c.AudioType,2,path);
                live=new(feed,consumer,path,new CancellationTokenSource(),Environment.TickCount64);
                return live;
            }
            catch
            {
                await ReleaseUnused();
                DeleteLiveFiles(path);
                throw;
            }
        }
        finally { access.Release(); }
    }

    static void DeleteLiveFiles(string path)
    {
        foreach(var file in new[]{path,path+".info",path+".writer.log"})
        {
            try
            {
                var f=new FileInfo(file);
                if(f.Exists&&(f.Attributes&FileAttributes.ReparsePoint)==0)f.Delete();
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
        }
    }
    async Task StopLiveLocked()
    {
        var s=live;
        if(s==null)return;
        live=null;
        s.Stop.Cancel();
        await s.Consumer.DisposeAsync();
        await ReleaseUnused();
        DeleteLiveFiles(s.Path);
    }
    // Give a due recording the tuner before its buffered start. A live
    // consumer on an already recording multiplex cannot free that tuner.
    async Task ReapLiveLocked()
    {
        var s=live;
        if(s==null)return;
        bool stop=s.Consumer.Exited||s.Feed.Producer.Exited||
            Environment.TickCount64-s.Started>TimeSpan.FromHours(2).TotalMilliseconds;
        try
        {
            var file=new FileInfo(s.Path);
            stop|=(file.Exists&&file.Length>=LiveLimit)||!HasReserve(s.Path);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { stop=true; }
        if(!stop && Free()==null && !active.Values.Any(x=>x.Feed==s.Feed))
        {
            var now=DateTimeOffset.UtcNow;
            stop=store.Current.Jobs.Any(j=>j.Pending&&!active.ContainsKey(j.Id)&&
                j.Start<=now.AddSeconds(30)&&j.End>now&&
                store.Current.Channels.TryGetValue(j.Show.Channel,out var c)&&!feeds.ContainsKey(c.Mux));
        }
        if(stop)await StopLiveLocked();
    }
    // FileWriter preallocates the TS file. Only its published little-endian
    // current position is readable, never the allocated file size.
    internal static long LiveOffset(string path,long allocated)
    {
        try
        {
            using var info=File.Open(path+".info",FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            Span<byte> bytes=stackalloc byte[8];
            info.ReadExactly(bytes);
            long end=BinaryPrimitives.ReadInt64LittleEndian(bytes);
            return end<0||end>allocated?0:end;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return 0;}
    }

    internal async Task StreamLive(HttpContext ctx,int id)
    {
        LiveCapture? s=null;
        try
        {
            s=await StartLive(id,ctx.RequestAborted);
            using var stop=CancellationTokenSource.CreateLinkedTokenSource(s.Stop.Token,ctx.RequestAborted);
            var ct=stop.Token;
            // Fail closed if a reused filter has disabled its current-offset
            // sidecar. Never deliver preallocated zeros as valid transport data.
            long progress=Environment.TickCount64;
            while(!File.Exists(s.Path)||LiveOffset(s.Path,new FileInfo(s.Path).Length)==0)
            {
                if(Environment.TickCount64-progress>10000)
                    throw new IOException("No live data; check FileWriter current position sidecar");
                await Task.Delay(100,ct);
            }
            using var input=new FileStream(s.Path,FileMode.Open,FileAccess.Read,
                FileShare.ReadWrite|FileShare.Delete,64*1024,true);
            ctx.Response.ContentType="video/mp2t";
            ctx.Response.Headers["Cache-Control"]="no-store";
            var bytes=new byte[64*1024];
            progress=Environment.TickCount64;
            while(!ct.IsCancellationRequested)
            {
                long available=LiveOffset(s.Path,input.Length)-input.Position;
                if(available<=0)
                {
                    if(Environment.TickCount64-progress>15000)break;
                    await Task.Delay(80,ct);
                    continue;
                }
                int count=await input.ReadAsync(bytes.AsMemory(0,(int)Math.Min(bytes.Length,available)),ct);
                if(count==0){await Task.Delay(80,ct);continue;}
                // Bounded backpressure; a disconnected or stalled client
                // must not retain the tuner or grow the buffer indefinitely.
                using var write=CancellationTokenSource.CreateLinkedTokenSource(ct);
                write.CancelAfter(TimeSpan.FromSeconds(10));
                await ctx.Response.Body.WriteAsync(bytes.AsMemory(0,count),write.Token);
                await ctx.Response.Body.FlushAsync(write.Token);
                progress=Environment.TickCount64;
            }
        }
        catch(OperationCanceledException) when(ctx.RequestAborted.IsCancellationRequested||s!=null)
        { if(ctx.Response.HasStarted)ctx.Abort(); }
        finally
        {
            if(s!=null)
            {
                await access.WaitAsync();
                try { if(ReferenceEquals(live,s))await StopLiveLocked(); }
                finally { access.Release();s.Stop.Dispose();DeleteLiveFiles(s.Path); }
            }
        }
    }
}
