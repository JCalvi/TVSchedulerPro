using System.Globalization;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Text.RegularExpressions;

// A catalogue of capture folders. Discovery never adds files to Managed
// (automatic retention/deletion remains restricted to TVSP-owned recordings).
static class PvrCatalogue
{
    static readonly StringComparer Names=StringComparer.OrdinalIgnoreCase;
    static readonly HashSet<string> Media=new([".ts",".tp",".mpg",".mpeg",".dvr-ms",".m2ts",".mkv",".mp4",".avi",".rec",".pva",".mpv",".mpa"],Names);
    static readonly HashSet<string> Images=new([".jpg",".jpeg",".png",".webp"],Names);
    internal sealed record Entry(Guid Id,string Path,long Size,DateTime Modified,DateTime Created,PvrRecording Recording,Guid? OldId,FileAttributes Attributes);
    static readonly object Gate=new();
    static Entry[] cached=[];
    // Under Gate, retain media notifications until the next successful snapshot.
    static readonly HashSet<string> recheck=new(Names);
    static string cacheKey="";
    static bool dirty=true,metadataWasReset;
    // Store only the scalar fields used by the catalogue, not complete XML trees.
    internal sealed record SidecarData(long Size,DateTime Modified,DateTime Created,string Root,Dictionary<string,string> Fields);
    static Dictionary<string,SidecarData> sidecars=new(Names);
    static readonly HashSet<string> MetadataFields=new(StringComparer.Ordinal){
        "ws_fullfilename","filename","epg_title","ws_name","title","showtitle","epg_subtitle","tagline",
        "ws_channel","channel","studio","epg_description","plot","description","ws_start","start","epg_start",
        "ws_stop","stop","runtime","season","episode","thumb"};
    sealed class MetadataScan(Dictionary<string,SidecarData> previous)
    {
        internal readonly Dictionary<string,SidecarData> Previous=previous,Next=new(Names);
        internal int Parsed,Reused;
        internal double Milliseconds;
    }
    internal readonly record struct CacheTiming(bool Refresh,int Parsed,int Reused,double MetadataMs,double TotalMs,double WaitMs,
        double EnumerationMs=0,double DirectoryMs=0,double EligibilityMs=0,double OpenMs=0,double ArtworkMs=0,
        int Directories=0,int Files=0,int OpenChecks=0,int IdentitiesReused=0,string Reason="");
    // Directory and artwork checks are shared only within a single refresh.
    // Never reuse these checks for play/delete or across filesystem events.
    sealed class ScanIo(Entry[] previous,bool displayOnly=false)
    {
        internal readonly bool DisplayOnly=displayOnly;
        internal readonly Dictionary<string,Entry> Previous=previous.ToDictionary(e=>e.Path,Names);
        internal readonly Dictionary<string,bool> SafeDirs=new(Names),ArtworkFiles=new(Names);
        internal readonly HashSet<string> Visited=new(Names);
        internal double EnumerationMs,DirectoryMs,EligibilityMs,OpenMs,ArtworkMs;
        internal int Directories,Files,OpenChecks,IdentitiesReused;
        internal bool DirectorySafe(string path)
        {
            path=Path.TrimEndingDirectorySeparator(path);
            if(SafeDirs.TryGetValue(path,out bool cached))return cached;
            if(!State.Local(path)||!Path.IsPathFullyQualified(path))return false;
            try {return CheckDirectory(new DirectoryInfo(path));}
            catch(Exception e) when(Recoverable(e)){return false;}
        }
        bool CheckDirectory(DirectoryInfo dir)
        {
            string path=Path.TrimEndingDirectorySeparator(dir.FullName);
            if(SafeDirs.TryGetValue(path,out bool cached))return cached;
            long started=Stopwatch.GetTimestamp();
            bool safe=false;
            DirectoryInfo? parent=null;
            try
            {
                safe=dir.Exists&&(dir.Attributes&FileAttributes.ReparsePoint)==0;
                if(safe)parent=dir.Parent;
            }
            catch(Exception e) when(Recoverable(e)){safe=false;}
            finally {DirectoryMs+=Stopwatch.GetElapsedTime(started).TotalMilliseconds;}
            // Record each ancestor only once; exclude recursion from own timing.
            if(safe&&parent!=null)safe=CheckDirectory(parent);
            return SafeDirs[path]=safe;
        }
    }
    internal static void Invalidate(IEnumerable<string>? changedPaths=null,bool resetMetadata=false)
    {
        lock(Gate)
        {
            dirty=true;
            if(resetMetadata){sidecars.Clear();metadataWasReset=true;}
            else if(changedPaths!=null)
                foreach(var path in changedPaths)
                {
                    sidecars.Remove(path);
                    if(Media.Contains(Path.GetExtension(path)))recheck.Add(path);
                    // A directory may have been renamed or replaced.
                    if(!RelevantFile(path))
                    {
                        foreach(var entry in cached)if(Under(entry.Path,path))recheck.Add(entry.Path);
                        foreach(var key in sidecars.Keys.Where(k=>Under(k,path)).ToArray())sidecars.Remove(key);
                    }
                }
        }
    }
    internal static string Configuration(State s)=>string.Join("|",s.Paths)+":"+s.Get("capture_epnfo.path.details")+":"+s.Get("capture.path.details")+":"+s.Get("capture_art.path.details");
    internal static IEnumerable<string> WatchRoots(State s)=>Roots(s).Concat(new[]{s.Get("capture_epnfo.path.details"),s.Get("capture.path.details"),s.Get("capture_art.path.details")}.Where(State.Local).Select(Path.GetFullPath)).Distinct(Names);
    internal static bool RelevantFile(string path)=>Media.Contains(Path.GetExtension(path))||Images.Contains(Path.GetExtension(path))||Path.GetExtension(path).Equals(".nfo",StringComparison.OrdinalIgnoreCase)||Path.GetExtension(path).Equals(".xml",StringComparison.OrdinalIgnoreCase);
    internal static bool Writing(State s,string path)=>Media.Contains(Path.GetExtension(path))&&Active(s,path);
    static string Undated(string value)=>Regex.Replace(value,@"^\(\d{4}-\d{2}-\d{2} \d{2}[-.]\d{2}\)\s+","",RegexOptions.CultureInvariant).Trim();
    static DateTimeOffset? FilenameDate(string stem)
    {
        var m=Regex.Match(stem,@"^\((\d{4}-\d{2}-\d{2} \d{2}[-.]\d{2})\)\s+");
        return m.Success&&DateTime.TryParseExact(m.Groups[1].Value.Replace('.', '-'),"yyyy-MM-dd HH-mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var dt)?new DateTimeOffset(dt):null;
    }
    static bool SafeDirectory(string path)
    {
        if(!State.Local(path)||!System.IO.Path.IsPathFullyQualified(path))return false;
        for(DirectoryInfo? dir=new(path);dir!=null;dir=dir.Parent)
            if(!dir.Exists||(dir.Attributes&FileAttributes.ReparsePoint)!=0)return false;
        return true;
    }
    static string[] Roots(State s)=>s.Paths.Where(State.Local).Select(Path.GetFullPath).Distinct(Names).ToArray();
    static bool Under(string file,string root)=>file.StartsWith(
        Path.TrimEndingDirectorySeparator(root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
    static bool SafeFile(FileInfo file,ScanIo? io=null)=>file.Exists&&(file.Attributes&FileAttributes.ReparsePoint)==0&&
        (io==null?SafeDirectory(file.DirectoryName!):io.DirectorySafe(file.DirectoryName!));
    static bool Recoverable(Exception e)=>e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException;
    static IEnumerable<FileInfo> Files(DirectoryInfo dir,ScanIo io)
    {
        if(!io.Visited.Add(Path.TrimEndingDirectorySeparator(dir.FullName))||!io.DirectorySafe(dir.FullName))yield break;
        FileSystemInfo[] children=[];
        long started=Stopwatch.GetTimestamp();
        try
        {
            // One enumeration provides both files and subdirectories with their attributes.
            children=dir.GetFileSystemInfos();
            io.Directories++;
        }
        catch(Exception e) when(Recoverable(e)){}
        finally {io.EnumerationMs+=Stopwatch.GetElapsedTime(started).TotalMilliseconds;}
        foreach(var item in children)
            if(item is FileInfo f){io.Files++;yield return f;}
        foreach(var item in children)
            if(item is DirectoryInfo d)
                foreach(var f in Files(d,io))yield return f;
    }
    static Guid Identity(string path)=>new(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant()))[..16]);
    static bool Active(State s,string path)=>s.Jobs.Any(j=>j.Pending&&Names.Equals(j.File,path));
    static Dictionary<string,string>? ReadXml(string path,string root,MetadataScan? scan,ScanIo io)
    {
        if(path=="")return null;
        long started=Stopwatch.GetTimestamp();
        try
        {
            var f=new FileInfo(path);
            if(!SafeFile(f,io)||f.Length is <=0 or >4194304)return null;
            var key=f.FullName;
            var size=f.Length;
            var modified=f.LastWriteTimeUtc;
            var created=f.CreationTimeUtc;
            if(scan!=null &&
                (scan.Next.TryGetValue(key,out var cached)||scan.Previous.TryGetValue(key,out cached)) &&
                cached.Root==root && cached.Size==size && cached.Modified==modified && cached.Created==created)
            {
                scan.Next[key]=cached;
                scan.Reused++;
                return cached.Fields;
            }
            using var file=f.OpenRead();
            using var reader=XmlReader.Create(file,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=4194304});
            var xml=XElement.Load(reader);
            if(xml.Name!=root)return null;
            var fields=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var element in xml.Elements())
                if(element.Name.NamespaceName==""&&MetadataFields.Contains(element.Name.LocalName))
                    fields.TryAdd(element.Name.LocalName,element.Value.Trim());
            if(scan!=null)
            {
                scan.Parsed++;
                scan.Next[key]=new(size,modified,created,root,fields);
            }
            return fields;
        }
        catch(Exception e) when(Recoverable(e)||e is XmlException){return null;}
        finally {if(scan!=null)scan.Milliseconds+=Stopwatch.GetElapsedTime(started).TotalMilliseconds;}
    }
    static string Value(Dictionary<string,string>? e,string name)=>e?.GetValueOrDefault(name)??"";
    static string First(params string[] values)=>values.FirstOrDefault(x=>!string.IsNullOrWhiteSpace(x))??"";
    static string Sidecar(State s,FileInfo file,string option,string name)
    {
        var folder=s.Get(option,"none");
        if(Names.Equals(folder,"same"))folder=file.DirectoryName!;
        return State.Local(folder)?Path.Combine(folder,name):"";
    }
    static int Number(Dictionary<string,string>? e,string name,int fallback=-1)
        =>int.TryParse(Value(e,name),NumberStyles.Integer,CultureInfo.InvariantCulture,out int n)&&n>=0?n:fallback;
    static DateTimeOffset? Date(string text)=>DateTimeOffset.TryParse(text,CultureInfo.InvariantCulture,DateTimeStyles.AssumeLocal,out var t)?t:null;
    static string Artwork(string[] allowed,string nfoPath,string value,ScanIo io)
    {
        if(value==""||nfoPath=="")return "";
        long started=Stopwatch.GetTimestamp();
        try
        {
            if(Path.IsPathRooted(value)&&!State.Local(value))return "";
            var file=new FileInfo(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(nfoPath)!,value)));
            if(!Images.Contains(file.Extension)||!allowed.Any(r=>Under(file.FullName,r)))return "";
            if(!io.ArtworkFiles.TryGetValue(file.FullName,out bool safe))
                io.ArtworkFiles[file.FullName]=safe=SafeFile(file,io);
            return safe?file.FullName:"";
        }
        catch(Exception e) when(Recoverable(e)){return "";}
        finally {io.ArtworkMs+=Stopwatch.GetElapsedTime(started).TotalMilliseconds;}
    }
    static bool Eligible(State s,FileInfo f,string[] roots,HashSet<string>? active=null,ILookup<string,SavedFile>? managed=null,ScanIo? io=null,Entry? previous=null)
    {
        long started=Stopwatch.GetTimestamp();
        try
        {
            if(!Media.Contains(f.Extension)||!roots.Any(r=>Under(f.FullName,r))||(active?.Contains(f.FullName)??Active(s,f.FullName))||
                !SafeFile(f,io)||f.Length<=0)return false;
            bool recent=f.LastWriteTimeUtc>DateTime.UtcNow.AddSeconds(-10);
            if(recent&&!(managed?[f.FullName]??s.Managed).Any(m=>Names.Equals(m.File,f.FullName)&&m.Size==f.Length&&m.Modified==f.LastWriteTimeUtc))return false;
            // The web list is a display hint. Never use it as permission to open a file.
            if(io?.DisplayOnly==true)return true;
            // Only discovery can supply a previously verified entry. A silent external
            // writer may leave a row visible, so actions always check the live file.
            if(!recent&&previous!=null&&previous.Attributes==f.Attributes&&!recheck.Contains(f.FullName))return true;
            long opening=Stopwatch.GetTimestamp();
            if(io!=null)io.OpenChecks++;
            try
            {
                using var test=File.OpenHandle(f.FullName,FileMode.Open,FileAccess.Read,FileShare.Read);
                return RandomAccess.GetLength(test)==f.Length;
            }
            finally {if(io!=null)io.OpenMs+=Stopwatch.GetElapsedTime(opening).TotalMilliseconds;}
        }
        finally {if(io!=null)io.EligibilityMs+=Stopwatch.GetElapsedTime(started).TotalMilliseconds;}
    }
    internal static Entry[] Scan(State s)=>Scan(s,null,new ScanIo([]));
    static Entry[] Scan(State s,MetadataScan? metadata,ScanIo io)
    {
        var roots=Roots(s);
        var artRoot=s.Get("capture_art.path.details","none");
        string[] allowedArtwork=roots;
        try
        {
            if(State.Local(artRoot))allowedArtwork=roots.Append(Path.GetFullPath(artRoot)).Distinct(Names).ToArray();
        }
        catch(Exception e) when(Recoverable(e)){allowedArtwork=[];}
        var active=s.Jobs.Where(j=>j.Pending&&j.File!="").Select(j=>j.File).ToHashSet(Names);
        var managed=s.Managed.ToLookup(m=>m.File,Names);
        var jobs=s.Jobs.Concat(s.Archive).Where(j=>j.Status=="Finished"&&j.File!="")
            .GroupBy(j=>j.File,Names).ToDictionary(g=>g.Key,g=>g.Last(),Names);
        var seen=new HashSet<string>(Names);
        var entries=new List<Entry>();
        foreach(var root in roots)
        foreach(var file in Files(new DirectoryInfo(root),io))
        {
            try
            {
                if(!seen.Add(file.FullName)||!Media.Contains(file.Extension))continue;
                jobs.TryGetValue(file.FullName,out var job);
                var stamp=file.LastWriteTimeUtc;
                var size=file.Length;
                var created=file.CreationTimeUtc;
                bool same=io.Previous.TryGetValue(file.FullName,out var previous)&&previous.Size==size&&previous.Modified==stamp&&previous.Created==created;
                if(!Eligible(s,file,roots,active,managed,io,same?previous:null))continue;
                var id=same?previous!.Id:Identity(file.FullName);
                var revision=same?previous!.Recording.Revision:Revision(file);
                if(same)io.IdentitiesReused++;
                var stem=Path.GetFileNameWithoutExtension(file.Name);
                var nfoPath=Sidecar(s,file,"capture_epnfo.path.details",stem+".nfo");
                var nfo=ReadXml(nfoPath,"episodedetails",metadata,io);
                if(nfo==null){nfoPath=Path.ChangeExtension(file.FullName,".nfo");nfo=ReadXml(nfoPath,"episodedetails",metadata,io);}
                var xml=ReadXml(Sidecar(s,file,"capture.path.details",file.Name+".xml"),"capture",metadata,io);
                // A central XML may share a filename with another capture. Reject
                // conflicting paths, while allowing historical files moved in place.
                var original=First(Value(xml,"ws_fullfilename"),Value(xml,"filename"));
                if(original!=""&&!Names.Equals(Path.GetFileName(original),file.Name))xml=null;
                var title=First(job?.Show.Title??"",Value(xml,"epg_title"),Value(xml,"ws_name"),Value(nfo,"title"),stem);
                title=Undated(title);
                var series=First(job?.Show.Title??"",Value(xml,"epg_title"),Value(nfo,"showtitle"),title);
                if(Names.Equals(series,"TV Recordings"))series=title;
                series=Undated(series);
                var episode=First(job?.Show.Subtitle??"",Value(xml,"epg_subtitle"),Value(nfo,"tagline"),
                    !Names.Equals(Undated(Value(nfo,"title")),series)?Value(nfo,"title"):"");
                var channel=First(job?.Show.Channel??"",Value(xml,"ws_channel"),Value(xml,"channel"),Value(nfo,"studio"));
                var plot=First(job?.Show.Description??"",Value(xml,"epg_description"),Value(nfo,"plot"),Value(xml,"description"));
                var start=job?.Start??Date(First(Value(xml,"ws_start"),Value(xml,"start"),Value(xml,"epg_start")))??FilenameDate(stem)??new DateTimeOffset(file.CreationTimeUtc);
                long seconds=job!=null?(long)(job.End-job.Start).TotalSeconds:
                    (Date(First(Value(xml,"ws_stop"),Value(xml,"stop"))) is {} stop?(long)(stop-start).TotalSeconds:
                    (long)Number(nfo,"runtime",0)*60);
                var recording=new PvrRecording(id.ToString("D"),s.Channels.TryGetValue(channel,out var c)?PvrApi.ChannelId(c):0,
                    channel,title,plot,start.ToUnixTimeSeconds(),(int)Math.Clamp(seconds,0,int.MaxValue),
                    episode,series.Replace('/','-').Replace('\\','-'),Number(nfo,"season"),Number(nfo,"episode"),Artwork(allowedArtwork,nfoPath,Value(nfo,"thumb"),io),revision);
                entries.Add(new(id,file.FullName,size,stamp,created,recording,job?.Id,file.Attributes));
            }
            catch(Exception e) when(Recoverable(e)){}
        }
        return entries.OrderByDescending(e=>e.Recording.Start).ThenBy(e=>e.Id).ToArray();
    }
    internal static Entry[] Snapshot(State s,bool force=false)=>Snapshot(s,out _,force);
    internal static Entry[] Snapshot(State s,out CacheTiming timing,bool force=false)
    {
        long started=Stopwatch.GetTimestamp();
        var key=Configuration(s);
        long waiting=Stopwatch.GetTimestamp();
        lock(Gate)
        {
            double waitMs=Stopwatch.GetElapsedTime(waiting).TotalMilliseconds;
            bool refresh=force||dirty||key!=cacheKey;
            MetadataScan? metadata=null;
            ScanIo? io=null;
            string reason=force?"forced":cacheKey==""?"initial":key!=cacheKey?"configuration":dirty?(metadataWasReset?"metadata reset":"invalidated"):"hit";
            if(refresh)
            {
                metadata=new(force||key!=cacheKey?new(Names):sidecars);
                io=new(force||key!=cacheKey||metadataWasReset?Array.Empty<Entry>():cached);
                cached=Scan(s,metadata,io);cacheKey=key;dirty=false;metadataWasReset=false;
                recheck.Clear();
                sidecars=metadata.Next;
            }
            timing=new(refresh,metadata?.Parsed??0,metadata?.Reused??0,metadata?.Milliseconds??0,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds,waitMs,
                io?.EnumerationMs??0,io?.DirectoryMs??0,io?.EligibilityMs??0,io?.OpenMs??0,io?.ArtworkMs??0,
                io?.Directories??0,io?.Files??0,io?.OpenChecks??0,io?.IdentitiesReused??0,reason);
            return cached;
        }
    }
    // One writer (RecordingEvents). Requests only read fully materialised arrays.
    // Persist parsed sidecars, never action tokens, permissions or media paths to serve.
    internal sealed record DisplayCache(string Configuration,Dictionary<string,SidecarData> Metadata);
    internal sealed class WebIndex(string directory)
    {
        sealed record View(string Key,Entry[] Rows);
        volatile View? view;
        Dictionary<string,SidecarData>? metadata;
        readonly string path=Path.Combine(directory,"recordings-v1.cache");
        const int Limit=32*1024*1024;
        internal Entry[]? Read(State state)
        {
            var current=view;
            return current!=null&&current.Key==Configuration(state)?current.Rows:null;
        }
        Dictionary<string,SidecarData> Load(string key)
        {
            try
            {
                using var file=File.OpenRead(path);
                if(file.Length is >0 and <=Limit)
                {
                    var saved=System.Text.Json.JsonSerializer.Deserialize(file,Contracts.For<DisplayCache>());
                    if(saved!=null && saved.Configuration==key && saved.Metadata!=null &&
                        saved.Metadata.Values.All(v=>v!=null && v.Fields!=null && v.Fields.Values.All(x=>x!=null)))
                        return new(saved.Metadata,Names);
                }
            }
            catch(Exception e) when(Recoverable(e)||e is System.Text.Json.JsonException){}
            return new(Names);
        }
        void Save(string key)
        {
            var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    System.Text.Json.JsonSerializer.Serialize(stream,new DisplayCache(key,metadata!),Contracts.For<DisplayCache>());
                    if(stream.Length>Limit)return;
                }
                File.Move(temp,path,true);
            }
            catch(Exception e) when(Recoverable(e)){}
            finally {try{File.Delete(temp);}catch(Exception e) when(Recoverable(e)){}}
        }
        internal CacheTiming Refresh(State state,string[] changes,bool reset)
        {
            var started=Stopwatch.GetTimestamp();
            var key=Configuration(state);
            var current=view;
            bool discard=reset||(current!=null&&current.Key!=key);
            var previous=discard?new Dictionary<string,SidecarData>(Names):metadata??Load(key);
            int before=previous.Count;
            foreach(var changed in changes)
            {
                previous.Remove(changed);
                if(!RelevantFile(changed))
                    foreach(var name in previous.Keys.Where(k=>Under(k,changed)).ToArray())previous.Remove(name);
            }
            var scan=new MetadataScan(previous);
            var io=new ScanIo(discard||current==null?[]:current.Rows,displayOnly:true);
            var rows=Scan(state,scan,io);
            metadata=scan.Next;
            view=new(key,rows);
            if(discard||scan.Parsed!=0||before!=metadata.Count)Save(key);
            return new(true,scan.Parsed,scan.Reused,scan.Milliseconds,Stopwatch.GetElapsedTime(started).TotalMilliseconds,0,
                io.EnumerationMs,io.DirectoryMs,io.EligibilityMs,io.OpenMs,io.ArtworkMs,io.Directories,io.Files,io.OpenChecks,io.IdentitiesReused,"background");
        }
    }
    internal static Entry[] WebRows(State s,HttpContext? ctx,out CacheTiming timing)
    {
        var index=ctx?.RequestServices?.GetService<RecordingEvents>()?.Index;
        if(index==null)return Snapshot(s,out timing);
        var started=Stopwatch.GetTimestamp();
        var rows=index.Read(s);
        timing=new(false,0,0,0,Stopwatch.GetElapsedTime(started).TotalMilliseconds,0,Reason:rows==null?"warming":"hit");
        return rows??[];
    }
    internal static Entry[] WebSnapshot(State s,HttpContext? ctx,out CacheTiming timing)
    {
        var rows=WebRows(s,ctx,out timing);
        if(ctx!=null)ctx.Response.Headers.Append("Server-Timing",FormattableString.Invariant(
            $"catalogue;dur={timing.TotalMs:F1};desc=\"{(timing.Refresh?"refresh":timing.Reason)}; parsed {timing.Parsed}, reused {timing.Reused}\", metadata;dur={timing.MetadataMs:F1}, enumeration;dur={timing.EnumerationMs:F1}, directories;dur={timing.DirectoryMs:F1}, eligibility;dur={timing.EligibilityMs:F1}, fileopen;dur={timing.OpenMs:F1}, artwork;dur={timing.ArtworkMs:F1}"));
        return rows;
    }
    internal const int SlowRecordingsEventId=1101;
    internal static string? SlowWebDiagnostic(string route,double elapsed,CacheTiming? timing)
    {
        if(elapsed<=1000)return null;
        string summary=FormattableString.Invariant($"Slow Recordings page ({route}): total {elapsed:F1} ms");
        if(timing is not {} t)return summary+"; catalogue not used.";
        return summary+FormattableString.Invariant(
            $"; catalogue {t.TotalMs:F1} ms ({(t.Refresh?"refresh":t.Reason)}); metadata {t.MetadataMs:F1} ms; cache lock wait {t.WaitMs:F1} ms; outside catalogue {Math.Max(0,elapsed-t.TotalMs):F1} ms; parsed {t.Parsed}, reused {t.Reused}; reason {t.Reason}; enumeration {t.EnumerationMs:F1} ms ({t.Directories} directories, {t.Files} files); directory safety {t.DirectoryMs:F1} ms; eligibility {t.EligibilityMs:F1} ms (including file open {t.OpenMs:F1} ms, {t.OpenChecks} checks); artwork {t.ArtworkMs:F1} ms; file identities reused {t.IdentitiesReused}.");
    }
    internal static void WebTiming(HttpContext? ctx,long started,CacheTiming? timing=null)
    {
        if(ctx==null)return;
        double elapsed=Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        ctx.Response.Headers.Append("Server-Timing",FormattableString.Invariant($"recordings;dur={elapsed:F1}"));
        var diagnostic=SlowWebDiagnostic(ctx.Request.Path.Value??"",elapsed,timing);
        if(diagnostic!=null)
            ctx.RequestServices?.GetService<ILoggerFactory>()?.CreateLogger("TVSchedulerPro.Recordings")
                .LogWarning(new EventId(SlowRecordingsEventId,"SlowRecordingsPage"),"{Diagnostic}",diagnostic);
    }
    internal static PvrRecording[] List(State s)=>Snapshot(s).Select(e=>e.Recording).ToArray();
    internal static string Revision(FileInfo file)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"{file.FullName.ToUpperInvariant()}|{file.CreationTimeUtc.Ticks}|{file.LastWriteTimeUtc.Ticks}|{file.Length}")));
    // Revalidate the live file before a remote action, not when rendering cached rows.
    internal static bool CurrentFile(State s,Entry entry,FileInfo file)=>
        Names.Equals(file.FullName,entry.Path)&&Roots(s).Any(r=>Under(file.FullName,r))&&
        SafeFile(file)&&Media.Contains(file.Extension)&&!Active(s,file.FullName)&&
        file.Length==entry.Size&&file.LastWriteTimeUtc==entry.Modified&&
        Revision(file)==entry.Recording.Revision;
    internal static State DeleteEntry(State s,Entry entry)=>DeleteFile(s,entry.Path,entry.Recording.Revision);
    // All explicit deletion surfaces use the same path, revision and sharing checks.
    // Recent closed files may be removed by the desktop UI; Kodi discovery retains
    // its settling delay. A revision is checked again while holding a file handle.
    internal static State DeleteFile(State s,string path,string revision)
    {
        var file=new FileInfo(path);
        if(!Roots(s).Any(r=>Under(file.FullName,r))||!SafeFile(file)||!Media.Contains(file.Extension)||
            Active(s,file.FullName)||Revision(file)!=revision)
            throw new InvalidDataException("Recording changed or is in use. Refresh the recordings list.");
        using(var handle=file.Open(FileMode.Open,FileAccess.Read,FileShare.Delete))
        {
            file.Refresh();
            if(!SafeFile(file)||Revision(file)!=revision||File.GetLastWriteTimeUtc(handle.SafeFileHandle)!=file.LastWriteTimeUtc||
                handle.Length!=file.Length)
                throw new InvalidDataException("Recording changed. Refresh the recordings list.");
            file.Delete();
        }
        MetadataCleanup.Deleted(s,file.FullName);
        return s with {Managed=s.Managed.Where(m=>!Names.Equals(m.File,file.FullName)).ToList()};
    }
    internal static void DeleteFile(Store store,string path,string revision)
    {
        store.Update(s=>DeleteFile(s,path,revision));
        Invalidate();
        store.SignalRecordingFilesChanged();
    }
    internal static IResult Delete(Store store,Guid id,string? revision)
    {
        var entry=Snapshot(store.Current).FirstOrDefault(e=>e.Id==id);
        if(entry==null)return Results.NoContent(); // Already removed; opaque ID cannot address another file.
        if(string.IsNullOrEmpty(revision)||entry.Recording.Revision!=revision)return Results.StatusCode(409);
        try
        {
            DeleteFile(store,entry.Path,revision!);
            return Results.NoContent();
        }
        catch(Exception e) when(Recoverable(e)||e is InvalidDataException){return Results.StatusCode(409);}
    }
    internal static IResult Play(Store store,Guid id)
    {
        var s=store.Current;
        var entry=Snapshot(s).FirstOrDefault(e=>e.Id==id||e.OldId==id);
        if(entry==null)return Results.NotFound();
        FileStream? stream=null;
        try
        {
            var file=new FileInfo(entry.Path);
            if(!Eligible(s,file,Roots(s))||file.Length!=entry.Size||file.LastWriteTimeUtc!=entry.Modified)return Results.NotFound();
            stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
            file.Refresh();
            if(stream.Length!=entry.Size||file.LastWriteTimeUtc!=entry.Modified||!SafeFile(file)||
                !Roots(store.Current).Any(r=>Under(file.FullName,r))||Active(store.Current,file.FullName))
            {stream.Dispose();return Results.NotFound();}
            return Results.File(stream,"application/octet-stream",enableRangeProcessing:true);
        }
        catch(Exception e) when(Recoverable(e)){stream?.Dispose();return Results.NotFound();}
    }
}
