using System.Text;
using System.Xml.Linq;
using System.Globalization;
sealed partial class Classic
{
    public static string Key(Show s)=>s.Channel+"|"+Id(s);
    static string Args(Show s)=>$"id={Id(s)}&channel={U(s.Channel)}";
    static string GridUrl(DateTimeOffset start)
    {
        var d=start.LocalDateTime.AddHours(-6);
        return $"{Epg}?action=12&year={d.Year}&month={d.Month}&day={d.Day}&scrollto={start.LocalDateTime.Hour}";
    }
    string Grid()
    {
        var now=DateTime.Now;
        var date=now.AddHours(-6);
        var day=new DateTime(N("year",date.Year),N("month",date.Month),N("day",date.Day),6,0,0,DateTimeKind.Local);
        var end=day.AddDays(1);
        int scroll=N("scrollto",-2);
        var tv=new XElement("tv",A("date",day.Day),A("month",day.ToString("MMM")),A("year",day.Year),
            A("day",day.DayOfWeek),A("scrollto",scroll==-1?now.Hour:scroll));
        if(now>=day && now<end) tv.Add(new XElement("nowLine",A("hour",now.Hour),A("minute",now.Minute)));
        var shows=guide.Shows;
        var state=S;
        foreach(var d in shows.Select(s=>s.Start.LocalDateTime.AddHours(-6).Date).Distinct().Order())
        {
            var name=d==now.Date?"Today":d.ToString("ddd");
            tv.Add(new XElement("days",A("name",d==day.Date?"("+name+")":name),
                new XElement("url",$"{Epg}?action=12&year={d.Year}&month={d.Month}&day={d.Day}")));
        }
        foreach(var channel in state.Mapping.Values.Concat(shows.Select(s=>s.Channel)).Distinct().Where(state.Channels.ContainsKey))
            tv.Add(new XElement("channel",new XElement("display-name",channel)));
        foreach(var s in shows.Where(s=>s.Start<end && s.End>day))
        {
            var start=s.Start<day?day:s.Start.LocalDateTime;
            var stop=s.End>end?end:s.End.LocalDateTime;
            tv.Add(new XElement("programme",A("channel",s.Channel),A("start",start.ToString("yyyyMMddHHmmss")),
                new XElement("title",s.Title),new XElement("sub-title",s.Subtitle),new XElement("category",s.Category),
                new XElement("desc",s.Description),new XElement("detailsUrl",Details(s)),new XElement("ignored",state.IsIgnored(s)?1:0),
                new XElement("length",Math.Max(1,Minutes(stop-start)))));
        }
        foreach(var job in state.Jobs.Where(j=>j.Start<end && j.End>day))
        {
            if(!state.On("epg.showunlinked")&&(job.FromGuide||job.Repeat==5)&&!shows.Any(p=>state.SameProgramme(job.Show,p))) continue;
            var start=job.Start<day?day:job.Start.LocalDateTime;
            var stop=job.End>end?end:job.End.LocalDateTime;
            int code=job.Status switch {"Skipped"=>1,"Recording"=>2,"Finished"=>3,"Cancelled"=>4,"Failed" or "Missed"=>5,_=>0};
            tv.Add(new XElement("schedule",A("channel",job.Show.Channel),A("start",start.ToString("yyyyMMddHHmmss")),A("duration",Minutes(stop-start)),
                new XElement("from_top",Minutes(start-day)),new XElement("id",job.Id),new XElement("itemState",code)));
            void Link(string name,string action)=>tv.Add(new XElement("actionUrl",A("name",name),A("item_id",job.Id),
                new XElement("url",$"{Sch}?action={action}&id={job.Id}")));
            if(Running(job)) Link("S","09"); else Link("D","04");
            if(job.Pending && !Running(job)) Link("E","01");
            if(job.Pending) Link("+","05");
            Link("L","07");
        }
        return WithActions(Transform(state.Get("path.theme.epg") switch {"epg-Horizontal.xsl"=>Horizontal,"epg-Vertical.xsl"=>Vertical,_=>GridSheet},tv));
    }
    string Search()
    {
        var kw=Q("kwMatch");
        var shows=guide.Shows;
        var cat=Q("catMatch","any");
        var channel=Q("chanMatch","any");
        var lo=N("startHH")*60+N("startMM");
        var hi=N("endHH",23)*60+N("endMM",59);
        var result=new StringBuilder();
        if(Q("search")=="yes")
        {
            var matches=shows.Where(s=>{
                int time=Minutes(s.Start.LocalDateTime.TimeOfDay);
                var text=N("typeMatch") switch {1=>s.Title,2=>s.Subtitle,3=>s.Description,4=>s.Actors,_=>s.Title+" "+s.Subtitle+" "+s.Description};
                return (channel=="any"||s.Channel==channel) && (cat=="any"||s.Category==cat) &&
                    (lo<=hi?time>=lo && time<=hi:time>=lo || time<=hi) &&
                    (N("ignored",2)==2 || S.IsIgnored(s)==(N("ignored")==1)) &&
                    text.Contains(kw,StringComparison.OrdinalIgnoreCase);
            }).ToList();
            result.Append($"Your quick search for ({H(kw)}) returned {matches.Count} results.<p>");
            if(matches.Count>0)
            {
                result.Append("<span class='areaTitle'>Search Results:</span><br><br><table class='epgSearchResults'><tr><td>Program Name</td><td>Time</td><td>Duration</td><td>Action</td></tr>");
                foreach(var group in matches.GroupBy(s=>s.Channel))
                {
                    result.Append($"<tr><td colspan='4'><span class='areaTitle'>Channel : {H(group.Key)}</span><br></td></tr>");
                    foreach(var s in group)
                        result.Append($"<tr><td class='epgSearchResults'>{H(Name(s))}</td><td class='epgSearchResults'>{s.Start.LocalDateTime:ddd d MMM} at {When(s.Start)}</td><td class='epgSearchResults'>{Minutes(s.End-s.Start)}</td><td class='epgSearchResults'>{Popup(s,"Details")} | <a class='infoNav' href='{H(GridUrl(s.Start))}'>EPG</a></td></tr>");
                }
                result.Append("</table>");
            }
        }
        string Choices(string key,params string[] texts)=>string.Concat(texts.Select((t,i)=>Option(i.ToString(),t,N(key,key=="ignored"?2:0)==i)));
        return Template("epg-qsearch",("kwMatch",H(kw)),("result",result),("typeList",Choices("typeMatch","Title, Subtitle or Description","Title","Subtitle","Description","Actor")),
            ("ignoredList",Choices("ignored","No","Yes","Any")),("catList",Option("any","Any")+Options(shows.Select(s=>s.Category).Where(c=>c!="").Distinct().Order(),cat)),
            ("chanList",Option("any","Any")+Options(S.Channels.Keys.Order(),channel)),("startHH",N("startHH").ToString("00")),("startMM",N("startMM").ToString("00")),
            ("endHH",N("endHH",23)),("endMM",N("endMM",59)));
    }
    static string Name(Show s)=>s.Title+(s.Subtitle==""?"":" ("+s.Subtitle+")");
    static string Popup(Show s,string text)=>$"<span class='programName' onclick=\"openDetails('{H(Details(s))}')\">{H(text)}</span>";
    Show Current()=>guide.Shows.FirstOrDefault(s=>s.Channel==Q("channel") && Id(s).ToString()==Q("id"))??throw new InvalidDataException("Programme not found.");
    string Programme(Show s)
    {
        string Field(string label,string text)=>$"<tr><td style='border: 1px solid #FFFFFF;' align='right' valign='top'><b>{label}:</b></td><td>{H(text)}</td></tr>";
        var args=Args(s);
        var ignored=S.IsIgnored(s);
        var buttons=Icon(Epg+"?action=add&"+args,"add","Add Schedule")+" | "+Icon(Auto+"?action=14&"+args,"reload","Create Auto-Add Item")+" | "+
            Icon(Epg+"?action=26&"+args,ignored?"add":"stop","Toggle ignore")+" | "+Icon(Auto+"?action=37&"+args,"log","Show match list item matches");
        var search=S.Get("guide.search.url").Replace("$TITLE",U(s.Title)).Replace("$SUB",U(s.Subtitle)).Replace("$CAT",U(s.Category));
        if(Uri.TryCreate(search,UriKind.Absolute,out var link)&&link.Scheme is "http" or "https") buttons+=" | "+Icon(search,"search","Search online");
        var body="<table align='center' border='0' cellpadding='4' cellspacing='2' width='90%'><tr><td align='right' colspan='2'>"+buttons+"</td></tr>"+
            Field("Name",Name(s))+Field("Time",When(s.Start))+Field("Date",s.Start.LocalDateTime.ToLongDateString())+
            Field("Duration",Minutes(s.End-s.Start)+" min")+Field("Channel",s.Channel)+Field("Ignored",ignored?"Yes":"No")+
            (s.Category!=""?Field("Category",string.Join(", ",s.Categories??[s.Category])):"")+
            (s.Episode!=""?Field("Episode",s.Episode):"")+(s.Rating!=""?Field("Rating",s.Rating):"")+
            (s.Directors!=""?Field("Directors",s.Directors):"")+(s.Language!=""?Field("Language",s.Language):"")+(s.Actors!=""?Field("Actors",s.Actors):"")+
            $"<tr><td style='border:1px solid white' colspan='2'>{H(s.Description)}<br></td></tr></table>";
        return Template("epg-details",("details",body));
    }
    async Task<IResult> Guide()
    {
        switch(Action)
        {
            case "now":return Html(NowNext(DateTimeOffset.Now));
            case "12":return Html(Grid());
            case "22":return Html(Search());
            case "25":return Go(Selected is Job j?GridUrl(j.Start):Epg+"?action=12");
            case "06":return Html(Programme(Current()));
            case "add":
                var show=Current();
                return Change(Sch,()=>store.Update(s=>show.End>DateTimeOffset.Now?s.AddGuide(show):throw new InvalidDataException("Programme has ended.")));
            case "26":
                var item=Current();
                return Change(Details(item),()=>store.Update(s=>s.ToggleIgnored(item)));
            case "03":if(!post) return Change("/",()=>{}); await guide.Fetch(); return Html(GuideReport());
            case "04":
                return Html(Template("epg-mapping",("channelmap",string.Concat(S.Mapping.Select((k,i)=>Row(H(k.Value),H(k.Key),
                    Icon(Epg+"?action=07&id="+i,"delete","Delete")+" "+Icon(Epg+"?action=24&id="+i+"&dir=0","up01","Up",7)+" "+
                    Icon(Epg+"?action=24&id="+i+"&dir=1","down01","Down",7))))),
                    ("wsChannels",Options(S.Channels.Keys.Order())),("epgChannels",Options(guide.Ids.Order())),("warning",H(guide.Error))).Replace("method=\"GET\"","method=\"POST\""));
            case "05":case "07":case "24":
                return Change(Epg+"?action=04",()=>{
                    store.Update(s=>{
                        var map=new Dictionary<string,string>(s.Mapping);
                        if(Action=="05")
                        {
                            if(!s.Channels.ContainsKey(Q("wsChannel")) || !guide.Ids.Contains(Q("epgChannel")))
                                throw new InvalidDataException("Select both channels.");
                            map[Q("epgChannel")]=Q("wsChannel");
                        }
                        else
                        {
                            var list=map.ToList();
                            int i=N("id",-1),target=i+(N("dir")==0?-1:1);
                            if(i<0 || i>=list.Count) return s;
                            if(Action=="07") list.RemoveAt(i);
                            else if(target>=0 && target<list.Count) (list[i],list[target])=(list[target],list[i]);
                            map=list.ToDictionary(p=>p.Key,p=>p.Value);
                        }
                        return s with {Mapping=map};
                    });
                    guide.Reload();
                });
            case "02":return Html(GuideReport());
            case "14":return await GuideAction();
            case "16":return Html(SourceForm());
            case "17":return Change(Epg+"?action=16",SaveSource);
            default:return Html(Unavailable());
        }
    }
    static List<string> Toggle(List<string> items,string value)=>items.Contains(value)?items.Where(i=>i!=value).ToList():[..items,value];
}
