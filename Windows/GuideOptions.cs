partial record State
{
    public bool OnDefaultPlay=>Int("filebrowser.showwsplay",1)==1;
    public const string Masks=".log,.mpg,.mpeg,.bin,.mpv,.mpa,.ts,.tp,.dvr-ms,.rec,.pva,.avi";
    public List<Show> IgnoredShows {get;init;}=[];
    public int KeepDefault=>Math.Clamp(Int("autodel.keepfor",30),1,999);
    public bool SameProgramme(Show a,Show b,string kind="cf")
    {
        if(a.Channel!=b.Channel||Math.Abs((a.Start-b.Start).TotalMinutes)>Int($"guide.item.{kind}tol.start")||
           Math.Abs(((a.End-a.Start)-(b.End-b.Start)).TotalMinutes)>Int($"guide.item.{kind}tol.duration")) return false;
        return a.Title==b.Title||On($"guide.item.{kind}match.inexact")&&
            (a.Title.StartsWith(b.Title,StringComparison.OrdinalIgnoreCase)||b.Title.StartsWith(a.Title,StringComparison.OrdinalIgnoreCase));
    }
    public bool IsIgnored(Show p)=>Ignored.Contains(Classic.Key(p))||IgnoredShows.Any(x=>SameProgramme(x,p,"ig"));
    public State ToggleIgnored(Show p)=>IsIgnored(p)?
        this with {Ignored=Ignored.Where(x=>x!=Classic.Key(p)).ToList(),IgnoredShows=IgnoredShows.Where(x=>!SameProgramme(x,p,"ig")).ToList()}:
        this with {IgnoredShows=[..IgnoredShows,p]};
    public State AddGuide(Show p)
    {
        if(Jobs.Any(j=>j.Pending&&SameProgramme(j.Show,p))) return this;
        int standard=Int("schedule.buffer.end",10);
        int extra=Int("schedule.buffer.end.epg");
        // The first Windows form stored an absolute EPG buffer. Java uses minutes per complete hour.
        int after=Get("schedule.padding.version")=="2"?standard+extra*(int)(p.End-p.Start).TotalHours:Int("schedule.buffer.end.epg",10);
        var next=Add(p,Int("schedule.buffer.start",5),Math.Clamp(after,0,720));
        if(next==this) return this;
        next.Jobs[^1]=next.Jobs[^1] with {FromGuide=true};
        return next;
    }
    public bool CanAutoAdd(Job candidate)
    {
        if(On("schedule.overlap")||Tuners.Count==0) return true;
        var jobs=Jobs.Where(j=>j.Pending&&j.Start<candidate.End&&candidate.Start<j.End&&Channels.ContainsKey(j.Show.Channel)).Append(candidate).ToArray();
        return jobs.Select(j=>j.Start<candidate.Start?candidate.Start:j.Start).Distinct().All(t=>
            jobs.Where(j=>j.Start<=t&&t<j.End).Select(j=>Channels[j.Show.Channel].Mux).Distinct().Count()<=Tuners.Count);
    }
}
