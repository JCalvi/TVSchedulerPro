using System.Text;

sealed partial class Classic
{
    internal static string Decorate(string html, State state,WebLevel? level=null)
    {
        var end=html.IndexOf("</head>",StringComparison.OrdinalIgnoreCase);
        if(end<0)return html;
        var running=state.Jobs.Where(Running).Select(j=>j.Show.Title).ToArray();
        var status=level?.Schedules=='-'?"Online":running.Length==0?"Ready":"Recording "+string.Join(", ",running);
        var viewport=html.Contains("name=\"viewport\"")?"":"<meta name='viewport' content='width=device-width,initial-scale=1'>";
        var logos=state.Get("estuary.logos","")==""?"":"<meta name='channel-logos' content='available'>";
        if(level is WebLevel access)viewport+=$"<meta name='web-access' content='{access.Code}'>";
        return html.Insert(end,viewport+logos+$"<meta name='recorder' content='{H(status)}'><link rel='stylesheet' href='/css/blue.css'><link rel='stylesheet' href='/css/modern.css'><script defer src='/javascript/blue.js'></script>");
    }

    static string Screen(string title,string body,string scripts="")=>
        $"<!doctype html><html><head><title>{H(title)}</title><script src='/javascript/main.js'></script>{ActionScript}{scripts}</head><body><main>{body}</main></body></html>";
    static string Tool(string url,string image,string label,string style="")=>
        $"<a class='tool {style}' href='{H(url)}'><img alt='' src='/images/{image}.png'>{H(label)}</a>";
    static string HelpButton(string id,string label,string? buttonId=null)=>$"""
        <button type="button" class="helpIcon"{(buttonId==null?"":$" id=\"{H(buttonId)}\"")} aria-label="{H(label)}" title="{H(label)}" aria-haspopup="dialog"
            aria-controls="{H(id)}" onclick="document.getElementById(this.getAttribute('aria-controls')).showModal()">
          <img src="/images/help.png" alt="" width="24" height="24">
        </button>
        """;
    static string Band(string image,string label,string help="")=>$"<div class='bar band'><h2><img src='/images/{image}.png' alt=''>{H(label)}</h2>{help}</div>";
    const string Refresh="<script src='/javascript/refresh.js'></script>";

    // Construct a safe summary instead of sending editable forms, keys or task commands.
    string SettingsSummary()
    {
        var state=S;
        var body=new StringBuilder("<div class='bar pageHeading'><h1>Settings · Read only</h1></div>");
        void Item(string label,object value)=>body.Append($"<div class='pad bar'><strong>{H(label)}</strong><span>{H(value)}</span></div>");
        body.Append(Band("settings","Recorder"));
        Item("Version",typeof(Classic).Assembly.GetName().Version?.ToString(3)??"");
        Item("Capture devices",state.Tuners.Count);
        Item("Channels",state.Channels.Count);
        Item("Channel mappings",state.Mapping.Count);
        Item("Guide entries",guide.Shows.Count());
        Item("Capture folders",state.Paths.Length);
        Item("Default recording duration",state.Int("schedule.duration",1)+" min");
        Item("Extend recording by",state.Int("schedule.extend",5)+" min");
        body.Append(Band("settings","Your access"));
        Item("Schedules / Recordings / Settings",webLevel.Code);
        return Screen("Settings",body.ToString());
    }

