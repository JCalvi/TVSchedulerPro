using System.Net;
using System.Xml.Linq;
using System.Text.RegularExpressions;

sealed partial class Classic
{
    string Password(State s,string field,string key,params string[] scope)=>
        Q(field)!=""?State.Seal(Q(field)):scope.All(k=>s.Get(k)==S.Get(k))?s.Get(key):"";
    string ScheduleFields()
    {
        var state=S;
        var parts=state.Get("guide.source.schedule","0:00:00").Split(':');
        return $"""
            <section id="scheduleFields">{GuideHelp("updates")}{Band("reload","Updates")}
            <div class="pad">
            <div class="flex">
            <label><input type="checkbox" name="scheduleImportEnabled" value="1" {Checked(state.On("guide.enabled"))}> Daily at</label>
            <input type="number" aria-label="Hour" min="0" max="23" name="scheduleHour" value="{H(parts.ElementAtOrDefault(1)??"00")}" required> :
            <input type="number" aria-label="Minute" min="0" max="59" name="scheduleMin" value="{H(parts.ElementAtOrDefault(2)??"00")}" required>
            <label>Before loading {TaskSelect("guide.source.schedule.pretask")}</label>
            <label>After loading {TaskSelect("guide.source.schedule.posttask")}</label>
            </div>
            <p id="watchOption"><label><input type="checkbox" name="guide.watch" value="1" {Checked(state.On("guide.watch"))}> Reload and run Auto-Add when local files change</label>
            <br><small>Watching replaces daily updates and skips the pre-load task.</small></p>
            <div role="status">{H(guide.ScheduleStatus)}</div>
            <div role="status">{H(guide.WatchError)}</div>
            </div></section>
            """;
    }

    (string,string)[] SourceOptions(XElement profile)
    {
        var rows=SafeCheck(profile.Element("safexmltv_config")!);
        var paths=rows.Where(r=>int.Parse(r[2])>0).Select(r=>LocalFeed(profile,r[0])).Where(p=>p!="").ToArray();
        bool watch=paths.Length>0 && Flag("guide.watch");
        if(watch && profile.Elements("output").Any(o=>paths.Any(p=>p.Equals(o.Value,StringComparison.OrdinalIgnoreCase) ||
            Directory.Exists(p) && Path.TrimEndingDirectorySeparator(p).Equals(Path.GetDirectoryName(o.Value),StringComparison.OrdinalIgnoreCase))))
            throw new InvalidDataException("Choose destinations outside the watched files and folders.");
        var config=profile.Element("safexmltv_config")!;
        bool direct=string.IsNullOrWhiteSpace((string?)config.Element("tzdetect")) && string.IsNullOrWhiteSpace((string?)config.Element("channelpairs")) && rows.Length==1 && paths.Length==1 && !profile.Elements("output").Any() &&
            !profile.Elements("map").Any() && Flag("directFile");
        string scheduled=watch?"0":Bit("scheduleImportEnabled");
        var time=$"{scheduled}:{Number("scheduleHour",0,23):00}:{Number("scheduleMin",0,59):00}";
        return [("guide.source.file",paths.FirstOrDefault()??""),("guide.search.url",Q("searchURL").Trim()),
            ("guide.warn.overlap",Bit("warnOverlapEnabled")),("guide.safe.sources",direct?"0":"1"),
            ("guide.safe.file","0"),("guide.source.type",direct?"0":"1"),("guide.enabled",scheduled),
            ("guide.watch",watch?"1":"0"),("guide.source.schedule",time),("guide.sources.revision",(string)profile.Attribute("revision")!),
            ("guide.source.schedule.pretask",Q("guide.source.schedule.pretask")),
            ("guide.source.schedule.posttask",Q("guide.source.schedule.posttask"))];
    }

