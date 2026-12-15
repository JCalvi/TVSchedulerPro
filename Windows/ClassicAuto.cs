using System.Text.Json;
sealed partial class Classic
{
    // Keep the most recent manual result across the POST redirect. A refresh
    // never reruns the scan or attributes another scan's results to this one.
    static volatile ScanReport? lastScan;
    string ScanSummary()
    {
        var report=lastScan;
        if(report==null || Q("scan")!=report.Id) return "";
        string DetailsFor(IEnumerable<Show> shows,string label,string colour)=>string.Concat(
            shows.OrderBy(p=>p.Start).Select(p=>$"<strong style='color:{colour}'>{label}</strong> - {H(p.Title)} ({H(p.Channel)}, {p.Start.LocalDateTime:ddd dd MMM h:mm tt})<br>"));
        return "<tr><td colspan='9'><br><span class='areaTitle'>Auto-Add Scan Results</span><p>"+
            DetailsFor(report.Added,"ADDED","#00ff00")+DetailsFor(report.Conflicts,"ERROR - Item overlapped","#800000")+
            $"Matched and added {report.Added.Count} items from the EPG data.<br>"+
            $"Total matched: {report.Matched} &nbsp; Already scheduled: {report.Existing} &nbsp; Ignored: {report.Ignored} &nbsp; Cancelled: {report.Cancelled} &nbsp; Conflicts: {report.Conflicts.Count}</p></td></tr>";
    }
    static string RuleKey(Rule rule)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(rule)));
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
                var channel=show!=null?(state.Get("schedule.aachan","1")=="1"?show.Channel:"*"):rule?.Channel??"";
                var initial="<tr><td><strong>Match List</strong></td><td><input name='title' required list='names' value='"+H(title)+"'><datalist id='names'>"+Options(names)+"</datalist></td></tr>"+
                    Row("Channel","<select name='channel'>"+Option("*","All channels",channel=="*")+Options(state.Channels.Keys.Order(),channel)+"</select>");
                return Html(Template("epg-auto-addform",("exists",$"<label><input type='checkbox' name='noRepeat' {Checked(rule?.ExcludeRepeats??state.On("schedule.aarpt"))}>Exclude repeats</label>"),("initialMatchList",initial),("index",index),("startBuff",rule?.Before??state.Int("schedule.buffer.start",5)),("endBuff",rule?.After??state.Int("schedule.buffer.end",10)),
                    ("AutoDelete",Checked(rule?.KeepDays>0)),("keepFor",rule?.KeepDays>0?rule.KeepDays:state.KeepDefault),("captureTypes",Radio("captype",-1,"AutoSelect",(rule?.Mode??-1)<0)+string.Concat(Modes.Select((m,i)=>Radio("captype",i,m,rule?.Mode==i)))),("fileNamePatterns",PatternChoices(rule?.Pattern??"default")),
                    ("CapturePath",PathChoices(rule?.PathIndex??-1)),("tasks",TaskChoices(rule?.TaskName??""))));
            case "04":case "delete":
                return Change(Auto+"?action=01",()=>store.Update(s=>{
                    var edited=s.Rules.ToList();
                    if(Action=="delete" && (index<0 || index>=edited.Count || RuleKey(edited[index])!=Q("rule")))
                        throw new InvalidDataException("The Auto-Add list changed. Reload it and try again.");
                    if(index>=0) edited.RemoveAt(index);
                    if(Action=="04")
                    {
                        var r=new Rule(Q("channel"),Q("title").Trim(),N("startbuffer"),N("endbuffer"),true,N("captype",-1),Q("namePattern","default"),N("path",-1),Q("task"),Retention(),Flag("noRepeat"));
                        if(r.Channel!="*"&&!s.Channels.ContainsKey(r.Channel) || r.Title=="" || r.Before is <0 or >720 || r.After is <0 or >720)
                            throw new InvalidDataException("Check channel, title and buffers.");
                        edited.Insert(index<0?edited.Count:index,r);
                    }
                    return (s with {Rules=edited.Distinct().ToList()}).ApplyRules(guide.Shows,DateTimeOffset.Now);
                }));
            case "15":
                var report=new ScanReport();
                return Change(Sch+"?scan="+report.Id,()=>{
                    store.Update(s=>s.ApplyRules(guide.Shows,DateTimeOffset.Now,report));
                    lastScan=report;
                });
            case "25":return Html(Template("epg-conflicts",("title","Auto-Add Conflicts"),("list",Rows(state.Jobs.Where(j=>j.Status=="Conflict"),true))));
            case "37":
                var item=Current();
                return Html(Template("epg-watchlist-matches",("title","Match List Matches"),("programDetails",H(item.Title)),
                    ("list",string.Concat(names.Where(n=>state.MatchesShow(n,item)).Select(n=>Row(H(n)))))));
            case "26":return Results.File(JsonSerializer.SerializeToUtf8Bytes(rules),"application/json","AutoAdd.json");
            case "18":return Results.File(JsonSerializer.SerializeToUtf8Bytes(new MatchBackup(names,state.Criteria)),"application/json","Matches.json");
            case "28":case "30":
                bool matches=Action=="30";
                string label=matches?"Matches.json or MatchList.xml":"AutoAdd.json or EpgAutoAdd.xml";
                if(!post) return Html(Page("Replace "+(matches?"match lists":"auto-add rules"),
                    $"<form method='post' enctype='multipart/form-data'>{label} <input type='file' name='file' required><input type='submit' value='Import'></form>"));
                if(upload==null||upload.Length>16000000) throw new InvalidDataException("Select a file up to 16 MB.");
                using(var data=new MemoryStream())
                {
                    upload.CopyTo(data);
                    var bytes=data.ToArray();
                    bool xml=upload.FileName.EndsWith(".xml",StringComparison.OrdinalIgnoreCase);
                    if(!xml&&matches&&bytes.FirstOrDefault()=='[') bytes=JsonSerializer.SerializeToUtf8Bytes(new MatchBackup(Decode<List<string>>(bytes),new()));
                    if(!xml&&!matches) bytes=JsonSerializer.SerializeToUtf8Bytes(new AutoBackup(Decode<List<Rule>>(bytes),state.Ignored,state.IgnoredShows));
                    var next=ApplyPart(state,matches?"MatchList":"AutoAdd",bytes,xml,[]);
                    ValidateBackup(next);
                    store.Update(x=>ReferenceEquals(x,state)?next:throw new InvalidOperationException("Settings changed, retry import."),true);
                }
                return Go(Auto+(matches?"?action=05":"?action=01"));
            case "01":case "":
                return Html(Template("epg-auto-add",("list",string.Concat(rules.Select((r,i)=>Row((i+1).ToString(),H(r.Title),H(r.Channel),r.Before.ToString(),r.After.ToString(),
                    Icon(Auto+"?action=03&index="+i,"edit","Edit")+Icon(Auto+"?action=delete&index="+i+"&rule="+RuleKey(r),"delete","Delete",item:r.Title)))))));
            default:return Html(Unavailable());
        }
    }
}
