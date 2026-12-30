using System.Collections.Concurrent;
using System.Xml.Linq;
using System.Xml.Xsl;

sealed partial class Classic
{
    const string KHome="/servlet/ApplyTransformRes?xml=root&xsl=kb-buttons", KSystem="/servlet/ApplyTransformRes?xml=sys-settings&xsl=kb-buttons",
        KGuide="/servlet/KBEpgDataRes",KSearch="/servlet/KBEpgItemsRes",KSchedule="/servlet/KBScheduleDataRes",
        KAuto="/servlet/KBAutoAddRes",KFiles="/servlet/KBFileManagerRes",KInfo="/servlet/KBSysInfoRes";
    static readonly ConcurrentDictionary<string,Lazy<ThemeSheet>> KSheets=new();
    int PageSize=>Math.Clamp(N("show",14),1,60);
    int Offset(int total)=>Math.Clamp(N("start"),0,Math.Max(0,total-1)/PageSize*PageSize);
    string KView(string sheet,XElement doc,string back=KHome)
    {
        var theme=KeyboardTheme();
        var key="../themes/calvi/xsl/"+sheet;
        var html=Transform(KSheets.GetOrAdd(key,k=>new(()=>Sheet(k))),doc);
        // Both themes use the same navigation and server-generated confirmation menus.
        if(sheet is "kb-buttons" or "kb-schedules" or "kb-list" or "kb-aa-list" or "kb-showfiles" or "kb-showproginfo")
        {
            if(doc.Attribute("back") is XAttribute b) back=b.Value;
            html=html.Replace("</body>","<script>window.Initialize=function(){const home="+Contracts.Text(back)+";"+MenuKeys+"}</script></body>");
        }
        if(sheet=="kb-showfiles")html=html.Replace("File Manager Table","Recordings");
        html=html.Replace("</head>","""
                <style>html{background:url('/themes/calvi/images/background.jpg') center top/cover no-repeat fixed}</style>
                <script>
                // Avoid holding Enter or Back across a series of page loads.
                document.addEventListener('keydown',e=>{
                  if(e.repeat && ['Enter','Escape','Home','Backspace'].includes(e.key)){
                    e.preventDefault(); e.stopImmediatePropagation();
                  }
                },true);
                </script></head>
                """,StringComparison.OrdinalIgnoreCase);
        if(theme=="estuary")
            html=html.Replace("</head>","<link rel='stylesheet' href='/css/estuary.css'></head>",StringComparison.OrdinalIgnoreCase);
        return html;
    }
    const string MenuKeys="""
      if(window.menuInitialized)return;
      window.menuInitialized=true;
      const items=Array.from(document.querySelectorAll('[id^="item_"][value]'));
      let current=0;
      function select(i){
        if(!items.length)return;
        const old=items[current];
        old.className=old.getAttribute('defaultClass')||old.className;
        current=(i+items.length)%items.length;
        const el=items[current];
        el.className=el.getAttribute('activeClass')||'ActiveButton';
        el.scrollIntoView({block:'nearest'});
        for(const id of ['contextline','schSubName']){
          const field=document.getElementById(id);
          if(field)field.textContent=el.getAttribute(id)||'';
        }
      }
      function openItem(el){
        if(!el)return;
        let url=el.getAttribute('value').replace(/scshow=(\d+)/,(_,d)=>'show='+Math.max(1,Math.floor((innerHeight-220)/d)));
        if(url.startsWith('post:')){
          const form=document.createElement('form');
          form.method='post';form.action=url.slice(5);document.body.appendChild(form);form.submit();
        }else location.assign(url);
      }
      items.forEach((el,i)=>{el.onclick=()=>{select(i);openItem(el)};el.style.cursor='pointer'});
      document.addEventListener('keydown',e=>{
        if(e.key==='Escape'||e.key==='Home'){if(location.pathname+location.search!==home)location.assign(home);}
        else if(e.key==='Enter')openItem(items[current]);
        else if(['ArrowDown','ArrowRight'].includes(e.key))select(current+1);
        else if(['ArrowUp','ArrowLeft'].includes(e.key))select(current-1);
        else return;
        e.preventDefault();
      });
      select(0);if(window!==window.top)window.focus();
    """;
    static XElement KButton(string label,string url)=>new("button",A("name",label),new XElement("url",url));
    IResult Buttons(string title,string back,params (string label,string url)[] items)=>Html(KView("kb-buttons",
        new XElement("buttons",A("title",title),A("back",back),items.Select(p=>KButton(p.label,p.url)))));
    IResult ConfirmKey(string title,string back,string url)=>Buttons(title,back,("Cancel",back),("Confirm","post:"+url));
    async Task<IResult> KeyboardPage(string route,HttpContext ctx)
    {
        if(route==KSchedule) return KeySchedules();
        if(route==KAuto) return KeyRules();
        if(route==KSearch) return KeySearch();
        if(route==KFiles) return KeyFiles(ctx);
        if(route==KInfo)
        {
            XElement Info(string name,object value,string units="")=>new("info",A("name",name),A("value",value),A("units",units));
            return Html(KView("kb-sys-info",new XElement("system",Info("Computer",Environment.MachineName),Info("Windows",Environment.OSVersion),
                Info("Capture devices",S.Tuners.Count),Info("Channels",S.Channels.Count),Info("Programmes",guide.Shows.Count),
                Info("Pending schedules",S.Jobs.Count(j=>j.Pending)),Info("Recording folder",S.Folder),Info("Guide status",guide.Error==""?"OK":guide.Error))));
        }
        if(Action is "03" or "04")
        {
            string title=Action=="03"?"Reload XMLTV":"Rescan XMLTV";
            if(!post) return ConfirmKey(title,KSystem,KGuide+"?action="+Action);
            if(Action=="03") await guide.Fetch();
            else store.Update(s=>s.ApplyRules(guide.Shows,DateTimeOffset.Now));
            return Buttons(title+" complete",KSystem,($"{guide.Shows.Count} programmes, {S.Jobs.Count(j=>j.Pending)} pending schedules",KSystem));
        }
        return KeyGuide();
    }
    IResult KeyFiles(HttpContext ctx)
    {
        if(Action is "folder" or "empty" or "deleteFolder") return FolderMenu();
        var state=S;
        if(Action is not ("info" or "task" or "01"))return KeyRecordingList(ctx,state);

        // A display row never authorises an operation. Keep the strict catalogue for actions.
        var masks=RecordingMasks(state);
        var path=Q("file");
        var chosen=PvrCatalogue.Snapshot(state).FirstOrDefault(f=>
            f.Path.Equals(path,StringComparison.OrdinalIgnoreCase)&&masks.Contains(Path.GetExtension(f.Path)));
        bool managed=state.Managed.Any(f=>string.Equals(f.File,path,StringComparison.OrdinalIgnoreCase));
        if(Action=="info")
        {
            if(chosen==null) return Go(KFiles);
            var options=new List<(string,string)>{("Back",KFiles)};
            if(managed) foreach(var t in S.Tasks.Where(t=>t.Value.Enabled))
                options.Add(("Run "+t.Key,KFiles+"?action=task&task="+U(t.Key)+"&file="+U(chosen.Path)));
            options.Add(("Delete recording",KFiles+"?action=01&file="+U(chosen.Path)+"&revision="+chosen.Recording.Revision));
            return Buttons($"{chosen.Path} — {chosen.Size/1048576:N0} MB — {chosen.Modified.ToLocalTime():g}",KFiles,options.ToArray());
        }
        if(Action=="task")
        {
            if(!post)return ConfirmKey("Run "+Q("task")+"?",KFiles,KFiles+"?action=task&task="+U(Q("task"))+"&file="+U(Q("file")));
            if(chosen==null||!managed||S.Tasks.GetValueOrDefault(Q("task"))?.Enabled!=true)
                throw new InvalidDataException("Recording or task unavailable.");
            _=TaskQueue.Start(store,Q("task"),chosen.Path);
            return Go(KFiles);
        }
        if(Action=="01")
        {
            if(chosen==null||chosen.Recording.Revision!=Q("revision"))
                return Buttons("Recording changed. Refresh the recordings list.",KFiles,("Back",KFiles));
            var target=KFiles+"?action=01&file="+U(chosen.Path)+"&revision="+chosen.Recording.Revision;
            if(!post)return ConfirmKey("Delete "+Path.GetFileName(chosen.Path)+"?",KFiles,target);
            PvrCatalogue.DeleteFile(store,chosen.Path,chosen.Recording.Revision);
            return Go(KFiles);
        }
        return Go(KFiles);
    }
    IResult KeyRecordingList(HttpContext ctx,State state)
    {
        long started=System.Diagnostics.Stopwatch.GetTimestamp();
        var entries=PvrCatalogue.WebSnapshot(state,ctx,out var timing);
        try
        {
            // The existing recordings event stream refreshes this page when the first index is ready.
            if(timing.Reason=="warming")return Buttons("Loading recordings…",KHome,("Back",KHome),("Refresh",KFiles));
            var masks=RecordingMasks(state);
            var files=entries.Where(f=>masks.Contains(Path.GetExtension(f.Path))).OrderByDescending(f=>f.Modified).ToArray();
            var managed=state.Managed.Select(f=>f.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var folders=files.Where(f=>managed.Contains(f.Path)).Select(f=>Path.GetDirectoryName(f.Path)!).Distinct().Order().ToArray();
            int count=files.Length+folders.Length;
            int start=Offset(count),end=Math.Min(count,start+PageSize);
            bool foldersFirst=state.Int("filebrowser.dirsattop",1)==1;
            var page=new XElement("files",A("back",KHome),A("path","Recordings"),A("start",start),A("show",PageSize),
                A("end",end),A("total",count));
            for(int i=start;i<end;i++)
            {
                if(foldersFirst?i<folders.Length:i>=files.Length)
                {
                    var dir=folders[foldersFirst?i:i-files.Length];
                    page.Add(new XElement("file",new XElement("name",dir),new XElement("size"),new XElement("action",KFiles+"?action=folder&dir="+U(dir))));
                }
                else
                {
                    var file=files[foldersFirst?i-folders.Length:i];
                    page.Add(new XElement("file",new XElement("name",Path.GetFileName(file.Path)),new XElement("size",A("units","MB"),file.Size/1048576),
                        new XElement("action",KFiles+"?action=info&file="+U(file.Path))));
                }
            }
            return Html(KView("kb-showfiles",page));
        }
        finally { PvrCatalogue.WebTiming(ctx,started,timing); }
    }
    IResult KeySchedules()
    {
        var job=Selected;
        var detail=KSchedule+"?action=04&id="+job?.Id;
        if(Action=="01") return KeyCalendar(job);
        if(Action=="02") return KeyForm(job,null);
        if(Action=="03"&&post) { fields["path"]=Q("capPath"); fields["autoDel"]=Flag("autoDel")?"true":"false"; Save(); return Go(KSchedule); }
        if(job!=null)
        {
            if(Action is "delete" or "extend" or "stop" or "skip")
            {
                if(!post) return ConfirmKey(Action+" "+job.Show.Title+"?",detail,KSchedule+"?action="+Action+"&id="+job.Id);
                if(Action=="delete") store.Update(s=>s.DeleteSchedule(job.Id,DateTimeOffset.UtcNow));
                else if(Action=="extend")store.Set(job.Id,j=>j.Extend(S.Int("schedule.extend",5)));
                else store.Update(s=>s.CancelOccurrence(job.Id,DateTimeOffset.UtcNow,Action=="skip"));
                return Go(KSchedule);
            }
            var list=new List<(string,string)>{("Back",KSchedule)};
            string Url(string action)=>KSchedule+"?action="+action+"&id="+job.Id;
            if(Action=="log") return Buttons("Recording log",detail,CaptureHistory.Lines(job.Id).Concat(CaptureHistory.Timeline(job)).TakeLast(12).Reverse().Select(l=>(l,detail)).Prepend(("Back",detail)).ToArray());
            list.Add(("Recording log",Url("log")));
            if(job.Pending&&!Running(job)){ list.Add(("Edit",Url("01"))); list.Add(("Skip",Url("skip"))); }
            if(job.Pending) list.Add(("Extend",Url("extend")));
            list.Add(Running(job)?("Stop",Url("stop")):("Delete",Url("delete")));
            return Buttons($"{job.Show.Title} — {job.Show.Channel} {job.Start:g} {job.Status} {job.Error}",KSchedule,list.ToArray());
        }
        var past=N("filter")==1;
        var now=DateTimeOffset.Now;
        var jobs=S.Jobs.Where(j=>(!j.Pending)==past).OrderBy(j=>j.Start).ToList();
        int start=Offset(jobs.Count);
        return Html(KView("kb-schedules",new XElement("schedules",A("start",start),A("show",PageSize),A("total",jobs.Count),
            A("end",Math.Min(start+PageSize,jobs.Count)),A("filter",past?1:0),jobs.Skip(start).Take(PageSize).Select(j=>
            new XElement("schedule",A("start",j.Start.LocalDateTime.ToString("ddd dd/MM HH:mm")),new XElement("schName",j.Show.Title),
            new XElement("schSubName",j.Show.Subtitle),new XElement("schChannel",j.Show.Channel),new XElement("schDur",Minutes(j.End-j.Start)),
            new XElement("schType",Kinds.ElementAtOrDefault(j.Repeat)),new XElement("schStatus",j.Status),new XElement("itemState",KeyState(j)),
            new XElement("action",KSchedule+"?action=04&id="+j.Id))))));
    }
    static int KeyState(Job j)=>j.Status switch {"Skipped"=>1,"Recording"=>2,"Finished"=>3,"Cancelled"=>4,"Failed" or "Missed" or "Partial"=>5,_=>0};
    IResult KeyCalendar(Job? job)
    {
        var date=job?.Start.LocalDateTime??DateTime.Today;
        var first=new DateTime(N("year",date.Year),N("month",date.Month-1)+1,1);
        var next=first.AddMonths(1);
        var prev=first.AddMonths(-1);
        int days=DateTime.DaysInMonth(first.Year,first.Month);
        var root=new XElement("calendar",A("description",first.ToString("MMMM yyyy")),A("selectedDay",Math.Clamp(N("day",date.Day),1,days)),
            A("nextMonth",next.Month-1),A("nextYear",next.Year),A("prevMonth",prev.Month-1),A("prevYear",prev.Year),A("itemID",job?.Id.ToString()??""),A("index",""),
            Enumerable.Range(0,7).Select(i=>new XElement("dayNames",new XElement("name",((DayOfWeek)i).ToString()[..3]))));
        for(int i=0;i<42;i++)
        {
            int d=i-(int)first.DayOfWeek+1;
            root.Add(new XElement("day",A("week",1+i/7),A("date",d<1||d>days?0:d),new XElement("url",
                $"{KSchedule}?action=02&day={d}&month={first.Month-1}&year={first.Year}&id={job?.Id}")));
        }
        return Html(KView("kb-cal",root));
    }
    static XElement KOptions(string name,string selected,IEnumerable<string> values)=>new(name,A("value",selected),values.Select(v=>new XElement("option",v)));
    static XElement KNumber(string name,int value,int max,int min=0,int amount=1)=>new(name,A("value",value),A("min",min),A("max",max),A("amount",amount));
    IResult KeyForm(Job? job,Rule? rule)
    {
        bool auto=rule!=null;
        int days=job?.KeepDays??rule?.KeepDays??0;
        var time=job?.Start.LocalDateTime??DateTime.Now.AddMinutes(5);
        var root=new XElement("details",A("index",N("index",-1)),A("id",job?.Id.ToString()??""),
            new XElement("captureType",A("value",job?.Mode??rule?.Mode??-1),Modes.Prepend("AutoSelect").Select((v,i)=>new XElement("option",A("value",i-1),v))),
            new XElement(auto?"capturePaths":"capturePath",A("value",job?.PathIndex??rule?.PathIndex??-1),S.Paths.Prepend("AutoSelect").Select((v,i)=>new XElement("option",A("value",i-1),v))),
            KOptions("posttask",job?.TaskName??rule?.TaskName??"",S.Tasks.Keys.Prepend("none")),
            KOptions(auto?"filenamePatterns":"pattern",job?.Pattern??rule?.Pattern??"default",S.Patterns),
            KNumber("keepfor",days>0?days:S.KeepDefault,999,1),new XElement("autoDel",A("value",auto?(days>0?"True":"False"):(days>0?"1":"0"))));
        if(rule!=null)
        {
            root.Add(new XElement("start",0),new XElement("show",PageSize),new XElement("referrer",KAuto),
                KNumber("startBuffer",rule.Before,720),KNumber("endBuffer",rule.After,720));
            return Html(KView("kb-aa-details",root));
        }
        if(S.Channels.Count==0) return Buttons("No channels configured",KHome,("Main Menu",KHome));
        root.Add(A("date",N("day")),A("month",N("month")),A("year",N("year")),new XElement("name",job?.Show.Title??""),
            KNumber("startTimeHour",time.Hour,23),KNumber("startTimeMin",time.Minute,59,0,5),
            KNumber("duration",job==null?S.Int("schedule.duration",60):Minutes(job.End-job.Start),9999,1,5),
            KOptions("channel",job?.Show.Channel??"",S.Channels.Keys.Order()),KNumber("type",job?.Repeat??0,5));
        return Html(KView("kb-details",root));
    }
    IResult KeyRules()
    {
        var rules=S.Rules;
        int index=N("index",-1);
        var rule=rules.ElementAtOrDefault(index);
        if(rule!=null)
        {
            string Url(string action)=>KAuto+"?action="+action+"&index="+index;
            if(Action=="05") return KeyForm(null,rule);
            if(Action=="test") return Buttons("Matches",Url("01"),guide.Shows.Where(p=>p.End>DateTimeOffset.Now&&rule.Accept(S,p))
                .Take(50).Select(p=>($"{p.Start.LocalDateTime:g} {p.Channel} {p.Title}",KDetails(p))).Prepend(("Back",Url("01"))).ToArray());
            if(Action=="lists") return Buttons("Match lists",Url("01"),S.Matches.Concat(rule.Names()).Distinct().Where(n=>n!=rule.Title)
                .Select(n=>((rule.Names().Contains(n)?"Remove ":"Add ")+n,Url("link")+"&name="+U(n))).Prepend(("Back",Url("01"))).ToArray());
            if(Action is "toggle" or "delete" or "06" or "up" or "down" or "link")
            {
                if(!post) return ConfirmKey(Action+" "+rule.Title+"?",KAuto,Url(Action)+"&name="+U(Q("name")));
                store.Update(s=>{
                    if(s.Rules.ElementAtOrDefault(index)!=rule) throw new InvalidOperationException("Rule changed.");
                    var copy=s.Rules.ToList();
                    if(Action=="delete") copy.RemoveAt(index);
                    else if(Action=="link")
                    {
                        var names=(rule.Additional??[]).ToList();
                        if(!names.Remove(Q("name")) && s.Matches.Contains(Q("name"))) names.Add(Q("name"));
                        copy[index]=rule with {Additional=names.ToArray()};
                    }
                    else if(Action is "up" or "down")
                    {
                        copy.RemoveAt(index);
                        copy.Insert(Math.Clamp(index+(Action=="up"?-1:1),0,copy.Count),rule);
                    }
                    else if(Action=="toggle") copy[index]=rule with {Enabled=!rule.Enabled};
                    else copy[index]=rule with {Before=Number("startbuffer",0,720),After=Number("endbuffer",0,720),Mode=Number("captype",-1,3),
                        TaskName=Q("task"),Pattern=Q("filenamePatterns"),PathIndex=N("capPath",-1),KeepDays=Q("autoDel")=="True"?Number("keepFor",1,999):0};
                    return (s with {Rules=copy}).ApplyRules(guide.Shows,DateTimeOffset.Now,rulesChanged:true);
                });
                return Go(KAuto);
            }
            return Buttons(rule.Title,KAuto,("Back",KAuto),("Edit",Url("05")),("Test",Url("test")),("Match lists",Url("lists")),("Move up",Url("up")),("Move down",Url("down")),(rule.Enabled?"Disable":"Enable",Url("toggle")),("Delete",Url("delete")));
        }
        return Html(KView("kb-aa-list",new XElement("items",A("start",Offset(rules.Count)),A("show",PageSize),A("total",rules.Count),
            new XElement("mainurl",KAuto+"?"),rules.Select((r,i)=>new XElement("aaitem",new XElement("title",r.Title),
            new XElement("enabled",r.Enabled),new XElement("startbuffer",r.Before),new XElement("endbuffer",r.After),
            new XElement("capturetype",r.Mode),new XElement("action",KAuto+"?action=01&index="+i))))));
    }
    static string KDetails(Show p)=>KGuide+"?action=05&"+Args(p);
    IResult KeySearch()
    {
        var shows=guide.Shows;
        if(Action!="04") return Html(KView("kb-searchepg",new XElement("search",new XElement("start",0),new XElement("show",PageSize),
            KOptions("channel","Any",S.Channels.Keys.Order().Prepend("Any")),
            KOptions("category","Any",shows.Select(p=>p.Category).Where(c=>c!="").Distinct().Order().Prepend("Any")))));
        var matches=shows.Where(p=>p.End>DateTimeOffset.Now&&(Q("chan") is "Any" or ""||Q("chan")==p.Channel)&&(Q("cat") is "Any" or ""||Q("cat")==p.Category)&&
            (Q("type") switch {"Title"=>p.Title,"Subtitle"=>p.Subtitle,"Description"=>p.Description,"Actor"=>p.Actors,_=>Name(p)+" "+p.Description})
            .Contains(Q("name"),StringComparison.OrdinalIgnoreCase)).ToList();
        string back=KSearch+"?action=03";
        string url=KSearch+"?action=04&"+string.Concat(new[]{"chan","cat","name","type"}.Select(k=>k+"="+U(Q(k))+"&"));
        return Html(KView("kb-list",new XElement("items",A("back",back),A("title","Search results — "+Q("name")),A("total",matches.Count),
            A("start",Offset(matches.Count)),A("show",PageSize),new XElement("mainurl",url),
            matches.Select(p=>KButton($"{p.Start.LocalDateTime:ddd dd/MM HH:mm}  {p.Channel}  {Name(p)}",KDetails(p))))));
    }
    static string KTime(DateTime d)=>$"{KGuide}?action=01&year={d.Year}&month={d.Month}&day={d.Day}&start={d.Hour}";
    IResult KeyGuide()
    {
        if(Action=="01") return KeyGrid();
        if(Action is "05" or "add" or "auto")
        {
            var p=Current();
            bool home=Q("from")=="home" && KeyboardTheme()=="estuary";
            string Url(string op)=>KGuide+"?action="+op+"&"+Args(p)+(home?"&from=home":"");
            var date=p.Start.LocalDateTime;
            var job=S.Jobs.FirstOrDefault(j=>j.Pending&&j.Show.Channel==p.Channel&&S.SameProgramme(j.Show,p));
            if(Action!="05")
            {
                if(!post) return ConfirmKey((Action=="add"?"Record ":"Auto-add ")+p.Title+"?",Url("05"),Url(Action));
                if(p.End<=DateTimeOffset.Now) throw new InvalidOperationException("Programme has ended.");
                store.Update(s=>{
                    int before=s.Int("schedule.buffer.start",5);
                    if(Action=="add") return s.AddGuide(p);
                    var rule=new Rule(s.Get("schedule.aachan","1")=="1"?p.Channel:"*",p.Title,before,s.Int("schedule.buffer.end",10),ExcludeRepeats:s.On("schedule.aarpt"));
                    return (s with {Rules=s.Rules.Append(rule).Distinct().ToList()}).ApplyRules(guide.Shows,DateTimeOffset.Now,rulesChanged:true);
                });
                return Go(Action=="add"?KSchedule:KAuto);
            }
            return Html(KView("kb-showproginfo",new XElement("programme",A("back",home?KHome:KTime(date)),
                A("returnLabel",home?"Home":"EPG"),A("returnUrl",home?KHome:KTime(date)+"&selected="+U(p.Title+"-"+p.Channel)),
                new XElement("title",p.Title),new XElement("sub-title",p.Subtitle),new XElement("description",p.Description),new XElement("channel",p.Channel),
                new XElement("start",date.ToString("ddd dd MMM HH:mm")),new XElement("duration",Minutes(p.End-p.Start)),new XElement("flags",p.Category),
                new XElement("addURL",job==null?Url("add"):KSchedule+"?action=04&id="+job.Id),new XElement("autoAddURL",Url("auto")))));
        }
        var days=guide.Shows.Select(p=>p.Start.LocalDateTime.Date).Append(DateTime.Today).Distinct().Order();
        return Buttons("Program Guide",KHome,days.Select(d=>(d==DateTime.Today?"Today":d.ToString("ddd dd MMM"),KTime(d.AddHours(d==DateTime.Today?DateTime.Now.Hour:6)))).Prepend(("Back",KHome)).ToArray());
    }
    IResult KeyGrid()
    {
        var now=DateTime.Now;
        int hours=Math.Clamp(N("span",3),1,12);
        var from=new DateTime(N("year",now.Year),N("month",now.Month),N("day",now.Day),N("start",now.Hour),0,0,DateTimeKind.Local);
        var to=from.AddHours(hours);
        var root=new XElement("tv",A("title",from.ToString("ddd dd MMM")),A("year",from.Year),A("month",from.Month),A("day",from.Day),A("start",from.Hour),A("show",hours),
            new XElement("navigation",new XElement("previous",KTime(from.AddHours(-hours))+"&span="+hours),new XElement("next",KTime(to)+"&span="+hours),
            new XElement("selected",Contracts.Text(Q("selected"))[1..^1])),
            Enumerable.Range(0,hours*2).Select(n=>new XElement("time",from.AddMinutes(n*30).ToString("HH:mm"))));
        if(now>=from&&now<to) root.Add(new XElement("now_pointer",A("min",Minutes(now-from))));
        var state=S;
        var shows=guide.Shows.Where(p=>p.Start<to&&p.End>from).ToLookup(p=>p.Channel);
        foreach(var channel in state.Mapping.Values.Concat(state.Channels.Keys).Distinct().Where(state.Channels.ContainsKey))
        {
            root.Add(new XElement("channel",new XElement("display-name",channel)));
            var jobs=state.Jobs.Where(j=>j.Show.Channel==channel&&j.Pending&&j.Start<to&&j.End>from).OrderBy(j=>j.Start).ToList();
            DateTime cursor=from;
            void Cell(DateTime end,Show? p)
            {
                if(end<=cursor) return;
                var job=jobs.FirstOrDefault(j=>p!=null&&state.SameProgramme(j.Show,p));
                root.Add(new XElement("programme",A("channel",channel),A("start",(p?.Start.LocalDateTime??cursor).ToString("HH:mm")),
                    A("stop",(p?.End.LocalDateTime??end).ToString("HH:mm")),new XElement("title",p?.Title??"No programme"),
                    new XElement("sub-title",p?.Subtitle),new XElement("desc",p?.Description),
                    new XElement("length",A("fits",p==null?0:(p.Start<from?2:0)+(p.End>to?1:0)),Math.Max(1,Minutes(end-cursor))),new XElement("programLength",p==null?0:Minutes(p.End-p.Start)),
                    new XElement("scheduled",A("state",job==null?-1:KeyState(job)),new XElement("start",job?.Start.ToLocalTime().ToString("HH:mm")),new XElement("stop",job?.End.ToLocalTime().ToString("HH:mm"))),
                    new XElement("showDetails",p==null?KGuide:KDetails(p))));
                cursor=end;
            }
            foreach(var p in shows[channel]) { Cell(p.Start.LocalDateTime,null); Cell(p.End>to?to:p.End.LocalDateTime,p); }
            Cell(to,null);
            if(!state.On("epg.showunlinked")) jobs.RemoveAll(j=>(j.FromGuide||j.Repeat==5)&&!shows[channel].Any(p=>state.SameProgramme(j.Show,p)));
            var ends=Enumerable.Repeat(from,4).ToArray();
            foreach(var j in jobs)
            {
                int line=Array.FindIndex(ends,e=>e<=j.Start.LocalDateTime||e==from);
                if(line<0) continue;
                var start=j.Start<from?from:j.Start.LocalDateTime;
                var end=j.End>to?to:j.End.LocalDateTime;
                root.Add(new XElement("schedule",A("channel",channel),A("overlapCount",line),A("prePadding",Minutes(start-ends[line])),A("span",Math.Max(1,Minutes(end-start))),
                    A("start",start.ToString("HH:mm")),A("stop",end.ToString("HH:mm")),A("duration",Minutes(j.End-j.Start)),A("fits",0),
                    new XElement("title",j.Show.Title),new XElement("itemStatus",j.Status),new XElement("itemState",KeyState(j)),new XElement("progEdit",KSchedule+"?action=04&id="+j.Id)));
                ends[line]=end;
            }
        }
        return Html(KView("kb-epg",root));
    }
}
