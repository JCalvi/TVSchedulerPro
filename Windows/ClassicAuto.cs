using System.Text.Json;
sealed partial class Classic
{
    IResult AutoPage()
    {
        var state=S;
        var rules=state.Rules;
        var names=state.Matches.Concat(rules.Select(r=>r.Title)).Distinct().Order().ToList();
        int index=N("index",-1);
        switch(Action)
        {
            case "36":
                var entries=guide.Shows.Where(s=>s.End>DateTimeOffset.Now && state.Watch.Any(w=>state.MatchesShow(w,s))).Select(s=>
                    Row(Popup(s,s.Title),H(s.Channel),H(s.Start.LocalDateTime)));
                return Html(Template("epg-watchlist-report",("title","Watch List"),("list","<table>"+string.Concat(entries)+"</table>")));
            case "33":return Html(Template("epg-watchlist",("title","Edit Watch List"),("addItems",Options(names.Except(state.Watch))),
                ("list",string.Concat(state.Watch.Select(w=>Row(H(w),Icon(Auto+"?action=35&watchlist="+U(w),"delete","Delete")))))));
            case "34":case "35":return Change(Auto+"?action=33",()=>store.Update(s=>{
                var name=Q("watchlist");
                if(name=="") return s;
                return s with {Watch=Action=="34"?s.Watch.Append(name).Distinct().ToList():s.Watch.Where(w=>w!=name).ToList()};
            }));
            case "05":return Html(Template("epg-matchLists",("title","EPG Match Lists"),("list",
                string.Concat(names.Select(n=>Row(H(n),Icon(Epg+"?action=22&search=yes&typeMatch=1&kwMatch="+U(n),"search","Search"),
                    Icon(Auto+"?action=deleteMatch&name="+U(n),"delete","Delete")))))));
            case "06":case "deleteMatch":return Change(Auto+"?action=05",()=>store.Update(s=>{
                var name=Q("name").Trim();
                return name==""?s:s with {Matches=Action=="06"?s.Matches.Append(name).Distinct().ToList():s.Matches.Where(n=>n!=name).ToList()};
            }));
            case "03":case "14":
                var rule=rules.ElementAtOrDefault(index);
                var show=Action=="14"?Current():null;
                var title=show?.Title??rule?.Title??"";
                var channel=show?.Channel??rule?.Channel??"";
                var initial="<tr><td><strong>Match List</strong></td><td><input name='title' required list='names' value='"+H(title)+"'><datalist id='names'>"+Options(names)+"</datalist></td></tr>"+
                    Row("Channel","<select name='channel'>"+Option("*","All channels",channel=="*")+Options(state.Channels.Keys.Order(),channel)+"</select>");
                return Html(Template("epg-auto-addform",("initialMatchList",initial),("index",index),("startBuff",rule?.Before??state.Int("schedule.buffer.start",5)),("endBuff",rule?.After??state.Int("schedule.buffer.end",10)),
                    ("AutoDelete",Checked(rule?.KeepDays>0)),("keepFor",rule?.KeepDays>0?rule.KeepDays:30),("captureTypes",Radio("captype",-1,"AutoSelect",true)),("fileNamePatterns",PatternChoices(rule?.Pattern??"default")),
                    ("CapturePath",PathChoices(rule?.PathIndex??-1)),("tasks",TaskChoices(rule?.TaskName??""))));
            case "04":case "delete":
                return Change(Auto+"?action=01",()=>store.Update(s=>{
                    var edited=s.Rules.ToList();
                    if(index>=0) edited.RemoveAt(index);
                    if(Action=="04")
                    {
                        var r=new Rule(Q("channel"),Q("title").Trim(),N("startbuffer"),N("endbuffer"),true,N("captype",-1),Q("namePattern","default"),N("path",-1),Q("task"),Retention());
                        if(r.Channel!="*"&&!s.Channels.ContainsKey(r.Channel) || r.Title=="" || r.Before is <0 or >720 || r.After is <0 or >720)
                            throw new InvalidDataException("Check channel, title and buffers.");
                        edited.Insert(index<0?edited.Count:index,r);
                    }
                    return (s with {Rules=edited.Distinct().ToList()}).ApplyRules(guide.Shows,DateTimeOffset.Now);
                }));
            case "15":return Change(Sch,()=>store.Update(s=>s.ApplyRules(guide.Shows,DateTimeOffset.Now)));
            case "25":return Html(Template("epg-conflicts",("title","Auto-Add Conflicts"),("list",Rows(state.Jobs.Where(j=>j.Status=="Conflict"),true))));
            case "37":
                var item=Current();
                return Html(Template("epg-watchlist-matches",("title","Match List Matches"),("programDetails",H(item.Title)),
                    ("list",string.Concat(names.Where(n=>n.Equals(item.Title,StringComparison.OrdinalIgnoreCase)).Select(n=>Row(H(n)))))));
            case "26":return Results.File(JsonSerializer.SerializeToUtf8Bytes(rules),"application/json","AutoAdd.json");
            case "18":return Results.File(JsonSerializer.SerializeToUtf8Bytes(names),"application/json","Matches.json");
            case "01":case "":
                return Html(Template("epg-auto-add",("list",string.Concat(rules.Select((r,i)=>Row((i+1).ToString(),H(r.Title),H(r.Channel),r.Before.ToString(),r.After.ToString(),
                    Icon(Auto+"?action=03&index="+i,"edit","Edit")+Icon(Auto+"?action=delete&index="+i,"delete","Delete")))))));
            default:return Html(Unavailable());
        }
    }
}
