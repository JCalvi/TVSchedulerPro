using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

sealed partial class Classic
{
    const string FeedRoute="/servlet/SafeFeeds";
    const int FeedLimit=64*1024*1024;
    static readonly SemaphoreSlim FeedLock=new(1,1);
    sealed record FeedShow(string Id,string Title,DateTimeOffset Start,DateTimeOffset End,XElement? Programme=null);
    sealed record FeedData(Dictionary<string,string> Names,List<FeedShow> Shows);
    sealed record FeedLink(string Target,int Minutes);
    static string FeedAddress(XElement profile,string name,string location)
    {
        var saved=profile.Elements("feed").FirstOrDefault(e=>(string?)e.Attribute("for")==name);
        return saved?.Value??(name.Equals("xmltv.net",StringComparison.OrdinalIgnoreCase) &&
            location.Equals("melbourne",StringComparison.OrdinalIgnoreCase)?"http://xmltv.net/xml_files/Melbourne.xml":"");
    }

    static Uri FeedUri(string value)
    {
        if(value.Length>2048 || !Uri.TryCreate(value,UriKind.Absolute,out var uri) ||
           uri.Scheme is not ("http" or "https") || !uri.IsDefaultPort || uri.UserInfo!="" ||
           uri.IsLoopback || uri.Fragment!="" || uri.HostNameType!=UriHostNameType.Dns)
            throw new InvalidDataException("Enter a public HTTP or HTTPS feed address without credentials, fragments or custom ports.");
        return uri;
    }

