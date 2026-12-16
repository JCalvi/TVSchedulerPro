using System.IO.Pipes;
using System.Security.Principal;
using System.Text;

// The authenticated file view selects the file. Only the desktop tray opens it.
sealed record Playback(string Path) : IResult
{
    public async Task ExecuteAsync(HttpContext context)
    {
        using var pipe=new NamedPipeClientStream(".", $"TVSP-Play-{context.Connection.LocalPort}",
            PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Anonymous);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            await pipe.ConnectAsync(1000,timeout.Token);
            var bytes=Encoding.UTF8.GetBytes(Path);
            await pipe.WriteAsync(BitConverter.GetBytes(bytes.Length),timeout.Token);
            await pipe.WriteAsync(bytes,timeout.Token);
            var reply=new byte[1];
            await pipe.ReadExactlyAsync(reply,timeout.Token);
            context.Response.StatusCode=reply[0]==1?204:422;
        }
        catch(Exception e) when(e is IOException or TimeoutException or UnauthorizedAccessException or OperationCanceledException)
        {
            context.Response.StatusCode=503;
        }
    }
}
