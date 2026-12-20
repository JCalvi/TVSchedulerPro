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

            var sort=RecordingSort(ctx);
            var catalogue=PvrCatalogue.WebSnapshot(state,ctx,out var timing);
            var rows=new StringBuilder();
            foreach(var item in OrderRecordings(catalogue.Where(e=>RemoteVisible(e,masks)),sort,
                e=>Path.GetFileName(e.Path),e=>e.Modified))
            {
                var name=Path.GetFileName(item.Path);
                string actions="";
                if(read)
                {
                    string link=RemoteRoute+"?id="+RecordingId(item)+"&action=";
                    if(full)actions=Icon(link+"delete","delete","Delete recording",item:name)+" ";
                    actions+=Icon(link+"play","play","Play recording")+" "+Icon(link+"download","down01","Download recording");
                }
                rows.Append(RecordingRow(name,item.Size,item.Recording,actions));
            }
            var result=Html(RecordingScreen(RemoteRoute,sort,rows.ToString(),"No completed recordings available."));
            PvrCatalogue.WebTiming(ctx,started,timing);
            return result;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return Results.NotFound();
        }
    }
}
