using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;

sealed class MetadataCleanup(Store store,ILogger<MetadataCleanup> log):BackgroundService
{
    internal const string Option="capture.cleanup.metadata";
    static readonly StringComparer Names=StringComparer.OrdinalIgnoreCase;
    static readonly string[] Formats=[".ts",".mpg",".dvr-ms"];
    static bool Recording(string path)=>Formats.Contains(Path.GetExtension(path),Names);
    static bool Same(string path)=>Names.Equals(path,"same");
    static string Folder(State s,string key)=>s.Get(key,"none");
    internal static bool Accessible(string folder)
    {
        if(!State.Local(folder) || !Path.IsPathFullyQualified(folder))return false;
        var dir=new DirectoryInfo(folder);
        if(!dir.Exists || dir.Parent==null)return false;
        for(DirectoryInfo? d=dir;d!=null;d=d.Parent)
            if((d.Attributes&FileAttributes.ReparsePoint)!=0)return false;
        using var entries=dir.EnumerateFileSystemInfos().GetEnumerator();
        entries.MoveNext();
        return true;
    }
    static bool Under(string file,string folder)=>Path.GetFullPath(file).StartsWith(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
    static string Sidecar(State s,string media,bool xml)
    {
        var dir=Folder(s,xml?"capture.path.details":"capture_epnfo.path.details");
        if(Same(dir))dir=Path.GetDirectoryName(media)!;
        if(!State.Local(dir))return "";
        return Path.GetFullPath(Path.Combine(dir,xml?Path.GetFileName(media)+".xml":Path.GetFileNameWithoutExtension(media)+".nfo"));
    }
    // Missing, inaccessible and redirected paths must never be treated as equivalent.
    static bool Absent(string path)
    {
        try {File.GetAttributes(path);return false;}
        catch(FileNotFoundException){return true;}
    }
    static bool Missing(State s,string media)
    {
        if(!Recording(media)||!s.Paths.Any(p=>Under(media,p))||!Accessible(Path.GetDirectoryName(media)!))return false;
        if(s.Jobs.Any(j=>j.Pending && Names.Equals(j.File,media)))return false;
        foreach(var ext in Formats.Concat([".mkv",".mp4",".mpeg",".m2ts",".avi"]))
            if(!Absent(Path.ChangeExtension(media,ext)))return false;
        return true;
    }
    static (XElement Root,string Hash)? Inspect(string path)
    {
        var f=new FileInfo(path);
        if(!f.Exists||f.Length is 0 or >4194304||(f.Attributes&FileAttributes.ReparsePoint)!=0||!Accessible(f.DirectoryName!))return null;
        try
        {
            using var stream=f.OpenRead();
            using var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,MaxCharactersInDocument=4194304});
            var root=XElement.Load(reader);
            stream.Position=0;
            return (root,Convert.ToHexString(SHA256.HashData(stream)));
        }
        catch(XmlException){return null;}
    }
    static string? MediaFromXml(XElement root)
    {
        if(root.Name!="capture")return null;
        string? name=(string?)root.Element("ws_fullfilename")??(string?)root.Element("filename");
        if(name==null||!State.Local(name)||!Path.IsPathFullyQualified(name)||!Recording(name))return null;
        return Path.GetFullPath(name);
    }
    static bool Episode(XElement root)=>root.Name=="episodedetails" && root.Element("title")!=null &&
        root.Element("aired")!=null && (root.Element("showtitle")!=null ||
        (root.Element("displayepisode")!=null && root.Element("studio")!=null && root.Element("id")!=null));

    internal static IEnumerable<(string Path,string Hash)> Candidates(State s,string media,bool legacy=false)
    {
        if(!s.On(Option)||!Recording(media)||!s.Paths.Any(p=>Under(media,p)))yield break;
        var xml=Sidecar(s,media,true);
        var nfo=Sidecar(s,media,false);
        bool known=legacy||s.Managed.Any(m=>Names.Equals(m.File,media));
        if(xml!="" && Inspect(xml) is {} x)
        {
            if(!Names.Equals(MediaFromXml(x.Root),media))yield break;
            known=true;
            yield return (xml,x.Hash);
        }
        if(!known || nfo=="" || Names.Equals(Path.GetFileName(nfo),"tvshow.nfo"))yield break;
        if(Inspect(nfo) is {} n && Episode(n.Root) &&
            !s.Managed.Any(m=>!Names.Equals(m.File,media) && Names.Equals(Sidecar(s,m.File,false),nfo) && File.Exists(m.File)))
            yield return (nfo,n.Hash);
    }
    internal static void Deleted(State s,string media)
    {
        if(!s.On(Option))return;
        try
        {
            if(!s.Paths.All(Accessible)||!Missing(s,media))return;
            foreach(var item in Candidates(s,media).ToArray())
                if(Missing(s,media) && Inspect(item.Path)?.Hash==item.Hash)File.Delete(item.Path);
        }
        catch(Exception ex){Console.Error.WriteLine("Metadata cleanup skipped: "+ex.Message);}
    }

    static IEnumerable<string> Files(string root)
    {
        foreach(var f in Directory.EnumerateFiles(root))yield return f;
        foreach(var sub in Directory.EnumerateDirectories(root))
        {
            if((File.GetAttributes(sub)&FileAttributes.ReparsePoint)!=0)continue;
            foreach(var f in Files(sub))yield return f;
        }
    }
    internal static void Sweep(State s,string directory,DateTimeOffset now,Func<State> latest,CancellationToken token)
    {
        string path=Path.Combine(directory,"metadata-missing.xml");
        if(!s.On(Option)){File.Delete(path);return;}
        if(s.Paths.Length==0||!s.Paths.All(Accessible))return;
        var xml=Folder(s,"capture.path.details");
        var nfo=Folder(s,"capture_epnfo.path.details");
        foreach(var dir in new[]{xml,nfo})
            if(State.Local(dir)&&!Accessible(dir))return;
        var media=new HashSet<string>(s.Managed.Select(m=>m.File).Where(Recording),Names);
        var present=new HashSet<string>(Names);
        var episodes=new List<string>();
        var metadata=new HashSet<string>(Names);
        foreach(var root in s.Paths)
        foreach(var file in Files(root))
        {
            token.ThrowIfCancellationRequested();
            if(Recording(file))present.Add(Path.GetFileNameWithoutExtension(file));
            if(Same(nfo)&&file.EndsWith(".nfo",StringComparison.OrdinalIgnoreCase))episodes.Add(file);
            if(Same(xml)&&file.EndsWith(".xml",StringComparison.OrdinalIgnoreCase))metadata.Add(file);
        }
        if(State.Local(xml))metadata.UnionWith(Directory.EnumerateFiles(xml,"*.xml"));
        foreach(var file in metadata)
        {
            token.ThrowIfCancellationRequested();
            if(!Recording(Path.GetFileNameWithoutExtension(file)))continue;
            if(Inspect(file) is {} data && MediaFromXml(data.Root) is {} original &&
                Names.Equals(Sidecar(s,original,true),file))media.Add(original);
        }
        // Legacy xml2nfo files can outlive both the media and its capture XML.
        // Restrict standalone recognition to the script's timestamped episode signature.
        var legacy=new HashSet<string>(Names);
        if(State.Local(nfo)&&s.Paths.Length==1)episodes.AddRange(Directory.EnumerateFiles(nfo,"*.nfo"));
        foreach(var file in episodes)
        {
            token.ThrowIfCancellationRequested();
            var stem=Path.GetFileNameWithoutExtension(file);
            if(present.Contains(stem)||Names.Equals(stem,"tvshow")||!System.Text.RegularExpressions.Regex.IsMatch(stem,@"^\(\d{4}-\d\d-\d\d \d\d[-.]\d\d\) "))continue;
            if(Inspect(file) is not {} info || !Episode(info.Root) || (string?)info.Root.Element("season")!="0" ||
                !long.TryParse((string?)info.Root.Element("id"),out var id) ||
                (string?)info.Root.Element("displayepisode")!=id.ToString())continue;
            var source=Path.Combine(Same(nfo)?Path.GetDirectoryName(file)!:s.Paths[0],stem+".ts");
            if(Names.Equals(Sidecar(s,source,false),file)){legacy.Add(source);media.Add(source);}
        }
        var prior=File.Exists(path)?XElement.Load(path).Elements("missing")
            .ToDictionary(m=>(string)m.Attribute("path")!,Names):new Dictionary<string,XElement>(Names);
        var next=new XElement("pending");
        var seen=new HashSet<string>(Names);
        foreach(var file in media)
        {
            token.ThrowIfCancellationRequested();
            if(present.Contains(Path.GetFileNameWithoutExtension(file))||!Missing(s,file))continue;
            foreach(var item in Candidates(s,file,legacy.Contains(file)).ToArray())
            {
                if(!seen.Add(item.Path))continue;
                var since=now;
                if(prior.TryGetValue(item.Path,out var old) && (string?)old.Attribute("hash")==item.Hash &&
                    Names.Equals((string?)old.Attribute("media"),file))since=(DateTimeOffset)old.Attribute("since")!;
                if(now-since>=TimeSpan.FromHours(24))
                {
                    var current=latest();
                    if(current.On(Option)&&current.Paths.SequenceEqual(s.Paths,Names)&&current.Paths.All(Accessible)&&
                        Names.Equals(item.Path,Sidecar(current,file,item.Path.EndsWith(".xml",StringComparison.OrdinalIgnoreCase))) &&
                        Missing(current,file)&&Inspect(item.Path)?.Hash==item.Hash)
                    {
                        File.Delete(item.Path);
                        continue;
                    }
                }
                next.Add(new XElement("missing",new XAttribute("path",item.Path),new XAttribute("media",file),
                    new XAttribute("hash",item.Hash),new XAttribute("since",since)));
            }
        }
        try {next.Save(path+".tmp");File.Move(path+".tmp",path,true);}
        finally {File.Delete(path+".tmp");}
    }
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var next=DateTimeOffset.MinValue;
        while(!ct.IsCancellationRequested)
        {
            try
            {
                var now=DateTimeOffset.UtcNow;
                if(!store.Current.On(Option))
                {
                    File.Delete(Path.Combine(store.DataDirectory,"metadata-missing.xml"));
                    next=DateTimeOffset.MinValue;
                }
                else if(now>=next)
                {
                    next=now.AddDays(1);
                    Sweep(store.Current,store.DataDirectory,now,()=>store.Current,ct);
                }
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){return;}
            catch(Exception ex){log.LogWarning(ex,"Recording metadata cleanup skipped");}
            await Task.Delay(TimeSpan.FromMinutes(1),ct);
        }
    }
}
