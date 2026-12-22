#if NATIVE_PREVIEW
global using ThemeSheet = System.String;
#else
global using ThemeSheet = System.Xml.Xsl.XslCompiledTransform;
#endif
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Xsl;
using Microsoft.AspNetCore.StaticFiles;

sealed partial class Classic(Store store,Listings guide,Recorder recorder,Func<Task<Dictionary<string,string>>> devices)
{
    static readonly string Root=Path.Combine(AppContext.BaseDirectory,"Classic");
    static readonly FileExtensionContentTypeProvider Types=new();
    static readonly Lazy<ThemeSheet> GridSheet=new(()=>Sheet("epg-Calvi"));
    static ThemeSheet Sheet(string file)
    {
        // Only trusted bundled sheets use internal DTD entities. External access is disabled.
        using var input=XmlReader.Create(Path.Combine(Root,"xsl",file+".xsl"),
            new XmlReaderSettings {DtdProcessing=DtdProcessing.Parse,XmlResolver=null,MaxCharactersFromEntities=100000});
#if NATIVE_PREVIEW
        return XElement.Load(input,LoadOptions.PreserveWhitespace).ToString(SaveOptions.DisableFormatting);
#else
        var sheet=new XslCompiledTransform();
        sheet.Load(input,XsltSettings.Default,null);
        return sheet;
#endif
    }
    static string Transform(Lazy<ThemeSheet> sheet,XElement xml)
    {
#if NATIVE_PREVIEW
        return NativeServices.Render(sheet.Value,xml.ToString(SaveOptions.DisableFormatting));
#else
        using var reader=xml.CreateReader();
        using var output=new MemoryStream();
        sheet.Value.Transform(reader,null,output);
        return Encoding.UTF8.GetString(output.ToArray()).TrimStart('\ufeff');
#endif
    }
    public static bool IsPage(string path)=>path is "/" or "/settings.html" or "/config.html" or "/custom-channel.html" or "/windows" || path.StartsWith("/servlet/");
    public static IResult? Asset(string path)
    {
        if(path!="/favicon.ico" && !Regex.IsMatch(path,@"^/(?:images|css|javascript|docs|themes/[A-Za-z0-9_-]+/(?:css|images|javascript))/[a-zA-Z0-9_+ ./-]+$")) return null;
        if(path.Contains("..")) return null;
        // Shared templates and cached pages use flat URLs. Resolve them before
        // looking on disk so old files left by an upgrade cannot shadow new icons.
        if(path.StartsWith("/images/",StringComparison.OrdinalIgnoreCase) && !path.AsSpan(8).Contains('/'))
        {
            var name=path[8..];
            if(name.EndsWith(".png",StringComparison.OrdinalIgnoreCase))
                path="/images/classic/"+name[..^4]+".svg";
            else if(name.EndsWith(".svg",StringComparison.OrdinalIgnoreCase) && !name.Equals("tvsp.svg",StringComparison.OrdinalIgnoreCase))
                path=name.StartsWith("classic-",StringComparison.OrdinalIgnoreCase)
                    ? "/images/classic/"+name[8..] : "/images/modern/"+name;
        }
        // Older stylesheets also used the explicit Classic PNG paths.
        else if(path.StartsWith("/images/classic/",StringComparison.OrdinalIgnoreCase) &&
                path.EndsWith(".png",StringComparison.OrdinalIgnoreCase))
            path=path[..^4]+".svg";
        if(!Types.TryGetContentType(path,out var type)) return null;
        var file=Path.Combine(Root,path[1..]);
        if(path.StartsWith("/docs/popup/",StringComparison.OrdinalIgnoreCase) && type=="text/html" && File.Exists(file))
        {
            const string styles="<meta name='viewport' content='width=device-width,initial-scale=1'><link rel='stylesheet' href='/css/blue.css'><link rel='stylesheet' href='/css/modern.css'><script defer src='/javascript/help.js'></script>";
            return Results.Content(File.ReadAllText(file).Replace("</head>",styles+"</head>",StringComparison.OrdinalIgnoreCase),"text/html");
        }
        return File.Exists(file) ? Results.File(file,type) : null;
    }
    public static string LoginPage(bool auth)=>Login.Replace("<!--credentials-->",auth?
        "<tr><td>Username</td><td><input id='user' required autocomplete='username'></td></tr><tr><td>Password</td><td><input type='password' required id='password' autocomplete='current-password'></td></tr>":"");
    const string Login="""
        <html><head><title>TV Scheduler Pro</title><meta name="viewport" content="width=device-width,initial-scale=1"><link rel="stylesheet" href="/css/blue.css"><link rel="stylesheet" href="/css/modern.css"><script src="/javascript/blue.js" defer></script></head>
        <body><center><br><br><img src="/images/logo.png" align="absmiddle" width="64" height="64">
        <span class="pageTitle"> TV Scheduler Pro</span><br><br>
        <form id="login"><table><tr><td class="itemheading">Access key</td>
        <td><input id="key" type="password" size="48" autofocus required></td><td><input type="submit" value="Connect"></td></tr><!--credentials--></table>
        <p>%ProgramData%\TV Scheduler Pro Windows\access.txt</p><p id="error"></p></form></center>
        <script>
        async function connect(key){
          const headers={'X-TVSP':key};
          if(document.getElementById('user')){
            headers['X-TVSP-User']=encodeURIComponent(document.getElementById('user').value);
            headers['X-TVSP-Password']=encodeURIComponent(document.getElementById('password').value);
          }
          const result=await fetch('/session',{method:'POST',headers});
          // Firefox can withhold a Strict cookie on reload after a cross-site arrival.
          // Drop the fragment so this always requests a document, even for an anchored link.
          if(result.ok) location.replace(location.href.split('#')[0]);
          else document.getElementById('error').textContent='Check your sign-in details.';
        }
        document.getElementById('login').onsubmit=e=>{e.preventDefault();connect(document.getElementById('key').value.trim())};
        if(sessionStorage.tvsp&&!document.getElementById("user"))connect(sessionStorage.tvsp);
        </script></body></html>
        """;
    static string H(object? value)=>WebUtility.HtmlEncode(value?.ToString()??"");
    static string U(string value)=>Uri.EscapeDataString(value).Replace("'","%27");
    static string Raw(string name)
    {
        var html=File.ReadAllText(Path.Combine(Root,name+".html"));
        if(name=="settings" || name.StartsWith("templates/"))
            html=WithActions(html);
        return html;
    }