    // Surface the existing Windows source during upgrade without changing the saved list until Save.
    static string[][] UpgradeSource(State state,XElement profile,string[][] rows)
    {
        if(state.Get("guide.sources.revision")!="" || state.On("guide.safe.sources"))return rows;
        bool web=state.On("guide.source.type");
        string value=state.Get(web?"guide.source.http":"guide.source.file").Trim();
        if(value=="" || (!web && (!State.Local(value) ||
            Path.GetFullPath(value).Equals(Path.Combine(Store.Root,"guide.xml"),StringComparison.OrdinalIgnoreCase))))return rows;
        if(rows.Any(r=>web?FeedAddress(profile,r[0],"")==value:LocalFeed(profile,r[0]).Equals(value,StringComparison.OrdinalIgnoreCase)))return rows;
        string label=web?"Web guide":"Local guide";
        while(rows.Any(r=>r[0].Equals(label,StringComparison.OrdinalIgnoreCase)))label+=" 2";
        profile.Add(new XElement("feed",new XAttribute("for",label),web?null:new XAttribute("file",value),web?value:""));
        string[] first=[label,"180","1","+All","SubTitle","Full","+0000","TTC"];
        return profile.Element("safexmltv_config")==null?[first]:[first,..rows];
    }
}
partial class Listings
{
    public static Uri Remote(State s)
    {
        if(!Uri.TryCreate(s.Get("guide.source.http"),UriKind.Absolute,out var uri)||uri.Scheme is not ("http" or "https")||uri.UserInfo!="")
            throw new InvalidDataException("Enter an HTTP or HTTPS XMLTV URL.");
        return uri;
    }
    public static TimeSpan? ImportTime(State s)
    {
        var time=s.Get("guide.source.schedule").Split(':');
        if(s.On("guide.watch") || !s.On("guide.enabled")||time.Length!=3||!int.TryParse(time[1],out int h)||!int.TryParse(time[2],out int m)||
            h is <0 or >23 || m is <0 or >59)return null;
        return new TimeSpan(h,m,0);
    }
    DateTime attemptedSlot, retryAt;
    int attempts;
    volatile string scheduleStatus="";
    public string ScheduleStatus => scheduleStatus;
    internal static bool ImportDue(DateTime now,DateTime slot,DateTime attempted,DateTime retry)
        => now>=slot && (slot!=attempted || now>=retry);

