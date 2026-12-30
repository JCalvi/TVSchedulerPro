using System.Text;
using System.Globalization;
sealed partial class Classic
{
    static readonly string[] Kinds=["Once","Daily","Weekly","Monthly","Week Day","EPG"];
    static readonly string[] Modes=["TS-Full","DVR-MS","TS-Mux","Cyberlink MpgMux"];
    static string Radio(string field,object value,string text,bool check)=>
        $"<label><input type='radio' name='{field}' value='{H(value)}' {(check?"checked":"")}>{H(text)}</label><br>";
    static string Row(params string[] values)=>"<tr>"+string.Concat(values.Select(v=>$"<td class='itemdata'>{v}</td>"))+"</tr>";
    static string When(DateTimeOffset time)=>time.LocalDateTime.ToString("hh:mm tt",CultureInfo.InvariantCulture);
    static bool Running(Job j)=>j.Status is "Starting" or "Recording";
    internal static string ScheduleStatus(Job job)=>
        job.Status=="Waiting" && job.RetryAt is {} retry
        ? $"<span class='tag Failed' title='{H(job.Error)}'>Retry at {When(retry)}</span>"
        : $"<span class='tag {(job.Status=="Partial"?"Failed":H(job.Status))}'>{H(job.Status)}</span>";
    string Rows(IEnumerable<Job> items,bool overlaps)
    {
        var result=new StringBuilder();
        int i=0;
        foreach(var job in items.OrderBy(j=>j.Start))
        {
            string Button(string action,string image,string label)=>Icon($"{Sch}?action={action}&id={job.Id}",image,label);
            string control=Running(job)?Button("09","stopitem","Stop"):Button("04","delete","Delete");
            if(job.Pending)
            {
                if(!Running(job)) control+=Button("01","edit","Edit");
                control+=Button("05","+5","Add Time");
                if(!Running(job)) control+=Button("06","skip","Skip");
            }
            var links=Button("07","log","Schedule Log")+" "+Icon($"{Epg}?action=25&id={job.Id}","epg","EPG Link");
            if(overlaps)
            {
                var simultaneous=S.Jobs.Where(j=>j.Pending && j.Start<job.End && j.End>job.Start);
                var count=simultaneous.Select(j=>S.Channels.GetValueOrDefault(j.Show.Channel)?.Mux).Distinct().Count();
                links=$"({count}) "+links;
            }
            var row=Row(links+" <b>"+H(job.Show.Title)+"</b>",$"<b>{When(job.Start)}</b><br><small>{job.Start.LocalDateTime:ddd, d MMM}</small>",
                Minutes(job.End-job.Start)+" min",$"<span class='scheduleChannel'>{H(job.Show.Channel)}</span>",Kinds[job.Repeat],ScheduleStatus(job),ReadOnlyWeb?"":control);
            result.Append(row.Replace("<tr>",i++%2==0?"<tr class='rowHi'>":"<tr class='rowLow'>"));
        }
        return result.ToString();
    }
    const string ScheduleSizing="""
        <script>
        // The programme details popup is reused after Add Schedule redirects here.
        if(window.opener && window.name==='popup'){
          window.addEventListener('load',()=>{
            const table=document.querySelector('.scheduletable');
            if(!table)return;
            const width=Math.min(screen.availWidth,Math.max(800,table.scrollWidth)+48+Math.max(0,outerWidth-innerWidth));
            const height=Math.min(screen.availHeight,document.body.scrollHeight+32+Math.max(0,outerHeight-innerHeight));
            if(width>outerWidth || height>outerHeight){
              const w=Math.max(outerWidth,width), h=Math.max(outerHeight,height);
              window.moveTo((screen.availLeft||0)+(screen.availWidth-w)/2,(screen.availTop||0)+(screen.availHeight-h)/2);
              window.resizeTo(w,h);
            }
          },{once:true});
        }
        </script>
        """;
    string ScheduleGroup(string label,IEnumerable<Job> jobs,bool overlaps,string empty="")
    {
        var items=jobs.ToArray();
        if(items.Length==0 && empty=="")return "";
        var header=Band(label=="Now Running"?"recording-live":label=="Next Schedule"?"next-schedule":label=="Past Schedules"?"log":"schedule",label+(items.Length==0?"":" · "+items.Length));
        if(items.Length==0)return $"<section>{header}<div class='pad'>{empty}</div></section>";
        return "<section>"+header+"<div class='scroll'><table class='scheduletable'>"+
            "<colgroup><col style='width:30%'><col style='width:14%'><col style='width:10%'><col style='width:11%'><col style='width:10%'><col style='width:11%'><col style='width:14%'></colgroup>"+
            "<thead><tr><th>Programme</th><th>Start</th><th>Duration</th><th>Channel</th><th>Type</th><th>Status</th><th>Actions</th></tr></thead><tbody>"+
            Rows(items,overlaps)+"</tbody></table></div></section>";
    }