    static string WithActions(string html)=>html.Replace("</head>",ActionScript+"</head>",StringComparison.OrdinalIgnoreCase);

    // Handle mutation links before the original inline handlers. Guide cells
    // stop bubbling and the status page also has its own confirmation.
    const string ActionScript="""
        <script>
        (()=>{
          const prompts={
            EpgAutoAddDataRes:{'13':'delete this match item',toggle:'change this rule',up:'raise priority',down:'lower priority',delete:'delete this Auto-Add rule',deleteMatch:'delete this match list','35':'remove this watch list entry','15':'run the Auto-Add Scan'},
            ScheduleDataRes:{'04':'delete this schedule','05':'extend this recording','06':'skip this schedule','09':'stop this recording'},
            EpgDataRes:{add:'schedule this programme','26':'change the ignore setting for this programme','03':'reload the EPG','07':'delete this channel mapping','24':'move this channel mapping'},
            SystemDataRes:{'13':'add this tuner','14':'remove this tuner','15':'move this tuner up','16':'move this tuner down',
              '28':'change this capture path','30':'change this filename pattern','37':'remove this theme mapping','43':'send a test email',
              '10':'delete this task',run:'run this task',keep:'keep this recording'},
            ChannelDataRes:{'06':'delete this channel'},
            ArchiveDataRes:{remove:'remove this archived schedule',deleteAllArchives:'delete all archives'},
            RemoteRecordings:{task:'run this task on the recording',delete:'permanently delete this recording'},
            FileManagementDataRes:{task:'run this task on the recording','01':'permanently delete this recording'},
            TaskManagementDataRes:{stop:'stop this task',remove:'remove this task log','08':'clear the task archive','04':'remove finished tasks'}
          };
          document.addEventListener('click',event=>{
            const link=event.target.closest('a[href]');
            if(!link || event.defaultPrevented || link.origin!==location.origin || !link.pathname.startsWith('/servlet/'))return;
            const actions=prompts[link.pathname.slice(9)];
            const query=new URL(link.href).searchParams;
            const action=query.get('action');
            if(!actions || !Object.hasOwn(actions,action))return;
            event.preventDefault();
            event.stopImmediatePropagation();
            const label=link.dataset.item || query.get('file') || '';
            const message='Are you sure you want to '+actions[action]+(label?' "'+label+'"':'')+'?';
            if(!window.confirm(message))return;
            const form=document.createElement('form');
            form.method='post';
            form.action=link.href;
            document.body.appendChild(form);
            form.submit();
          },true);
        })();
        </script>
        """;
    string Template(string name,params (string key,object? value)[] fields)
    {
        var dict=fields.ToDictionary(x=>x.key,x=>x.value?.ToString()??"");
        var text=Raw("templates/"+name);
        if(name is "serverproperties" or "settings-data" or "TaskEdit" or "ImportForm")
            dict["challenge"]=S.On("security.captcha")?Challenge(name):"";
        return Regex.Replace(text,@"\$([A-Za-z][A-Za-z0-9_]*)\$?",m=>dict.GetValueOrDefault(m.Groups[1].Value,""));
    }
    static string Icon(string url,string image,string label,int size=24,string item="")=>
        $"<a class='noUnder' data-item='{H(item)}' href='{H(url)}'><img src='/images/{image}.png' align='absmiddle' border='0' width='{size}' height='{size}' title='{H(label)}' alt='{H(label)}'></a>";
    static string Option(string value,string text,bool selected=false)=>$"<option value='{H(value)}' {(selected?"selected":"")}>{H(text)}</option>";
    static string Options(IEnumerable<string> items,string selected="")=>string.Concat(items.Select(i=>Option(i,i,i==selected)));
    static string Page(string title,string body)=>"""
        <html><head><title>TV Scheduler Pro</title><link rel="stylesheet" href="/css/main.css"><script src="/javascript/main.js"></script></head>
        <body><center><br><br><a href="/"><img border="0" src="/images/logo.png" align="absmiddle" width="64" height="64"></a>
        <span class="pageTitle"> TV Scheduler Pro</span><br><br><table class="areaHeading"><tr><td><span class="areaTitle">
        """+H(title)+"</span></td><td align='right'>"+Icon("/","home","Home")+" <a href='/settings.html' class='areaTitle'>System</a></td></tr><tr><td colspan='2'>"+body+"</td></tr></table></center></body></html>";
    const string Sch="/servlet/ScheduleDataRes", Epg="/servlet/EpgDataRes", Auto="/servlet/EpgAutoAddDataRes",
                 Sys="/servlet/SystemDataRes", Chan="/servlet/ChannelDataRes";
    readonly Dictionary<string,string> fields=new(StringComparer.OrdinalIgnoreCase);
    string Q(string key,string fallback="")=>fields.GetValueOrDefault(key,fallback);
    int N(string key,int fallback=0)=>int.TryParse(Q(key),out var i)?i:fallback;
    string Action=>Q("action");
    State S=>store.Current;
    Job? Selected=>Guid.TryParse(Q("id"),out var id)?S.Jobs.Find(j=>j.Id==id):null;
    bool post;
    string agent="";
    IFormFile? upload;
    bool keyboard;
    WebLevel webLevel=WebLevel.Full;
    bool remoteWeb;
    bool ReadOnlyWeb=>webLevel.Schedules!='W';
    internal static bool AdminPage(string path)=>path is "/settings.html" or "/config.html" or "/custom-channel.html" or
        Sys or Chan or FeedRoute or "/servlet/SafeXMLTV" or "/servlet/EstuaryLogo" or KFiles or KInfo or
        "/servlet/FileManagementDataRes" or "/servlet/ArchiveDataRes" or "/servlet/TaskManagementDataRes";

