using System.Net;
using System.Xml.Linq;
using System.Text.RegularExpressions;

sealed partial class Classic
{
    static readonly (string field,string key)[] SourceFields=[("fileDIR","guide.source.file"),("httpURL","guide.source.http"),
        ("httpUser","guide.source.http.usr"),("httpProxyServer","proxy.server"),("httpProxyPort","proxy.port"),("proxyUser","proxy.server.usr"),("searchURL","guide.search.url")];
    static readonly (string field,string key)[] SourceFlags=[("clipStartEnabled","guide.clip.start"),("postActionNameEnabled","guide.action.name"),("warnOverlapEnabled","guide.warn.overlap")];
    const string XmlButtons="""
        <button type="button" id="xmlFile">Browse File...</button>
        <button type="button" id="xmlFolder">Browse Folder...</button>
        </div><span id="xmlStatus" role="status"></span>
        <script>
        (()=>{
          const file=document.getElementById('xmlFile'), folder=document.getElementById('xmlFolder');
          const message=document.getElementById('xmlStatus');
          async function browse(url){
            file.disabled=folder.disabled=true;
            message.textContent='Opening Windows picker...';
            try {
              const response=await fetch(url,{method:'POST'});
              if(!response.ok)throw Error();
              const result=await response.json();
              if(!result.available)throw Error();
              if(!result.path){message.textContent='Selection cancelled.';return}
              document.getElementById('fileDIR').value=result.path;
              document.querySelector('input[name=sourceType][value="0"]').checked=true;
              message.textContent='Click Submit to save.';
            } catch {
              message.textContent='Start the Windows tray app or enter the path manually.';
            } finally { file.disabled=folder.disabled=false }
          }
          file.onclick=()=>browse('/xmltv-file');
          folder.onclick=()=>browse('/xmltv-folder');
        })();
        </script>
        """;
    string SourceForm()
    {
        var s=S;
        var parts=s.Get("guide.source.schedule","0:00:00").Split(':');
        var args=SourceFields.Select(p=>(p.field,(object?)H(s.Get(p.key,p.field=="fileDIR"?Path.Combine(Store.Root,"guide.xml"):"")))).ToList();
        args.AddRange(SourceFlags.Select(p=>(p.field,(object?)Checked(s.On(p.key)))));
        args.AddRange([("FileSelected",Checked(!s.On("guide.source.type"))),("HttpSelected",Checked(s.On("guide.source.type"))),
            ("scheduleImportEnabled",Checked(s.On("guide.enabled"))),("scheduleHour",H(parts.ElementAtOrDefault(1)??"00")),("scheduleMin",H(parts.ElementAtOrDefault(2)??"00")),
            ("preLoadEpgTaskSelect",TaskSelect("guide.source.schedule.pretask")),("usingCAPTCHA","false"),("TITLE","$TITLE"),("SUB","$SUB"),("CAT","$CAT")]);
        var html=Template("epg-sourceSettings",args.ToArray())
            .Replace(">Directory </td>",">File or folder </td>")
            .Replace("Password' type='text'","Password' type='password' placeholder='Unchanged'");
        // Keep the shared Java template intact. The Windows recorder configures web feeds in SafeXMLTV.
        var web=html.IndexOf(" Http Web Source",StringComparison.Ordinal);
        var schedule=html.IndexOf("Schedule Data Load",web,StringComparison.Ordinal);
        var actions=html.IndexOf("Pre/Post Load Actions",schedule,StringComparison.Ordinal);
        var view=html.IndexOf("EPG View Options",actions,StringComparison.Ordinal);
        string legacy=s.On("guide.source.type")&&!s.On("guide.safe.sources")
            ?"Your previous HTTP import continues until you save. Configure its public feed in SafeXMLTV before switching.":"";
        html=html[..web]+"<strong> SafeXMLTV</strong><p>Load the enabled sources in priority order. A single web feed works on its own.</p>"+
            $"<a href='{SafeRoute}'>Configure SafeXMLTV</a> · <a href='{FeedRoute}?action=merge'>Preview merged guide</a> {legacy}</td></tr>"+
            html[html.LastIndexOf("<tr>",schedule,StringComparison.Ordinal)..html.LastIndexOf("<tr>",actions,StringComparison.Ordinal)]+
            html[html.LastIndexOf("<tr>",view,StringComparison.Ordinal)..];
        html=html.Replace(" File Source</strong>"," File or folder</strong>");
        html=Regex.Replace(html,@"<p><strong>HTTP Web Source</strong>.*?(?=<p><strong>Schedule Data Load)",
            "<p><strong>SafeXMLTV</strong><br>Configure downloads, channel maps, repeat history and merge options in SafeXMLTV. Processing a file uses only that file or folder.</p>",RegexOptions.Singleline);
        html=Regex.Replace(html,@"<p><strong>Remove any epg items.*?(?=<p><strong>Search URL)","",RegexOptions.Singleline);
        var input=html.IndexOf("id=\"fileDIR\"",StringComparison.Ordinal);
        if(input>=0)
        {
            var begin=html.LastIndexOf("<input",input,StringComparison.Ordinal);
            html=html.Insert(html.IndexOf('>',input)+1,XmlButtons+
            $"<br><label><input type='checkbox' name='safeFile' value='1' {Checked(s.On("guide.safe.file"))}> Process this file or folder with SafeXMLTV</label>"+
            $"<br><label><input type='checkbox' name='guide.watch' value='1' {Checked(s.On("guide.watch"))}> Automatically reload XMLTV and run Auto-Add when this file or folder changes</label>"+
            "<br><small>Use an external file or folder. Watching replaces scheduled imports and skips the pre-load task. Enable reports in <a href='/servlet/SystemDataRes?action=41'>Email Notification</a>.</small>"+
            $"<div role='status'>{H(guide.WatchError)}</div>");
            html=html.Insert(begin,"<div class='xmlPicker'>");
        }
        return Upload(html,"guide","XMLTV");
    }
    string Password(State s,string field,string key,params string[] scope)=>
        Q(field)!=""?State.Seal(Q(field)):scope.All(k=>s.Get(k)==S.Get(k))?s.Get(key):"";
    void SaveSource()=>store.Update(s=>{
        var next=s.SetOptions(("guide.source.file",Q("fileDIR").Trim()),("guide.search.url",Q("searchURL").Trim()),
            ("guide.warn.overlap",Bit("warnOverlapEnabled")),("guide.safe.sources",Bit("sourceType")),
            ("guide.safe.file",!Flag("sourceType") && Flag("safeFile")?"1":"0"));
        bool watch=!Flag("sourceType") && Flag("guide.watch");
        if(watch && Path.GetFullPath(next.Get("guide.source.file")).Equals(Path.Combine(Store.Root,"guide.xml"),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose the downloader's external XMLTV file instead of the internal guide.xml cache.");
        string scheduled=watch?"0":Bit("scheduleImportEnabled");
        var time=$"{scheduled}:{Number("scheduleHour",0,23):00}:{Number("scheduleMin",0,59):00}";
        if(Flag("sourceType") || Flag("safeFile"))
        {
            if(!File.Exists(Path.Combine(store.DataDirectory,"safexmltv.xml")))
                throw new InvalidDataException("Save a SafeXMLTV configuration before enabling processing.");
            if(!Flag("sourceType") && Path.GetFullPath(next.Get("guide.source.file")).Equals(Path.Combine(store.DataDirectory,"guide.xml"),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose an external XMLTV file or folder for SafeXMLTV.");
        }
        if(!Flag("sourceType") && !State.Local(next.Get("guide.source.file"))) throw new InvalidDataException("Enter a local XMLTV file or folder.");
        return next.SetOptions(("guide.source.type",Bit("sourceType")),("guide.enabled",scheduled),("guide.watch",watch?"1":"0"),("guide.source.schedule",time),
            ("guide.source.schedule.pretask",Q("guide.source.schedule.pretask")));
    });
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
    DateOnly? last;
    async Task Scheduled(CancellationToken ct)
    {
        var now=DateTime.Now;
        var today=DateOnly.FromDateTime(now);
        if(today==last || ImportTime(store.Current) is not TimeSpan import || now.TimeOfDay<import)return;
        last=today;
        await Fetch(ct);
    }
    public async Task Fetch(CancellationToken ct=default,ScanReport? report=null)
    {
        var s=store.Current;
        await TaskQueue.Start(store,s.Get("guide.source.schedule.pretask")).WaitAsync(TimeSpan.FromMinutes(10),ct);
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
            if(Path.GetFullPath(file).Equals(path,StringComparison.OrdinalIgnoreCase)) { Reload(report:report); return; }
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
