using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

record Channel(string Name, int Frequency, int Bandwidth, int ProgramId, int Video, int Audio, int AudioType, int Mode)
{
    public (int,int) Mux => (Frequency,Bandwidth);
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Frequency <= 0 || Bandwidth <= 0 || ProgramId is < 1 or > 65535)
            throw new InvalidDataException($"Invalid channel {Name}");
    }
}
record Show(string Channel, string Title, DateTimeOffset Start, DateTimeOffset End, string Description, string Category="", string Subtitle="", string Actors="",int[]? Flags=null,string Language="",string Rating="",string Directors="",string Episode="",string[]? Categories=null);
record Rule(string Channel, string Title, int Before, int After, bool Enabled=true,int Mode=-1,string Pattern="default",int PathIndex=-1,string TaskName="",int KeepDays=0,bool ExcludeRepeats=false,string[]? Additional=null,int CheckType=1)
{
    public IEnumerable<string> Names()=>new[]{Title}.Concat(Additional??[]);
    public bool Accept(State s,Show p)=> (!ExcludeRepeats||p.Flags?.Contains(0)!=true) &&
        (Channel=="*"||Channel==p.Channel) && Names().Any(n=>s.MatchesShow(n,p));
}
record SuppressedOccurrence(string Channel,DateTimeOffset Start,DateTimeOffset End,string Title);
record CapturePart(string File,DateTimeOffset Started,DateTimeOffset Stopped,string Reason);
record Job(Guid Id, Show Show, int Before, int After, string Status = "Waiting", string File = "", string Error = "", int Repeat = 0, int Mode = -1, string Pattern="default", int PathIndex=-1, string TaskName="", int KeepDays=0,bool FromGuide=false,DateTimeOffset? RetryAt=null,DateTimeOffset? StopAt=null,DateTimeOffset? PlannedEnd=null)
{
    public CapturePart[]? Parts {get;init;}
    public DateTimeOffset? CaptureStarted {get;init;}
    internal bool HasData=>Parts?.Any(p=>p.File!="")==true;
    internal bool Interrupted=>Parts is {Length:>0};
    public DateTimeOffset Start => Show.Start.AddMinutes(-Before);
    public DateTimeOffset End => StopAt??PlannedEnd??Show.End.AddMinutes(After);
    internal Job Extend(int minutes)=>Pending&&!StopAt.HasValue?this with {After=Math.Clamp(After+minutes,0,720),PlannedEnd=PlannedEnd?.AddMinutes(Math.Clamp(After+minutes,0,720)-After)}:this;
    // A manual stop keeps the job active until the recorder has closed its graph.
    internal Job RequestStop(DateTimeOffset now)=>Status is "Starting" or "Recording"
        ? this with {StopAt=StopAt??(now<Start?Start:now<End?now:End),RetryAt=null}
        : Pending?this with {Status="Cancelled",RetryAt=null}:this;
    public bool Pending => Status is "Waiting" or "Recording" or "Starting" or "Conflict";
}
partial record State
{
    public Dictionary<string,Channel> Channels {get; init;} = new();
    public Dictionary<string,string> Mapping {get; init;} = new();
    public List<Job> Jobs {get; init;} = [];
    public List<Job> Archive {get;init;}=[];
    // Older schedule.json files have no suppression list. Source-generated
    // deserialization can supply null for missing init-only members.
    List<SuppressedOccurrence> suppressed=[];
    public List<SuppressedOccurrence> Suppressed {get=>suppressed;init=>suppressed=value??[];}
    public List<string> Watch {get;init;}=[];
    public List<string> Ignored {get;init;}=[];
    public List<string> Matches {get;init;}=[];
    public int HistoryHours {get;init;}
    public bool DeleteHistory {get;init;}
    public List<Rule> Rules {get; init;} = [];
    public List<string> Tuners {get; init;} = [];
    // Machine-specific executable. Never populated by imported system options.
    public string? FFmpegPath {get;init;}
    public string Folder {get; init;} = Path.Combine(Store.Root,"Recordings");