    // Resolve at connect time and connect to that exact address on each hop.
    static bool PublicFeedIp(IPAddress ip)
    {
        if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();
        var b=ip.GetAddressBytes();
        if(b.Length==16)return (b[0]&0xe0)==0x20 && !(b[0]==0x20 && (b[1]==2 || (b[1]==1 && (b[2]==0 || b[2]==13 && b[3]==184))));
        return b[0] is not (0 or 10 or 127 or >=224) &&
            !(b[0]==100 && b[1] is >=64 and <=127) && !(b[0]==169 && b[1]==254) &&
            !(b[0]==172 && b[1] is >=16 and <=31) && !(b[0]==192 && (b[1]==168 || (b[1]==0 && b[2] is 0 or 2) || b[1]==88 && b[2]==99)) &&
            !(b[0]==198 && (b[1] is 18 or 19 || b[1]==51 && b[2]==100)) && !(b[0]==203 && b[1]==0 && b[2]==113);
    }
    static async ValueTask<Stream> FeedConnect(SocketsHttpConnectionContext context,CancellationToken ct)
    {
        var endpoint=context.DnsEndPoint;
        var ips=await Dns.GetHostAddressesAsync(endpoint.Host,ct);
        var allowed=ips.Where(PublicFeedIp).OrderBy(ip=>ip.AddressFamily!=AddressFamily.InterNetwork).ToArray();
        if(allowed.Length==0)throw new HttpRequestException("A public feed address is required.");
        var socket=new Socket(SocketType.Stream,ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(allowed,endpoint.Port,ct);
            return new NetworkStream(socket,true);
        }
        catch { socket.Dispose(); throw; }
    }
    static async Task<byte[]> FeedBytes(Stream input,CancellationToken ct)
    {
        static async Task<byte[]> Read(Stream stream,CancellationToken token)
        {
            using var buffer=new MemoryStream();
            byte[] chunk=new byte[65536];
            int n;
            while((n=await stream.ReadAsync(chunk,token))!=0)
            {
                if(buffer.Length+n>FeedLimit)throw new InvalidDataException("XMLTV exceeds the 64 MB limit.");
                buffer.Write(chunk,0,n);
            }
            return buffer.ToArray();
        }
        var bytes=await Read(input,ct);
        if(bytes.Length<2 || bytes[0]!=31 || bytes[1]!=139)return bytes;
        using var gzip=new GZipStream(new MemoryStream(bytes),CompressionMode.Decompress);
        return await Read(gzip,ct);
    }
    static async Task<byte[]> FetchFeed(HttpClient client,Uri uri,CancellationToken ct)
    {
        for(int i=0;i<5;i++)
        {
            using var response=await client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,ct);
            if(response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect &&
               response.Headers.Location is Uri location)
            {
                var next=FeedUri(new Uri(uri,location).AbsoluteUri);
                if(uri.Scheme=="https" && next.Scheme!="https")throw new InvalidDataException("Insecure feed redirect.");
                uri=next;
                continue;
            }
            response.EnsureSuccessStatusCode();
            using var stream=await response.Content.ReadAsStreamAsync(ct);
            return await FeedBytes(stream,ct);
        }
        throw new InvalidDataException("Too many feed redirects.");
    }

    static FeedData ReadFeed(byte[] bytes,int minimum,DateTimeOffset now,bool metadata=false)
    {
        var names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var shows=new List<FeedShow>();
        using var input=new MemoryStream(bytes);
        using var reader=XmlReader.Create(input,new XmlReaderSettings{DtdProcessing=DtdProcessing.Ignore,XmlResolver=null,MaxCharactersInDocument=FeedLimit});
        if(reader.MoveToContent()!=XmlNodeType.Element||reader.Name!="tv")throw new InvalidDataException("Expected an XMLTV document.");
        while(reader.Read())
        {
            if(reader.Depth!=1 || reader.NodeType!=XmlNodeType.Element || reader.Name is not ("channel" or "programme"))continue;
            using var nested=reader.ReadSubtree();
            var e=XElement.Load(nested);
            if(e.Name=="channel")
            {
                string id=((string?)e.Attribute("id")??"").Trim();
                if(id.Length is 0 or >256)throw new InvalidDataException("Missing or oversized channel ID.");
                names[id]=e.Elements("display-name").Select(x=>x.Value.Trim()).FirstOrDefault(x=>x!="")??id;
            }
            else if(e.Name=="programme")
            {
                string id=((string?)e.Attribute("channel")??"").Trim(), title=((string?)e.Element("title")??"").Trim();
                var a=(string?)e.Attribute("start");
                var b=(string?)e.Attribute("stop");
                if(id.Length is 0 or >256 || title=="" || string.IsNullOrWhiteSpace(a)||string.IsNullOrWhiteSpace(b))continue;
                try
                {
                    var start=Import.Time(a);
                    var end=Import.Time(b);
                    if(end<=start || start.Year<=1 || end.Year>=9999)continue;
                    names.TryAdd(id,id);
                    shows.Add(new(id,title,start,end,metadata?e:null));
                }
                catch(Exception ex) when(ex is FormatException or ArgumentException or OverflowException){ continue; }
            }
            if(names.Count>2000||shows.Count>300000)throw new InvalidDataException("Too many XMLTV channels or programmes.");
        }
        if(shows.Count<Math.Max(1,minimum))throw new InvalidDataException($"Only {shows.Count} valid programmes. Minimum required is {Math.Max(1,minimum)}.");
        if(!shows.Any(x=>x.End>now))throw new InvalidDataException("The feed contains no current or future programmes.");
        return new(names,shows);
    }

    static string FeedCache(string directory,string location,string name,string address)
    {
        if(BroadcastFeed(name))name=BroadcastName; // One physical scan, multiple merge passes.
        string hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(location+"\0"+name+"\0"+address)));
        return Path.Combine(directory,"SafeXMLTV-cache",hash+".xml");
    }
    static FeedData StoreFeed(string path,byte[] bytes,int minimum)
    {
        var feed=ReadFeed(bytes,minimum,DateTimeOffset.UtcNow);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp=path+".tmp";
        try
        {
            File.WriteAllBytes(temp,bytes);
            File.Move(temp,path,true);
        }
        finally { File.Delete(temp); }
        return feed;
    }
    static FeedData? CachedFeed(string path,int days,int minimum,bool metadata=false)
    {
        if(!File.Exists(path))return null;
        if(days<=0 || DateTime.UtcNow-File.GetLastWriteTimeUtc(path)>TimeSpan.FromDays(Math.Min(days,36500)))
            throw new InvalidDataException("The cached guide is outside the selected cache window.");
        if(new FileInfo(path).Length>FeedLimit)throw new InvalidDataException("Cache file too large.");
        return ReadFeed(File.ReadAllBytes(path),minimum,DateTimeOffset.UtcNow,metadata);
    }

    static Dictionary<string,FeedLink> FeedLinks(XElement profile,string name)
    {
        var links=new Dictionary<string,FeedLink>(StringComparer.OrdinalIgnoreCase);
        var map=profile.Elements("map").FirstOrDefault(e=>(string?)e.Attribute("for")==name)?.Element("channelmap");
        if(map!=null)foreach(var item in map.Elements())
        {
            string id=((string?)item.Element("source")??"").Trim();
            if(id!="")links[id]=new(((string?)item.Element("name")??"").Trim(),SafeMinutes(item.Element("offset")?.Value.Trim()??""));
        }
        return links;
    }
    // An XMLTV id is local to the feed. Only the resulting guide name
    // participates in TVSP's existing EPG-to-tuner mapping.
    static string TunedChannel(State state,string guideName)
    {
        if(guideName=="")return "";
        var target=state.Mapping.GetValueOrDefault(guideName)??guideName;
        return state.Channels.ContainsKey(target)?target:"";
    }
    static string EpgIdentity(State state,string name)
    {
        if(state.Mapping.ContainsKey(name))return name;
        var aliases=state.Mapping.Where(m=>m.Value==name).Select(m=>m.Key).Take(2).ToArray();
        return aliases.Length==1?aliases[0]:name;
    }
    static string ServiceSuggestion(State state,string source,string id)
    {
        if(BroadcastFeed(source) && id.StartsWith("dvb:",StringComparison.Ordinal))
            return state.Mapping.ContainsKey(id[4..]) && TunedChannel(state,id[4..])!=""?id[4..]:"";
        if(!BroadcastFeed(source) ||
           !int.TryParse(id,out int service) || service<1)return "";
        // Service IDs can repeat on different multiplexes. Never pick the first match.
        var candidates=state.Channels.Where(pair=>pair.Value.ProgramId==service).Take(2).ToArray();
        if(candidates.Length!=1)return "";
        var tuned=candidates[0].Key;
        var existing=state.Mapping.Where(m=>m.Value==tuned).Select(m=>m.Key).Take(2).ToArray();
        if(existing.Length>1)return "";
        string guideName=existing.Length==1?existing[0]:tuned;
        return TunedChannel(state,guideName)==tuned?guideName:"";
    }
    static int FeedShift(FeedLink link,int source,int global)=>link.Minutes!=0?link.Minutes:source!=0?source:global;

    static void WriteFeedMap(string path,XElement profile,string source,Dictionary<string,FeedLink> links)
    {
        profile.Elements("map").Where(m=>(string?)m.Attribute("for")==source).Remove();
        if(links.Count!=0)
        {
            var map=new XElement("channelmap",links.Select(pair=>new XElement("channel",
                new XElement("source",pair.Key),new XElement("name",pair.Value.Target),
                new XElement("offset",SafeOffset(pair.Value.Minutes.ToString())))));
            profile.Add(new XElement("map",new XAttribute("for",source),map));
        }
        lock(SafeGate)
        {
            var latest=XElement.Load(path);
            if((string?)latest.Attribute("revision")!=(string?)profile.Attribute("revision"))
                throw new InvalidDataException("Configuration changed. Reload the source.");
            profile.Element("history")?.Remove();
            profile.Add(latest.Element("history"));
            profile.SetAttributeValue("revision",Guid.NewGuid());
            try { profile.Save(path+".tmp",SaveOptions.DisableFormatting); File.Move(path+".tmp",path,true); }
            finally { File.Delete(path+".tmp"); }
        }
    }
    static async Task<byte[]> DownloadFeed(Uri url,int attempts,int timeout,CancellationToken ct)
    {
        using var handler=new SocketsHttpHandler{UseCookies=false,UseProxy=false,AllowAutoRedirect=false,
            AutomaticDecompression=DecompressionMethods.All,ConnectCallback=FeedConnect};
        using var client=new HttpClient(handler){Timeout=Timeout.InfiniteTimeSpan};
        client.DefaultRequestHeaders.UserAgent.ParseAdd("TVSchedulerPro/1.0");
        for(int attempt=1;;attempt++)
        {
            using var timer=CancellationTokenSource.CreateLinkedTokenSource(ct);
            if(timeout>0)timer.CancelAfter(TimeSpan.FromSeconds(Math.Min(timeout,86400)));
            try {return await FetchFeed(client,url,timer.Token);}
            catch(Exception e) when(!ct.IsCancellationRequested && attempt<Math.Min(attempts,5) &&
                e is HttpRequestException or IOException or OperationCanceledException)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt),ct);
            }
        }
    }

    // FeedLock serialises runs. Progress reads must remain independent of that lock.
    sealed record ScanStatus(Guid Id,int Completed,int Total,string Frequency);
    static volatile ScanStatus? activeGuideScan;
    static IResult ScanUpdate(HttpRequest req)
    {
        req.HttpContext.Response.Headers.CacheControl="no-store";
        var scan=activeGuideScan;
        if(scan==null || !Guid.TryParse(req.Query["scanId"].ToString(),out var id) || scan.Id!=id)
            return Results.NoContent();
        return Results.Text(FormattableString.Invariant($"{scan.Completed} {scan.Total} {scan.Frequency}"));
    }

    const string ScanAssets="""
        <style>
        .guideScan{display:grid;gap:5px;margin-top:8px;font-size:14px;white-space:normal}
        .guideScan progress{width:100%;height:10px;accent-color:var(--accent)}
        .guideScan small{font-variant-numeric:tabular-nums}
        </style>
        <script>
        (()=>{
          let stop=null
          window.addEventListener('pagehide',()=>stop?.())
          document.addEventListener('submit',event=>{
            const form=event.target, url=new URL(form.action)
            if(event.defaultPrevented||url.searchParams.get('action')!=='scan')return
            if(stop){event.preventDefault();return}
            const row=Array.from(document.querySelectorAll('#safeRows tr')).find(r=>r.dataset.source===form.elements.namedItem('source').value)
            const id=Array.from(crypto.getRandomValues(new Uint8Array(16)),v=>v.toString(16).padStart(2,'0')).join('')
            url.searchParams.set('scanId',id)
            form.action=url.href
            url.searchParams.set('action','scanProgress')
            const panel=document.createElement('div')
            panel.className='guideScan'
            panel.innerHTML='<span role="status">Starting broadcast scan…</span><progress aria-label="Frequencies completed"></progress><small></small>'
            if(row)row.querySelector('.sourceLabel').after(panel)
            else form.after(panel)
            const [label,bar,elapsed]=panel.children
            const start=performance.now()
            const clock=()=>{
              const seconds=Math.floor((performance.now()-start)/1000)
              elapsed.textContent=Math.floor(seconds/60)+':'+String(seconds%60).padStart(2,'0')+' elapsed'
            }
            clock()
            const timer=setInterval(clock,1000)
            const blocked=[...document.querySelectorAll('#safeRows [data-do=run]:enabled,form[action*="action=scan"] button[type=submit]:enabled')]
            blocked.forEach(button=>button.disabled=true)
            let poll,misses=0
            const clear=()=>{
              clearInterval(timer);clearTimeout(poll);panel.remove()
              blocked.forEach(button=>button.disabled=false)
              stop=null
            }
            stop=clear
            async function read(){
              try{
                const response=await fetch(url,{cache:'no-store'})
                if(stop!==clear)return
                if(response.status===204){
                  if(++misses>=8){clear();return}
                }else if(response.ok){
                  const data=await response.text()
                  if(stop!==clear)return
                  if(/^\d+ \d+ \d+(?:,\d+)*$/.test(data)){
                    misses=0
                    const [done,total,frequency]=data.split(' ')
                    bar.max=total;bar.value=done
                    const message=done===total?'Preparing guide preview…':'Scanning '+frequency.split(',').join(', ')+' kHz · '+done+' of '+total+' completed'
                    if(label.textContent!==message)label.textContent=message
                  }
                }
              }catch{/* Keep elapsed time visible if a status request is interrupted. */}
              if(stop===clear)poll=setTimeout(read,1000)
            }
            poll=setTimeout(read,250)
          })
        })()
        </script>
        """;

    async Task<IResult> SafeFeeds(HttpRequest req)
    {
        if(req.IsHttps && webLevel!=WebLevel.Full)return Results.StatusCode(403);
        if(!post && Action=="scanProgress")return ScanUpdate(req);
        var ct=req.HttpContext.RequestAborted;
        if(!await FeedLock.WaitAsync(0,ct))return Html(Screen("EPG Sources",$"<h1>EPG Sources</h1><section class='pad'>Another source is loading. <a href='{FeedRoute}'>Return to sources</a></section>"));
        try
        {
            string path=Path.Combine(store.DataDirectory,"safexmltv.xml");
            XElement profile;
            lock(SafeGate)
            {
                if(!File.Exists(path))return Go(SafeRoute);
                profile=XElement.Load(path);
            }
            var config=profile.Element("safexmltv_config")??throw new InvalidDataException("Save your EPG sources first.");
            var rows=SafeCheck(config);
            if(!post && Action is "merge" or "export")return MergedGuide(profile,config,rows,ct);
            var row=rows.FirstOrDefault(r=>r[0]==Q("source"))??rows[0];
            string source=row[0],location=(string)config.Element("location")!;
            string revision=(string)profile.Attribute("revision")!;
            if(post && (Q("revision")!=revision||source!=Q("source")))throw new InvalidDataException("Source changed. Refresh the page.");
            string address=FeedAddress(profile,source,location);
            string cache=FeedCache(store.DataDirectory,location,source,address);
            int days=(int?)config.Element("xmldays")??7, minimum=(int?)config.Element("minprog")??10;
            int attempts=int.Parse(row[2]);
            bool canDownload=attempts>0 && !BroadcastFeed(source) && address!="";
            string message=Q("mapped")=="1"?"Channel map saved.":"";
            bool broadcast=BroadcastFeed(source);
            var links=broadcast?new Dictionary<string,FeedLink>(StringComparer.OrdinalIgnoreCase):FeedLinks(profile,source);
            FeedData? data=null;
            bool editing=Q("editMap")=="1" || Action=="map";
            string PageUrl(int page)=>FeedRoute+"?source="+U(source)+"&page="+page+(editing?"&editMap=1":"");
            int page=Math.Clamp(N("page"),0,999);
            if(post && Action=="map")
            {
                if(broadcast)throw new InvalidDataException("Broadcast channels are matched automatically.");
                int count=N("count");
                if(count is <1 or >75)throw new InvalidDataException("Invalid mapping page.");
                for(int i=0;i<count;i++)
                {
                    var id=Q("id"+i).Trim();
                    var target=Q("target"+i).Trim();
                    if(id.Length is <1 or >256 || target.Length>256)throw new InvalidDataException("Invalid channel ID or guide name.");
                    if(target=="")links.Remove(id);
                    else links[id]=new FeedLink(target,SafeMinutes(SafeOffset(Q("minutes"+i))));
                }
                WriteFeedMap(path,profile,source,links);
                return Go(PageUrl(page)+"&mapped=1");
            }
            if(post && Action=="clear")
            {
                File.Delete(cache);
                return Go(PageUrl(0));
            }
            if(post)
            {
                if(attempts==0)throw new InvalidDataException("Enable this source in EPG Sources settings first.");
                try
                {
                    byte[] bytes;
                    if(Action=="scan" && broadcast)
                    {
                        bool report=Guid.TryParse(Q("scanId"),out var id);
                        bytes=await recorder.ScanGuide(S,ct,(done,total,frequency)=>{
                            if(report)activeGuideScan=new ScanStatus(id,done,total,frequency);
                        });
                    }
                    else if(Action=="download" && canDownload)
                        bytes=await DownloadFeed(FeedUri(address),attempts,int.Parse(row[1]),ct);
                    else if(Action=="file" && upload is {Length:>0 and <=FeedLimit})
                    {
                        var files=req.Form.Files.GetFiles("file");
                        if(files.Count>1 && !broadcast)throw new InvalidDataException("Select one file for this source.");
                        bytes=await SourceFiles(files,ct);
                    }
                    else throw new InvalidDataException("Choose an XMLTV file up to 64 MB or configure a download URL.");
                    data=days>0?StoreFeed(cache,bytes,minimum):ReadFeed(bytes,minimum,DateTimeOffset.UtcNow);
                    message=Action=="file"?"File loaded.":Action=="scan"?"Broadcast scan complete.":"Download complete.";
                }
                catch(Exception e) when(!ct.IsCancellationRequested && e is InvalidDataException or IOException or HttpRequestException or XmlException or OperationCanceledException or UnauthorizedAccessException)
                {
                    message=e switch {
                        InvalidDataException=>e.Message,
                        XmlException=>"Malformed XMLTV file.",
                        HttpRequestException http when http.StatusCode!=null=>$"Download failed (HTTP {(int)http.StatusCode}).",
                        OperationCanceledException=>"Download timed out.",
                        _=>"Could not download or store the feed."
                    };
                }
            }
            var local=LocalFeed(profile,source);
            if(local!="" && (attempts>0 || editing))
            {
                try { data=LocalGuide(local,false); }
                catch(Exception ex) when(editing && ex is IOException or XmlException or InvalidDataException or UnauthorizedAccessException)
                { message="Cannot read the local XMLTV guide. Check the path and file contents. Only saved mappings are available."; }
            }
            if(data==null && days>0 && local=="")
            {
                try
                {
                    data=CachedFeed(cache,days,minimum);
                    if(data!=null)message+=" Showing cached listings.";
                }
                catch(Exception ex) when(ex is XmlException or IOException or InvalidDataException or UnauthorizedAccessException)
                { message+=" No usable cache. Refresh the source."; }
            }
            var state=S;
            string CheckFeed()=>S.On("security.captcha")?Challenge("safexmltv").Replace("id='check'","class='check'"):"";
            string hidden=$"<input type='hidden' name='revision' value='{H(revision)}'><input type='hidden' name='source' value='{H(source)}'>";
            string Form(string op)=>$"<form class='flex' method='post' action='{FeedRoute}?action={op}&amp;page={page}' enctype='multipart/form-data'>{hidden}";
            string Button(string label)=>CheckFeed()+$"<button class='primary' type='submit'>{H(label)}</button></form>";
            var html=new StringBuilder($"""
                <div class="bar pageHeading"><h1>EPG source preview</h1><div class="flex">{Tool(FeedRoute+"?action=merge","epg","Preview merged guide","primary")}{Tool(SafeRoute,"settings","EPG Sources")}{Tool(Epg+"?action=04","epg","TVSP channel mapping")}</div></div>
                <section>{Band("source","Source preview")}
                <div class="pad"><form class="flex" method="get" action="{FeedRoute}">
                <label>Saved source <select name="source">{string.Concat(rows.Select(r=>Option(r[0],SourceLabel(r[0]),r[0]==source)))}</select></label>
                <button type="submit">Open source</button></form>
                <p>These listings stay separate from the live guide and Auto-Add. Broadcast matches use TVSP service IDs. Save external channel mappings before changing sources.</p>
                """);
            if(local!="" && attempts>0)html.Append($"<p>Local XMLTV file · {H(local)}</p>");
            else if(local!="" && editing)html.Append($"<p>Local XMLTV file · {H(local)}</p><p>This source is disabled. Editing the channel map leaves it disabled.</p>");
            else if(attempts==0)html.Append("<p>Source disabled. Enable it in EPG Sources and save.</p>");
            else
            {
                if(broadcast)html.Append(Form("scan")).Append(Button("Scan broadcast guide"));
                if(canDownload)html.Append(Form("download")).Append($"<strong>{H(FeedUri(address).Host)}</strong>").Append(Button("Download XMLTV"));
                else html.Append(broadcast?"<p>Scan mapped TVSP channels using a free tuner. Listings use the EPG data channel name from Channel Mapping.</p>":"<p>Load a file or set a URL under source options.</p>");
                html.Append(Form("file")).Append($"<label>XMLTV file <input type='file' {(broadcast?"multiple":"")} required name='file' accept='.xml,.xmltv,.gz'></label>").Append(Button("Load file"));
            }
            html.Append($"<p role='status'>{H(message)}</p>");
            if(local!="")html.Append("<p>With no saved map, feeds use TVSP channel IDs and display names. Saving a map uses only the selected channels.</p>");
            else if(days==0)html.Append("<p>Caching disabled. Reload the feed after saving mappings.</p>");
            else if(File.Exists(cache))html.Append(Form("clear")).Append($"<span>Last good copy · {File.GetLastWriteTime(cache):dd MMM yyyy HH:mm} · {days} day cache</span>").Append(Button("Clear cache"));
            html.Append("</div></section>");
            var names=data?.Names??new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            if(!broadcast && links.Count==0)
                foreach(var (id,label) in names)
                {
                    string name=EpgIdentity(state,state.Mapping.ContainsKey(id)?id:
                        state.Mapping.ContainsKey(label)||state.Channels.ContainsKey(label)?label:id);
                    if(TunedChannel(state,name)!="")links[id]=new(name,0);
                }
            var all=names.Keys.Union(links.Keys,StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
            var totals=data?.Shows.GroupBy(x=>x.Id,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.Count(),StringComparer.OrdinalIgnoreCase);
            var current=all.Skip(page*75).Take(75).ToArray();
            if(broadcast && data!=null)
            {
                var skipped=new List<string>();
                foreach(var id in names.Keys.Union(data.Shows.Select(show=>show.Id),StringComparer.OrdinalIgnoreCase))
                {
                    var target=ServiceSuggestion(state,source,id);
                    if(target!="")links[id]=new FeedLink(target,0);
                    else skipped.Add(id);
                }
                html.Append($"<section class='pad'>TVSP matched {links.Count} broadcast services automatically.");
                if(skipped.Count>0)html.Append($" Skipped unknown or ambiguous service IDs: {H(string.Join(", ",skipped))}.");
                html.Append("</section>");
            }
            if(!broadcast && current.Length!=0)
            {
                var known=state.Mapping.Keys.Concat(state.Channels.Keys).Concat(links.Values.Select(l=>l.Target)).Distinct().Order();
                html.Append($"<section class='dataList'>{Band("epg","Channel mapping")}<div class='pad'>Enter a shared EPG name for each source ID. TVSP matches that name to a tuned channel. Leave it blank to skip the ID.</div>")
                    .Append(Form("map").Replace("class='flex'","id='feedMap'"))
                    .Append($"<input type='hidden' name='count' value='{current.Length}'><datalist id='guideNames'>{Options(known)}</datalist>")
                    .Append("<div class='scroll'><table class='standardTable'><thead><tr><th>Source channel / ID</th><th>Programmes</th><th>EPG name</th><th>TVSP channel</th><th>Offset (min)</th></tr></thead><tbody>");
                for(int i=0;i<current.Length;i++)
                {
                    var id=current[i];
                    var link=links.GetValueOrDefault(id)??new FeedLink("",0);
                    var tuned=TunedChannel(state,link.Target);
                    html.Append($"""
                        <tr><td>{H(names.GetValueOrDefault(id)??"Absent from feed")}<br><small>{H(id)}</small><input name="id{i}" type="hidden" value="{H(id)}"></td>
                        <td>{totals?.GetValueOrDefault(id)??0}</td>
                        <td><input aria-label="EPG name for {H(id)}" name="target{i}" value="{H(link.Target)}" list="guideNames" maxlength="256"></td>
                        <td>{H(link.Target==""?"Skipped":tuned==""?"Unmatched":tuned)}</td>
                        <td><input aria-label="Offset for {H(id)}" name="minutes{i}" type="number" min="-1439" max="1439" required value="{link.Minutes}"></td></tr>
                        """);
                }
                html.Append("</tbody></table></div><div class='formFooter'>");
                if(page>0)html.Append($"<a href='{H(PageUrl(page-1))}'>Previous</a>");
                if((page+1)*75<all.Length)html.Append($"<a href='{H(PageUrl(page+1))}'>Next</a>");
                html.Append(CheckFeed()).Append("<button class='primary' type='submit'>Save channel map</button></div></form></section>");
            }
            if(data!=null)
            {
                int sourceMinutes=SafeMinutes(row[6]),global=SafeMinutes(config.Element("tzoffset")?.Value??"");
                var upcoming=new List<(DateTimeOffset Start,DateTimeOffset End,string Name,string Channel,string Title)>();
                var now=DateTimeOffset.Now;
                foreach(var show in data.Shows)
                {
                    if(!links.TryGetValue(show.Id,out var link))continue;
                    var tuned=TunedChannel(state,link.Target);
                    if(tuned=="")continue;
                    int offset=FeedShift(link,sourceMinutes,global);
                    if(show.End.AddMinutes(offset)<=now)continue;
                    upcoming.Add((show.Start.AddMinutes(offset),show.End.AddMinutes(offset),link.Target,tuned,System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(show.Title.ToLowerInvariant())));
                }
                html.Append($"<section class='dataList' id='feedPreview'>{Band("epg","Programme preview")}<div class='pad'>{data.Shows.Count} valid programmes · {names.Count} source channels · {upcoming.Count} current or future programmes matched. Times use the first non-zero adjustment from channel, source or global settings.</div>");
                if(upcoming.Count>0)
                {
                    html.Append("<div class='scroll'><table class='standardTable'><thead><tr><th>Start</th><th>Finish</th><th>Programme</th><th>EPG name</th><th>TVSP channel</th></tr></thead><tbody>");
                    foreach(var item in upcoming.OrderBy(x=>x.Start).Take(25))
                        html.Append($"<tr><td>{item.Start.LocalDateTime:dd MMM HH:mm}</td><td>{item.End.LocalDateTime:dd MMM HH:mm}</td><td>{H(item.Title)}</td><td>{H(item.Name)}</td><td>{H(item.Channel)}</td></tr>");
                    html.Append("</tbody></table></div>");
                }
                html.Append("</section>");
            }
            return Html(Screen("EPG source preview",html.ToString(),ScanAssets+"<style>main section .pad form+form{margin-top:14px}#feedMap input{max-width:100%}#feedMap input[type=number]{width:100px}#feedMap .standardTable{min-width:780px}</style>"));
        }
        finally { activeGuideScan=null; FeedLock.Release(); }
    }
}
