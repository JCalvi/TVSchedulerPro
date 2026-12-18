using System.Security.Cryptography;
using System.Xml.Linq;

partial class Listings
{
    const int XmlLimit=128*1024*1024;
    record SourceFile(string Name,long Size,DateTime Modified,DateTime Created);
    SourceFile[] candidate=[];
    bool checkedCandidate;
    public string WatchError {get;private set;}="";

    SourceFile[] Snapshot(string source)=>Snapshot(source,path);
    internal static MemoryStream FolderXml(string directory)
    {
        var result=new MemoryStream();
        MergeLocal(Snapshot(directory,Path.Combine(Store.Root,"guide.xml")),result);
        return result;
    }
    static SourceFile[] Snapshot(string source,string path)
    {
        if(!State.Local(source))throw new InvalidDataException("Choose a local XMLTV file or folder.");
        string[] files=Directory.Exists(source)?Directory.EnumerateFiles(source)
            .Where(f=>(Path.GetExtension(f).ToLowerInvariant() is ".xml" or ".xmltv") &&
                !Path.GetFullPath(f).Equals(path,StringComparison.OrdinalIgnoreCase))
            .Take(257).Order(StringComparer.OrdinalIgnoreCase).ToArray():[source];
        var snapshot=files.Select(name=>{
            var f=new FileInfo(name);
            return new SourceFile(f.FullName,f.Length,f.LastWriteTimeUtc,f.CreationTimeUtc);
        }).ToArray();
        if(snapshot.Length is 0 or >256 || snapshot.Sum(f=>f.Size)>XmlLimit)
            throw new InvalidDataException("Select 1 to 256 XMLTV files totalling up to 128 MB.");
        return snapshot;
    }

    static void MergeLocal(SourceFile[] files,MemoryStream buffer)
    {
        var tv=new XElement("tv");
        var ids=new HashSet<string>();
        foreach(var f in files)
        {
            using var input=File.OpenRead(f.Name);
            var source=Import.Xml(input);
            if(source.Name!="tv")throw new InvalidDataException("Expected XMLTV.");
            tv.Add(source.Elements("channel").Where(c=>ids.Add((string)c.Attribute("id")!)),source.Elements("programme"));
        }
        tv.Save(buffer);
        buffer.Position=0;
    }

    // Poll metadata only. Rename-over updates and changes made while asleep
    // are picked up even if the original file or directory did not exist.
    internal bool CheckExternal()
    {
        var state=store.Current;
        var file=state.Get("guide.source.file");
        if(!state.On("guide.watch") || state.On("guide.source.type"))
        {
            candidate=[];
            WatchError="";
            return false;
        }
        var next=Snapshot(file);
        if(!next.SequenceEqual(candidate))
        {
            candidate=next;
            checkedCandidate=false;
            return false;
        }
        if(checkedCandidate)return false;
        using var buffer=new MemoryStream();
        MergeLocal(next,buffer);
        if(state.On("guide.safe.file"))Classic.SafeProcessFile(store.DataDirectory,state,buffer,CancellationToken.None);
        if(!next.SequenceEqual(Snapshot(file)))return false;
        lock(gate)
        {
            var current=store.Current;
            if(!current.On("guide.watch") || current.On("guide.source.type") || current.Get("guide.source.file")!=file || current.On("guide.safe.file")!=state.On("guide.safe.file"))
                return false;
            // Compare the merged XML with the cache, including after a restart,
            // a manual import or an unchanged download with a new timestamp.
            if(File.Exists(path) && new FileInfo(path).Length==buffer.Length)
            {
                using var cached=File.OpenRead(path);
                if(SHA256.HashData(cached).AsSpan().SequenceEqual(SHA256.HashData(buffer)))
                {
                    WatchError="";
                    checkedCandidate=true;
                    return false;
                }
                buffer.Position=0;
            }
            Replace(buffer,new ScanReport(),watched:true);
            WatchError="";
            checkedCandidate=true;
            return true;
        }
    }

    string watchedRevision="";
    async Task CheckInputs(CancellationToken ct)
    {
        var state=store.Current;
        if(!state.On("guide.watch") || !state.On("guide.safe.sources")){if(CheckExternal())AfterGuideLoad(state);return;}
        var revision=state.Get("guide.sources.revision");
        var paths=Classic.LocalInputs(store.DataDirectory);
        SourceFile[] Files()=>paths.SelectMany(p=>Snapshot(p)).ToArray();
        var files=Files();
        if(revision!=watchedRevision || !candidate.SequenceEqual(files))
        {
            candidate=files;
            watchedRevision=revision;
            checkedCandidate=false;
            return;
        }
        if(checkedCandidate || files.Length==0)return;
        using var buffer=await Classic.SafeDownload(store.DataDirectory,state,ct,broadcastRecorder);
        if(store.Current.Get("guide.sources.revision")!=revision || !files.SequenceEqual(Files()))return;
        bool same=false;
        lock(gate)
        {
            if(File.Exists(path) && new FileInfo(path).Length==buffer.Length)
            {
                using var cached=File.OpenRead(path);
                same=SHA256.HashData(cached).AsSpan().SequenceEqual(SHA256.HashData(buffer));
                buffer.Position=0;
            }
            if(!same)Replace(buffer,new ScanReport(),watched:true);
            WatchError="";
            checkedCandidate=true;
        }
        if(!same)AfterGuideLoad(state);
    }
    async Task PollExternal(CancellationToken ct)
    {
        try
        {
            await CheckInputs(ct);
            // Only a changed source needs the extra stability check.
            if(candidate.Length!=0 && !checkedCandidate)
            {
                await Task.Delay(TimeSpan.FromSeconds(5),ct);
                await CheckInputs(ct);
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested) { throw; }
        catch(Exception e)
        {
            if(WatchError!=e.Message)logger.LogWarning(e,"External XMLTV update failed");
            WatchError=e.Message;
            candidate=[];
        }
    }
}
