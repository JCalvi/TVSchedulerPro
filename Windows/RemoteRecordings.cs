using System.Security.Cryptography;
using System.Text;

sealed partial class Classic
{
    internal const string RemoteRoute="/servlet/RemoteRecordings";

    // Resolve opaque links against the shared catalogue, binding each link to
    // the exact file revision. Never accept a client-supplied filesystem path.
    static string RecordingId(PvrCatalogue.Entry item)=>Convert.ToHexString(HMACSHA256.HashData(fileKey,
        Encoding.UTF8.GetBytes($"remote|{item.Recording.Revision}")));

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

    static string RecordingDuration(PvrRecording? info)
    {
        if(info==null||info.Duration<=0)return "—";
        var t=TimeSpan.FromSeconds(info.Duration);
        return t.TotalHours>=1?$"{(int)t.TotalHours}h {t.Minutes}m":$"{t.Minutes}m {t.Seconds:00}s";
    }

    IResult RemoteRecordings(HttpContext ctx)
    {
        long started=System.Diagnostics.Stopwatch.GetTimestamp();
        if(!ctx.Request.IsHttps || webLevel.Recordings=='-')return Results.StatusCode(403);
        bool full=webLevel.Recordings=='W';
        bool read=webLevel.Recordings is 'R' or 'W';
        if((Action=="delete" && !full) || ((Action is "play" or "download") && !read))return Results.StatusCode(403);
        if(post!=(Action=="delete"))return Results.StatusCode(405);
        if(Action is not ("" or "delete" or "play" or "download"))return Results.NotFound();

        try
        {
            var state=S;
            var masks=RecordingMasks(state);
            if(Action!="")
            {
                var id=Q("id");
                var entry=PvrCatalogue.Snapshot(state).FirstOrDefault(x=>RemoteVisible(x,masks)&&RecordingId(x)==id);
                if(entry==null || RemoteFile(state,entry) is not FileInfo file)return Results.NotFound();
                if(Action=="delete")
                {
                    return Change(RemoteRoute,()=>PvrCatalogue.DeleteFile(store,file.FullName,entry.Recording.Revision));
                }

                var mime=file.Extension.ToLowerInvariant() switch {
                    ".ts" or ".tp" or ".m2ts"=>"video/mp2t",".mp4"=>"video/mp4",".mkv"=>"video/x-matroska",
                    ".avi"=>"video/x-msvideo",".mpg" or ".mpeg"=>"video/mpeg",_=>"application/octet-stream"
                };
                ctx.Response.Headers["X-Content-Type-Options"]="nosniff";
                var stream=file.Open(FileMode.Open,FileAccess.Read,FileShare.Read);
                try
                {
                    if(stream.Length!=entry.Size || File.GetLastWriteTimeUtc(stream.SafeFileHandle)!=entry.Modified ||
                        RemoteFile(store.Current,entry)==null)
                        throw new InvalidDataException("Recording changed.");
                    return Results.Stream(stream,mime,Action=="download"?file.Name:null,enableRangeProcessing:true);
                }
                catch { stream.Dispose(); throw; }
            }

            var body=new StringBuilder("<div id='recordingsHeading' class='bar pageHeading'><h1>Recordings</h1></div>");
            var catalogue=PvrCatalogue.WebSnapshot(state,ctx,out var timing);
            body.Append("<p class='pad'>Completed recordings in configured capture folders.");
            if(read)body.Append(" If your browser cannot play a recording, download it and open it in a media player.");
            body.Append("</p>");
            int count=0;
            foreach(var item in catalogue.Where(e=>RemoteVisible(e,masks)).OrderByDescending(x=>x.Modified))
            {
                count++;
                var name=H(Path.GetFileName(item.Path));
                var info=item.Recording;
                var channel=info?.Channel??"";
                var episode=info?.EpisodeTitle??"";
                body.Append($"<div class='pad bar' style='flex-wrap:wrap'><div style='flex:1 1 18rem;overflow-wrap:anywhere'><strong title='{H(info?.Description??"")}'>{name}</strong><br><small>{H(episode)}{(episode!=""?" · ":"")}{item.Modified.ToLocalTime():g} · {item.Size/1048576.0:N1} MB · {H(RecordingDuration(info))}</small></div><span class='recordingChannel'>{H(channel)}</span>");
                if(read)
                {
                    string link=RemoteRoute+"?id="+RecordingId(item)+"&amp;action=";
                    body.Append($"<a class='tool' href='{link}play'>Play</a><a class='tool' href='{link}download'>Download</a>");
                    if(full)body.Append($"<a class='tool' href='{link}delete' data-item='{name}'>Delete</a>");
                }
                body.Append("</div>");
            }
            if(count==0)body.Append("<p class='pad'>No completed recordings available.</p>");
            var result=Html(Screen("Recordings",body.ToString()));
            PvrCatalogue.WebTiming(ctx,started,timing);
            return result;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return Results.NotFound();
        }
    }
}