    // Match the action actually dispatched, after the query/form fields have been combined.
    internal static bool BrowseAction(string? path,string action)=>(path,action) switch {
        ("/" or "/servlet/ChannelLogo" or "/servlet/SignalStatisticsImageDataRes" or "/servlet/ContinuityImageDataRes",_)=>true,
        (Sch,"" or "07") or (Epg,"now" or "12" or "22" or "25" or "06")=>true,
        (Auto,"36" or "37" or "25") or (RemoteRoute,"" or "player" or "playing" or "play" or "stream" or "download")=>true,
        ("/servlet/ApplyTransformRes" or KGuide or KSearch or KSchedule,"")=>true,
        _=>false
    };
    string? listWatch;
    IResult Html(string content)
    {
        var html=keyboard?content:Decorate(content,S,remoteWeb?webLevel:null);
        if(listWatch!=null)
        {
            var script="<script>const tvspWatchUrl="+Contracts.Text(listWatch)+";"+ListWatchScript+"</script>";
            html=html.Replace("</body>",script+"</body>",StringComparison.OrdinalIgnoreCase);
        }
        return Results.Content(html,"text/html; charset=utf-8");
    }
    const string ListWatchScript="""
        (() => {
          // EventSource reconnects only when its persistent connection is lost.
          // No timer requests or refresh polling from the browser.
          const stream=new EventSource(tvspWatchUrl);
          let changed=false;
          const refresh=()=>{
            if(!changed||document.hidden||document.activeElement?.matches('input,textarea,select,[contenteditable]'))return;
            changed=false;
            stream.close();
            location.reload();
          };
          stream.onmessage=()=>{changed=true;refresh();};
          document.addEventListener('visibilitychange',refresh);
          document.addEventListener('focusout',()=>queueMicrotask(refresh));
          window.addEventListener('pagehide',()=>stream.close(),{once:true});
        })();
        """;

