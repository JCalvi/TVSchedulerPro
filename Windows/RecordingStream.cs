using System.Diagnostics;

// Keep the validated handle open until playback ends. Neither a client-provided
// path nor a URL ever reaches the helper. Only its standard pipes carry media.
sealed class RecordingStream(FileStream recording,bool compatible,PlaybackHelper.Target helper) : IResult
{
    static readonly SemaphoreSlim Slots = new(4,4);
    // Keep the seek-back window larger than the default 5 MB TS probe so an
    // early PMT survives short reads while FFmpeg scans the service list.
    const string Arguments = "-nostdin -hide_banner -loglevel error -filter_threads 2 -threads 2 -resync_size 8388608 -protocol_whitelist pipe -f mpegts -i pipe:0 " +
        "-map 0:v:0 -map 0:a:0? -c:v copy -c:a aac -ac 2 -ar 48000 -b:a 160k " +
        "-movflags +frag_keyframe+empty_moov+default_base_moof -flush_packets 1 -f mp4 pipe:1";

    const string Progressive = "-c:v libx264 -vf yadif=deint=interlaced,scale=w=min(1280\\,iw):h=-2 " +
        "-pix_fmt yuv420p -preset veryfast -crf 22 -g 50 -threads:v 3 -tune zerolatency";

    public async Task ExecuteAsync(HttpContext context)
    {
        await using var input = recording;
        var response = context.Response;
        response.Headers.CacheControl = "private, no-store";
        response.Headers.AcceptRanges = "none";
        response.ContentType = "video/mp4";
        if (HttpMethods.IsHead(context.Request.Method)) return;
        if (!Slots.Wait(0))
        {
            response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }
        try
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted,
                context.RequestServices.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping);
            stop.CancelAfter(TimeSpan.FromSeconds(25));
            if(helper.Profile!=null)
            {
                await using var link=await UserPlayback.Connect(helper,compatible?(byte)2:(byte)1,stop.Token);
                var send=FeedAsync(input,link.Input,stop.Token);
                try { await Deliver(link.Output,response.Body,stop); }
                finally { stop.Cancel();await send; }
            }
            else await ConvertStream(helper.File,compatible,input,response.Body,stop);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or System.ComponentModel.Win32Exception
            or TimeoutException or UnauthorizedAccessException or InvalidDataException)
        {
            if (response.HasStarted) context.Abort();
            else response.StatusCode = StatusCodes.Status502BadGateway;
        }
        finally { Slots.Release(); }
    }

    static async Task Deliver(Stream source,Stream destination,CancellationTokenSource stop)
    {
        byte[] buffer = new byte[65536];
        int count = await source.ReadAsync(buffer,stop.Token);
        if (count == 0) throw new IOException("Empty playback stream.");
        stop.CancelAfter(Timeout.InfiniteTimeSpan);
        await destination.WriteAsync(buffer.AsMemory(0,count),stop.Token);
        await source.CopyToAsync(destination,65536,stop.Token);
    }

    internal static async Task ConvertStream(string helper,bool compatible,Stream input,Stream destination,CancellationTokenSource stop,bool repaired=false)
    {
        using var process = new Process { StartInfo = new ProcessStartInfo(helper,compatible ? Arguments.Replace("-c:v copy",Progressive) : Arguments) {
            UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true,
            RedirectStandardOutput=true, RedirectStandardError=true,
            WorkingDirectory=Path.GetDirectoryName(helper)!
        }};
        process.StartInfo.Environment.Remove("FFREPORT");
        if (!process.Start()) throw new IOException("Playback helper did not start.");
        // Killing the helper also releases blocked Windows pipe reads/writes.
        using var registration = stop.Token.Register(() => {
            try { if (!process.HasExited) process.Kill(); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });
        var feed = FeedAsync(input,process.StandardInput.BaseStream,stop.Token,repaired);
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        try
        {
            await Deliver(process.StandardOutput.BaseStream,destination,stop);
            await process.WaitForExitAsync(stop.Token);
            if (process.ExitCode != 0) throw new IOException("Playback helper failed.");
        }
        finally
        {
            stop.Cancel();
            await Task.WhenAll(feed,errors);
        }
    }

    static async Task FeedAsync(Stream input,Stream pipe,CancellationToken token,bool repaired=false)
    {
        try
        {
            using (pipe)
            {
                if(repaired)await input.CopyToAsync(pipe,65536,token);
                else await TransportPlayback.CopyAsync(input,pipe,token);
            }
        }
        catch (IOException) { /* FFmpeg exited or rejected the input. */ }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }
}
