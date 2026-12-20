using System.Diagnostics;

// Keep the validated handle open until playback ends. Neither a client-provided
// path nor a URL ever reaches the helper. Only its standard pipes carry media.
sealed class RecordingStream(FileStream recording,bool compatible,string helper) : IResult
{
    // The service can run as LocalSystem. Never search PATH, the working
    // directory, a recording folder or any value supplied by the web client.
    internal static string? FindHelper()
    {
        var configured = Environment.GetEnvironmentVariable("TVSP_FFMPEG",EnvironmentVariableTarget.Machine)
            ?? Environment.GetEnvironmentVariable("TVSP_FFMPEG");
        var path = configured ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "FFmpeg","bin","ffmpeg.exe");
        return ValidHelper(path) && File.Exists(path) ? path : null;
    }

    internal static bool ValidHelper(string path) =>
        path.Length>3 && char.IsAsciiLetter(path[0]) && path[1]==':' && path[2]=='\\' &&
        Path.GetFileName(path).Equals("ffmpeg.exe",StringComparison.OrdinalIgnoreCase);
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
            using var process = new Process { StartInfo = new ProcessStartInfo(helper,compatible ? Arguments.Replace("-c:v copy",Progressive) : Arguments) {
                UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true,
                RedirectStandardOutput=true, RedirectStandardError=true,
                WorkingDirectory=Path.GetDirectoryName(helper)!
            }};
            process.StartInfo.Environment.Remove("FFREPORT");
            if (!process.Start()) throw new IOException("Playback helper did not start.");
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted,
                context.RequestServices.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping);
            stop.CancelAfter(TimeSpan.FromSeconds(25));
            // Killing the helper also releases blocked Windows pipe reads/writes.
            using var registration = stop.Token.Register(() => {
                try { if (!process.HasExited) process.Kill(); }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            });
            var feed = FeedAsync(input,process.StandardInput.BaseStream,stop.Token);
            var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
            try
            {
                var output = process.StandardOutput.BaseStream;
                byte[] buffer = new byte[65536];
                int count = await output.ReadAsync(buffer,stop.Token);
                if (count == 0) throw new IOException("Empty playback stream.");
                stop.CancelAfter(Timeout.InfiniteTimeSpan);
                await response.Body.WriteAsync(buffer.AsMemory(0,count),stop.Token);
                await output.CopyToAsync(response.Body,65536,stop.Token);
                await process.WaitForExitAsync(stop.Token);
                if (process.ExitCode != 0) throw new IOException("Playback helper failed.");
            }
            finally
            {
                stop.Cancel();
                await Task.WhenAll(feed,errors);
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            if (response.HasStarted) context.Abort();
            else response.StatusCode = StatusCodes.Status502BadGateway;
        }
        finally { Slots.Release(); }
    }

    static async Task FeedAsync(Stream input,Stream pipe,CancellationToken token)
    {
        try
        {
            using (pipe) await TransportPlayback.CopyAsync(input,pipe,token);
        }
        catch (IOException) { /* FFmpeg exited or rejected the input. */ }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }
}
