using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Globalization;

sealed partial class Classic
{
    static async Task<byte[]> SourceFiles(IReadOnlyList<IFormFile> files,CancellationToken ct)
    {
        if(files.Count>64 || files.Sum(f=>f.Length)>FeedLimit)
            throw new InvalidDataException("Select at most 64 files totalling up to 64 MB.");
        var tv=new XElement("tv");
        int total=0;
        foreach(var file in files)
        {
            using var input=file.OpenReadStream();
            var bytes=await FeedBytes(input,ct);
            if(files.Count==1)return bytes;
            total+=bytes.Length;
            if(total>FeedLimit)throw new InvalidDataException("Combined XML exceeds 64 MB.");
            using var reader=XmlReader.Create(new MemoryStream(bytes),new XmlReaderSettings{
                DtdProcessing=DtdProcessing.Ignore,XmlResolver=null,MaxCharactersInDocument=FeedLimit});
            var root=XElement.Load(reader);
            if(root.Name!="tv")throw new InvalidDataException("Expected XMLTV in each broadcast file.");
            tv.Add(root.Elements().Where(x=>x.Name=="channel"||x.Name=="programme"));
        }
        var result=Encoding.UTF8.GetBytes(tv.ToString(SaveOptions.DisableFormatting));
        if(result.Length>FeedLimit)throw new InvalidDataException("Combined XML exceeds 64 MB.");
        return result;
    }

    sealed record Listing(Show Item,XElement Xml,string Source,bool Match,int Priority);
    static bool PreferListing(string method,Listing? old,Listing next)
    {
        if(old==null)return next.Match || !method.Equals("Match",StringComparison.OrdinalIgnoreCase);
        if(next.Match!=old.Match)return next.Match;
        int subtitle=next.Item.Subtitle.Length.CompareTo(old.Item.Subtitle.Length);
        bool longer=next.Item.Description.Length>old.Item.Description.Length;
        return method.ToLowerInvariant() switch {
            "subtitle"=>subtitle>0 || (subtitle==0 && longer),
            "description"=>longer,
            _=>false
        };
    }
    static string EpisodeKey(string value)=>Regex.Replace(value,"[^A-Za-z0-9&+]","").ToLowerInvariant();
    static string GuideTitle(string title)=>CultureInfo.CurrentCulture.TextInfo.ToTitleCase(title.ToLowerInvariant());
    static string GuideDate(DateTimeOffset time)=>time.UtcDateTime.ToString("yyyyMMddHHmmss",CultureInfo.InvariantCulture)+" +0000";