    public State Add(Show show, int before, int after)
    {
        if (!Channels.ContainsKey(show.Channel) || string.IsNullOrWhiteSpace(show.Title) ||
            show.End <= show.Start || before is < 0 or > 720 || after is < 0 or > 720)
            throw new InvalidDataException("Check channel, title, times and padding.");
        if (Jobs.Any(j => j.Show.Channel == show.Channel && j.Show.Start == show.Start && j.Status is not ("Cancelled" or "Skipped")))
            return this;
        return this with { Jobs = [..Jobs, new(Guid.NewGuid(),show,before,after)], Suppressed=Suppressed.Where(x=>x.Channel!=show.Channel||x.Start!=show.Start||!string.Equals(x.Title,show.Title,StringComparison.OrdinalIgnoreCase)).ToList() };
    }
    // Cancelling an individual occurrence must not remove the recurring rule.
    internal State CancelOccurrence(Guid id,DateTimeOffset now,bool skip=false)
    {
        var j=Jobs.Find(x=>x.Id==id);
        if(j==null||!j.Pending||skip&&j.Status is ("Starting" or "Recording"))return this;
        var next=j.Status is "Starting" or "Recording"?j.RequestStop(now):
            j with {Status=skip||j.Repeat is >=1 and <=4?"Skipped":"Cancelled",RetryAt=null};
        var suppressed=Suppressed.Where(x=>x.End>now&&!(x.Channel==j.Show.Channel&&x.Start==j.Show.Start&&string.Equals(x.Title,j.Show.Title,StringComparison.OrdinalIgnoreCase))).ToList();
        if(j.Show.End>now)suppressed.Add(new(j.Show.Channel,j.Show.Start,j.Show.End,j.Show.Title));
        return this with {Jobs=Jobs.Select(x=>x.Id==id?next:x).ToList(),Suppressed=suppressed};
    }
    internal State DeleteSchedule(Guid id,DateTimeOffset now)
    {
        var j=Jobs.Find(x=>x.Id==id);
        if(j==null)return this;
        if(j.Status is "Starting" or "Recording")return this;
        var next=j.Pending?CancelOccurrence(id,now):this;
        return next with {Jobs=next.Jobs.Where(x=>x.Id!=id).ToList()};
    }
    public List<Show> ScanConflicts {get;init;}=[];
    public State ApplyRules(IEnumerable<Show> shows, DateTimeOffset now, ScanReport? report=null,bool rulesChanged=false)
    {
        var candidates=shows.Where(p=>p.End>now && Channels.ContainsKey(p.Channel)).OrderBy(p=>p.Start).ToArray();
        // A channel's last listing says nothing about later slots or internal gaps.
        var byChannel=candidates.ToLookup(p=>p.Channel);
        var previous=new List<Job>();
        foreach(var j in Jobs.Where(j=>j.Status=="Waiting"&&j.Repeat==5&&j.FromGuide&&j.Start>now&&j.File==""&&j.RetryAt==null))
        {
            bool covered=byChannel[j.Show.Channel].Any(p=>p.Start<=j.Show.Start&&j.Show.Start<p.End);
            if(covered || (rulesChanged &&
                (!Rules.Any(r=>r.Enabled&&r.Accept(this,j.Show))||IsIgnored(j.Show))))
                previous.Add(j);
            else if(report!=null)
            {
                report.Protected++;
                report.Incomplete.Add(j.Show.Channel);
            }
        }
        if(candidates.Length==0 && previous.Count==0)return this;
        var state=this with {Jobs=Jobs.Except(previous).ToList(),ScanConflicts=[]};
        var handled=new HashSet<(string,DateTimeOffset)>();
        foreach(var rule in Rules.Where(r=>r.Enabled))
        foreach(var show in candidates)
        {
            if(!rule.Accept(this,show)||!handled.Add((show.Channel,show.Start))) continue;
            if(state.Suppressed.Any(x=>x.Channel==show.Channel&&x.Start==show.Start&&x.End>now&&string.Equals(x.Title,show.Title,StringComparison.OrdinalIgnoreCase)))
            {if(report!=null)report.Cancelled++;continue;}
            if(IsIgnored(show)) { if(report!=null) report.Ignored++; continue; }
            var existing=state.Jobs.Find(j => (j.Show.Channel==show.Channel && j.Show.Start==show.Start &&
                (j.Status is not ("Cancelled" or "Skipped")||string.Equals(j.Show.Title,show.Title,StringComparison.OrdinalIgnoreCase))) ||
                rule.CheckType!=0 && SameProgramme(rule.CheckType==2?j.Show with {Channel=show.Channel}:j.Show,show));
            if(existing!=null)
            {
                if(report!=null)
                {
                    if(existing.Status=="Cancelled") report.Cancelled++;
                    else report.Existing++;
                }
                continue;
            }
            var job=new Job(Guid.NewGuid(),show,rule.Before,rule.After,Repeat:5,Mode:rule.Mode,Pattern:rule.Pattern,PathIndex:rule.PathIndex,TaskName:rule.TaskName,KeepDays:rule.KeepDays,FromGuide:true);
            if(!state.CanAutoAdd(job)) { state.ScanConflicts.Add(show); report?.Conflicts.Add(show); continue; }
            var prior=previous.Find(j=>j.Show.Channel==show.Channel&&j.Show.Start==show.Start&&j.Show.Title==show.Title);
            if(prior!=null)
            {
                job=job with {Id=prior.Id};
                previous.Remove(prior);
                if(report!=null) report.Existing++;
            }
            else report?.Added.Add(show);
            state=state with {Jobs=[..state.Jobs,job]};
        }
        if(report!=null) report.Removed=previous.Count;
        return state;
    }
}

