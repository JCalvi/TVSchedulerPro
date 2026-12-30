using System.Net;
using System.Security.Cryptography;
using System.Xml.Linq;
using System.Xml;

#if NATIVE_PREVIEW
if(args is ["--check-upgrade"])
{
    Environment.ExitCode=(await TrayUpdate.CheckRecorder(CancellationToken.None))==null ? 0 : 1;
    return;
}
if(args is ["--test-update-window"]) { TrayUpdate.TestWindow(); return; }
if(args is ["--check-updates"]) { TrayUpdate.Run(); return; }
if(args is ["--remove-firewall"]) { Environment.ExitCode=RecorderFirewall.Apply(null)?0:1; return; }
if(args is ["--authorise-launch"]) { Environment.ExitCode=QuickLaunch.Authorise(); return; }
if(args is ["--kb" or "--main"]) { Environment.ExitCode=await QuickLaunch.Open(args[0]=="--kb"); return; }
if(args is ["--copy-key"]) { Environment.ExitCode=Tray.CopyAccessKey(); return; }
if(args is ["-register" or "-unregister"]) { Environment.ExitCode=Tray.Register(args[0]=="-register"); return; }
if(args is ["-open_home" or "-open_config"]) { Environment.ExitCode=await Tray.Shortcut(args[0]=="-open_config"); return; }
if(args is ["--tray","--startup"] && !Tray.StartAtLogin)return;
if(args is ["--tray"] or ["--tray","--startup"]) { Environment.ExitCode=Tray.Run(); return; }
#endif
if(args is ["--update-stations-from",var archive])
{
    try {Console.WriteLine(await Acma.Refresh(null,CancellationToken.None,archivePath:archive));}
    catch(Exception ex){Console.Error.WriteLine($"ACMA cache import failed: {ex.Message}");Environment.ExitCode=1;}
    return;
}
if(args.Contains("--self-test")) { Acma.Verify(); Tests.Run(); Classic.Verify(); return; }
if(args.Contains("--helper-test")) { await Tests.Helpers(); return; }
var builder=WebApplication.CreateSlimBuilder(new WebApplicationOptions {Args=args, ContentRootPath=AppContext.BaseDirectory});
builder.WebHost.UseKestrelHttpsConfiguration();
builder.Services.ConfigureHttpJsonOptions(o=>o.SerializerOptions.TypeInfoResolverChain.Insert(0,Contracts.Default));
builder.Services.AddWindowsService(o=>o.ServiceName="TVSPWindows");
var listener=Listener.Load();
builder.WebHost.ConfigureKestrel(o=>{
    listener.Bind(o);
    o.Limits.MaxRequestBodySize=128*1024*1024;
});
Directory.CreateDirectory(Store.Root);
using var instance=File.Open(Path.Combine(Store.Root,"service.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
var store=new Store(Store.Root);
var tokenFile=Path.Combine(Store.Root,"access.txt");
if(!File.Exists(tokenFile)) File.WriteAllText(tokenFile,Convert.ToHexString(RandomNumberGenerator.GetBytes(24)));
var token=File.ReadAllText(tokenFile).Trim();
if(token.Length<32) throw new InvalidDataException("Invalid access key");
builder.Services.AddSingleton(store);
builder.Services.AddSingleton(listener);
builder.Services.AddSingleton<Recorder>();
builder.Services.AddSingleton<RecordingEvents>();
builder.Services.AddHostedService<RecordingEvents>(s=>s.GetRequiredService<RecordingEvents>());
builder.Services.AddHostedService<MetadataCleanup>();
builder.Services.AddHostedService<Recorder>(s=>s.GetRequiredService<Recorder>());
builder.Services.AddSingleton<Listings>();
builder.Services.AddHostedService<Listings>(s=>s.GetRequiredService<Listings>());
var app=builder.Build();
if(store.RecoveryWarning is string recoveryWarning)
    app.Logger.LogWarning(new EventId(1102,"ScheduleRecovery"),"{RecoveryWarning}",recoveryWarning);
if(listener.CertificateFailed)
    app.Logger.LogWarning("LAN access disabled because the HTTPS certificate is unavailable or invalid. Local recording remains enabled. Review Settings > Network Access and restart the service.");
var session=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
var launcher=new QuickLaunch();
var accessVersion=store.Current.Access;
var credentials=store.Current.WebCredentials;
app.Use(async (ctx,next)=>{
    lock(store)
    {
        if(credentials!=store.Current.WebCredentials)
        {
            credentials=store.Current.WebCredentials;
            session=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        }
        if(accessVersion!=store.Current.Access)
        {
            accessVersion=store.Current.Access;
            var updated=State.Reveal(accessVersion);
            if(updated!=token) { token=updated; session=Convert.ToHexString(RandomNumberGenerator.GetBytes(32)); }
        }
    }
    if(listener.Denial(ctx) is string denial)
    {
        ctx.Response.StatusCode=403;
        ctx.Response.Headers.CacheControl="no-store";
        ctx.Response.ContentType="text/plain; charset=utf-8";
        await ctx.Response.WriteAsync("TV Scheduler Pro — "+denial);
        return;
    }
    ctx.Response.Headers["Cache-Control"]="no-store";
    ctx.Response.Headers["X-Frame-Options"]="SAMEORIGIN";
    var req=ctx.Request;
    var path=req.Path.Value ?? "";
    if(HttpMethods.IsGet(req.Method) && Classic.Asset(path) is IResult asset)
    {
        if(path.StartsWith("/themes/",StringComparison.Ordinal))
            ctx.Response.Headers.CacheControl="private, max-age=300";
        await asset.ExecuteAsync(ctx);
        return;
    }
    if(req.IsHttps && !Listener.AllowsWeb(listener.WebAccessFor(ctx.Connection.RemoteIpAddress),path,req.Method)) { ctx.Response.StatusCode=403; return; }
    var settings=store.Current;
    if(settings.On("security.accesslog")) AccessLog.Record(req);
    if(path is "/launch" or "/launch/challenge" or "/launch/redeem")
    {
        if(req.IsHttps || ctx.Connection.LocalPort!=listener.LocalPort || req.Host.Value!=$"localhost:{listener.LocalPort}")
        {ctx.Response.StatusCode=403;return;}
        if(path=="/launch" && HttpMethods.IsGet(req.Method))
        {
            ctx.Response.Headers["Referrer-Policy"]="no-referrer";
            ctx.Response.Headers["Content-Security-Policy"]="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'";
            ctx.Response.ContentType="text/html; charset=utf-8";
            await ctx.Response.WriteAsync(QuickLaunch.Page);
            return;
        }
        if(!HttpMethods.IsPost(req.Method)||settings.On("security.authentication"))
        {ctx.Response.StatusCode=403;return;}
        var generation=session;
        if(path=="/launch/challenge" && req.Headers["X-TVSP-Launch"]=="1" && !req.Headers.ContainsKey("Origin"))
        {
            var nonce=launcher.Issue(generation);
            if(nonce=="")ctx.Response.StatusCode=429;
            else await ctx.Response.WriteAsync(nonce);
            return;
        }
        if(path=="/launch/redeem" && req.Headers.Origin.ToString()==$"http://{req.Host}" &&
            launcher.Redeem(req.Headers["X-TVSP-Ticket"].ToString(),listener.LocalPort,token,generation))
        {
            ctx.Response.Cookies.Append("tvsp-session",generation,new CookieOptions {Path="/",HttpOnly=true,SameSite=SameSiteMode.Strict});
            ctx.Response.StatusCode=204;
            return;
        }
        ctx.Response.StatusCode=403;
        return;
    }
    bool headerAuth=req.Headers["X-TVSP"].ToString()==token&&settings.VerifyWebLogin(req);
    if(path.StartsWith("/api/pvr/",StringComparison.OrdinalIgnoreCase) && !headerAuth)
    { ctx.Response.StatusCode=401; return; }
    if(!headerAuth)
    {
        if(path=="/session"||req.Cookies["tvsp-session"]!=session)
        {
            if(HttpMethods.IsGet(req.Method) && Classic.IsPage(path))
            {
                ctx.Response.ContentType="text/html; charset=utf-8";
                await ctx.Response.WriteAsync(Classic.LoginPage(settings.On("security.authentication")));
                return;
            }
            ctx.Response.StatusCode=401;
            return;
        }
        if(!HttpMethods.IsGet(req.Method) && req.Headers.Origin.ToString()!=$"{req.Scheme}://{req.Host}")
        { ctx.Response.StatusCode=403; return; }
    }
    if(req.IsHttps && settings.Get("security.groups")!="" && !await new GroupAccess(State.Reveal(settings.Get("security.groups"))).Allowed(req))
    {
        ctx.Response.Headers.WWWAuthenticate="Basic realm=\"TVSP\", charset=\"UTF-8\"";
        ctx.Response.StatusCode=401;
        return;
    }
    try { await next(); }
    catch(Exception ex) when (ex is IOException or InvalidDataException or FormatException or XmlException
        or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException)
    {
        if(ctx.Response.HasStarted) throw;
        ctx.Response.StatusCode=400;
        await ctx.Response.WriteAsJsonAsync(new ErrorResponse(ex.Message),Contracts.Web.ErrorResponse);
    }
});
app.MapPost("/session",(HttpContext ctx)=>{
    if(ctx.Request.Headers["X-TVSP"].ToString()!=token) return Results.Unauthorized();
    ctx.Response.Cookies.Append("tvsp-session",session,new CookieOptions {
        Path="/",Secure=ctx.Request.IsHttps,HttpOnly=true,SameSite=SameSiteMode.Strict });
    return Results.Ok();
});
app.MapGet("/windows",()=>Results.Redirect("/settings.html"));
foreach(var route in new[]{"/","/settings.html","/config.html","/custom-channel.html","/servlet/{name}"})
    app.MapMethods(route,["GET","POST"], async (HttpContext ctx)=>{
        var ui=new Classic(store,ctx.RequestServices.GetRequiredService<Listings>(),ctx.RequestServices.GetRequiredService<Recorder>(),Devices);
        await (await ui.Render(ctx)).ExecuteAsync(ctx);
    });
app.MapPost("/capture-folder",async (HttpContext ctx)=>{await (await Classic.PickPath(ctx,Picker.Folder)).ExecuteAsync(ctx);});
app.MapPost("/ffmpeg-file",async (HttpContext ctx)=>{await (await Classic.PickPath(ctx,Picker.FFmpeg)).ExecuteAsync(ctx);});
app.MapPost("/ffmpeg-version",async (HttpContext ctx)=>{
    if(ctx.Request.ContentLength is null or >32768 || !ctx.Request.HasFormContentType)
    { ctx.Response.StatusCode=400;return; }
    var form=await ctx.Request.ReadFormAsync(ctx.RequestAborted);
    var result=await PlaybackHelper.Check(form["path"].ToString().Trim(),ctx.RequestAborted);
    await Results.Text(result.Message,statusCode:result.Valid?200:400).ExecuteAsync(ctx);
});
app.MapPost("/xmltv-file",async (HttpContext ctx)=>{await (await Classic.PickPath(ctx,Picker.XmlFile)).ExecuteAsync(ctx);});
app.MapPost("/xmltv-folder",async (HttpContext ctx)=>{await (await Classic.PickPath(ctx,Picker.XmlFolder)).ExecuteAsync(ctx);});
app.MapGet("/state",()=>{var s=store.Current;return new StateResponse(s.Channels,s.Tuners,s.Mapping,s.Rules,s.Jobs,s.Folder);});
app.MapGet("/tuners",async ()=>await Devices());
app.MapPost("/tuners",async (string[] ids)=>{
    var devices=await Devices();
    if(ids.Any(id=>!devices.ContainsKey(id))) throw new InvalidDataException("Unknown tuner");
    store.Update(s=>s with {Tuners=ids.Distinct().ToList()});
});
app.MapPost("/scan",async (int frequency,int bandwidth,Recorder recorder,Listings guide)=>{
    Merge(await recorder.Scan(frequency,bandwidth));
    guide.Reload();
});
app.MapPost("/channels",async (HttpRequest request,Listings guide)=>{
    using var data=await Body(request);
    Merge(Import.Xml(data).Elements("channel").Select(Import.Legacy).ToArray());
    guide.Reload();
});
app.MapPost("/legacy",async (HttpRequest request)=>{
    using var data=await Body(request);
    return await Classic.ImportLegacy(store,data.ToArray(),Devices);
});
app.MapPost("/map",(string id,string channel,Listings guide)=>{
    store.Update(s=>{
        if(!s.Channels.ContainsKey(channel)) throw new InvalidDataException("Unknown channel");
        return s with {Mapping=new(s.Mapping){[id]=channel}};
    });
    guide.Reload();
});
app.MapPost("/guide",async (HttpRequest request,Listings guide)=>{
    using var data=await Body(request);
    guide.Replace(data);
});
app.MapGet("/guide",(Listings guide,string? q,string? channel,int? offset)=>{
    var list=guide.Shows.Where(s=>s.End>DateTimeOffset.UtcNow && (string.IsNullOrEmpty(channel)||s.Channel==channel)
        && (string.IsNullOrEmpty(q)||s.Title.Contains(q,StringComparison.OrdinalIgnoreCase)));
    return new GuideResponse(guide.Ids,guide.Error,list.Skip(offset??0).Take(100).ToArray());
});
app.MapPost("/record",(Request r)=>store.Update(s=>{
    if(r.Show.End<=DateTimeOffset.UtcNow) throw new InvalidDataException("Recording has already ended");
    var next=s;
    if(r.Repeat is not ("once" or "daily" or "weekly") || r.Count is <1 or >365)
        throw new InvalidDataException("Invalid repetition");
    for(int i=0;i<(r.Repeat is "daily" or "weekly" ? r.Count : 1);i++)
    {
        var start=new DateTimeOffset(r.Show.Start.LocalDateTime.AddDays(i*(r.Repeat=="weekly"?7:1)));
        next=next.Add(r.Show with {Start=start,End=start+(r.Show.End-r.Show.Start)},r.Before,r.After);
    }
    return next;
}));
app.MapPost("/rules",(Rule rule,Listings guide)=>store.Update(s=>{
    if(!s.Channels.ContainsKey(rule.Channel) || string.IsNullOrWhiteSpace(rule.Title) ||
        rule.Before is <0 or >720 || rule.After is <0 or >720) throw new InvalidDataException("Invalid rule");
    return (s with {Rules=s.Rules.Append(rule).Distinct().ToList()}).ApplyRules(guide.Shows,DateTimeOffset.UtcNow,rulesChanged:true);
}));
static string RuleJson(Rule r)=>Contracts.Text(r);
app.MapPost("/remove-rule",(Rule rule,Listings guide)=>store.Update(s=>(s with {Rules=s.Rules.Where(r=>RuleJson(r)!=RuleJson(rule)).ToList()}).ApplyRules(guide.Shows,DateTimeOffset.Now,rulesChanged:true)));
app.MapPost("/cancel/{id:guid}",(Guid id)=>store.Update(s=>s.CancelOccurrence(id,DateTimeOffset.UtcNow)));
PvrApi.Map(app);
Console.WriteLine($"Open http://localhost:{listener.LocalPort} using the key in {tokenFile}");
#if NATIVE_PREVIEW
app.Lifetime.ApplicationStarted.Register(()=>_ = Tray.Broadcast(store,listener.LocalPort,app.Lifetime.ApplicationStopping));
#endif
app.Lifetime.ApplicationStarted.Register(()=>RecorderFirewall.Apply(listener,app.Logger));
app.Run();

static async Task<Dictionary<string,string>> Devices() => (await Graph.Query("device"))
    .ToDictionary(x=>(string)x.Element("id")!,x=>(string)x.Element("name")!);
static async Task<MemoryStream> Body(HttpRequest request)
{
    var data=new MemoryStream();
    await request.Body.CopyToAsync(data);
    data.Position=0;
    return data;
}
void Merge(Channel[] channels)
{
    if(channels.Length==0) throw new InvalidDataException("No channels found");
    store.Update(s=>{
        var copy=new Dictionary<string,Channel>(s.Channels);
        foreach(var c in channels) { c.Validate(); copy[c.Name]=c; }
        return s with {Channels=copy};
    });
}
record Request(Show Show,int Before,int After,string Repeat,int Count);

partial class Listings(Store store,ILogger<Listings> logger,Recorder? broadcastRecorder=null) : BackgroundService
{
    readonly string path=Path.Combine(store.DataDirectory,"guide.xml");
    readonly object gate=new();
    DateTime loaded;
    public List<Show> Shows {get;private set;}=[];
    public string[] Ids {get;private set;}=[];
    public string Error {get;private set;}="";
    public void Replace(MemoryStream data,ScanReport? report=null,bool watched=false,bool requireCurrent=false)
    {
        lock(gate)
        {
            var tv=Import.Xml(data);
            var shows=Parse(tv);
            if((watched || requireCurrent) && !shows.Any(p=>p.End>DateTimeOffset.Now))
                throw new InvalidDataException("No current or future programmes matched your channels. Kept the previous guide.");
            File.WriteAllBytes(path+".tmp",data.ToArray());
            File.Move(path+".tmp",path,true);
            Publish(tv,shows,File.GetLastWriteTimeUtc(path),report:report ?? new ScanReport());
        }
    }
    List<Show> Parse(XElement tv)
    {
        if(tv.Name!="tv") throw new InvalidDataException("Expected XMLTV file");
        return ProcessShows(Import.Guide(tv,store.Current));
    }
    public string CoverageWarning {get;private set;}="";
    void Publish(XElement tv,List<Show> shows,DateTime stamp,bool apply=true,ScanReport? report=null)
    {
        if(apply)
        {
            var scan=report??new ScanReport();
            var now=DateTimeOffset.UtcNow;
            var ends=shows.Where(p=>p.End>now).GroupBy(p=>p.Channel).ToDictionary(g=>g.Key,g=>g.Max(p=>p.End));
            foreach(var old in Shows.Where(p=>p.End>now).GroupBy(p=>p.Channel))
                if(store.Current.Channels.ContainsKey(old.Key)&&(!ends.TryGetValue(old.Key,out var end)||end<old.Max(p=>p.End)))
                    scan.Incomplete.Add(old.Key);
            store.Update(s=>s.ApplyRules(shows,now,scan));
            CoverageWarning=scan.Coverage;
            if(CoverageWarning!="")
            {
                logger.LogWarning(new EventId(1103,"GuideCoverage"),"{Coverage}",CoverageWarning);
                ScheduleLog(CoverageWarning);
            }
        }
        Shows=shows;
        Ids=tv.Elements("channel").Select(c=>(string)c.Attribute("id")!).ToArray();
        Error="";
        loaded=stamp;
        if(apply && report!=null) Mail.GuideReport(store.Current,store.DataDirectory,report.Summary(shows.Count));
    }
    public void Reload(bool force=true,bool apply=true,ScanReport? report=null)
    {
        lock(gate)
        {
            var stamp=File.GetLastWriteTimeUtc(path);
            if(!File.Exists(path) || (!force && stamp==loaded)) return;
            using var f=File.OpenRead(path);
            var tv=Import.Xml(f);
            // A startup cache read or unchanged channel remap is not a guide update.
            if(loaded!=default && stamp!=loaded)report??=new ScanReport();
            Publish(tv,Parse(tv),stamp,apply,report);
        }
    }
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var startup=store.Current;
        if(startup.On("email.send.serverstarted"))
            Mail.Notify(startup,"serverstarted",Mail.StartupReport(startup,DateTimeOffset.Now));
        using var timer=new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try {
                try { Reload(false); }
                catch(Exception ex) { Error=ex.Message; logger.LogWarning(ex,"Cached guide load failed"); }
                await Scheduled(ct);
                var s=store.Current;
                if(s.On("email.send.weeklyreport")&&s.Get("mail.last")!=DateTime.Today.ToString("yyyyMMdd")&&DateTime.Today.DayOfWeek==DayOfWeek.Monday)
                {
                    store.Update(x=>x.SetOptions(("mail.last",DateTime.Today.ToString("yyyyMMdd"))));
                    Mail.Notify(s,"weeklyreport",string.Join(Environment.NewLine,s.Jobs.Select(j=>$"{j.Start:g} {j.Show.Title} {j.Status}")));
                }
            }
            catch(Exception e) { Error=e.Message; logger.LogWarning(e,"Guide load failed"); }
            await PollExternal(ct);
        } while(await timer.WaitForNextTickAsync(ct));
    }
}
