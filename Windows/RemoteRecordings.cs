using System.Security.Cryptography;
using System.Text;

sealed partial class Classic
{
    internal const string RemoteRoute="/servlet/RemoteRecordings";

    // Resolve opaque links against the current catalogue. Never accept a client path.
    static string RecordingId(SavedFile item)=>Convert.ToHexString(HMACSHA256.HashData(fileKey,
        Encoding.UTF8.GetBytes($"remote|{item.File}|{item.Modified.Ticks}|{item.Size}")));

    static FileInfo? RemoteFile(State state,SavedFile item,string[] roots,HashSet<string> masks)
    {
        if(!State.Local(item.File))return null;
        var file=new FileInfo(item.File);
        if(!Media(file) || !masks.Contains(file.Extension) || !file.Exists ||
            (file.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System))!=0 ||
            file.Directory==null || !CaptureFolder(file.Directory,roots) ||
            file.Length!=item.Size || file.LastWriteTimeUtc!=item.Modified ||
            state.Jobs.Any(j=>Running(j)&&file.FullName.Equals(j.File,StringComparison.OrdinalIgnoreCase)))return null;
        return file;
    }

    static string[] RemoteRoots(State state)=>state.Paths.Where(State.Local).Select(p=>Path.TrimEndingDirectorySeparator(Path.GetFullPath(p))).ToArray();

    static string RecordingDuration(PvrRecording? info)
    {
        if(info==null||info.Duration<=0)return "—";
        var t=TimeSpan.FromSeconds(info.Duration);
        return t.TotalHours>=1?$"{(int)t.TotalHours}h {t.Minutes}m":$"{t.Minutes}m {t.Seconds:00}s";
    }

    IResult RemoteRecordings(HttpContext ctx)
    {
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
            var roots=RemoteRoots(state);
            if(Action!="")
            {
                var id=Q("id");
                var entry=state.Managed.Find(x=>RecordingId(x)==id);
                if(entry==null || RemoteFile(state,entry,roots,masks) is not FileInfo file)return Results.NotFound();
                if(Action=="delete")
                {
                    return Change(RemoteRoute,()=>store.Update(s=>{
                        if(!s.Managed.Contains(entry) || RemoteFile(s,entry,RemoteRoots(s),RecordingMasks(s)) is not FileInfo current)
                            throw new InvalidDataException("Recording changed.");
                        current.Delete();
                        MetadataCleanup.Deleted(s,current.FullName);
                        return s with {Managed=s.Managed.Where(x=>!x.File.Equals(current.FullName,StringComparison.OrdinalIgnoreCase)).ToList()};
                    }));
                }

                var mime=file.Extension.ToLowerInvariant() switch {
                    ".ts" or ".tp" or ".m2ts"=>"video/mp2t",".mp4"=>"video/mp4",".mkv"=>"video/x-matroska",
                    ".avi"=>"video/x-msvideo",".mpg" or ".mpeg"=>"video/mpeg",_=>"application/octet-stream"
                };
                ctx.Response.Headers["X-Content-Type-Options"]="nosniff";
                var stream=file.Open(FileMode.Open,FileAccess.Read,FileShare.Read);
                try
                {
                    if(stream.Length!=entry.Size || File.GetLastWriteTimeUtc(stream.SafeFileHandle)!=entry.Modified)
                        throw new InvalidDataException("Recording changed.");
                    return Results.Stream(stream,mime,Action=="download"?file.Name:null,enableRangeProcessing:true);
                }
                catch { stream.Dispose(); throw; }
            }

            var body=new StringBuilder("<div id='recordingsHeading' class='bar pageHeading'><h1>Recordings</h1></div>");
            var metadata=PvrCatalogue.Snapshot(state).ToDictionary(e=>e.Path,e=>e.Recording,StringComparer.OrdinalIgnoreCase);
            body.Append("<p class='pad'>Completed recordings tracked by TVSP.");
            if(read)body.Append(" If your browser cannot play a recording, download it and open it in a media player.");
            body.Append("</p>");
            int count=0;
            foreach(var item in state.Managed.OrderByDescending(x=>x.Modified))
            {
                if(RemoteFile(state,item,roots,masks) is not FileInfo file)continue;
                count++;
                var name=H(file.Name);
                var info=metadata.GetValueOrDefault(file.FullName);
                var channel=info?.Channel??"";
                var episode=info?.EpisodeTitle??"";
                body.Append($"<div class='pad bar' style='flex-wrap:wrap'><div style='flex:1 1 18rem;overflow-wrap:anywhere'><strong title='{H(info?.Description??"")}'>{name}</strong><br><small>{H(episode)}{(episode!=""?" · ":"")}{file.LastWriteTime:g} · {file.Length/1048576.0:N1} MB · {H(RecordingDuration(info))}</small></div><span class='recordingChannel'>{H(channel)}</span>");
                if(read)
                {
                    string link=RemoteRoute+"?id="+RecordingId(item)+"&amp;action=";
                    body.Append($"<a class='tool' href='{link}play'>Play</a><a class='tool' href='{link}download'>Download</a>");
                    if(full)body.Append($"<a class='tool' href='{link}delete' data-item='{name}'>Delete</a>");
                }
                body.Append("</div>");
            }
            if(count==0)body.Append("<p class='pad'>No completed recordings available.</p>");
            return Html(Screen("Recordings",body.ToString()));
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return Results.NotFound();
        }
    }
}