sealed class ScanReport
{
    public string Id {get;}=Guid.NewGuid().ToString("N");
    public List<Show> Added {get;}=[];
    public List<Show> Conflicts {get;}=[];
    public int Removed, Existing, Ignored, Cancelled, Protected;
    public HashSet<string> Incomplete {get;}=[];
    public string Coverage=>Incomplete.Count==0?"":$"Incomplete guide for {string.Join(", ",Incomplete.Order())}. Preserved {Protected} Auto-Add timer(s) outside confirmed coverage.";
    public string Summary(int count)=>$"EPG Reload/Rescan Results\n{count} programmes available\n{Added.Count} added, {Existing} existing, {Removed} removed, {Conflicts.Count} conflicts"+(Coverage==""?"":"\n"+Coverage);
    public int Matched=>Added.Count+Conflicts.Count+Existing+Ignored+Cancelled;
}

class Store
{
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"TV Scheduler Pro Windows");
    readonly object gate = new();
    readonly string path;
    volatile State state;
    public State Current => state;
    internal event Action<State,State>? Changed;
    internal event Action? RecordingFilesChanged;
    internal void SignalRecordingFilesChanged()=>RecordingFilesChanged?.Invoke();
    public string DataDirectory=>Path.GetDirectoryName(path)!;
    public string? RecoveryWarning {get;}
    static State ReadProfile(string file)
    {
        using var data=JsonDocument.Parse(File.ReadAllBytes(file));
        var root=data.RootElement;
        // The ZIP installer can seed a profile containing only Folder.
        if(root.ValueKind==JsonValueKind.Object && root.TryGetProperty("Folder",out var seed) &&
           root.EnumerateObject().Count()==1 && seed.ValueKind==JsonValueKind.String &&
           !string.IsNullOrWhiteSpace(seed.GetString())) return new State {Folder=seed.GetString()!};
        if(root.ValueKind!=JsonValueKind.Object || !root.TryGetProperty("Jobs",out _) ||
           !root.TryGetProperty("Channels",out _))
            throw new InvalidDataException("Unrecognised schedule profile.");
        var value=root.Deserialize(Contracts.Default.State) ?? throw new InvalidDataException("Empty schedule.");
        if(string.IsNullOrWhiteSpace(value.Folder)||value.Channels==null||value.Channels.Values.Any(c=>c==null)||
           value.Jobs==null||value.Jobs.Any(j=>j?.Show?.Channel==null||j.Status==null||j.File==null||j.Parts?.Any(p=>p?.File==null||p.Reason==null)==true)||
           value.Jobs.DistinctBy(j=>j.Id).Count()!=value.Jobs.Count||
           value.Archive==null||value.Archive.Any(j=>j?.Show==null)||value.Rules==null||
           value.Rules.Any(r=>r?.Channel==null||r.Title==null)||value.Options==null||value.Tuners==null||
           value.Tasks==null||value.Managed==null||value.Mapping==null||value.Suppressed.Any(x=>x==null))
            throw new InvalidDataException("Incomplete schedule profile.");
        return value;
    }
    public Store(string directory)
    {
        Directory.CreateDirectory(directory);
        path=Path.Combine(directory,"schedule.json");
        var damaged=new List<string>();
        foreach(var file in new[]{path,path+".bak",path+".bak2"})
        {
            try { state=ReadProfile(file); }
            catch(FileNotFoundException) { continue; }
            catch(Exception e) when(e is JsonException or InvalidDataException)
            { damaged.Add(file); continue; }
            if(file!=path)
            {
                string suffix=".corrupt-"+Guid.NewGuid().ToString("N");
                // Keep the validated fallback intact until the primary is durable.
                foreach(var bad in damaged.Where(f=>f!=path)) File.Move(bad,bad+suffix);
                WriteTemporary(state);
                if(damaged.Contains(path)) File.Replace(path+".tmp",path,path+suffix);
                else File.Move(path+".tmp",path);
                RecoveryWarning="Recovered schedule.json from "+Path.GetFileName(file)+
                    ". Check settings and upcoming recordings. Damaged copies retained: "+damaged.Count+".";
            }
            if(state.Jobs.Any(j=>j.Status is "Recording" or "Starting"))
                Update(s=>s with {Jobs=s.Jobs.Select(j=>j.Status is "Recording" or "Starting"
                    ? CaptureHistory.Restart(j,DateTimeOffset.Now) : j).ToList()});
            return;
        }
        if(damaged.Count>0 || File.Exists(Path.Combine(directory,"access.txt")) ||
           Directory.EnumerateFiles(directory,"schedule.json.*").Any())
            throw new InvalidDataException("No valid schedule.json or recovery copy. Restore a trusted profile before starting TVSPWindows.");
        state=new();
        WriteTemporary(state);
        File.Move(path+".tmp",path);
    }
    void WriteTemporary(State value)
    {
        using var f=File.Create(path+".tmp");
        JsonSerializer.Serialize(f,value,Contracts.Default.State);
        f.Flush(true);
    }
    public void Update(Func<State,State> change,bool backup=false)
    {
        State before,next;
        lock(gate)
        {
            before=state;
            next = change(state);
            if (ReferenceEquals(next,state)) return;
            WriteTemporary(next);
            if(backup) File.Copy(path,path+".before-restore",true);
            if(File.Exists(path+".bak")) File.Move(path+".bak",path+".bak2",true);
            File.Replace(path+".tmp",path,path+".bak");
            state = next;
        }
        Changed?.Invoke(before,next);
    }
    public void Set(Guid id, Func<Job,Job> change) => Update(s => {
        var jobs = s.Jobs.ToList();
        var i = jobs.FindIndex(j=>j.Id==id);
        if (i < 0) throw new InvalidDataException("Unknown recording");
        var job = change(jobs[i]);
        if (job == jobs[i]) return s;
        jobs[i] = job;
        return s with {Jobs=jobs};
    });
}

