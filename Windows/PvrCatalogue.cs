using System.Globalization;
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
    internal sealed record Entry(Guid Id,string Path,long Size,DateTime Modified,DateTime Created,PvrRecording Recording,Guid? OldId);
    static readonly object Gate=new();
    static Entry[] cached=[];
    static string cacheKey="";
    static bool dirty=true;
    internal static void Invalidate(){lock(Gate)dirty=true;}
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
    static bool SafeFile(FileInfo file)=>file.Exists&&(file.Attributes&FileAttributes.ReparsePoint)==0&&SafeDirectory(file.DirectoryName!);
    static bool Recoverable(Exception e)=>e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException;
    static IEnumerable<FileInfo> Files(string root)
    {
        FileInfo[] files=[];
        DirectoryInfo[] dirs=[];
        try
        {
            if(SafeDirectory(root))
            {
                var info=new DirectoryInfo(root);
                files=info.GetFiles();
                dirs=info.GetDirectories();
            }
        }
        catch(Exception e) when(Recoverable(e)){}
        foreach(var f in files)yield return f;
        foreach(var d in dirs)
            foreach(var f in Files(d.FullName))yield return f;
    }
    static Guid Identity(string path)=>new(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant()))[..16]);
    static bool Active(State s,string path)=>s.Jobs.Any(j=>j.Pending&&Names.Equals(j.File,path));
    static XElement? ReadXml(string path,string root)
    {
        try
        {
            if(path=="")return null;
            var f=new FileInfo(path);
            if(!SafeFile(f)||f.Length is <=0 or >4194304)return null;
            using var file=f.OpenRead();
            using var reader=XmlReader.Create(file,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=4194304});
            var xml=XElement.Load(reader);
            return xml.Name==root?xml:null;
        }
        catch(Exception e) when(Recoverable(e)||e is XmlException){return null;}
    }
    static string Value(XElement? e,string name)=>((string?)e?.Element(name)??"").Trim();
    static string First(params string[] values)=>values.FirstOrDefault(x=>!string.IsNullOrWhiteSpace(x))??"";
    static string Sidecar(State s,FileInfo file,string option,string name)
    {
        var folder=s.Get(option,"none");
        if(Names.Equals(folder,"same"))folder=file.DirectoryName!;
        return State.Local(folder)?Path.Combine(folder,name):"";
    }
    static int Number(XElement? e,string name,int fallback=-1)
        =>int.TryParse(Value(e,name),NumberStyles.Integer,CultureInfo.InvariantCulture,out int n)&&n>=0?n:fallback;
    static DateTimeOffset? Date(string text)=>DateTimeOffset.TryParse(text,CultureInfo.InvariantCulture,DateTimeStyles.AssumeLocal,out var t)?t:null;
    static string Artwork(State s,FileInfo media,string nfoPath,string value)
    {
        try
        {
            if(value==""||nfoPath==""||Path.IsPathRooted(value)&&!State.Local(value))return "";
            var file=new FileInfo(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(nfoPath)!,value)));
            var root=s.Get("capture_art.path.details","none");
            var allowed=Roots(s).Concat(State.Local(root)?[Path.GetFullPath(root)]:Array.Empty<string>());
            return Images.Contains(file.Extension)&&allowed.Any(r=>Under(file.FullName,r))&&SafeFile(file)?file.FullName:"";
        }
        catch(Exception e) when(Recoverable(e)){return "";}
    }
    static bool Eligible(State s,FileInfo f,string[] roots)
    {
        if(!Media.Contains(f.Extension)||!roots.Any(r=>Under(f.FullName,r))||Active(s,f.FullName)||
            !SafeFile(f)||f.Length<=0)return false;
        // Exclude temporary/partial output and recordings still open for writing,
        // even when another process or legacy TVSP created the file.
        if(f.LastWriteTimeUtc>DateTime.UtcNow.AddSeconds(-10)&&!s.Managed.Any(m=>Names.Equals(m.File,f.FullName)&&m.Size==f.Length&&m.Modified==f.LastWriteTimeUtc))return false;
        using var test=File.Open(f.FullName,FileMode.Open,FileAccess.Read,FileShare.Read);
        return test.Length==f.Length;
    }
    internal static Entry[] Scan(State s)
    {
        var roots=Roots(s);
        var jobs=s.Jobs.Concat(s.Archive).Where(j=>j.Status=="Finished"&&j.File!="")
            .GroupBy(j=>j.File,Names).ToDictionary(g=>g.Key,g=>g.Last(),Names);
        var seen=new HashSet<string>(Names);
        var entries=new List<Entry>();
        foreach(var root in roots)
        foreach(var file in Files(root))
        {
            try
            {
                if(!seen.Add(file.FullName)||!Eligible(s,file,roots))continue;
                jobs.TryGetValue(file.FullName,out var job);
                var stamp=file.LastWriteTimeUtc;
                var size=file.Length;
                var created=file.CreationTimeUtc;
                var revision=Revision(file);
                var stem=Path.GetFileNameWithoutExtension(file.Name);
                var nfoPath=Sidecar(s,file,"capture_epnfo.path.details",stem+".nfo");
                var nfo=ReadXml(nfoPath,"episodedetails");
                if(nfo==null){nfoPath=Path.ChangeExtension(file.FullName,".nfo");nfo=ReadXml(nfoPath,"episodedetails");}
                var xml=ReadXml(Sidecar(s,file,"capture.path.details",file.Name+".xml"),"capture");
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
                var id=Identity(file.FullName);
                var recording=new PvrRecording(id.ToString("D"),s.Channels.TryGetValue(channel,out var c)?PvrApi.ChannelId(c):0,
                    channel,title,plot,start.ToUnixTimeSeconds(),(int)Math.Clamp(seconds,0,int.MaxValue),
                    episode,series.Replace('/','-').Replace('\\','-'),Number(nfo,"season"),Number(nfo,"episode"),Artwork(s,file,nfoPath,Value(nfo,"thumb")),revision);
                entries.Add(new(id,file.FullName,size,stamp,created,recording,job?.Id));
            }
            catch(Exception e) when(Recoverable(e)){}
        }
        return entries.OrderByDescending(e=>e.Recording.Start).ThenBy(e=>e.Id).ToArray();
    }
    internal static Entry[] Snapshot(State s,bool force=false)
    {
        var key=Configuration(s);
        lock(Gate)
        {
            if(force||dirty||key!=cacheKey)
            {
                cached=Scan(s);cacheKey=key;dirty=false;
            }
            return cached;
        }
    }
    internal static PvrRecording[] List(State s)=>Snapshot(s).Select(e=>e.Recording).ToArray();
    internal static string Revision(FileInfo file)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"{file.FullName.ToUpperInvariant()}|{file.CreationTimeUtc.Ticks}|{file.LastWriteTimeUtc.Ticks}|{file.Length}")));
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