    void ScheduleLog(string message)
    {
        scheduleStatus=$"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}";
        try
        {
            var dir=Directory.CreateDirectory(Path.Combine(store.DataDirectory,"Logs"));
            File.AppendAllText(Path.Combine(dir.FullName,"EPG-Schedule.log"),scheduleStatus+Environment.NewLine);
        }
        catch(Exception ex) { logger.LogWarning(ex,"Cannot write EPG schedule log"); }
    }
    string scheduleConfig="";
    async Task Scheduled(CancellationToken ct)
    {
        var state=store.Current;
        var time=ImportTime(state);
        var config=time is TimeSpan t
            ? $"Daily EPG scheduled for {t:hh\\:mm}. "+(state.Int("schedule.wake.system",45)<=0?"Wake timer disabled.":"Wake timer shared with recordings.")
            : state.On("guide.watch")?"Daily EPG disabled by file watching.":"Daily EPG disabled.";
        if(config!=scheduleConfig)
        {
            scheduleConfig=config;
            ScheduleLog(config);
        }
        if(time is not TimeSpan import)return;
        var now=DateTime.Now;
        var slot=now.Date+import;
        if(!ImportDue(now,slot,attemptedSlot,retryAt))return;
        if(slot!=attemptedSlot)attempts=0;
        attemptedSlot=slot;
        retryAt=DateTime.MaxValue;
        ScheduleLog($"Scheduled EPG load started for {slot:HH:mm}, attempt {++attempts} of 3.");
        try
        {
            await Fetch(ct);
            ScheduleLog($"Scheduled EPG load completed. {config}");
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested)
        {
            ScheduleLog("Scheduled EPG load cancelled during shutdown.");
            throw;
        }
        catch(Exception ex)
        {
            var next=DateTime.Now.AddMinutes(5);
            if(attempts<3 && next.Date==slot.Date)retryAt=next;
            var action=retryAt==DateTime.MaxValue?"No further retries today.":$"Retry at {next:HH:mm:ss}.";
            ScheduleLog($"Scheduled EPG load failed ({ex.GetType().Name}). {action} See Windows Application log for details.");
            throw;
        }
    }
    public async Task Fetch(CancellationToken ct=default,ScanReport? report=null)
    {
        var s=store.Current;
        await TaskQueue.Start(store,s.Get("guide.source.schedule.pretask")).WaitAsync(TimeSpan.FromMinutes(10),ct);
        await LoadSources(s,ct,report);
        AfterGuideLoad(s);
    }
    void AfterGuideLoad(State state)
    {
        _=TaskQueue.Start(store,state.Get("guide.source.schedule.posttask"));
    }
    async Task LoadSources(State s,CancellationToken ct,ScanReport? report)
    {
        using var buffer=new MemoryStream();
        if(s.On("guide.source.type") && s.On("guide.safe.sources"))
        {
            using var merged=await Classic.SafeDownload(store.DataDirectory,s,ct,broadcastRecorder);
            if(!store.Current.On("guide.safe.sources"))throw new InvalidDataException("Guide source changed during refresh.");
            Replace(merged,report,requireCurrent:true);
            return;
        }
        if(s.On("guide.source.type"))
        {
            var uri=Remote(s);
            using var handler=new HttpClientHandler {AllowAutoRedirect=false,AutomaticDecompression=DecompressionMethods.All,UseProxy=false};
            if(s.Get("proxy.server")!="")
            {
                var proxy=new WebProxy(s.Get("proxy.server"),s.Int("proxy.port",8080));
                if(s.Get("proxy.server.usr")!="") proxy.Credentials=new NetworkCredential(s.Get("proxy.server.usr"),State.Reveal(s.Get("proxy.server.pwd")));
                handler.UseProxy=true;
                handler.Proxy=proxy;
            }
            if(s.Get("guide.source.http.usr")!="")
            {
                if(uri.Scheme!="https") throw new InvalidDataException("Guide authentication requires HTTPS.");
                handler.Credentials=new NetworkCredential(s.Get("guide.source.http.usr"),State.Reveal(s.Get("guide.source.http.pwd")));
            }
            using var client=new HttpClient(handler){MaxResponseContentBufferSize=XmlLimit};
            await buffer.WriteAsync(await client.GetByteArrayAsync(uri,ct),ct);
        }
        else
        {
            var file=s.Get("guide.source.file",path);
            if(!State.Local(file)) throw new InvalidDataException("Choose a local file or folder.");
            if(Path.GetFullPath(file).Equals(path,StringComparison.OrdinalIgnoreCase)) { Reload(report:report ?? new ScanReport()); return; }
            MergeLocal(Snapshot(file),buffer);
            if(s.On("guide.safe.file"))Classic.SafeProcessFile(store.DataDirectory,s,buffer,ct);
        }
        buffer.Position=0;
        Replace(buffer,report,requireCurrent:s.On("guide.safe.file"));
    }
    List<Show> ProcessShows(List<Show> shows)
    {
        var s=store.Current;
        if(s.On("guide.clip.start")) shows.RemoveAll(p=>p.Start<DateTimeOffset.Now);
        if(!s.On("guide.action.name")&&!s.On("guide.warn.overlap")) return shows;
        var result=new List<Show>();
        foreach(var group in shows.GroupBy(p=>p.Channel))
        foreach(var p in group)
        {
            if(result.LastOrDefault() is Show prev&&prev.Channel==p.Channel)
            {
                if(prev.End>p.Start&&s.On("guide.warn.overlap")) logger.LogWarning("Overlapping programmes on {Channel} at {Start}",p.Channel,p.Start);
                if(s.On("guide.action.name")&&prev.End==p.Start&&prev.Title==p.Title)
                {
                    result[^1]=prev with {End=p.End,Description=prev.Description+" "+p.Description,Subtitle=prev.Subtitle+" / "+p.Subtitle};
                    continue;
                }
            }
            result.Add(p);
        }
        return result.OrderBy(p=>p.Start).ToList();
    }
}
