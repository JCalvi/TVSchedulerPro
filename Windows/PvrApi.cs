using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Globalization;

// Versioned, loopback-only API. The existing middleware requires X-TVSP and
// optional web credentials. Never expose tuner paths, access keys or settings.
record PvrChannel(int Id,string Name,int Number,bool Radio);
record PvrProgramme(int Id,int ChannelId,string Title,long Start,long End,string Description);
record PvrTimer(int Id,int ChannelId,string Title,long Start,long End,int Before,int After,string Status,bool ReadOnly);
record PvrRecording(string Id,int ChannelId,string Channel,string Title,string Description,long Start,int Duration,string EpisodeTitle="",string Series="",int Season=-1,int Episode=-1,string Artwork="",string Revision="");
record PvrTimerRequest(int ChannelId,string Title,long Start,long End,int Before,int After);
static class PvrApi
{
    static int Id(string text)
    {
        int id=BinaryPrimitives.ReadInt32LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(text)))&int.MaxValue;
        return id==0?1:id;
    }
    internal static int ChannelId(Channel c)=>Id(FormattableString.Invariant($"channel:{c.Frequency}:{c.Bandwidth}:{c.ProgramId}:{c.Name}"));
    internal static int TimerId(Job j)=>Id("timer:"+j.Id.ToString("N"));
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
    internal static State Add(State s,PvrTimerRequest request,IEnumerable<Show> guide,DateTimeOffset? now=null)
    {
        var c=ChannelFor(s,request.ChannelId);
        var start=DateTimeOffset.FromUnixTimeSeconds(request.Start);
        var end=DateTimeOffset.FromUnixTimeSeconds(request.End);
        if(end<=(now??DateTimeOffset.UtcNow) || end-start>TimeSpan.FromDays(7))throw new InvalidDataException("Invalid recording window");
        // Preserve the requested recording window, including Record now, while
        // using the real guide entry to populate filenames and capture XML/NFO.
        var matches=guide.Where(p=>p.Channel==c.Name && p.Start<=start && start<p.End).ToArray();
        var match=matches.FirstOrDefault(p=>p.Title.Equals(request.Title,StringComparison.OrdinalIgnoreCase))
            ??(matches.Length==1 && matches[0].Start==start?matches[0]:null);
        var show=match is null?new Show(c.Name,request.Title,start,end,""):match with {Start=start,End=end};
        return s.Add(show,request.Before,request.After);
    }
    internal static State Cancel(State s,int id,DateTimeOffset? now=null)
    {
        var jobs=s.Jobs.Concat(s.Archive).DistinctBy(j=>j.Id).Where(j=>TimerId(j)==id).ToArray();
        if(jobs.Length!=1||jobs[0].Repeat!=0)throw new InvalidDataException("Unknown or recurring timer");
        if(!jobs[0].Pending)return s; // A repeated stop after completion is harmless.
        return s with {Jobs=s.Jobs.Select(j=>j.Id==jobs[0].Id?j.RequestStop(now??DateTimeOffset.UtcNow):j).ToList()};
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
        api.MapPost("/timers",(Store s,Listings g,PvrTimerRequest request)=>{s.Update(x=>Add(x,request,g.Shows));return Results.NoContent();});
        api.MapDelete("/timers/{id:int}",(Store s,int id)=>{s.Update(x=>Cancel(x,id));return Results.NoContent();});
        api.MapGet("/recordings/events",(HttpContext ctx,RecordingEvents events)=>events.Stream(ctx));
        api.MapGet("/recordings",(Store s)=>Results.Json(PvrCatalogue.List(s.Current),Contracts.Web.PvrRecordingArray));
        api.MapDelete("/recordings/{id:guid}",(Store s,Guid id,string? revision)=>PvrCatalogue.Delete(s,id,revision));
        api.MapMethods("/recordings/{id:guid}/stream",["GET","HEAD"],(Store s,Guid id)=>PvrCatalogue.Play(s,id));
    }
}
