using System.Security.Cryptography;
using System.Text;

sealed partial class Classic
{
    internal const string RemoteRoute="/servlet/RemoteRecordings";

    // Resolve opaque links against the shared catalogue, binding each link to
    // the exact file revision. Never accept a client-supplied filesystem path.
    static string RecordingId(PvrCatalogue.Entry item)=>Convert.ToHexString(HMACSHA256.HashData(fileKey,
        Encoding.UTF8.GetBytes($"remote|{item.Recording.Revision}")));

    // Bind the choice to both the recording revision and the server-side
    // task. Never take a command, argument list or filename from the client.
    static string RecordingTaskId(string id,string name,WorkItem work)=>Convert.ToHexString(
        HMACSHA256.HashData(fileKey,Encoding.UTF8.GetBytes($"task|{id}|{name.Length}:{name}|{work.Command}")));

    static bool RemoteVisible(PvrCatalogue.Entry item,HashSet<string> masks)=>
        masks.Contains(Path.GetExtension(item.Path)) &&
        (item.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System))==0;

    static FileInfo? RemoteFile(State state,PvrCatalogue.Entry item)
    {
        if(!State.Local(item.Path))return null;
        var file=new FileInfo(item.Path);
        if(!RecordingMasks(state).Contains(file.Extension) ||
            !PvrCatalogue.CurrentFile(state,item,file) ||
            (file.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System))!=0)return null;
        return file;
    }

    // The player is a separate authenticated page. Its source remains the
    // revision-bound HTTPS endpoint, not a path or a client-supplied URL.
    string RemotePlayer(PvrCatalogue.Entry entry,string filename,string extension,bool original,bool compatible)
    {
        var link=RemoteRoute+"?id="+RecordingId(entry)+"&action=";
        var transport=extension.ToLowerInvariant() is ".ts" or ".tp" or ".m2ts";
        bool assisted=transport && !original && PlaybackHelper.Find(S.FFmpegPath)!=null;
        bool browserTs=transport && !assisted;
        return Screen("Play recording",$"""
            <div class="bar pageHeading"><h1>Play recording</h1></div>
            <section class="pad remotePlayback">
                <h2>{H(filename)}</h2>
                <video id="remoteVideo" controls playsinline preload="metadata" data-source="{H(link+(assisted?(compatible?"stream&compatible=1":"stream"):"play"))}" data-transport="{(browserTs?"true":"false")}"></video>
                <p id="playbackStatus" class="muted" role="status" aria-live="polite">Preparing playback…</p>
                <div class="flex">
                    {(assisted && !compatible?Tool(link+"player&compatible=1","play","Compatibility playback"):"")}
                    {(assisted?Tool(link+"player&original=1","play","Try original stream"):"")}
                    {Tool(link+"download","down01","Download recording")}
                    <a class="tool" href="{RemoteRoute}">Back to Recordings</a>
                </div>
                {(browserTs && !original?"<p class='muted'>Using browser playback. External FFmpeg is unavailable on the recorder. For a user installation, start the TVSP tray app.</p>":"")}
                {(transport?"<p class='muted'>Playback requires a browser-compatible video codec. Seeking is limited to buffered video.</p>":"")}
            </section>
            """,(browserTs?"<script defer src='/javascript/vendor/mpegts.js'></script>":"")+
                "<script defer src='/javascript/remote-playback.js'></script>");
    }

    IResult RemoteRecordings(HttpContext ctx)
    {
        long started=System.Diagnostics.Stopwatch.GetTimestamp();
        if(!ctx.Request.IsHttps || webLevel.Recordings=='-')return Results.StatusCode(403);
        bool full=webLevel.Recordings=='W';
        bool read=webLevel.Recordings is 'R' or 'W';
        if(((Action is "delete" or "tasks" or "task") && !full) || ((Action is "player" or "play" or "stream" or "download" or "playing") && !read))return Results.StatusCode(403);
        if(post!=(Action is "delete" or "task"))return Results.StatusCode(405);
        if(Action is not ("" or "delete" or "tasks" or "task" or "player" or "play" or "stream" or "download" or "playing"))return Results.NotFound();

        try
        {
            var state=S;
            var masks=RecordingMasks(state);
            if(Action!="")
            {
                var id=Q("id");
                var entry=PvrCatalogue.WebRows(state,ctx,out _).FirstOrDefault(x=>RemoteVisible(x,masks)&&RecordingId(x)==id);
                if(entry==null || RemoteFile(state,entry) is not FileInfo file)return Results.NotFound();
                if(Action=="playing")
                {
                    // A cross-site image, link or prefetch cannot send this header.
                    if(ctx.Request.Headers["X-TVSP-Playback"]!="1")return Results.StatusCode(403);
                    ctx.Response.Headers.CacheControl="no-store";
                    RemotePlaybackPower.Playing();
                    return Results.NoContent();
                }
                if(Action=="delete")
                {
                    return Change(RemoteRoute,()=>PvrCatalogue.DeleteFile(store,file.FullName,entry.Recording.Revision));
                }

                if(Action=="tasks")return RecordingTasks(state,file.Name,RemoteRoute,
                    (name,work)=>RemoteRoute+"?id="+id+"&action=task&task="+RecordingTaskId(id,name,work));
                if(Action=="task")
                {
                    var choice=state.Tasks.FirstOrDefault(t=>t.Value.Enabled &&
                        RecordingTaskId(id,t.Key,t.Value)==Q("task"));
                    if(choice.Key==null || !TaskQueue.Valid(choice.Value.Command))return Results.NotFound();
                    _=TaskQueue.Start(store,choice.Key,file.FullName,validateTarget:current=>
                        current.Tasks.GetValueOrDefault(choice.Key)==choice.Value && RemoteFile(current,entry)!=null);
                    return Go(RemoteRoute);
                }

                if(Action=="player")return Html(RemotePlayer(entry,file.Name,file.Extension,Q("original")=="1",Q("compatible")=="1"));

                var mime=file.Extension.ToLowerInvariant() switch {
                    ".ts" or ".tp" or ".m2ts"=>"video/mp2t",".mp4"=>"video/mp4",".mkv"=>"video/x-matroska",
                    ".avi"=>"video/x-msvideo",".mpg" or ".mpeg"=>"video/mpeg",_=>"application/octet-stream"
                };
                if(Action=="stream" && mime!="video/mp2t")return Results.NotFound();
                var helper=Action=="stream"?PlaybackHelper.Find(S.FFmpegPath):null;
                if(Action=="stream" && helper==null)return Results.StatusCode(503);
                ctx.Response.Headers["X-Content-Type-Options"]="nosniff";
                var stream=file.Open(FileMode.Open,FileAccess.Read,FileShare.Read);
                try
                {
                    if(stream.Length!=entry.Size || File.GetLastWriteTimeUtc(stream.SafeFileHandle)!=entry.Modified ||
                        RemoteFile(store.Current,entry)==null)
                        throw new InvalidDataException("Recording changed.");
                    if(helper!=null)return new RecordingStream(stream,Q("compatible")=="1",helper);
                    return Results.Stream(stream,mime,Action=="download"?file.Name:null,enableRangeProcessing:true);
                }
                catch { stream.Dispose(); throw; }
            }

            var sort=RecordingSort(ctx);
            var catalogue=PvrCatalogue.WebSnapshot(state,ctx,out var timing);
            var rows=new StringBuilder();
            foreach(var item in OrderRecordings(catalogue.Where(e=>RemoteVisible(e,masks)&&!PvrCatalogue.Writing(state,e.Path)),sort,
                e=>Path.GetFileName(e.Path),e=>e.Modified))
            {
                var name=Path.GetFileName(item.Path);
                string actions="";
                if(read)
                {
                    string link=RemoteRoute+"?id="+RecordingId(item)+"&action=";
                    actions=RecordingActions(full?link+"delete":null,full?link+"tasks":null,
                        Icon(link+"player","play","Play recording"),link+"download",name);
                }
                rows.Append(RecordingRow(name,item.Size,item.Recording,actions));
            }
            var result=Html(RecordingScreen(RemoteRoute,sort,rows.ToString(),timing.Reason=="warming"?"Loading recordings…":"No completed recordings available."));
            PvrCatalogue.WebTiming(ctx,started,timing);
            return result;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return Results.NotFound();
        }
    }
}