    string ScheduleList()
    {
        var state=S;
        bool overlap=N("ShowOverlap")==1;
        var body="<div class='bar pageHeading' id='scheduleHeading'><h1>Current Schedules</h1><div class='flex'>"+
            Tool(Sch+(overlap?"":"?ShowOverlap=1"),overlap?"stop":"log",(overlap?"Hide":"Show")+" Overlaps")+
            (remoteWeb && !ReadOnlyWeb?Tool(Auto+"?action=01","addsch","Auto-Add")+Tool(Auto+"?action=05","log","Match Lists"):"")+
            (ReadOnlyWeb?"":Tool(Sch+"?action=01","addsch","Add New","primary"))+"</div></div>"+
            ScheduleGroup("Pending Schedules",state.Jobs.Where(j=>j.Pending),overlap,state.Jobs.Count==0?"No Schedule Items":"")+
            (ReadOnlyWeb?"":ScanSummary())+ScheduleGroup("Past Schedules",state.Jobs.Where(j=>!j.Pending),overlap);
        var archive=$"""
            <section class="archiveRetention">
            <button type="button" class="helpIcon" aria-label="Help for automatic deletion" onclick="showHelp('sch.autodel')"><img src="/images/help.png" alt="" width="24" height="24"></button>
            <details><summary>Archive and retention</summary>
            <form class="pad flex" method="post" action="{Sch}" onsubmit="return confirm('Apply this action to matching schedules?')">
            <input type="hidden" name="action" value="13">
            <select name="deleteaction"><option value="0">Archive</option><option value="1">Delete</option></select>
            schedules older than <select name="older"><option value="-1">All</option><option value="0">Now</option>
            <option value="1">1 minute</option><option value="60">1 hour</option><option value="1440" selected>1 Day</option>
            <option value="7200">5 Days</option><option value="20160">14 Days</option></select>
            with status of <select name="status"><option value="-1">All</option><option value="3" selected>Finished</option>
            <option value="5">Error</option><option value="1">Skipped</option></select><button>Submit</button></form>
            <form class="pad flex" method="post" action="{Sch}"><input type="hidden" name="action" value="14">
            Auto <select name="deleteaction">{Option("0","Archive",!state.DeleteHistory)}{Option("1","Delete",state.DeleteHistory)}</select>
            schedules <input type="number" min="0" max="999" name="deleteafter" value="{state.HistoryHours}"> hours after finishing
            <button>Update</button>
            <a class="tool primary archiveEnd" href="/servlet/ArchiveDataRes?action=showArchive">View Archive</a></form>
            </details></section>
            """;
        return Screen("Current Schedules",body+(ReadOnlyWeb?"":archive),ScheduleSizing);
    }
    string Calendar()
    {
        var current=Selected?.Start.LocalDateTime??DateTime.Now;
        var first=new DateTime(N("year",current.Year),N("month",current.Month-1)+1,1);
        var id=Selected is Job j?"&id="+j.Id:"";
        string Link(DateTime date,string text)=>$"<a class='infoNav' href='?action=01&month={date.Month-1}&year={date.Year}{id}'>{text}</a>";
        var html=new StringBuilder("<tr><td class='calendarTitle' colspan='7'>");
        html.Append(Link(first.AddMonths(-1),"&lt;&lt;")+" "+first.ToString("MMMM yyyy")+" "+Link(first.AddMonths(1),"&gt;&gt;")+"</td></tr>");
        html.Append("<tr>"+string.Concat("SUN MON TUES WED THUR FRI SAT".Split().Select(d=>$"<td class='calendarweek'>{d}</td>"))+"</tr>");
        var start=first.AddDays(-(int)first.DayOfWeek);
        for(var d=start;d<first.AddMonths(1);d=d.AddDays(7))
        {
            html.Append("<tr>");
            for(int i=0;i<7;i++)
            {
                var day=d.AddDays(i);
                var url=$"?action=02&day={day.Day}&month={day.Month-1}&year={day.Year}{id}";
                if(day.Month!=first.Month) html.Append("<td class='calendarday'>&nbsp;</td>");
                else html.Append($"<td onclick=\"location.href='{url}'\" class='{(day==current.Date?"calendarToday":"calendarday")}'><a class='noUnder' href='{url}'>{day.Day}</a></td>");
            }
            html.Append("</tr>");
        }
        return Template("calendar",("calendar",html));
    }
    string Edit()
    {
        var job=Selected;
        var start=job?.Start.LocalDateTime??DateTime.Now;
        var fieldsHtml=string.Concat(new[]{"day","month","year"}.Select(k=>$"<input type='hidden' name='{k}' value='{N(k)}'>"));
        if(job!=null) fieldsHtml+=$"<input type='hidden' name='id' value='{job.Id}'>";
        var paths=PathChoices(job?.PathIndex??-1);
        var modes=Radio("captype",-1,"AutoSelect",(job?.Mode??-1)==-1)+string.Concat(Modes.Select((m,i)=>Radio("captype",i,m,job?.Mode==i)));
        return Template("itemdetails",
            ("repeatOptions",job==null?"<label>Occurrences (daily/weekly only) <input name='occurrences' type='number' min='1' max='365' placeholder='Unlimited'></label>":""),
            ("instantAction",job==null?"<button type='submit' name='recordNow' value='1'>Record now</button>":""),
            ("hour",start.ToString("HH")),("min",start.ToString("mm")),("fields",fieldsHtml),
            ("duration",job==null?S.Int("schedule.duration",1):Minutes(job.End-job.Start)),("name",H(job?.Show.Title)),
            ("channels",string.Concat(S.Channels.Keys.Order().Select(c=>Radio("channel",c,c,c==job?.Show.Channel)))),
            ("item_type",string.Concat(Kinds.Select((k,i)=>Radio("type",i,k,(job?.Repeat??0)==i)))),
            ("item_captype",modes),("keepfor",job?.KeepDays>0?job.KeepDays:S.KeepDefault),("adtrue",Checked(job?.KeepDays>0)),("tasks",TaskChoices(job?.TaskName??"")),
            ("pattern",PatternChoices(job?.Pattern??"default")),("CapturePaths",paths));
    }
    void Save()
    {
        bool recordNow=Q("recordNow")=="1";
        int type=recordNow?0:N("type");
        bool bounded=!recordNow&&Q("occurrences")!="";
        int count=bounded?N("occurrences",-1):1;
        if(bounded&&(Q("id")!=""||type is not (1 or 2)||count is <1 or >365) || recordNow&&Q("id")!="")
            throw new InvalidDataException("A fixed occurrence count is for new daily or weekly schedules only.");
        var start=recordNow?DateTimeOffset.Now:new DateTimeOffset(new DateTime(N("year"),N("month")+1,N("day"),N("hour",-1),N("min",-1),0,DateTimeKind.Local));
        var end=start.AddMinutes(N("duration"));
        var channel=Q("channel");
        if(end<=start || end<=DateTimeOffset.Now || type is <0 or >5 || N("captype",-1) is <-1 or >3)
            throw new InvalidDataException("Check schedule times and type.");
        var show=new Show(channel,string.IsNullOrWhiteSpace(Q("name"))?channel:Q("name"),start,end,"");
        store.Update(s=>{
            var jobs=s.Jobs.ToList();
            var id=Guid.TryParse(Q("id"),out var requested)?requested:Guid.NewGuid();
            if(Q("id")!="" && jobs.RemoveAll(j=>j.Id==id && j.Pending && !Running(j))!=1)
                throw new InvalidDataException("Schedule is no longer editable.");
            if(!s.Channels.ContainsKey(channel) || jobs.Any(j=>j.Pending && j.Start==start && j.Show.Channel==channel))
                throw new InvalidDataException("Unknown channel or duplicate schedule.");
            for(int i=0;i<count;i++)
            {
                var occurrence=i==0?start:new DateTimeOffset(start.LocalDateTime.AddDays(i*(type==2?7:1)));
                if(i>0 && jobs.Any(j=>j.Pending&&j.Start==occurrence&&j.Show.Channel==channel))
                    throw new InvalidDataException("A requested occurrence overlaps an existing schedule start.");
                jobs.Add(new Job(i==0?id:Guid.NewGuid(),show with {Start=occurrence,End=occurrence+(end-start)},0,0,
                    Repeat:bounded?0:type,Mode:N("captype",-1),Pattern:Q("namePattern","default"),PathIndex:N("path",-1),
                    TaskName:Q("task"),KeepDays:Retention()));
            }
            return s with {Jobs=jobs};
        });
    }
    IResult Schedule()
    {
        var job=Selected;
        if(Action=="12")return Change(Sch,()=>{
            var show=Current();
            if(show.End<=DateTimeOffset.Now)throw new InvalidDataException("Programme has ended.");
            store.Update(s=>s.AddGuide(show));
        });
        if(Action=="01") return Html(Calendar());
        if(Action=="02") return Html(Edit());
        if(Action=="03") return Change(Sch,Save);
        if(Action=="14") return Change(Sch,()=>store.Update(s=>s with {HistoryHours=Math.Clamp(N("deleteafter"),0,999),DeleteHistory=N("deleteaction")==1}));
        if(Action=="13") return Change(Sch,()=>store.Update(s=>s.Cleanup(N("older"),N("deleteaction")==1,N("status",-1))));
        if(job==null && Action is ("07" or "15" or "16") && Guid.TryParse(Q("id"),out var archived)) job=S.Archive.Find(j=>j.Id==archived);
        if(job==null) return Html(ScheduleList());
        var history=Action=="07"?CaptureHistory.Lines(job.Id):Array.Empty<string>();
        var summary=history.LastOrDefault(line=>line.Contains(" Quality: "));
        return Action switch {
            "04"=>Change(Sch,()=>store.Update(s=>s.DeleteSchedule(job.Id,DateTimeOffset.UtcNow))),
            "05"=>Change(Sch,()=>store.Set(job.Id,j=>j.Extend(S.Int("schedule.extend",5)))),
            "06"=>Change(Sch,()=>store.Update(s=>s.CancelOccurrence(job.Id,DateTimeOffset.UtcNow,true))),
            "09"=>Change(Sch,()=>store.Update(s=>s.CancelOccurrence(job.Id,DateTimeOffset.UtcNow))),
            "07"=>Html(Template("info",("schedule_id",job.Id),("info","<p style='border: solid 1px #fff; padding: 3px;'>Schedule Details:</p><table>"+
                Row("Name",H(job.Show.Title))+Row("Start",H(job.Start.LocalDateTime))+Row("Stop",H(job.End.LocalDateTime))+Row("Channel",H(job.Show.Channel))+Row("Status",ScheduleStatus(job))+Row("File",H(job.File))+Row("Error",H(job.Error))+string.Concat(CaptureHistory.Timeline(job).Select(t=>Row("Segment",H(t))))+(summary==null?"":Row("Recording quality",H(summary.Split(" Quality: ",2)[1])))+"</table>"+$"<p><a href='/servlet/SignalStatisticsImageDataRes?action=01&amp;data=strength&amp;id={job.Id}'>Signal strength</a> · <a href='/servlet/SignalStatisticsImageDataRes?action=01&amp;data=quality&amp;id={job.Id}'>Signal quality</a></p>"+SignalChart(history)+"<pre>"+H(string.Join("\n",history.TakeLast(300)))+"</pre>"))),
            "15" or "16"=>Results.File(CaptureHistory.Zip(job),"application/zip","TVSP-"+job.Id+".zip"),
            _=>Html(ScheduleList())
        };
    }
}