    static IEnumerable<string[]> GuideRows(XElement config,string key)=>
        ((string?)config.Element(key)??"").Split(";;",StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)
            .Select(line=>line.Split("::",StringSplitOptions.TrimEntries));
    static List<(Regex title,int minute,string channel)> GuideReferences(XElement config)
    {
        var rules=new List<(Regex,int,string)>();
        foreach(var f in GuideRows(config,"tzdetect"))
        {
            if(f.Length!=3 || f.Any(string.IsNullOrEmpty) || !TimeOnly.TryParseExact(f[1],"HHmm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var time))
                throw new InvalidDataException("Use title::HHmm::EPG channel for each reference programme.");
            try { rules.Add((new Regex(f[0],RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(150)),time.Hour*60+time.Minute,f[2])); }
            catch(ArgumentException){throw new InvalidDataException("Invalid reference programme title pattern.");}
        }
        return rules;
    }
    static List<(string from,string to)> GuidePairs(XElement config)
    {
        var pairs=new List<(string,string)>();
        foreach(var f in GuideRows(config,"channelpairs"))
        {
            if(f.Length!=2 || f.Any(string.IsNullOrEmpty) || f[0].Equals(f[1],StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Use two different EPG names for a channel pair, for example Seven::Seven HD.");
            pairs.Add((f[0],f[1]));
        }
        return pairs;
    }

    sealed class MergeGuide(XElement config,XElement profile,State state,DateTimeOffset now)
    {
        readonly Dictionary<(string,long),Listing> slots=new();
        readonly HashSet<string> history=new(((string?)profile.Element("history")??"").Split('\n',StringSplitOptions.RemoveEmptyEntries),StringComparer.OrdinalIgnoreCase);
        readonly string[] matches=state.Matches.Concat(state.Criteria.Keys).Distinct().ToArray();
        public int Replaced,Filtered,Repaired,Repeats;
        int Number(string key)=>(int?)config.Element(key)??SafeNumbers.First(n=>n.key==key).initial;
        static Regex Pattern(string value)=>new(value,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(150));
        static Regex? Filter(string? raw)=>string.IsNullOrWhiteSpace(raw)?null:Pattern(raw.Trim());
        readonly Regex? exclude=Filter((string?)config.Element("exclude"));
        readonly Regex? repeatExclude=Filter((string?)config.Element("repeatexclude"));
        static (Regex rule,string replacement)[] Rules(string? value)=>(value??"")
            .Split(";;",StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
            .Select(s=>s.Split("::",2)).Where(a=>a.Length==2 && a[0]!="")
            .Select(a=>(Pattern(a[0]),a[1])).ToArray();
        readonly (Regex,string)[] before=Rules((string?)config.Element("prereplace"));
        readonly (Regex,string)[] after=Rules((string?)config.Element("postreplace"));
        static XElement Apply(XElement item,(Regex,string)[] rules)
        {
            if(rules.Length==0)return item;
            string raw=item.ToString(SaveOptions.DisableFormatting);
            foreach(var (pattern,value) in rules)
            {
                raw=pattern.Replace(raw,value);
                if(raw.Length>2097152)throw new InvalidDataException("Programme replacement too large.");
            }
            using var reader=XmlReader.Create(new StringReader(raw),new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null});
            var result=XDocument.Load(reader).Root!;
            if(result.Name!="programme" || string.IsNullOrWhiteSpace(result.Element("title")?.Value))
                throw new InvalidDataException("Check replacement rules. A programme lost its title.");
            return result;
        }

        // Compare mapped local wall times. A tie or a majority of on-time shows means no shift.
        int ReferenceShift(FeedData feed,Dictionary<string,FeedLink> links,int shift,int global,CancellationToken ct)
        {
            var refs=GuideReferences(config);
            if(refs.Count==0)return 0;
            var votes=new Dictionary<int,int>();
            var until=now.AddHours(Math.Min(Number("tzlookaheadmaximum"),8760));
            foreach(var show in feed.Shows)
            {
                ct.ThrowIfCancellationRequested();
                if(!links.TryGetValue(show.Id,out var link))continue;
                var start=show.Start.AddMinutes(FeedShift(link,shift,global));
                if(start<now || start>until)continue;
                var channel=EpgIdentity(state,link.Target);
                foreach(var rule in refs)
                {
                    if(!channel.Equals(rule.channel,StringComparison.OrdinalIgnoreCase) || !rule.title.IsMatch(show.Title))continue;
                    var local=start.LocalDateTime;
                    int delta=(rule.minute-local.Hour*60-local.Minute+2160)%1440-720;
                    if(Math.Abs(delta)>Number("tzdetectupperlimit"))continue;
                    if(Math.Abs(delta)<Number("tzdetectlowerlimit"))delta=0;
                    votes[delta]=votes.GetValueOrDefault(delta)+1;
                    break;
                }
            }
            var best=votes.OrderByDescending(x=>x.Value).FirstOrDefault();
            return best.Value>votes.Values.Sum()/2?best.Key:0;
        }

        void FillPairs(List<Listing> result,CancellationToken ct)
        {
            var pairs=GuidePairs(config);
            if(pairs.Count==0)return;
            var originals=result.ToLookup(x=>x.Item.Channel,StringComparer.OrdinalIgnoreCase);
            foreach(var (from,to) in pairs)
            {
                var target=EpgIdentity(state,to);
                var source=EpgIdentity(state,from);
                if(TunedChannel(state,target)=="" || target.Equals(source,StringComparison.OrdinalIgnoreCase))continue;
                var occupied=result.Where(x=>x.Item.Channel.Equals(target,StringComparison.OrdinalIgnoreCase)).OrderBy(x=>x.Item.Start).ToArray();
                int i=0;
                foreach(var entry in originals[source])
                {
                    ct.ThrowIfCancellationRequested();
                    while(i<occupied.Length && occupied[i].Item.End<=entry.Item.Start)i++;
                    if(i<occupied.Length && occupied[i].Item.Start<entry.Item.End)continue;
                    if(result.Count>=300000)throw new InvalidDataException("Channel pairs exceed 300,000 programmes.");
                    var xml=new XElement(entry.Xml);
                    xml.SetAttributeValue("channel",target);
                    result.Add(entry with {Item=entry.Item with {Channel=target},Xml=xml});
                }
            }
            result.Sort((a,b)=>a.Item.Start!=b.Item.Start?a.Item.Start.CompareTo(b.Item.Start):string.CompareOrdinal(a.Item.Channel,b.Item.Channel));
        }

        public void Add(string[] row,int priority,FeedData feed,CancellationToken ct)
        {
            var links=FeedLinks(profile,row[0]);
            if(!BroadcastFeed(row[0]) && links.Count==0)
            {
                foreach(var (id,label) in feed.Names)
                {
                    string target=state.Mapping.ContainsKey(id)?id:
                        state.Mapping.ContainsKey(label)||state.Channels.ContainsKey(label)?label:id;
                    if(TunedChannel(state,target)!="")links[id]=new(target,0);
                }
            }
            if(BroadcastFeed(row[0]))
            {
                links.Clear();
                foreach(var id in feed.Names.Keys)
                {
                    var suggested=ServiceSuggestion(state,row[0],id);
                    if(suggested!="")links[id]=new(suggested,0);
                }
            }
            var today=now.LocalDateTime.Date;
            int keep=Math.Min(Number("mindays"),36500);
            var earliest=keep==0?now.LocalDateTime:today.AddDays(1-keep);
            var latest=today.AddDays(Math.Min(Number("maxdays"),36500)+1);
            int min=Number("mindur"),max=Number("maxdur");
            long interval=TimeSpan.TicksPerMinute*(long)Number("mround");
            int shift=SafeMinutes(row[6]),global=SafeMinutes((string?)config.Element("tzoffset")??"");
            int correction=ReferenceShift(feed,links,shift,global,ct);
            foreach(var raw in feed.Shows)
            {
                ct.ThrowIfCancellationRequested();
                Filtered++;
                if(!links.TryGetValue(raw.Id,out var link))continue;
                string channel=EpgIdentity(state,link.Target);
                string tuned=TunedChannel(state,channel);
                if(tuned=="")continue;
                int offset=FeedShift(link,shift,global)+correction;
                var start=raw.Start.AddMinutes(offset);
                var end=raw.End.AddMinutes(offset);
                double duration=(end-start).TotalMinutes;
                if(end.LocalDateTime<=earliest || start.LocalDateTime>=latest || duration<min || duration>max)continue;
                var xml=Apply(raw.Programme!,before);
                string title=GuideTitle(xml.Element("title")!.Value.Trim());
                if(title=="" || exclude?.IsMatch(title)==true)continue;
                var item=new Show(channel,title,start,end,(string?)xml.Element("desc")??"",(string?)xml.Element("category")??"",(string?)xml.Element("sub-title")??"");
                bool match=matches.Any(name=>state.MatchesShow(name,item with {Channel=tuned}));
                var entry=new Listing(item,xml,SourceLabel(row[0]),match,priority);
                var key=(channel,interval==0?start.UtcTicks:(start.UtcTicks+interval/2)/interval);
                slots.TryGetValue(key,out var old);
                if(!PreferListing(row[4],old,entry))continue;
                if(old!=null)Replaced++;
                if(slots.Count>=300000)throw new InvalidDataException("Merged guide exceeds 300,000 programmes.");
                slots[key]=entry;
                Filtered--;
            }
        }

        public List<Listing> Finish(CancellationToken ct)
        {
            var result=new List<Listing>();
            var seen=new HashSet<string>(history,StringComparer.OrdinalIgnoreCase);
            bool credits=string.Equals((string?)config.Element("dcredits"),"true",StringComparison.OrdinalIgnoreCase);
            foreach(var group in slots.Values.GroupBy(x=>x.Item.Channel).OrderBy(g=>g.Key))
            {
                var line=new List<Listing>();
                foreach(var entry in group.OrderBy(x=>x.Item.Start))
                {
                    ct.ThrowIfCancellationRequested();
                    while(line.Count>0)
                    {
                        var prev=line[^1];
                        var a=prev.Item;
                        var b=entry.Item;
                        var diff=(b.Start-a.End).TotalMinutes;
                        if(diff==0)break;
                        var overlap=diff<0;
                        var delta=Math.Abs(diff);
                        var pct=delta*100/(a.End-a.Start).TotalMinutes;
                        var threshold=Number(overlap?"repmaxolapmin":"repmaxgapmin");
                        var limit=Number(overlap?"repmaxolappct":"repmaxgappct");
                        if(delta<=threshold && pct<=limit && b.Start>a.Start && (!overlap || b.End>a.End))
                        {
                            line[^1]=prev with { Item=a with {End=b.Start} };
                            Repaired++;
                            break;
                        }
                        if(!overlap)break;
                        bool wins=entry.Match!=prev.Match?entry.Match:entry.Priority<prev.Priority;
                        if(!wins)break;
                        line.RemoveAt(line.Count-1);
                        Filtered++;
                    }
                    if(line.Count>0 && line[^1].Item.End>entry.Item.Start){Filtered++;continue;}
                    line.Add(entry);
                }
                result.AddRange(line);
            }
            if(Number("mindays")==0 || LegacyClip(config))result.RemoveAll(e=>e.Item.Start<now);
            if((string?)config.Element("mergedoubles")=="True")
            {
                for(int i=result.Count-1;i>0;i--)
                {
                    var a=result[i-1];
                    var b=result[i];
                    if(a.Item.Channel!=b.Item.Channel || a.Item.End!=b.Item.Start || a.Item.Title!=b.Item.Title)continue;
                    var combined=a.Item with {End=b.Item.End,Subtitle=string.Join(" / ",new[]{a.Item.Subtitle,b.Item.Subtitle}.Where(t=>t!="")),
                        Description=(a.Item.Description+" "+b.Item.Description).Trim()};
                    if(combined.Subtitle!="")a.Xml.SetElementValue("sub-title",combined.Subtitle);
                    if(combined.Description!="")a.Xml.SetElementValue("desc",combined.Description);
                    result[i-1]=a with { Item=combined };
                    result.RemoveAt(i);
                }
            }
            result.Sort((a,b)=>a.Item.Start!=b.Item.Start?a.Item.Start.CompareTo(b.Item.Start):string.CompareOrdinal(a.Item.Channel,b.Item.Channel));
            foreach(var entry in result)
            {
                ct.ThrowIfCancellationRequested();
                var item=entry.Item;
                var xml=entry.Xml;
                xml.Element("title")!.Value=item.Title;
                string subtitle=EpisodeKey(item.Subtitle);
                if(subtitle!="" && repeatExclude?.IsMatch(subtitle)!=true && !seen.Add(EpisodeKey(item.Title)+"#"+subtitle)
                    && xml.Element("previously-shown")==null)
                {
                    xml.Add(new XElement("previously-shown"));
                    Repeats++;
                }
                if(credits)
                {
                    var people=string.Join(", ",xml.Elements("credits").Elements().Select(e=>e.Value.Trim()).Where(v=>v!="").Distinct());
                    if(people!="" && !item.Description.Contains(people,StringComparison.OrdinalIgnoreCase))
                        xml.SetElementValue("desc",(item.Description+" "+people).Trim());
                }
                var final=Apply(xml,after);
                if(final!=xml)xml.ReplaceNodes(final.Nodes());
                xml.SetAttributeValue("channel",item.Channel);
                xml.SetAttributeValue("start",GuideDate(item.Start));
                xml.SetAttributeValue("stop",GuideDate(item.End));
            }
            FillPairs(result,ct);
            return result;
        }
    }

    static MemoryStream WriteMerged(List<Listing> entries)
    {
        var channels=entries.Select(e=>e.Item.Channel).Distinct().Order().ToArray();
        var output=new MemoryStream();
        using(var writer=XmlWriter.Create(output,new XmlWriterSettings{Encoding=new UTF8Encoding(false)}))
        {
            writer.WriteStartElement("tv");
            writer.WriteAttributeString("generator-info-name","TV Scheduler Pro SafeXMLTV");
            foreach(var channel in channels)
                new XElement("channel",new XAttribute("id",channel),new XElement("display-name",channel)).WriteTo(writer);
            foreach(var entry in entries)entry.Xml.WriteTo(writer);
            writer.WriteEndElement();
        }
        output.Position=0;
        return output;
    }

    static XElement ReadSafeProfile(string directory)
    {
        lock(SafeGate)
        {
            var path=Path.Combine(directory,"safexmltv.xml");
            if(!File.Exists(path))throw new InvalidDataException("Save EPG Sources settings before importing.");
            return XElement.Load(path);
        }
    }

    static MemoryStream ReadyGuide(MergeGuide engine,CancellationToken ct)
    {
        var entries=engine.Finish(ct);
        if(!entries.Any(e=>e.Item.End>DateTimeOffset.Now))
            throw new InvalidDataException("The merge found no current or future programmes. Kept the previous guide.");
        return WriteMerged(entries);
    }

    internal static void SafeProcessFile(string directory,State state,MemoryStream buffer,CancellationToken ct)
    {
        var profile=ReadSafeProfile(directory);
        var config=profile.Element("safexmltv_config")??throw new InvalidDataException("Missing EPG Sources settings.");
        var now=DateTimeOffset.Now;
        var engine=new MergeGuide(config,profile,state,now);
        var data=ReadFeed(buffer.ToArray(),1,now,true);
        engine.Add(["","0","1","+All","SubTitle","Full","+0000","TTC"],0,data,ct);
        using var result=ReadyGuide(engine,ct);
        buffer.SetLength(0);
        result.CopyTo(buffer);
        buffer.Position=0;
    }

    internal static async Task<MemoryStream> SafeDownload(string directory,State state,CancellationToken ct,Recorder? recorder=null)
    {
        await FeedLock.WaitAsync(ct);
        try
        {
            var profile=ReadSafeProfile(directory);
            var config=profile.Element("safexmltv_config")??throw new InvalidDataException("Missing EPG Sources settings.");
            var rows=SafeCheck(config);
            string location=(string)config.Element("location")!;
            int days=(int?)config.Element("xmldays")??7,minimum=(int?)config.Element("minprog")??10;
            var engine=new MergeGuide(config,profile,state,DateTimeOffset.Now);
            long total=0;
            FeedData? broadcastData=null;
            bool scanned=false;
            for(int i=0;i<rows.Length;i++)
            {
                var row=rows[i];
                int attempts=int.Parse(row[2]);
                if(attempts==0)continue;
                string name=row[0],url=FeedAddress(profile,name,location),path=FeedCache(directory,location,name,url);
                FeedData? data=null;
                var local=LocalFeed(profile,name);
                if(BroadcastFeed(name) && scanned)
                {
                    if(broadcastData!=null)engine.Add(row,i,broadcastData,ct);
                    continue;
                }
                if(BroadcastFeed(name) && recorder!=null)
                {
                    scanned=true;
                    try
                    {
                        var bytes=await recorder.ScanGuide(state,ct);
                        data=ReadFeed(bytes,1,DateTimeOffset.UtcNow,true);
                        if(days>0)StoreFeed(path,bytes,1);
                        total+=bytes.Length;
                    }
                    catch(Exception ex) when(!ct.IsCancellationRequested && ex is IOException or InvalidDataException or OperationCanceledException or System.ComponentModel.Win32Exception)
                    {
                        if(days==0 || !File.Exists(path))continue;
                    }
                }
                else if(local!="")
                {
                    data=ReadLocal(local,true,out long size);
                    total+=size;
                }
                else if(!BroadcastFeed(name) && url!="")
                {
                    try
                    {
                        var bytes=await DownloadFeed(FeedUri(url),attempts,int.Parse(row[1]),ct);
                        data=ReadFeed(bytes,minimum,DateTimeOffset.UtcNow,true);
                        if(days>0)StoreFeed(path,bytes,minimum);
                        total+=bytes.Length;
                    }
                    catch(Exception ex) when(!ct.IsCancellationRequested && ex is HttpRequestException or IOException or InvalidDataException or XmlException or OperationCanceledException)
                    {
                        if(days==0 || !File.Exists(path))throw new InvalidDataException($"Refresh failed for {name}. Kept the previous guide.",ex);
                    }
                }
                if(data==null && days>0 && File.Exists(path))
                {
                    total+=new FileInfo(path).Length;
                    data=CachedFeed(path,days,minimum,true);
                }
                if(BroadcastFeed(name))broadcastData=data;
                if(data==null)continue;
                if(total>128L*1024*1024)throw new InvalidDataException("Combined XMLTV sources exceed 128 MB.");
                engine.Add(row,i,data,ct);
            }
            if((string?)ReadSafeProfile(directory).Attribute("revision")!=(string?)profile.Attribute("revision"))
                throw new InvalidDataException("EPG Sources settings changed during refresh. Try again.");
            var guide=ReadyGuide(engine,ct);
            ct.ThrowIfCancellationRequested();
            WriteOutputs(profile,guide);
            return guide;
        }
        catch(RegexMatchTimeoutException){throw new InvalidDataException("A SafeXMLTV rule timed out.");}
        finally { FeedLock.Release(); }
    }

    IResult MergedGuide(XElement profile,XElement config,string[][] rows,CancellationToken ct)
    {
        try
        {
            var engine=new MergeGuide(config,profile,S,DateTimeOffset.Now);
            string location=(string)config.Element("location")!;
            int days=(int?)config.Element("xmldays")??7, minimum=(int?)config.Element("minprog")??10;
            var reports=new List<(string Name,string Method,string Status)>();
            FeedData? broadcastPreview=null;
            long total=0;
            for(int i=0;i<rows.Length;i++)
            {
                var row=rows[i];
                var name=row[0];
                string status="Disabled";
                if(int.Parse(row[2])>0)
                {
                    var path=FeedCache(store.DataDirectory,location,name,FeedAddress(profile,name,location));
                    FeedData? data=null;
                    status=days==0?"Enable caching to merge":"Load this source first";
                    var local=LocalFeed(profile,name);
                    if(local!="")
                    {
                        data=ReadLocal(local,true,out long size);
                        total+=size;
                        if(total>128L*1024*1024)throw new InvalidDataException("Combined XMLTV sources exceed 128 MB.");
                        status="Local file";
                    }
                    else if(BroadcastFeed(name) && broadcastPreview!=null)data=broadcastPreview;
                    else if(days>0 && File.Exists(path))
                    {
                        total+=new FileInfo(path).Length;
                        if(total>128L*1024*1024)throw new InvalidDataException("Combined XMLTV sources exceed 128 MB.");
                        try { data=CachedFeed(path,days,minimum,true); }
                        catch(Exception ex) when(ex is InvalidDataException or IOException or UnauthorizedAccessException or XmlException)
                        { status="Expired or invalid. Reload this source."; }
                    }
                    if(data!=null)
                    {
                        if(BroadcastFeed(name))broadcastPreview=data;
                        engine.Add(row,i,data,ct);
                        status=$"{data.Shows.Count:N0} loaded";
                    }
                }
                reports.Add((SourceLabel(name),row[4],status));
            }
            var entries=engine.Finish(ct);
            var channels=entries.Select(e=>e.Item.Channel).Distinct().Order().ToArray();
            if(Action=="export" && entries.Count>0)
            {
                using var output=WriteMerged(entries);
                return Results.File(output.ToArray(),"application/xml","SafeXMLTV.xml");
            }
            var html=new StringBuilder($"""
                <div class="bar pageHeading"><h1>Merged guide</h1><div class="flex">
                {Tool(FeedRoute,"epg","Downloads and mapping")}{Tool(SafeRoute,"settings","EPG Sources")}</div></div>
                <section class="dataList">{Band("source","Source priority")}
                <div class="pad">This preview reads local files and cached listings. It leaves the live guide, Auto-Add and recordings unchanged. Missing or disabled feeds are skipped.</div>
                <div class="scroll"><table class="standardTable"><thead><tr><th>Source</th><th>Method</th><th>Input</th><th>In guide</th></tr></thead><tbody>
                """);
            for(int i=0;i<reports.Count;i++)
            {
                var r=reports[i];
                html.Append($"<tr><td>{i+1}. {H(r.Name)}</td><td>{H(r.Method)}</td><td>{H(r.Status)}</td><td>{entries.Count(x=>x.Priority==i):N0}</td></tr>");
            }
            html.Append($"""
                </tbody></table></div></section>
                <section class="dataList" id="mergedGuide">{Band("epg","Merged programmes")}
                <div class="pad bar"><span>{entries.Count:N0} programmes · {channels.Length} channels · {engine.Replaced} replacements · {engine.Filtered} skipped · {engine.Repaired} time repairs · {engine.Repeats} repeats marked</span>
                {(entries.Count==0?"Load sources and check channel mappings.":Tool(FeedRoute+"?action=export","epg","Download XMLTV","primary"))}</div>
                """);
            if(entries.Count>0)
            {
                int page=Math.Clamp(N("page"),0,(entries.Count-1)/100);
                html.Append("<div class='scroll'><table class='standardTable'><thead><tr><th>Start</th><th>Finish</th><th>Channel</th><th>Programme</th><th>Source</th></tr></thead><tbody>");
                int programmeIndex=0;
                foreach(var entry in entries.Skip(page*100).Take(100))
                {
                    string infoId=$"programme-{programmeIndex++}";
                    var item=entry.Item;
                    var xml=entry.Xml;
                    string repeat=xml.Element("previously-shown")!=null?" · Repeat":"";
                    string title=H(xml.Element("title")!.Value)+repeat;
                    html.Append($"""
                        <tr><td>{item.Start.LocalDateTime:dd MMM HH:mm}</td><td>{item.End.LocalDateTime:HH:mm}</td><td>{H(item.Channel)}</td>
                        <td><button type="button" class="programmeInfo" popovertarget="{infoId}">{title}</button>
                        <div popover id="{infoId}" class="infoDialog">
                          <button type="button" popovertarget="{infoId}" popovertargetaction="hide">Close</button>
                          <h3>{title}</h3>{H((string?)xml.Element("sub-title")??"")}<p>{H((string?)xml.Element("desc")??"")}</p>
                        </div></td><td>{H(entry.Source)}</td></tr>
                        """);
                }
                html.Append("</tbody></table></div><div class='pad bar'>");
                if(page>0)html.Append($"<a href='{FeedRoute}?action=merge&amp;page={page-1}'>Previous</a>");
                if(entries.Count>(page+1)*100)html.Append($"<a href='{FeedRoute}?action=merge&amp;page={page+1}'>Next</a>");
                html.Append("</div>");
            }
            return Html(Screen("Merged guide",html.Append("</section>").ToString(),""));
        }
        catch(RegexMatchTimeoutException){throw new InvalidDataException("A SafeXMLTV pattern took too long. Check the programme rules.");}
    }
}