    static IResult Go(string url)=>Results.Redirect(url);
    static string Unavailable()=>Page("TV Scheduler Pro","This option is not available in the Windows version. <a href='/settings.html'>Settings</a>");
    public async Task<IResult> Render(HttpContext ctx)
    {
        var req=ctx.Request;
        remoteWeb=req.IsHttps;
        webLevel=remoteWeb?ctx.RequestServices.GetRequiredService<Listener>().WebAccessFor(ctx.Connection.RemoteIpAddress):WebLevel.Full;
        agent=req.Headers.UserAgent.ToString();
        keyboard=req.Path.Value is "/servlet/ApplyTransformRes" or KGuide or KSchedule or KSearch or KAuto or KFiles or KInfo;
        post=HttpMethods.IsPost(req.Method);
        foreach(var item in req.Query) fields[item.Key]=item.Value.ToString();
        try
        {
            if(post && req.HasFormContentType)
            {
                var form=await req.ReadFormAsync();
                foreach(var item in form) fields[item.Key]=item.Value.ToString();
                upload=form.Files.GetFile("file");
            }
            bool timerList=req.Path.Value is Sch or KSchedule;
            bool recordingList=req.Path.Value is KFiles or RemoteRoute or "/servlet/FileManagementDataRes";
            if(!post&&(timerList||recordingList))
            {
                var events=ctx.RequestServices.GetRequiredService<RecordingEvents>();
                bool allowed=timerList?webLevel.Schedules!='-':webLevel.Recordings!='-';
                // Local keyboard/desktop and remote recording/schedule access
                // have already passed the route-level middleware permissions.
                if(Action=="watch")
                {
                    if(!allowed)return Results.StatusCode(403);
                    await events.WebStream(ctx,timerList,Q("version"));
                    return Results.Empty;
                }
                if(allowed&&Action==""&&Q("id")=="")
                    listWatch=req.Path.Value+"?action=watch&version="+U(events.Version(timerList));
            }
            if(remoteWeb && req.Path.Value=="/settings.html" && webLevel.Settings=='R')
                return Html(SettingsSummary());
            if(webLevel.Schedules=='-' && req.Path.Value==Epg && Action=="25")return Results.StatusCode(403);
            if(ReadOnlyWeb && req.Path.Value!=RemoteRoute && (post || !BrowseAction(req.Path.Value,Action)))return Results.StatusCode(403);
            if(webLevel!=WebLevel.Full && (req.Path.Value,Action) is (Epg,"03" or "14" or "05" or "07" or "16" or "17" or "24") or (KGuide,"03") or (Auto,"18" or "26" or "28" or "29" or "30" or "31"))
                return Results.StatusCode(403);
            if(post && S.On("security.captcha")) VerifyChallenge(req.Path.Value!);
            return req.Path.Value switch {
                "/" => Html(Status()),
                "/settings.html"=>Html(Raw("settings")),
                "/config.html"=>Html(Raw("config")),
                "/custom-channel.html"=>Html(Raw("custom-channel").Replace("$chanOldName","")),
                "/servlet/ChannelLogo" when !post=>ChannelLogo(ctx),
                "/servlet/EstuaryLogo" when !post=>ChannelLogo(ctx),
                "/servlet/ApplyTransformRes"=>Html(Keyboard()),
                KGuide or KSchedule or KSearch or KAuto or KFiles or KInfo=>await KeyboardPage(req.Path.Value!,ctx),
                "/servlet/ContinuityImageDataRes"=>ContinuityImage(),
                "/servlet/SignalStatisticsImageDataRes"=>SignalImage(),
                Sch=>Schedule(),
                "/servlet/SafeXMLTV"=>post ? Results.StatusCode(403) : Go(SafeRoute),
                Epg when Action is "16" or "17"=>SafeSetup(req),
                FeedRoute=>await SafeFeeds(req),
                Epg=>await Guide(),
                Sys when Action=="artReport"=>ArtworkReportPage(),
                Sys when Action=="refreshArt"=>!post||req.Headers["X-TVSP-Art"]!="1"?Results.StatusCode(403):
                    await Task.Run(()=>RunArtworkReport(ctx.RequestAborted),ctx.RequestAborted),
                Sys when Action=="network"=>NetworkAccess(ctx),
                Sys=>await SystemPage(),
                Chan=>await Channels(),
                Auto=>AutoPage(),
                RemoteRoute=>RemoteRecordings(ctx),
                "/servlet/FileManagementDataRes"=>Files(ctx),
                "/servlet/ArchiveDataRes" when Action=="deleteAllArchives"=>Change(Sch,()=>store.Update(s=>s with {Archive=[]})),
                "/servlet/ArchiveDataRes"=>ArchivePage(),
                "/servlet/TaskManagementDataRes"=>TaskStatus(),
                _=>Html(Unavailable())
            };
        }
        catch(Exception e) when(e is ArgumentException or InvalidOperationException or InvalidDataException or IOException or XmlException or FormatException or System.ComponentModel.Win32Exception or OperationCanceledException or System.Text.Json.JsonException or System.Security.Cryptography.CryptographicException or UnauthorizedAccessException or HttpRequestException or OverflowException or System.Xml.Xsl.XsltException)
        {
            if(req.Path.StartsWithSegments("/servlet") && req.Path.Value!.StartsWith("/servlet/KB",StringComparison.Ordinal))
                return Buttons(e.Message,KHome,("Main Menu",KHome));
            return Html(Page("TV Scheduler Pro",H(e.Message)+"<p><a href='javascript:history.back()'>Back</a></p>")); }
    }
    // Preserve the original link appearance without accepting state changes by GET.
    IResult Change(string destination,Action apply)
    {
        if(!post) return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
        apply();
        return Go(destination);
    }
    static XAttribute A(string key,object value)=>new(key,value);
    static long Id(Show show)=>show.Start.ToUnixTimeMilliseconds();
    static string Details(Show show)=>$"{Epg}?action=06&id={Id(show)}&channel={U(show.Channel)}";
    static int Minutes(TimeSpan span)=>(int)span.TotalMinutes;
}