partial record State
{
    public State Cleanup(int minutes,bool delete,int status)
    {
        var cutoff=DateTimeOffset.Now.AddMinutes(-Math.Max(0,minutes));
        var expired=Jobs.Where(j=>!j.Pending && (minutes<0 || j.End<cutoff) && status switch {
            3=>j.Status=="Finished",5=>j.Status is "Failed" or "Missed" or "Partial",1=>j.Status=="Skipped",-1=>true,_=>false
        }).ToList();
        if(expired.Count==0) return this;
        return this with {Jobs=Jobs.Except(expired).ToList(),Archive=delete?Archive:[..Archive,..expired]};
    }
    public State Advance(DateTimeOffset now)
    {
        var jobs=Jobs;
        foreach(var j in Jobs.Where(j=>j.Repeat is >=1 and <=4 && !j.Pending))
        {
            if(jobs==Jobs) jobs=Jobs.ToList();
            jobs[jobs.IndexOf(j)]=j with {Repeat=0};
            if(j.Status=="Cancelled" || !Channels.ContainsKey(j.Show.Channel)) continue;
            var date=j.Show.Start.LocalDateTime;
            DateTimeOffset start;
            do
            {
                date=j.Repeat switch {2=>date.AddDays(7),3=>date.AddMonths(1),_=>date.AddDays(1)};
                start=new DateTimeOffset(date);
            } while((j.Repeat==4 && date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) ||
                    start+(j.Show.End-j.Show.Start)<=now ||
                    jobs.Any(x=>x.Pending && x.Show.Channel==j.Show.Channel && x.Show.Start==start));
            jobs.Add(new Job(Guid.NewGuid(),j.Show with {Start=start,End=start+(j.Show.End-j.Show.Start)},j.Before,j.After,Repeat:j.Repeat,Mode:j.Mode,Pattern:j.Pattern,PathIndex:j.PathIndex,TaskName:j.TaskName,KeepDays:j.KeepDays));
        }
        return jobs==Jobs?this:this with {Jobs=jobs};
    }
}
