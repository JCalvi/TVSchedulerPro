using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Text.RegularExpressions;

// Staging only. No guide, timer, task or tuner mutations belong here.
sealed partial class Classic
{
    const string SafeRoute=Epg+"?action=16";
    static readonly object SafeGate=new();
    static readonly string[] SafeRules="exclude prereplace postreplace repeatexclude repeattag tzdetect overrunners channelpairs".Split(' ');
    static readonly string[] SafeOther="clipstart mergedoubles charset repeatpruneml dcredits resolvex validate timezone tzoffset xmlfile mapfile matchfile repeatfile captures".Split(' ');
    static readonly (string key,string title,int initial)[] SafeNumbers=[
        ("maxdays","Days ahead",7),("mindays","Days to keep including today",1),("xmldays","Cache days",7),("minprog","Minimum programmes",10),
        ("repmaxgapmin","Gap repair (min)",30),("repmaxgappct","Gap repair (%)",50),("repmaxolapmin","Overlap repair (min)",10),("repmaxolappct","Overlap repair (%)",50),
        ("mindur","Minimum duration (min)",1),("maxdur","Maximum duration (min)",725),("mround","Match rounding (min)",5),("seconds","Seconds",1),
        ("remmaxolappct","Remove overlap (%)",80),("remmaxoltmpct","Similar title overlap (%)",50),("tzdetectlowerlimit","Minimum offset (min)",60),
        ("tzdetectupperlimit","Maximum offset (min)",120),("tzlookaheadmaximum","Look ahead (hours)",40),("xmlroll","XML rollover",23),("logdays","Log days",7),("logroll","Log rollover",23)];
    static readonly string[] SafeKeys=["location","sources",..SafeNumbers.Select(n=>n.key),..SafeOther,..SafeRules];
    // Accept these 11.5 keys on input but never write them to the staged profile.
    static readonly string[] SafeIgnored="clipstart charset resolvex validate timezone xmlfile mapfile matchfile repeatfile captures seconds xmlroll logdays logroll repeattag".Split(' ');
    static int SafeMinutes(string value)
    {
        if(value=="")return 0;
        if(!Regex.IsMatch(value,@"^[+-](?:[01][0-9]|2[0-3])[0-5][0-9]$"))
            throw new InvalidDataException("Expected a signed HHMM guide offset.");
        return (value[0]=='-'?-1:1)*(int.Parse(value.Substring(1,2))*60+int.Parse(value[3..]));
    }
    static string SafeOffset(string value)
    {
        if(!int.TryParse(value,out int minutes) || minutes is <-1439 or >1439)
            throw new InvalidDataException("Enter a whole number of minutes between -1439 and 1439.");
        int total=Math.Abs(minutes);
        return $"{(minutes<0?"-":"+")}{total/60:00}{total%60:00}";
    }
    static XElement SafeRead(IFormFile file,string root)
    {
        if(file.Length is <=0 or >1048576)throw new InvalidDataException("Choose an XML file up to 1 MB.");
        using var stream=file.OpenReadStream();
        using var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=1048576});
        var xml=XDocument.Load(reader).Root;
        if(xml==null||xml.Name!=root)throw new InvalidDataException($"Expected a {root} document.");
        return xml;
    }
    static string[] SafeSplit(string line)
    {
        var f=line.Split("::",StringSplitOptions.TrimEntries);
        if(f.Length!=8 || f.Any(v=>v.Length is 0 or >200 || v.Contains(';') || v.Any(char.IsControl)) ||
           !int.TryParse(f[1],out int seconds)||seconds<0 || !int.TryParse(f[2],out int tries)||tries<0 ||
           !new[]{"SubTitle","Description","Match","Empty"}.Contains(f[4],StringComparer.OrdinalIgnoreCase) ||
           !new[]{"Full","Process"}.Contains(f[5],StringComparer.OrdinalIgnoreCase) ||
           !Regex.IsMatch(f[6],@"^[+-](?:[01][0-9]|2[0-3])[0-5][0-9]$") ||
           !new[]{"NC","TUC","TLC","TTC"}.Contains(f[7],StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid SafeXMLTV source. Check its name, timeout, attempts, computer, method, mode, offset and format.");
        return f;
    }
    static string[][] SafeCheck(XElement config)
    {
        if(config.HasAttributes || config.Elements().Any(e=>e.HasElements || e.HasAttributes || !SafeKeys.Contains(e.Name.ToString()) || config.Elements(e.Name).Count()!=1))
            throw new InvalidDataException("Unexpected or duplicate SafeXMLTV settings. Select a SafeXMLTV import file.");
        var rows=((string?)config.Element("sources")??"").Split(";;",StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Select(SafeSplit).ToArray();
        if(rows.Length is <1 or >64 || rows.Select(row=>row[0]).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=rows.Length)
            throw new InvalidDataException("Provide 1 to 64 sources with distinct names.");
        if(string.IsNullOrWhiteSpace((string?)config.Element("location")))throw new InvalidDataException("Enter a location.");
        foreach(var (key,title,_) in SafeNumbers.Where(n=>!SafeIgnored.Contains(n.key)))
            if(config.Element(key) is XElement el && (!int.TryParse(el.Value,out int number)||number<0||(key.EndsWith("pct") && number>100)))
                throw new InvalidDataException($"Invalid value for {title}.");
        // All legacy EPGScan directories belong to a single broadcast source.
        if(rows.All(r=>!BroadcastFeed(r[0]) || r[0]==BroadcastName || r[0].StartsWith(BroadcastName+" #",StringComparison.Ordinal)))return rows;
        var broadcast=rows.Where(r=>BroadcastFeed(r[0])).ToArray();
        if(broadcast.Length==0)return rows;
        var shared=(string[])(broadcast.FirstOrDefault(r=>int.Parse(r[2])>0)??broadcast[0]).Clone();
        shared[0]=BroadcastName;
        shared[2]=int.Parse(shared[2])>0?"1":"0";
        shared[6]="+0000";
        return rows.Where(r=>!BroadcastFeed(r[0])||ReferenceEquals(r,broadcast[0]))
            .Select(r=>BroadcastFeed(r[0])?shared:r).ToArray();
    }

    static XElement SafeMap(IFormFile file,string source)
    {
        var map=SafeRead(file,"channelmap");
        if(!map.HasElements || map.Elements().Any(e=>string.IsNullOrWhiteSpace((string?)e.Element("name"))||string.IsNullOrWhiteSpace((string?)e.Element("source"))))
            throw new InvalidDataException($"Invalid channel map for {source}. Each entry needs name and source.");
        return new XElement("map",new XAttribute("for",source),map);
    }
    static XElement SafeHistory(IFormFile file)
    {
        if(file.Length>4194304)throw new InvalidDataException("Repeat history exceeds 4 MB.");
        using var input=new StreamReader(file.OpenReadStream(),Encoding.Latin1,true);
        var items=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while(input.ReadLine() is string line)
        {
            if(string.IsNullOrWhiteSpace(line))continue;
            if(!line.Contains('#')||line.Length>4096)throw new InvalidDataException("Expected title#subtitle entries in repeatlist.txt.");
            items.Add(line.Trim());
        }
        if(items.Count==0)throw new InvalidDataException("Repeat history is empty.");
        return new XElement("history",new XAttribute("count",items.Count),string.Join("\n",items));
    }

    static bool AddEpisode(HashSet<string> items,string name,string episode)
    {
        var title=Regex.Replace(name,"[^A-Za-z0-9&+]","").ToLowerInvariant();
        var subtitle=Regex.Replace(episode,"[^A-Za-z0-9&+/]","").ToLowerInvariant();
        var parts=subtitle.Split('/',StringSplitOptions.RemoveEmptyEntries);
        if(title.Length==0||parts.Length==0)return false;
        if(title.Length+subtitle.Length>4095 || parts.Length>100)throw new InvalidDataException("Capture title or subtitle is too long.");
        items.Add(title+"#"+string.Concat(parts));
        if(parts.Length>1 && !parts.Any(part=>part.All(char.IsDigit)))
            foreach(var part in parts)items.Add(title+"#"+part);
        return true;
    }
    static XElement EpisodeHistory(IEnumerable<string> keys)
    {
        var all=keys.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var text=string.Join("\n",all);
        if(Encoding.UTF8.GetByteCount(text)>4194301)throw new InvalidDataException("Repeat history exceeds 4 MB.");
        return new XElement("history",new XAttribute("count",all.Length),text);
    }
    internal static void RememberEpisode(string directory,Show show)
    {
        var additions=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if(!AddEpisode(additions,show.Title,show.Subtitle))return;
        lock(SafeGate)
        {
            var path=Path.Combine(directory,"safexmltv.xml");
            var profile=File.Exists(path)?XElement.Load(path):new XElement("profile");
            var history=profile.Element("history");
            var items=new HashSet<string>((history?.Value??"").Split('\n',StringSplitOptions.RemoveEmptyEntries),StringComparer.OrdinalIgnoreCase);
            if(items.IsSupersetOf(additions))return;
            var next=EpisodeHistory(items.Concat(additions));
            if(history==null)profile.Add(next);else history.ReplaceWith(next);
            // History additions do not invalidate a running guide refresh.
            try {profile.Save(path+".tmp",SaveOptions.DisableFormatting);File.Move(path+".tmp",path,true);}
            finally {File.Delete(path+".tmp");}
        }
    }

    static XElement SafeCaptures(XElement? history,IReadOnlyList<IFormFile> files)
    {
        if(files.Count>500 || files.Sum(f=>f.Length)>16*1024*1024)
            throw new InvalidDataException("Import up to 500 capture files and 16 MB per batch.");
        var items=new HashSet<string>((history?.Value??"").Split('\n',StringSplitOptions.RemoveEmptyEntries),StringComparer.OrdinalIgnoreCase);
        bool found=false;
        foreach(var file in files)
        {
            var capture=SafeRead(file,"capture");
            string Field(string name)=>capture.Descendants().FirstOrDefault(e=>e.Name.LocalName.Equals(name,StringComparison.OrdinalIgnoreCase))?.Value??"";
            found|=AddEpisode(items,Field("epg_title"),Field("epg_subtitle"));
        }
        if(!found)throw new InvalidDataException("No capture XML contained both an EPG title and subtitle.");
        return new XElement("history",new XAttribute("count",items.Count),string.Join("\n",items));
    }

    IResult SafeSetup(HttpRequest request)
    {
        if(request.IsHttps && webLevel!=WebLevel.Full)return Results.StatusCode(403);
        var path=Path.Combine(store.DataDirectory,"safexmltv.xml");
        XElement Read()=>File.Exists(path)?XElement.Load(path):new XElement("profile");
        XElement profile;
        lock(SafeGate)profile=Read();
        if(!post && Q("history")=="1")
            return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(profile.Element("history")?.Value??"")).ToArray(),"text/plain; charset=utf-8","repeatlist.txt");
        var revision=(string?)profile.Attribute("revision")??"";
        var config=profile.Element("safexmltv_config")??new XElement("safexmltv_config");
        if(post && Action=="16")
        {
            config=SafeRead(upload??throw new InvalidDataException("Select config.xml."),"safexmltv_config");
            SafeCheck(config);
            if(LegacyClip(config))config.SetElementValue("mindays",0);
            config.Elements().Where(e=>SafeIgnored.Contains(e.Name.LocalName)).Remove();
        }
        else if(post)
        {
            if(Action!="17"||!request.HasFormContentType||Q("revision")!=revision)
                throw new InvalidDataException("Settings changed. Reload EPG Sources before saving.");
            var form=request.Form;
            var updated=new XElement("profile",new XAttribute("revision",Guid.NewGuid()));
            config=new XElement("safexmltv_config");
            foreach(var key in SafeKeys.Where(k=>k!="sources"))
            {
                string field="cfg_"+key;
                if(SafeIgnored.Contains(key))continue;
                var value=key switch {
                    "mergedoubles" or "repeatpruneml" or "dcredits"=>form.ContainsKey(field)?"True":"False",
                    "tzoffset"=>SafeOffset(Q(field)),
                    _=>Q(field).ReplaceLineEndings("\n").Trim()
                };
                config.Add(new XElement(key,value));
            }
            var lines=new List<string>();
            int broadcasts=0;
            foreach(var id in form["row"])
            {
                if(id==null||!int.TryParse(id,out _))throw new InvalidDataException("Invalid source row.");
                var values=Enumerable.Range(0,8).Select(i=>Q($"s{id}_{i}").Trim()).ToArray();
                values[3]="+All"; // The old per-machine filter is not used by the recorder.
                values[5]="Full";
                bool broadcast=Q("kind"+id)=="broadcast";
                if(broadcast)
                {
                    values[0]=++broadcasts==1?BroadcastName:BroadcastName+" #"+broadcasts;
                    values[6]="0";
                }
                else if(BroadcastFeed(values[0]))throw new InvalidDataException("Choose EPG from Broadcast in the Input list.");
                bool local=Q("kind"+id)=="file";
                if(broadcast || local) { values[1]="600"; values[2]="1"; }
                var attempts=values[2];
                if(!int.TryParse(attempts,out int tries)||tries<1)throw new InvalidDataException("Enter at least one attempt.");
                if(Q("enabled"+id)=="0")values[2]="0";
                values[6]=SafeOffset(values[6]);
                values[7]="TTC";
                if(values.Any(v=>v.Contains("::")||v.Contains(';')))throw new InvalidDataException("Source values cannot contain :: or ;.");
                lines.Add(string.Join("::",values));
                var name=values[0];
                var address=local||broadcast?"":Q("url"+id).Trim();
                if(address!="")FeedUri(address);
                updated.Add(new XElement("feed",new XAttribute("for",name),
                    values[2]=="0"?new XAttribute("attempts",tries):null,
                    local?new XAttribute("file",InputPath(Q("filePath"+id).Trim())):null,address));
                if(broadcast)continue;
                var mapUpload=form.Files.GetFile("map"+id);
                if(mapUpload is {Length:>0})updated.Add(SafeMap(mapUpload,name));
                else if(!form.ContainsKey("clear"+id))
                    updated.Add(profile.Elements("map").FirstOrDefault(m=>(string?)m.Attribute("for")==name));
            }
            config.Add(new XElement("sources",string.Join(";;\n",lines)));
            SafeCheck(config);
            if(GuideReferences(config).Count>0 && (int)config.Element("tzdetectlowerlimit")!>(int)config.Element("tzdetectupperlimit")!)
                throw new InvalidDataException("Minimum reference offset exceeds the maximum.");
            GuidePairs(config);
            updated.Add(config);
            var targets=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var id in form["destination"])
            {
                if(!int.TryParse(id,out _))throw new InvalidDataException("Invalid destination.");
                var target=GuidePath(Q("output"+id).Trim(),true);
                if(!targets.Add(target)||targets.Count>32)throw new InvalidDataException("Choose up to 32 distinct XMLTV destinations.");
                bool replace=form.ContainsKey("replace"+id);
                if(File.Exists(target) && !replace)throw new InvalidDataException($"Tick Replace existing XMLTV for {target}.");
                updated.Add(new XElement("output",new XAttribute("replace",replace),target));
            }
            XElement? savedHistory=form.ContainsKey("clearHistory")?null:profile.Element("history");
            if(form.Files.GetFile("history") is {Length:>0} history)savedHistory=SafeHistory(history);
            if(form.Files.GetFile("folderHistory") is {Length:>0} folder)
            {
                var added=SafeHistory(folder);
                var entries=string.Join("\n",savedHistory?.Value,added.Value).Split('\n',StringSplitOptions.RemoveEmptyEntries)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                savedHistory=new XElement("history",new XAttribute("count",entries.Length),string.Join("\n",entries));
            }
            var captures=form.Files.GetFiles("captureXml");
            if(captures.Count>0)savedHistory=SafeCaptures(savedHistory,captures);
            if(savedHistory!=null && Encoding.UTF8.GetByteCount(savedHistory.Value)>4194301)
                throw new InvalidDataException("Combined repeat history exceeds 4 MB.");
            updated.Add(savedHistory);
            var options=SourceOptions(updated);
            lock(SafeGate)
            {
                var latest=Read();
                if(((string?)latest.Attribute("revision")??"")!=revision)throw new InvalidDataException("Another window saved changes. Reload EPG Sources.");
                if(latest.Element("history") is {} current && current.Value!=profile.Element("history")?.Value)
                {
                    var previous=(profile.Element("history")?.Value??"").Split('\n');
                    var extra=current.Value.Split('\n').Except(previous,StringComparer.OrdinalIgnoreCase);
                    updated.Element("history")?.Remove();
                    updated.Add(EpisodeHistory((savedHistory?.Value??"").Split('\n',StringSplitOptions.RemoveEmptyEntries).Concat(extra)));
                }
                var tmp=path+".tmp";
                try
                {
                    updated.Save(tmp,SaveOptions.DisableFormatting);
                    File.Move(tmp,path,true);
                    try { store.Update(state=>state.SetOptions(options)); }
                    catch
                    {
                        if(revision=="" && latest.Element("history")==null)File.Delete(path);
                        else { latest.Save(tmp,SaveOptions.DisableFormatting); File.Move(tmp,path,true); }
                        throw;
                    }
                }
                finally { File.Delete(tmp); }
            }
            return Go(SafeRoute+"&saved=1");
        }
        return Html(SafeScreen(config,profile,revision,post));
    }

    const string BroadcastName=@"epgscan\broadcast";
    static bool BroadcastFeed(string name)=>name.Replace('/','\\').StartsWith("epgscan\\",StringComparison.OrdinalIgnoreCase);
    static string SourceLabel(string name)=>BroadcastFeed(name)?"EPG from Broadcast"+(name.StartsWith(BroadcastName+" #",StringComparison.Ordinal)?name[BroadcastName.Length..]:""):
        name.Equals("xmltv.net",StringComparison.OrdinalIgnoreCase)?"XMLTV.net":name;

    static string GuideHelp(string key)
    {
        var (title,body)=key switch
        {
            "sources"=>("Sources","<p>TVSP reads enabled sources in priority order. Use the arrows to reorder them. Run Now tests a saved source without changing the live guide.</p><p>Edit channel map links file or web channel IDs to EPG names. You can edit a disabled local file. Broadcast uses TVSP mappings automatically. Multiple broadcast rows share a scan.</p><p>Preview import lets you review an old SafeXMLTV configuration before saving.</p>"),
            "updates"=>("Updates","<p>Enter daily time in 24-hour format using the recorder’s local clock. Before loading runs first and TVSP waits up to ten minutes for it.</p><p>After loading starts once the guide and Auto-Add update succeeds. Watching files replaces the daily schedule and skips Before loading. Unchanged files and previews do not trigger After loading.</p>"),
            "processing"=>("Guide processing","<p>Minimum programmes protects against a failed download that still produces valid XML with too few listings. TVSP checks the total valid listings in each download or manual upload before channel mapping. With 10, a feed of nine listings is rejected. A usable cached copy can be used instead. For a small test feed, use 1.</p><p>At least one listing must be current or upcoming. Local paths and fresh automatic broadcast scans use a minimum of one. Cache days limits how long a saved copy can be reused. Zero disables cache reuse.</p><p>Days ahead limits future listings. Days to keep starts at midnight today for 1, yesterday for 2, or now for 0. Import unchanged bypasses merge processing. Automatic pruning of history for inactive lists is currently inactive.</p>"),
            "advanced"=>("Advanced settings","<p>The overlap warning reports conflicting listings. Programme search URL sets the external search address. Global adjustment shifts times in minutes. Leave it at zero unless listings are consistently early or late.</p><p>Match rounding groups starts into time slots on the same channel for comparison. Zero requires identical start times. Duration limits filter short or long listings before merging.</p>"),
            "repair"=>("Gap and overlap repair","<p>TVSP adjusts the earlier programme’s end to meet the next start when both limits allow it. A six-minute gap after a 30-minute show needs at least 6 minutes and 20%. Legacy removal percentages discarded heavily overlapping listings, with a separate threshold for similar titles. TVSP saves those two settings but does not apply them.</p>"),
            "reference"=>("Reference programmes","<p>Use a predictable show and its mapped EPG channel, for example ^Midday Report$::1200::ABC1. Separate entries with ;; and use 24-hour local time. Leave blank to disable.</p><p>TVSP compares upcoming starts within the look-ahead window after manual offsets. Differences below the minimum count as on time. Differences above the maximum are ignored. Only a majority agreement shifts the source.</p>"),
            "rules"=>("Programme rules and channel pairs","<p>Exclude programmes uses a case-insensitive regular expression against titles. Exclude from repeat detection keeps the listing but skips repeat marking.</p><p>Enter replacements as pattern::replacement and separate rules with ;;. Before rules run before listings compete. After rules apply to the merged result. Preview before reloading.</p><p>Legacy SafeXMLTV allowed extra time for recordings following overrunning shows. Overrunner rules are currently inactive.</p><p>Seven::Seven HD copies Seven programmes to Seven HD only where the entire slot is empty. Use mapped EPG names and separate pairs with ;;. Copies cannot feed another pair. Leave blank to disable.</p>"),
            "history"=>("Repeat history","<p>TVSP automatically records completed episodes with a subtitle, even when capture XML is disabled. Choose folder scans XML files in the folder and all subfolders. Only episode keys are submitted. Files without a title and episode subtitle are skipped.</p><p>View repeat list searches saved title and subtitle keys. These can omit spaces and punctuation. Unsaved imports are excluded. Importing repeatlist.txt replaces the list. Folder and individual XML selections then add unique episodes when you save. Export before clearing history.</p>"),
            "dest"=>("Destinations","<p>Leave this section empty to use the guide only in TVSP. Add a full XMLTV path for each extra copy of the processed guide.</p><p>Replace existing XMLTV allows overwriting a file, including an input after it has been read. Keep outputs outside watched folders. Saving settings and previews never write output files.</p>"),
            _=>throw new ArgumentException(nameof(key))
        };
        return $"""
            <button type="button" class="guideHelp helpIcon" popovertarget="help-{key}" aria-label="Help for {title}"><img src="/images/help.png" alt="" width="24" height="24"></button>
            <div popover id="help-{key}" class="guideHelpText" aria-label="{title}">
            <button type="button" popovertarget="help-{key}" popovertargetaction="hide">Close</button>
            <h3>{title}</h3>{body}</div>
            """;
    }

    static bool LegacyClip(XElement config)=>config.Element("clipstart")?.Value.Trim() is "1" or "True" or "true";

    string SafeScreen(XElement config,XElement profile,string revision,bool preview)
    {
        bool clip=LegacyClip(config) || (!config.HasElements && S.On("guide.clip.start"));
        string Value(string key,string fallback="")=>key=="mindays" && clip?"0":config.Element(key)?.Value.Trim()??fallback;
        string[][] rows=config.HasElements?SafeCheck(config):
            [ [@"epgscan\broadcast","600","1","+All","SubTitle","Full","+0000","NC"],
              ["xmltv.net","180","1","+All","SubTitle","Full","+0000","NC"] ];
        if(!preview)rows=UpgradeSource(S,profile,rows);
        string Settings(string id,string[] f)
        {
            bool broadcast=BroadcastFeed(f[0]);
            var saved=profile.Elements("feed").FirstOrDefault(e=>(string?)e.Attribute("for")==f[0]);
            string tries=int.Parse(f[2])>0?f[2]:((int?)saved?.Attribute("attempts")??1).ToString();
            string Input(int i,string label,string type="text")=>
                $"<input aria-label='{label}' name='s{id}_{i}' type='{type}' {(type=="number"?i==2?"min=1":"min=0":"")} required maxlength='200' value='{H(i==2?tries:i==0&&broadcast?"":f[i])}'>";
            var map=profile.Elements("map").FirstOrDefault(m=>(string?)m.Attribute("for")==f[0])?.Element("channelmap");
            var count=map?.Elements().Count()??0;
            var local=LocalFeed(profile,f[0]);
            return $"""
                <details class="sourceEditor"><summary>{(broadcast?"Broadcast":local!=""?"File or folder":FeedAddress(profile,f[0],Value("location"))!=""?"Web":"Web or upload")} · {count} channel{(count==1?"":"s")} mapped</summary>
                <div class="sourceFields">
                <label>Input <select class="inputKind" name="kind{id}">{Option("web","Web or upload",!broadcast&&local=="")}{Option("file","File or folder",local!="")}{Option("broadcast","EPG from Broadcast",broadcast)}</select></label>
                <label class="externalName">Source name {Input(0,"Source name")}</label>
                </div>
                <div class="filePath"><input aria-label="Input XMLTV path" type="text" name="filePath{id}" value="{H(local)}" placeholder="Full path to file or folder">
                <button type="button" data-pick>Browse File…</button><button type="button" data-pick="folder">Browse Folder…</button>
                <small class="pickerStatus" role="status"></small></div>
                <div class="flex timing"><label>Timeout (s) {Input(1,"Timeout","number")}</label>
                <label>Attempts {Input(2,"Attempts","number")}</label>
                </div>
                <label class="feedUrl">Public XMLTV URL<input type="url" maxlength="2048" placeholder="Optional" name="url{id}" value="{H(FeedAddress(profile,f[0],Value("location")))}"></label>
                {(SafeMinutes(f[6])==0?$"<input type='hidden' name='s{id}_6' value='0'>":$"<label>Imported correction (minutes)<input type='number' min='-1439' max='1439' required name='s{id}_6' value='{SafeMinutes(f[6])}'></label>")}
                </details>
                """;
        }
        string Row(string id,string[] first,string settings)
        {
            var name=first[0];
            var broadcast=BroadcastFeed(name);
            var method=$"s{id}_4";
            bool enabled=int.Parse(first[2])>0;
            bool saved=!preview && revision!="" && profile.Elements("feed").Any(feed=>(string?)feed.Attribute("for")==name);
            string op=S.On("security.captcha")?"preview":broadcast?"scan":FeedAddress(profile,name,Value("location"))!=""?"download":"preview";
            string ActionButton(string opName,string icon,string label)=>$"<button type='button' data-do='{opName}' aria-label='{label}' title='{label}'><img src='/images/{icon}.png' width='23' height='23' alt=''></button>";
            var open=saved && !broadcast
                ?$"<a href='{H(FeedRoute+"?source="+U(name)+"&editMap=1#feedMap")}'>Edit channel map</a>":"Save configuration to open the mapping editor.";
            var mapping=$"""
                <details><summary>Channel mapping</summary>
                {open}
                <label>Import channelmap.xml <input type="file" name="map{id}" accept=".xml"></label>
                <label><input type="checkbox" name="clear{id}"> Clear saved map</label>
                </details>
                """;
            return $"""
                <tr data-saved="{(saved?"1":"0")}" data-source="{H(name)}" data-operation="{op}">
                <td><input type="hidden" name="row" value="{id}"><input type="hidden" class="enabled" name="enabled{id}" value="{(enabled?1:0)}">
                <span class="position"></span></td>
                <td><strong class="sourceLabel">{H(name==""?"New source":SourceLabel(name))}</strong>{settings}</td>
                <td><select aria-label="Merge method" name="{method}">{string.Concat(new[]{"SubTitle","Description","Match","Empty"}.Select(v=>Option(v,v,v.Equals(first[4],StringComparison.OrdinalIgnoreCase))))}</select></td>
                <td><span class="automatic">TVSP channel mapping</span>{mapping}</td>
                <td><div class="sourceActions">
                {ActionButton("toggle",enabled?"tick":"stop",enabled?"Disable":"Enable")}
                {ActionButton("run","RunTask","Run Now")}
                {ActionButton("up","up01","Move up")}{ActionButton("down","down01","Move down")}{ActionButton("remove","delete","Remove")}
                </div></td></tr>
                """;
        }
        var items=string.Concat(rows.Select((f,i)=>Row(i.ToString(),f,Settings(i.ToString(),f))));
        string[] blank=["","600","1","+All","SubTitle","Full","+0000","TTC"];
        var template=Row("INDEX",blank,Settings("INDEX",blank));
        string Numbers(params string[] keys)=>string.Concat(keys.Select(key=>{
            var n=SafeNumbers.Single(entry=>entry.key==key);
            string limit=key.EndsWith("pct")?"max='100'":"";
            return $"<label>{n.title}<input type='number' min='0' {limit} required name='cfg_{key}' value='{H(Value(key,n.initial.ToString()))}'></label>";
        }));
        string Toggle(string key,string label,bool initial)
        {
            var raw=Value(key);
            bool enabled=raw==""?initial:raw=="1"||raw.Equals("true",StringComparison.OrdinalIgnoreCase);
            return $"<label><input type='checkbox' name='cfg_{key}' value='1' {Checked(enabled)}> {label}</label>";
        }
        string Rule(string key,string label)=>$"<label>{label}<textarea rows='4' name='cfg_{key}'>{H(Value(key))}</textarea></label>";
        var repeats=(int?)profile.Element("history")?.Attribute("count")??0;
        var status=preview?"Import preview · Check the sources and rules before saving.":Q("saved")=="1"?"EPG sources saved.":S.Get("guide.sources.revision")=="" && revision!="" && !S.On("guide.safe.sources")?"Review the combined list before saving. All enabled sources and destinations will be used on the next reload.":"";
        var previewLink=revision!="" && !preview?Tool(FeedRoute,"epg","Downloads and mapping","primary")+Tool(FeedRoute+"?action=merge","epg","Preview merged guide"):"";
        var body=$"""
            <div class="bar pageHeading"><h1>EPG Sources</h1><div class="flex">{previewLink}</div></div>
            <div id="safeSetup">
            {(status!=""?$"<p role='status'>{H(status)}</p>":"")}
            <form method="post" action="{SafeRoute}" enctype="multipart/form-data" id="profileImport"></form>
            <form id="sourceRun" method="post" action="{FeedRoute}">
            <input type="hidden" name="revision" value="{H(revision)}"><input type="hidden" name="source"></form>
            <form method="post" action="{Epg}?action=17" enctype="multipart/form-data" id="safeEdit">
            <input name="revision" type="hidden" value="{revision}">
            <section class="dataList">{GuideHelp("sources")}{Band("source",$"Sources · {rows.Length}")}
            <div class="pad bar"><label>Location <input name="cfg_location" required value="{H(Value("location","melbourne"))}"></label>
            <button type="button" id="safeAdd">+ Add source</button></div>
            <div class="scroll"><table class="standardTable"><thead><tr><th>Priority</th><th>Source</th><th>Method</th><th>Channels</th><th>Actions</th></tr></thead>
            <tbody id="safeRows">{items}</tbody></table></div>
            <div class="pad">Use the arrows to set priority. The first source has highest priority. Save changes to apply enabled sources. Run Now previews one saved source without updating the live guide. Removing or renaming a source drops its saved map.
            <details id="importOptions"><summary>Import configuration</summary>
            <div class="flex"><label>SafeXMLTV Import File <input form="profileImport" name="file" type="file" accept=".xml" required></label>
            <button form="profileImport" type="submit">Preview import</button></div></details>
            <details><summary>How merge methods work</summary>
            <p><b>SubTitle</b> prefers the longest subtitle, then the longest description.<br>
            <b>Description</b> prefers the longest description.<br>
            <b>Match</b> requires an exclusive match.<br>
            <b>Empty</b> accepts an exclusive match or an empty timeslot without merging.</p>
            <p>Titles use Title Case. Times follow the XMLTV timestamps and the recorder’s local time zone. Use Preview merged guide to test your saved settings against loaded sources.</p></details></div></section>
            <template id="safeTemplate">{template}</template>
            {ScheduleFields()}
            <section id="safeProcessing">{GuideHelp("processing")}{Band("epg","Guide processing")}
            <div class="pad">
            <p id="directOption"><label><input name="directFile" type="checkbox" value="1" {Checked(!S.On("guide.source.type")&&!S.On("guide.safe.file"))}> Import the single local guide unchanged</label></p>
            <div class="safeGrid">{Numbers("maxdays","mindays","xmldays","minprog")}</div>
            <p>Set days to keep to 0 for programmes starting now or later (excludes shows already on air), or 1 to keep listings from midnight today.</p>
            <div class="safeChecks">
            {Toggle("repeatpruneml","Remove repeat history for inactive match lists",false)}
            {Toggle("mergedoubles","Merge double episodes",S.On("guide.action.name"))}
            {Toggle("dcredits","Append missing credits to programme descriptions",true)}
            </div></div></section>
            <section class="pad">{GuideHelp("advanced")}<details id="safeAdvanced"><summary>Advanced settings</summary>
            <div class="advancedOptions">
            <label><input name="warnOverlapEnabled" type="checkbox" value="1" {Checked(S.On("guide.warn.overlap"))}> Warn when EPG items overlap</label>
            <label>Programme search URL <input type="text" name="searchURL" value="{H(S.Get("guide.search.url"))}"></label>
            </div>
            <div class="safeGrid">
            <label>Global guide adjustment (minutes)<input required type="number" min="-1439" max="1439" name="cfg_tzoffset" value="{SafeMinutes(Value("tzoffset"))}"><small>TVSP uses Windows local time. Adjust only if listings are incorrect.</small></label>
            {Numbers("mround","mindur","maxdur")}</div>
            {GuideHelp("repair")}<details><summary>Gap and overlap repair</summary>
            <div class="safeGrid">{Numbers("repmaxgapmin","repmaxgappct","repmaxolapmin","repmaxolappct","remmaxolappct","remmaxoltmpct")}</div></details>
            {GuideHelp("reference")}<details><summary>Time correction using reference programmes</summary>
            <div class="safeGrid">{Rule("tzdetect","Reference programmes (title::time::channel)")}{Numbers("tzdetectlowerlimit","tzdetectupperlimit","tzlookaheadmaximum")}</div></details>
            </details></section>
            <section class="pad">{GuideHelp("rules")}<details><summary>Programme rules and channel pairs</summary>
            <div class="safeGrid">{Rule("exclude","Exclude programmes")}{Rule("repeatexclude","Exclude from repeat detection")}
            {Rule("prereplace","Replacements before merging")}{Rule("postreplace","Replacements after merging")}
            {Rule("overrunners","Programmes that often overrun")}{Rule("channelpairs","Fill empty channels from another channel")}</div></details></section>
            <section class="pad">{GuideHelp("history")}<details><summary>Repeat history · {repeats} saved entries</summary>
            <p>Recorded titles and episode subtitles mark repeats. Files and folders add unique episodes when you save.</p>
            <div class="safeGrid">
            <label>Add capture XML files (up to 500, 16 MB total)<input type="file" name="captureXml" accept=".xml" multiple></label>
            <div>Scan capture XML folder and subfolders
            <div class="flex folderChoice"><button type="button" id="chooseRecordingFolder">Choose folder…</button>
            <input type="file" id="recordingFolder" webkitdirectory multiple hidden>
            <span id="folderName"></span></div>
            <small>Only episode keys are sent to TVSP.</small>
            <div id="folderStatus" role="status"></div></div></div>
            <div class="safeGrid"><label>Replace history from repeatlist.txt<input type="file" name="history" accept=".txt"></label>
            {(repeats>0?$"<div class='flex'><button type='button' id='viewRepeats' aria-haspopup='dialog'>View repeat list</button><a id='exportRepeats' href='{SafeRoute}&amp;history=1' download>Export repeatlist.txt</a></div>":"")}</div>
            <label><input type="checkbox" name="clearHistory"> Clear existing history before import</label></details></section>
            <section class="dataList" id="safeDestinations">{GuideHelp("dest")}{Band("source","Destinations")}
            <div class="pad bar"><span>Save copies of the finished guide when the guide reloads. Leave empty for TVSP only.</span>
            <button type="button" id="addDestination">+ Add destination</button></div>
            <div class="scroll"><table class="standardTable"><thead><tr><th>XMLTV file</th><th>Overwrite</th><th>Actions</th></tr></thead>
            <tbody id="outputRows">{string.Concat(profile.Elements("output").Select((x,i)=>OutputRow(i.ToString(),x.Value,(bool?)x.Attribute("replace")==true)))}</tbody></table></div>
            <template id="outputTemplate">{OutputRow("INDEX")}</template>
            <div class="pad" role="status" id="pathStatus">Files are read before writing. To write back to a source file, enable replacement for that path. Preview and Save configuration do not write files.</div></section>
            <div class="formFooter">{(S.On("security.captcha")?Challenge("epg-sourceSettings"):"")}
            <a href="{SafeRoute}">Discard changes</a><input type="submit" class="primary" value="Save configuration"></div>
            </form>
            <dialog id="repeatViewer" aria-labelledby="repeatHeading">
            <div class="repeatBar"><h2 id="repeatHeading">Repeat history</h2><button type="button" id="repeatClose">Close</button></div>
            <small>Saved matching keys may omit spaces and punctuation. Save imports first to see changes here.</small>
            <input id="repeatQuery" type="search" aria-label="Search repeat history" placeholder="Search title or episode subtitle" autofocus>
            <div class="repeatScroll"><table aria-label="Saved repeat entries"><thead><tr><th>Title key</th><th>Episode subtitle key</th></tr></thead>
            <tbody id="repeatRows"></tbody></table></div>
            <div class="repeatBar"><span id="repeatStatus" role="status"></span>
            <div class="flex"><button type="button" id="repeatPrev">Previous</button><button type="button" id="repeatNext">Next</button></div></div>
            </dialog></div>
            """;
        return Screen("EPG Sources",body,SafeAssets+ScanAssets);
    }

    const string SafeAssets="""
        <style>
        #repeatViewer{margin:auto;box-sizing:border-box;width:min(860px,94vw);padding:20px;border:1px solid var(--line);border-radius:12px;background:var(--paper);color:var(--ink)}
        #repeatViewer::backdrop{background:#10234266}
        #repeatViewer .repeatBar{display:flex;align-items:center;justify-content:space-between;gap:8px;flex-wrap:wrap}
        #repeatViewer h2{margin:0}
        #repeatViewer small{display:block;margin-top:8px}
        #repeatViewer #repeatQuery{box-sizing:border-box;width:100%;max-width:none;margin:14px 0}
        #repeatViewer .repeatScroll{max-height:50vh;overflow:auto;margin-bottom:14px}
        #repeatViewer table{width:100%;table-layout:fixed;border-spacing:0}
        #repeatViewer :is(th,td){padding:8px 12px;text-align:left;overflow-wrap:anywhere;border-bottom:1px solid var(--line)}
        #repeatViewer th{position:sticky;top:0;background:var(--paper);color:var(--ink)}
        #safeAdvanced .advancedOptions{display:grid;gap:16px;margin-top:18px}
        #safeAdvanced .advancedOptions label{display:flex;align-items:center;gap:8px;flex-wrap:wrap}
        #safeAdvanced input[name=searchURL]{flex:1 1 320px;max-width:640px}
        #safeAdvanced>.safeGrid{align-items:start;border-top:1px solid var(--line);padding-top:16px}
        #safeAdvanced small{font-weight:400;line-height:1.4}
        #safeSetup .folderChoice{margin-block:6px;overflow-wrap:anywhere}
        #safeSetup section,#safeAdvanced{position:relative}
        #safeSetup summary:has(.guideHelp){position:relative;padding-right:48px;min-height:42px;box-sizing:border-box}
        #safeSetup summary>.guideHelp{position:absolute;right:0;top:50%;transform:translateY(-50%)}
        #safeSetup .band:has(.guideHelp){flex-wrap:nowrap}
        #safeSetup .guideHelpText{margin:auto;padding:22px;width:min(520px,88vw);max-height:80vh;overflow:auto;background:var(--paper);color:var(--ink);border:1px solid var(--line);border-radius:12px;line-height:1.5}
        #safeSetup .guideHelpText::backdrop{background:#10234266}
        #safeSetup .guideHelpText button{float:right}
        #safeSetup .guideHelpText h3{margin:4px 0 20px}
        #safeSetup .safeChecks{display:grid;gap:10px;margin-top:14px}
        #safeSetup .safeChecks label{display:flex;align-items:center;gap:8px}
        #safeSetup details details{margin-top:16px}
        #safeSetup .safeGrid{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,235px),1fr));gap:14px}
        #safeSetup details .safeGrid{margin-top:16px;grid-template-columns:repeat(auto-fit,minmax(min(100%,380px),1fr))}
        #safeSetup .safeGrid label,#safeSetup td details label{display:grid;gap:5px}
        #safeSetup td details label{margin-top:10px}
        #safeSetup td details label:has([type=checkbox]){display:block}
        #safeSetup td{vertical-align:top}
        #safeSetup summary{cursor:pointer;color:var(--accent);font-weight:600}
        #safeSetup td summary{font-size:13px}
        #safeSetup .standardTable th{white-space:nowrap;overflow-wrap:normal}
        #safeSetup .standardTable th:first-child{width:76px}
        #safeSetup .standardTable th:nth-child(2){width:auto}
        #safeSetup .standardTable th:last-child{width:202px}
        #safeSetup td:nth-child(2){min-width:245px}
        #safeSetup td:nth-child(4){width:23%}
        #safeSetup td:nth-child(3){width:165px}
        #safeSetup td summary{margin-top:3px}
        #safeSetup .standardTable td{padding-block:8px}
        #safeSetup .standardTable td details{margin:0;padding:0}
        #safeSetup td select{max-width:100%}
        #safeSetup td input[type=number]{width:92px}
        #safeSetup input,#safeSetup textarea{min-width:0;max-width:100%}
        #safeSetup td input[type=text],#safeSetup textarea{width:100%}
        #safeSetup textarea{font:14px monospace;background:var(--paper);color:var(--ink);border:1px solid var(--line);padding:8px;border-radius:6px}
        #safeSetup button{white-space:nowrap}
        #safeSetup td:last-child{white-space:nowrap}
        #safeSetup [hidden]{display:none!important}
        #safeSetup #safeDestinations th:first-child{width:auto}
        #safeSetup #safeDestinations th:nth-child(2){width:260px}
        #safeSetup #safeDestinations th:last-child{width:128px}
        #safeSetup #safeDestinations input[type=text],#safeSetup .filePath input{flex:1;min-width:165px}
        #scheduleFields input[type=number]{width:78px}
        #safeSetup .filePath{display:grid;grid-template-columns:minmax(0,1fr) auto auto;align-items:center;gap:8px;margin-top:10px}
        #safeSetup .pickerStatus{grid-column:1/-1}
        #safeSetup .sourceFields{display:grid;grid-template-columns:1fr 2fr;gap:12px}
        #safeSetup .sourceActions{display:flex;justify-content:flex-end;gap:4px}
        #safeSetup .sourceActions button{display:grid;place-items:center;min-width:32px;min-height:32px;padding:3px;background:transparent;box-shadow:none;border:0}
        #safeSetup .sourceActions button:hover{background:var(--line)}
        #safeSetup .sourceActions button:disabled{opacity:.35}
        #safeSetup .sourceActions img{pointer-events:none}
        #safeRows tr.inactive .sourceLabel{opacity:.55;text-decoration:line-through}
        #safeSetup table:has(#safeRows){display:block;min-width:840px}
        #safeSetup table:has(#safeRows) :is(thead,tbody){display:block}
        #safeSetup table:has(#safeRows) tr{display:grid;grid-template-columns:90px minmax(190px,1fr) 155px minmax(180px,24%) 220px;align-items:start}
        #safeSetup table:has(#safeRows) :is(th,td){width:auto;min-width:0;height:100%;box-sizing:border-box}
        #safeSetup #safeRows td:has(.sourceEditor[open]){display:contents}
        #safeSetup #safeRows td:has(.sourceEditor[open]) strong{padding:10px 14px}
        #safeSetup #safeRows .sourceEditor[open]{grid-column:1/-1;grid-row:2;padding:0 16px 16px}
        #safeSetup #safeRows .sourceEditor input:not([type=number]),#safeSetup #safeRows .inputKind{width:100%;max-width:none}
        #safeSetup .formFooter{justify-content:flex-end;margin:16px 0;border-radius:12px;flex-wrap:wrap}
        </style>
        <script>
        document.addEventListener('DOMContentLoaded',()=>{
          // Keep the popup outside the disclosure. Only the trigger belongs in its heading.
          for(const button of document.querySelectorAll('#safeSetup .guideHelp')){
            const next=button.nextElementSibling.nextElementSibling
            const heading=next.matches('details')?next.querySelector(':scope > summary'):next
            heading.append(button)
          }
          const edit=document.getElementById('safeEdit'), folder=document.getElementById('recordingFolder')
          const status=document.getElementById('folderStatus'), save=edit.querySelector('input[type=submit]')
          let historyFile=null
          edit.addEventListener('formdata',e=>{if(historyFile)e.formData.set('folderHistory',historyFile)})
          const viewRepeats=document.getElementById('viewRepeats')
          if(viewRepeats){
            const dialog=document.getElementById('repeatViewer'), query=document.getElementById('repeatQuery')
            const body=document.getElementById('repeatRows'), info=document.getElementById('repeatStatus')
            const prev=document.getElementById('repeatPrev'), next=document.getElementById('repeatNext')
            const pageSize=100, normalize=s=>s.toLowerCase().replace(/[\s._-]+/g,'')
            let entries=[], matches=[], start=0, request
            function render(){
              body.replaceChildren()
              for(const key of matches.slice(start,start+pageSize)){
                const row=body.insertRow(), split=key.indexOf('#')
                row.insertCell().textContent=split<0?key:key.slice(0,split)
                row.insertCell().textContent=split<0?'':key.slice(split+1)
              }
              dialog.querySelector('.repeatScroll').scrollTop=0
              prev.disabled=start===0
              next.disabled=start+pageSize>=matches.length
              info.textContent=matches.length
                ?(start+1)+'–'+Math.min(start+pageSize,matches.length)+' of '+matches.length
                :entries.length?'No matching entries':'No saved entries'
            }
            function filter(){
              const term=normalize(query.value)
              matches=term?entries.filter(key=>normalize(key).includes(term)):entries
              start=0
              render()
            }
            query.oninput=filter
            prev.onclick=()=>{start-=pageSize;render()}
            next.onclick=()=>{start+=pageSize;render()}
            document.getElementById('repeatClose').onclick=()=>dialog.close()
            dialog.onkeydown=event=>{
              if(event.key==='Escape'){event.preventDefault();dialog.close()}
            }
            dialog.onclose=()=>{
              if(dialog.open)return
              request?.abort()
              entries=[];matches=[];body.replaceChildren()
            }
            viewRepeats.onclick=async()=>{
              request?.abort()
              body.replaceChildren()
              const current=request=new AbortController()
              query.value=''
              prev.disabled=next.disabled=query.disabled=true
              info.textContent='Loading saved entries…'
              dialog.showModal()
              try{
                const response=await fetch(document.getElementById('exportRepeats').href,{cache:'no-store',signal:current.signal})
                if(!response.ok||!response.headers.get('content-type')?.startsWith('text/plain'))throw Error()
                const data=await response.text()
                if(current.signal.aborted)return
                entries=data.split(/\r?\n/).filter(Boolean)
                filter()
                query.disabled=false
                query.focus()
              }catch{
                if(!current.signal.aborted)info.textContent='Could not load repeat history. Close and try again.'
              }
            }
          }
          const chooseFolder=document.getElementById('chooseRecordingFolder')
          chooseFolder.onclick=()=>folder.click()
          folder.onchange=async()=>{
            document.getElementById('folderName').textContent=folder.files[0]?.webkitRelativePath.split('/')[0]||''
            const files=Array.from(folder.files).filter(f=>/\.xml$/i.test(f.name))
            historyFile=null
            const keys=new Set()
            let skipped=0,done=0
            chooseFolder.disabled=save.disabled=folder.disabled=true
            try{
              for(const f of files){
                if(done++%25===0)status.textContent='Scanning '+done+' of '+files.length+' XML files…'
                try{
                  if(f.size>1048576)throw Error()
                  const bytes=await f.arrayBuffer()
                  const enc=new TextDecoder().decode(bytes.slice(0,180)).match(/encoding\s*=\s*["']([^"']+)/i)
                  const xml=new TextDecoder(enc?enc[1]:'utf-8').decode(bytes)
                  if(/<!DOCTYPE/i.test(xml))throw Error()
                  const doc=new DOMParser().parseFromString(xml,'application/xml')
                  if(doc.documentElement.localName!=='capture'||doc.querySelector('parsererror'))throw Error()
                  const field=n=>(doc.querySelector(n)?.textContent||'').toLowerCase()
                  const title=field('epg_title').replace(/[^a-z0-9&+]/g,'')
                  const parts=field('epg_subtitle').replace(/[^a-z0-9&+/]/g,'').split('/').filter(Boolean)
                  if(!title||!parts.length||parts.length>100||title.length+parts.join('').length>4095)throw Error()
                  keys.add(title+'#'+parts.join(''))
                  if(parts.length>1&&!parts.some(x=>/^\d+$/.test(x)))for(const part of parts)keys.add(title+'#'+part)
                }catch{skipped++}
              }
              if(keys.size)historyFile=new File(['\uFEFF',Array.from(keys).join('\n')],'folder.txt',{type:'text/plain'})
              status.textContent=files.length+' XML files · '+keys.size+' unique episode keys · '+skipped+' skipped. Save configuration to add these entries.'
            }finally{chooseFolder.disabled=save.disabled=folder.disabled=false}
          }
          let changed=false
          const outputs=document.getElementById('outputRows'), addDest=document.getElementById('addDestination')
          let nextDest=outputs.children.length
          addDest.onclick=()=>{
            changed=true
            const row=document.getElementById('outputTemplate').content.firstElementChild.cloneNode(true)
            for(const el of row.querySelectorAll('[name]'))el.name=el.name.replace('INDEX',nextDest)
            row.querySelector('[name=destination]').value=nextDest++
            outputs.append(row)
            row.querySelector('input[type=text]').focus()
            addDest.disabled=outputs.children.length>=32;refresh()
          }
          edit.addEventListener('click',async e=>{
            if(e.target.hasAttribute('data-delete')){changed=true;e.target.closest('tr').remove();addDest.disabled=false;refresh()}
            if(!e.target.hasAttribute('data-pick'))return
            try{
              const response=await fetch(e.target.dataset.pick==='folder'?'/xmltv-folder':'/xmltv-file',{method:'POST'})
              const result=await response.json()
              if(!result.available)throw Error()
              if(result.path){
                const group=e.target.closest('.filePath')
                if(group){
                  group.querySelector('input').value=result.path
                  group.querySelector('input').dispatchEvent(new Event('input',{bubbles:true}))
                  group.querySelector('.pickerStatus').textContent='Save configuration to apply.'
                }else e.target.previousElementSibling.value=result.path
              }
            }catch{document.getElementById('pathStatus').textContent='Start the TVSP tray or enter a full path manually.'}
          })
          const rows=document.getElementById('safeRows'), template=document.getElementById('safeTemplate')
          let index=rows.children.length
          edit.addEventListener('input',()=>{changed=true})
          function inputType(row){
            const kind=row.querySelector('.inputKind').value, file=kind==='file', broadcast=kind==='broadcast'
            const name=row.querySelector('[aria-label="Source name"]')
            if(file&&!name.value)name.value='Local guide '+(Number(row.querySelector('[name=row]').value)+1)
            for(const [selector,visible] of [['.filePath',file],['.timing',kind==='web'],['.feedUrl',kind==='web'],['.externalName',!broadcast],['td:nth-child(4) details',!broadcast]]){
              const group=row.querySelector(selector)
              group.hidden=!visible
              for(const input of group.querySelectorAll('input'))input.disabled=!visible
            }
            row.querySelector('.automatic').hidden=!broadcast
            row.querySelector('.filePath input').required=file
            const summary=row.querySelector('.sourceEditor summary')
            summary.textContent=broadcast?'Broadcast':(file?'File or folder':'Web or upload')+' · '+row.dataset.mapping
          }
          function setup(row){
            row.dataset.mapping=row.querySelector('.sourceEditor summary').textContent.split(' · ').pop()
            inputType(row)
          }
          for(const row of rows.children)setup(row)
          edit.addEventListener('change',e=>{
            if(e.target.matches('.inputKind'))inputType(e.target.closest('tr'))
            refresh()
          })
          edit.addEventListener('input',e=>{
            if(e.target.closest('#safeRows')||e.target.name==='cfg_location'){
              for(const row of rows.children)if(row.contains(e.target)||e.target.name==='cfg_location')row.dataset.saved='0'
              refresh()
            }
          })
          function refresh(){
            const count=rows.children.length
            rows.closest('section').querySelector('h2').lastChild.textContent='Sources · '+count
            document.getElementById('safeAdd').disabled=count>=64
            let local=0,broadcasts=0
            for(const [i,row] of Array.from(rows.children).entries()){
              const enabled=row.querySelector('.enabled').value==='1',kind=row.querySelector('.inputKind').value
              if(enabled&&kind==='file')local++
              const name=row.querySelector('[aria-label="Source name"]').value
              row.querySelector('.sourceLabel').textContent=kind==='broadcast'?'EPG from Broadcast'+(++broadcasts===1?'':' #'+broadcasts):name.toLowerCase()==='xmltv.net'?'XMLTV.net':name||'New source'
              row.querySelector('.position').textContent=i+1
              row.querySelector('[data-do=up]').disabled=i===0
              row.querySelector('[data-do=down]').disabled=i===count-1
              row.classList.toggle('inactive',!enabled)
              const toggle=row.querySelector('[data-do=toggle]'),run=row.querySelector('[data-do=run]')
              toggle.title=enabled?'Disable':'Enable'
              toggle.setAttribute('aria-label',toggle.title)
              toggle.firstElementChild.src='/images/'+(enabled?'tick':'stop')+'.png'
              run.disabled=!enabled||row.dataset.saved!=='1'
              run.title=!enabled?'Source disabled':run.disabled?'Save configuration before running':'Run Now'
            }
            document.getElementById('watchOption').hidden=!local
            document.getElementById('directOption').hidden=!(count===1&&local===1&&!outputs.children.length&&!edit.elements.cfg_tzdetect.value.trim()&&!edit.elements.cfg_channelpairs.value.trim())
            edit.querySelector('[name=scheduleImportEnabled]').disabled=local>0&&edit.querySelector('[name="guide.watch"]').checked
          }
          document.getElementById('safeAdd').onclick=()=>{
            changed=true
            const row=template.content.firstElementChild.cloneNode(true)
            for(const el of row.querySelectorAll('[name]'))el.name=el.name.replace('INDEX',index)
            row.querySelector('[name=row]').value=index++
            row.querySelector('details').open=true
            rows.append(row);setup(row);refresh();row.querySelector('.inputKind').focus()
          }
          rows.onclick=e=>{
            const op=e.target.closest('[data-do]')?.dataset.do,row=e.target.closest('tr')
            if(op && op!=='run')changed=true
            if(op==='up')rows.insertBefore(row,row.previousElementSibling)
            if(op==='down')rows.insertBefore(row.nextElementSibling,row)
            if(op==='remove')row.remove()
            if(op==='toggle'){
              const flag=row.querySelector('.enabled')
              flag.value=flag.value==='1'?'0':'1'
              row.dataset.saved='0'
            }
            if(op==='run'){
              if(changed&&!confirm('Leave this page and run the saved source? Unsaved changes will be lost.'))return
              const form=document.getElementById('sourceRun')
              form.elements.namedItem('source').value=row.dataset.source
              if(row.dataset.operation==='preview'){
                location.assign(form.action+'?source='+encodeURIComponent(row.dataset.source))
              }else{
                form.action=form.action.split('?')[0]+'?action='+row.dataset.operation
                form.requestSubmit()
                return
              }
            }
            if(op)refresh()
          }
          refresh()
        })
        </script>
        """;
}
