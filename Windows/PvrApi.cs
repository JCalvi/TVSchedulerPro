using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Globalization;

// Versioned, loopback-only API. The existing middleware requires X-TVSP and
// optional web credentials. Never expose tuner paths, access keys or settings.
record PvrChannel(int Id,string Name,int Number,bool Radio);
record PvrProgramme(int Id,int ChannelId,string Title,long Start,long End,string Description);
record PvrTimer(int Id,int ChannelId,string Title,long Start,long End,int Before,int After,string Status,bool ReadOnly);
record PvrRecording(string Id,int ChannelId,string Channel,string Title,string Description,long Start,int Duration);
record PvrTimerRequest(int ChannelId,string Title,long Start,long End,int Before,int After);
static class PvrApi
{
    static int Id(string text)
    {
        int id=BinaryPrimitives.ReadInt32LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(text)))&int.MaxValue;
        return id==0?1:id;
    }
    internal static int ChannelId(Channel c)=>Id(FormattableString.Invariant($"channel:{c.Frequency}:{c.Bandwidth}:{c.ProgramId}:{c.Name}"));
    static int TimerId(Job j)=>Id("timer:"+j.Id.ToString("N"));
    static int ProgrammeId(int channel,long start)=>Id(FormattableString.Invariant($"epg:{channel}:{start}"));
    static T[] Unique<T>(IEnumerable<T> values,Func<T,int> id)
    {
        var items=values.ToArray();
        if(items.Select(id).Distinct().Count()!=items.Length)throw new InvalidDataException("PVR identity collision");
        return items;
    }
    internal static PvrChannel[] Channels(State s)=>Unique(s.Channels.Values.OrderBy(c=>c.Name,StringComparer.Ordinal)
        .Select((c,i)=>new PvrChannel(ChannelId(c),c.Name,i+1,c.Video<0&&c.Audio>=0)),c=>c.Id);
    internal static Channel ChannelFor(State s,int id)
    {
        var found=s.Channels.Values.Where(c=>ChannelId(c)==id).ToArray();
        return found.Length==1?found[0]:throw new InvalidDataException("Unknown or ambiguous channel");
    }
    internal static PvrProgramme[] Guide(State s,IEnumerable<Show> shows,int channel,long start,long end)
    {
        var c=ChannelFor(s,channel);
        if(end<=start || end-start>32L*86400)throw new InvalidDataException("Invalid EPG range");
        return Unique(shows.Where(p=>p.Channel==c.Name&&p.Start.ToUnixTimeSeconds()<end&&p.End.ToUnixTimeSeconds()>start)
            .DistinctBy(p=>p.Start).OrderBy(p=>p.Start).Select(p=>new PvrProgramme(
                ProgrammeId(channel,p.Start.ToUnixTimeSeconds()),channel,p.Title,p.Start.ToUnixTimeSeconds(),
                p.End.ToUnixTimeSeconds(),p.Description)),p=>p.Id);
    }
    static PvrTimer[] Timers(State s)=>Unique(s.Jobs.Where(j=>j.Pending&&s.Channels.ContainsKey(j.Show.Channel))
        .Select(j=>new PvrTimer(TimerId(j),ChannelId(s.Channels[j.Show.Channel]),j.Show.Title,
            j.Show.Start.ToUnixTimeSeconds(),j.Show.End.ToUnixTimeSeconds(),j.Before,j.After,j.Status,j.Repeat!=0)),t=>t.Id);
    static State Add(State s,PvrTimerRequest request)
    {
        var c=ChannelFor(s,request.ChannelId);
        var start=DateTimeOffset.FromUnixTimeSeconds(request.Start);
        var end=DateTimeOffset.FromUnixTimeSeconds(request.End);
        if(end<=DateTimeOffset.UtcNow || end-start>TimeSpan.FromDays(7))throw new InvalidDataException("Invalid recording window");
        return s.Add(new Show(c.Name,request.Title,start,end,""),request.Before,request.After);
    }
    static State Cancel(State s,int id)
    {
        var jobs=s.Jobs.Where(j=>j.Pending&&TimerId(j)==id).ToArray();
        if(jobs.Length!=1||jobs[0].Repeat!=0||jobs[0].Status is "Starting" or "Recording")
            throw new InvalidDataException("Only waiting one-off timers can be cancelled from Kodi");
        return s with {Jobs=s.Jobs.Select(j=>j.Id==jobs[0].Id?j with {Status="Cancelled"}:j).ToList()};
    }
    // Only completed, tracked recordings in configured capture folders may be
    // read. IDs are opaque GUIDs, not user-supplied filesystem paths.
    static FileInfo? RecordingFile(State s,Job j)
    {
        if(j.Status!="Finished"||string.IsNullOrEmpty(j.File)||!Path.IsPathFullyQualified(j.File))return null;
        try
        {
            var f=new FileInfo(j.File);
            var tracked=s.Managed.FirstOrDefault(m=>string.Equals(m.File,f.FullName,StringComparison.OrdinalIgnoreCase));
            if(tracked==null||!f.Exists||f.Length!=tracked.Size||f.LastWriteTimeUtc!=tracked.Modified||
                (f.Attributes&FileAttributes.ReparsePoint)!=0)return null;
            var allowed=s.Paths.Append(s.Folder).Select(p=>Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool inside=false;
            for(var d=f.Directory;d!=null;d=d.Parent)
            {
                if(!d.Exists||(d.Attributes&FileAttributes.ReparsePoint)!=0)return null;
                inside|=allowed.Contains(Path.TrimEndingDirectorySeparator(d.FullName));
            }
            return inside?f:null;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException){return null;}
    }
    static IEnumerable<Job> RecordedJobs(State s)=>s.Jobs.Concat(s.Archive).DistinctBy(j=>j.Id);
    static PvrRecording[] Recordings(State s)=>RecordedJobs(s).Where(j=>RecordingFile(s,j)!=null)
        .Select(j=>new PvrRecording(j.Id.ToString("D"),s.Channels.TryGetValue(j.Show.Channel,out var c)?ChannelId(c):0,
            j.Show.Channel,j.Show.Title,j.Show.Description,j.Start.ToUnixTimeSeconds(),
            (int)Math.Clamp((j.End-j.Start).TotalSeconds,0,int.MaxValue))).ToArray();
    static IResult Play(Store store,Guid id)
    {
        var s=store.Current;
        var j=RecordedJobs(s).FirstOrDefault(x=>x.Id==id);
        if(j==null||RecordingFile(s,j) is not FileInfo f)return Results.NotFound();
        var stream=new FileStream(f.FullName,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
        try
        {
            if(stream.Length!=f.Length||RecordingFile(store.Current,j)==null){stream.Dispose();return Results.NotFound();}
            return Results.File(stream,"application/octet-stream",enableRangeProcessing:true);
        }
        catch {stream.Dispose();throw;}
    }
    public static void Map(WebApplication app)
    {
        var api=app.MapGroup("/api/pvr/v1");
        api.MapGet("/live/{channel:int}",async (HttpContext ctx,Recorder recorder,int channel)=>
            await recorder.StreamLive(ctx,channel));
        api.MapGet("/channels",(Store s)=>Results.Json(Channels(s.Current),Contracts.Web.PvrChannelArray));
        api.MapGet("/epg/{channel:int}",(Store s,Listings g,int channel,long start,long end)=>
            Results.Json(Guide(s.Current,g.Shows,channel,start,end),Contracts.Web.PvrProgrammeArray));
        api.MapGet("/timers",(Store s)=>Results.Json(Timers(s.Current),Contracts.Web.PvrTimerArray));
        api.MapPost("/timers",(Store s,PvrTimerRequest request)=>{s.Update(x=>Add(x,request));return Results.NoContent();});
        api.MapDelete("/timers/{id:int}",(Store s,int id)=>{s.Update(x=>Cancel(x,id));return Results.NoContent();});
        api.MapGet("/recordings",(Store s)=>Results.Json(Recordings(s.Current),Contracts.Web.PvrRecordingArray));
        api.MapMethods("/recordings/{id:guid}/stream",["GET","HEAD"],(Store s,Guid id)=>Play(s,id));
    }
}