    string Status()
    {
        var state=S;
        var now=DateTimeOffset.Now;
        var jobs=state.Jobs.Where(j=>j.Pending && !Running(j) && j.End>now).OrderBy(j=>j.Start).ToList();
        var body=new StringBuilder("<div class='bar pageHeading' id='homeHeading'><h1>System Status</h1></div>");
        if(webLevel.Schedules!='-')body.Append(ScheduleGroup("Now Running",state.Jobs.Where(Running),false,"No running captures"));
        if(webLevel.Schedules!='-')body.Append(ScheduleGroup("Next Schedule",jobs.TakeWhile(j=>j.Start<jobs[0].End),false,"No pending schedules"));
        if(webLevel.Schedules=='-')body.Append("<p class='pad'>Choose a section from the menu above.</p>");
        if(webLevel.Recordings=='-')return Screen("TV Scheduler Pro System Status",body.ToString(),Refresh);
        body.Append("<section>").Append(Band("disk","Free Space"));
        foreach(var folder in state.Paths)
        {
            var free="Path not available";
            string meter="";
            try
            {
                var drive=new DriveInfo(Path.GetPathRoot(folder)!);
                var available=drive.AvailableFreeSpace;
                var total=drive.TotalSize;
                free=$"{available/1048576:N0} MB free";
                if(total>0)
                {
                    var amount=available>=(1L<<40)?$"{available/(double)(1L<<40):N2} TB":$"{available/(double)(1L<<30):N2} GB";
                    var percent=100.0*available/total;
                    free=$"<span class='classicSpace'>{free}</span><span class='modernOnly' title='{H(free)}'>{amount} free · {percent:N0}%</span>";
                    meter=$"<progress class='modernOnly' aria-label='Free space on {H(folder)}' max='{total}' value='{available}'></progress>";
                }
            }
            catch(Exception e) when(e is IOException or ArgumentException or UnauthorizedAccessException) {}
            string target=webLevel==WebLevel.Full ? "/servlet/FileManagementDataRes?path="+U(folder) : RemoteRoute;
            body.Append($"<div class='pad bar diskSpace'><a href='{H(target)}'>{H(folder)}</a><b>{free}</b>{meter}</div>");
        }
        body.Append($"</section><section class='pad bar wakeTimer'><b>Wake timer</b><span>{H(recorder.WakeStatus)}</span></section><p class='muted'>TV Scheduler Pro {typeof(Classic).Assembly.GetName().Version?.ToString(3)} · Windows x64</p>");
        return Screen("TV Scheduler Pro System Status",body.ToString(),Refresh);
    }

    string NowNext(DateTimeOffset now)
    {
        var state=S;
        var groups=guide.Shows.Where(p=>p.End>now).ToLookup(p=>p.Channel);
        var channels=state.Mapping.Values.Concat(state.Channels.Keys).Distinct().Where(state.Channels.ContainsKey);
        var timers=state.Jobs.Where(j=>webLevel.Schedules!='-' && j.Pending).ToLookup(j=>j.Show.Channel);
        var body=new StringBuilder("<div class='bar pageHeading'><h1>Now &amp; Next</h1><div class='flex'>");
        body.Append(Tool(Epg+"?action=now","reload","Refresh"));
        body.Append("</div></div><section id='nowNext'>").Append(Band("now_next","On TV · "+When(now)));
        body.Append("<div class='pair labels'><b>Channel</b><b>Now</b><b>Next</b></div>");
        string Cell(Show? p,bool live)
        {
            var prefix=live?"Now":"Next";
            if(p==null)return $"<div data-label='{prefix}' class='muted'>No listing</div>";
            var timer=timers[p.Channel].FirstOrDefault(j=>state.SameProgramme(j.Show,p));
            string mark=timer==null?"":ScheduleStatus(timer);
            var date=p.Start.LocalDateTime.Date==now.LocalDateTime.Date?"":p.Start.LocalDateTime.ToString("ddd d MMM ");
            var progress=live?$"<progress aria-label='Programme elapsed' max='100' value='{(int)(100*((now-p.Start)/(p.End-p.Start)))}'></progress>":"";
            return $"<div data-label='{prefix}'><a class='programme' target='popup' href='{H(Details(p))}'>{H(Name(p))}</a> {mark}<small>{date}{When(p.Start)} – {When(p.End)}</small>{progress}</div>";
        }
        if(groups.Count==0)body.Append("<div class='pad'>No EPG items</div>");
        foreach(var channel in channels)
        {
            var shows=groups[channel];
            var current=shows.Where(p=>p.Start<=now).MaxBy(p=>p.Start);
            var next=shows.Where(p=>p.Start>now).MinBy(p=>p.Start);
            body.Append($"<div class='pair'><b>{H(channel)}</b>{Cell(current,true)}{Cell(next,false)}</div>");
        }
        return Screen("Now & Next",body.Append("</section>").ToString());
    }
}