static class Import
{
    public static XElement Xml(Stream stream)
    {
        using var reader = XmlReader.Create(stream,new XmlReaderSettings {
            DtdProcessing=DtdProcessing.Ignore, XmlResolver=null, MaxCharactersInDocument=128*1024*1024 });
        return XElement.Load(reader);
    }
    public static Channel Legacy(XElement x) => new((string)x.Attribute("name")!, (int)x.Element("frequency")!,
        (int)x.Element("bandwidth")!, (int)x.Element("program_id")!, (int)x.Element("video_id")!,
        (int)x.Element("audio_id")!, (int)x.Element("audio_id")!.Attribute("type")!,
        (int?)x.Element("capture_type") is int mode ? mode : -1);
    public static Channel Scan(XElement x,int freq,int band)
    {
        var streams=x.Elements("stream");
        var video=streams.FirstOrDefault(e=>(int)e.Element("type")! == 0);
        var audio=streams.FirstOrDefault(e=>(int)e.Element("type")! is 1 or 2);
        return new((string)x.Element("name")!,freq,band,(int)x.Element("id")!,
            (int?)video?.Element("id") ?? -1,(int?)audio?.Element("id") ?? -1,(int?)audio?.Element("type") ?? -1,-1);
    }
    public static DateTimeOffset Time(string value)
    {
        var parts=value.Trim().Split(' ',StringSplitOptions.RemoveEmptyEntries);
        var date=DateTime.ParseExact(parts[0],["yyyyMMddHHmmss","yyyyMMddHHmm"],CultureInfo.InvariantCulture,DateTimeStyles.None);
        if (parts.Length==1) return new DateTimeOffset(date);
        var zone=parts[1];
        if (zone is "Z" or "UTC" or "GMT") return new(date,TimeSpan.Zero);
        if (zone.Length!=5 || zone[0] is not ('+' or '-')) throw new FormatException("Expected XMLTV numeric UTC offset");
        return new(date,TimeSpan.ParseExact(zone[1..],"hhmm",CultureInfo.InvariantCulture)*(zone[0]=='-'?-1:1));
    }
    public static List<Show> Guide(XElement tv,State state)
    {
        var names=tv.Elements("channel").ToDictionary(c=>(string)c.Attribute("id")!,
            c=>c.Elements("display-name").Select(n=>n.Value).FirstOrDefault(state.Channels.ContainsKey));
        var shows=new List<Show>();
        foreach(var x in tv.Elements("programme"))
        {
            var id=(string)x.Attribute("channel")!;
            var name=state.Mapping.GetValueOrDefault(id) ?? names.GetValueOrDefault(id) ?? id;
            if (!state.Channels.ContainsKey(name) || x.Attribute("stop")==null || x.Element("title")==null) continue;
            var show=new Show(name,x.Element("title")!.Value,Time((string)x.Attribute("start")!),
                Time((string)x.Attribute("stop")!), (string?)x.Element("desc") ?? "", (string?)x.Element("category") ?? "", (string?)x.Element("sub-title") ?? "",
                string.Join(", ",x.Elements("credits").Elements("actor").Select(a=>a.Value)),
                new[]{x.Element("previously-shown")!=null,x.Element("live")!=null,(string?)x.Element("video")?.Element("aspect")=="16:9",
                    ((string?)x.Element("video")?.Element("quality"))?.Contains("HD")==true,x.Element("subtitles")!=null,x.Element("premiere")!=null}
                    .Select((on,i)=>on?i:-1).Where(i=>i>=0).ToArray(),
                (string?)x.Element("language")??"", (string?)x.Element("rating")?.Element("value")??"",
                string.Join(", ",x.Elements("credits").Elements("director").Select(d=>d.Value)),
                (string?)x.Element("episode-num")??"",x.Elements("category").Select(c=>c.Value).ToArray());
            if(show.End>show.Start) shows.Add(show);
        }
        return shows.OrderBy(s=>s.Start).ToList();
    }
}
