using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using System.Security.Cryptography;

sealed partial class Classic
{
    static readonly Dictionary<string,string> Groups=new(){
        ["Channels"]="Channels.xml",["DeviceSelection"]="CaptureDevices.sof",["ChannelMapping"]="ChannelMap.sof",
        ["MatchList"]="MatchList.xml",["WatchList"]="EPGWatchList.xml",["AutoAdd"]="EpgAutoAdd.xml",
        ["AgentMapping"]="AgentMap.sof",["Tasks"]="Tasks.xml",["SystemProp"]="ServerProperties.sof",
        ["Schedules"]="Times.sof",["AuthSettings"]="authentication.prop"
    };
    internal record MatchBackup(List<string> Names,Dictionary<string,List<Criterion>> Criteria);
    internal record LoginBackup(string Access,string Username,string Password,bool Enabled,string Groups="");
    internal record SetupBackup(string Folder,Dictionary<string,string> Values,int Hours,bool Delete);
    internal record AutoBackup(List<Rule> Rules,List<string> Ignored,List<Show>? Shows=null);
    string[] SelectedGroups()
    {
        var selected=Groups.Keys.Where(k=>Q(k)=="true").ToArray();
        if(selected.Length==0) throw new InvalidDataException("Select at least one group.");
        return selected;
    }
    static readonly string[] LoginKeys=["security.username","security.password","security.authentication","security.groups"];
    IResult SaveBackup()
    {
        var s=S;
        using var buffer=new MemoryStream();
        using(var zip=new ZipArchive(buffer,ZipArchiveMode.Create,true))
        foreach(var key in SelectedGroups())
        {

            object part=key switch {
                "Channels"=>s.Channels.Values.ToArray(),"DeviceSelection"=>s.Tuners,"ChannelMapping"=>s.Mapping,
                "WatchList"=>s.Watch,"MatchList"=>new MatchBackup(s.Matches,s.Criteria),
                "AutoAdd"=>new AutoBackup(s.Rules,s.Ignored,s.IgnoredShows),"Tasks"=>s.Tasks,"AgentMapping"=>s.Agents,
                "SystemProp"=>new SetupBackup(s.Folder,s.Options.Where(p=>p.Key!="email.server" && !LoginKeys.Contains(p.Key)).ToDictionary(p=>p.Key,p=>p.Value),s.HistoryHours,s.DeleteHistory),
                "Schedules"=>s.Jobs,"AuthSettings"=>new LoginBackup(State.Seal(File.ReadAllText(Path.Combine(Store.Root,"access.txt")).Trim()),s.WebCredentials.User,s.WebCredentials.Password,s.WebCredentials.Enabled,s.Get("security.groups")),
                _=>throw new InvalidDataException()
            };
            var data=Contracts.Bytes(part);
            using(var output=zip.CreateEntry("Windows/"+key+".json").Open()) output.Write(data);
            using var proof=zip.CreateEntry("Windows/"+key+".proof").Open();
            proof.Write(Encoding.UTF8.GetBytes(State.Seal(key+Convert.ToHexString(SHA256.HashData(data)))));
        }
        return Results.File(buffer.ToArray(),"application/zip","TV Scheduler Pro Settings.zip");
    }
    static T Decode<T>(byte[] bytes) where T:class=>JsonSerializer.Deserialize(bytes,Contracts.For<T>())??throw new InvalidDataException("Empty backup group.");
    static XElement Xml(byte[] bytes,string root)
    {
        var xml=Import.Xml(new MemoryStream(bytes));
        if(xml.Name!=root) throw new InvalidDataException("Expected "+root);
        return xml;
    }
    static string Attr(XElement e,string name)=>e.Attribute(name)?.Value??throw new InvalidDataException("Missing "+name);
    static Dictionary<string,WorkItem> TaskXml(byte[] bytes)=>Xml(bytes,"tasks").Elements("task").ToDictionary(e=>Attr(e,"name"),
        e=>new WorkItem((string?)e.Element("command")??"",false,(int?)e.Element("delay")??0,(bool?)e.Element("whenNotCapturing")??false,
            Math.Max(1,(int?)e.Element("concurrent")??1),(int?)e.Element("timeToNextSchedule")??0,(bool?)e.Element("autoRemove")??false,(bool?)e.Element("powerTask")));
    static List<Rule> RulesXml(byte[] bytes)=>Xml(bytes,"auto-add").Elements("item").Select(e=>{
        var names=e.Descendants("matchListName").Select(x=>x.Value).ToArray();
        return new Rule("*",names.FirstOrDefault()??"",
            (int?)e.Element("buffer")?.Attribute("start")??0,(int?)e.Element("buffer")?.Attribute("end")??0,
            (bool?)e.Attribute("enabled")??true,(int?)e.Attribute("captureType")??-1,
            (string?)e.Element("fileNamePattern")??"default",(int?)e.Element("capturePathIndex")??-1,
            (string?)e.Element("postTask")??"",
            (bool?)e.Element("autoDel")?.Attribute("enabled")==true?(int?)e.Element("autoDel")?.Attribute("keepFor")??30:0,
            Additional:names.Skip(1).ToArray(),CheckType:(int?)e.Element("existingCheckType")??1);
    }).ToList();
    static MatchBackup MatchesXml(byte[] bytes)
    {
        var matches=Xml(bytes,"match-list").Elements("MatchList").ToDictionary(e=>Attr(e,"name"),
            e=>e.Elements("MatchListItem").Elements().Select(Criterion.From).ToList());
        return new(matches.Keys.ToList(),matches);
    }
    static void ImportLegacyEmail(State current,Dictionary<string,string> map,List<string> notes)
    {
        // JC.299 exported email.server even though its form changed email.server.address.
        // Never mix a partial SMTP profile with another server's credentials.
        map.Remove("email.server",out var legacy);
        bool complete=!string.IsNullOrWhiteSpace(map.GetValueOrDefault("email.server.address")) &&
            map.ContainsKey("email.server.port") && map.ContainsKey("email.security") &&
            map.ContainsKey("email.auth.enabled") && (map["email.auth.enabled"]!="1" ||
                (map.ContainsKey("email.auth.user") && map.ContainsKey("email.auth.password")));
        if(complete)return;
        if(!string.IsNullOrWhiteSpace(current.Get("email.server.address")))
        {
            foreach(var key in map.Keys.Where(k=>k.StartsWith("email.",StringComparison.Ordinal)).ToArray())map.Remove(key);
            foreach(var pair in current.Options.Where(p=>p.Key.StartsWith("email.",StringComparison.Ordinal) && p.Key!="email.server"))
                map[pair.Key]=pair.Value;
            notes.Add("Incomplete legacy email backup. Kept current email settings.");
            return;
        }
        if(string.IsNullOrWhiteSpace(map.GetValueOrDefault("email.server.address")) && !string.IsNullOrWhiteSpace(legacy))
            map["email.server.address"]=legacy;
        notes.Add("Legacy email settings are incomplete. Verify the SMTP server, port, security and login before sending.");
    }
    static State ApplyPart(State s,string key,byte[] data,bool old,List<string> notes,bool trusted=false)
    {
        switch(key)
        {
            case "Channels":
                var channels=old?Xml(data,"channels").Elements("channel").Select(Import.Legacy).ToArray():Decode<Channel[]>(data);
                foreach(var c in channels) c.Validate();
                return s with {Channels=channels.ToDictionary(c=>c.Name)};
            case "DeviceSelection":
                var ids=old?new Legacy(data).Load().Devices:Decode<List<string>>(data);
                if(ids.Any(x=>string.IsNullOrWhiteSpace(x)||x.StartsWith('-'))) throw new InvalidDataException("Invalid tuner ID.");
                return s with {Tuners=ids.Distinct().ToList()};
            case "ChannelMapping":return s with {Mapping=old?new Legacy(data).Map(true):Decode<Dictionary<string,string>>(data)};
            case "AgentMapping":return s with {Agents=old?new Legacy(data).Map():Decode<Dictionary<string,string>>(data)};
            case "WatchList":return s with {Watch=old?Xml(data,"watch-list").Elements("item").Select(e=>e.Value).ToList():Decode<List<string>>(data)};
            case "MatchList":
                var matches=old?MatchesXml(data):Decode<MatchBackup>(data);
                return s with {Matches=matches.Names??throw new InvalidDataException(),Criteria=matches.Criteria??throw new InvalidDataException()};
            case "AutoAdd":
                var auto=old?new AutoBackup(RulesXml(data),[]):Decode<AutoBackup>(data);
                if(auto.Rules.Any(r=>string.IsNullOrWhiteSpace(r.Title)||r.Before is <0 or >720||r.After is <0 or >720)) throw new InvalidDataException("Invalid rule.");
                return s with {Rules=auto.Rules,IgnoredShows=auto.Shows??[],Ignored=auto.Ignored??throw new InvalidDataException()};
            case "Schedules":
                var jobs=old?new Legacy(data).Timers():Decode<List<Job>>(data);
                if(old)
                {
                    var history=jobs.Where(j=>!j.Pending).ToList();
                    jobs.RemoveAll(j=>!j.Pending);
                    s=s with {Archive=s.Archive.Concat(history).DistinctBy(j=>(j.Show.Channel,j.Start,j.Show.Title)).ToList()};
                    notes.Add($"Migrated {history.Count} history entries into the archive.");
                }
                if(jobs.Select(j=>j.Id).Distinct().Count()!=jobs.Count || jobs.Any(j=>j.Repeat is <0 or >5 || j.End<=j.Start || j.Show.Title==null))
                    throw new InvalidDataException("Invalid schedule.");
                return s with {Jobs=jobs.Select(j=>j with {Status=Running(j)?"Waiting":j.Status,KeepDays=trusted||old?j.KeepDays:0}).ToList()};
            case "Tasks":
                var tasks=old?TaskXml(data):Decode<Dictionary<string,WorkItem>>(data);
                if(trusted) return s with {Tasks=tasks};
                notes.Add("Imported tasks must be reviewed and enabled before running.");
                return s with {Tasks=tasks.ToDictionary(p=>p.Key,p=>p.Value with {Enabled=false})};
            case "SystemProp":
                var setup=old?new SetupBackup(s.Folder,new Legacy(data).Map(),s.HistoryHours,s.DeleteHistory):Decode<SetupBackup>(data);
                var map=setup.Values;
                foreach(var keyName in LoginKeys)
                {
                    map.Remove(keyName);
                    if(s.Options.TryGetValue(keyName,out var existing)) map[keyName]=existing;
                }
                if(old)
                {
                    map["schedule.padding.version"]="2";
                    foreach(var k in State.Secrets) if(map.TryGetValue(k,out var value)) map[k]=State.Seal(value);
                }
                else if(!trusted) foreach(var k in State.Secrets)
                {
                    if(map.Remove(k)) notes.Add("Re-enter password for "+k);
                }
                // Only authenticated settings from this installation can reactivate unattended operations.
                if(!trusted)
                {
                foreach(string securityKey in new[]{"security.accesslog","security.captcha","server.kbled"})
                {
                    map.Remove(securityKey);
                    if(s.Options.TryGetValue(securityKey,out var existing)) map[securityKey]=existing;
                }
                foreach(var k in map.Keys.Where(k=>k.StartsWith("email.send.")||k=="capture.deletetofreespace"||k=="guide.enabled"||k=="guide.watch").ToList()) map[k]="0";
                notes.Add("Review automatic email, guide downloads and space cleanup before enabling them again.");
                }
                if(old)ImportLegacyEmail(s,map,notes);
                else if(trusted && map.TryGetValue("email.auth.password",out var password) && password!="")
                    State.Reveal(password);
                var paths=map.GetValueOrDefault("capture.path",setup.Folder).Split(';').Where(p=>State.Local(p)&&Directory.Exists(p)).ToList();
                if(paths.Count==0) { paths.Add(s.Folder); notes.Add("Kept current folder because the saved path was unavailable."); }
                map["capture.path"]=string.Join(';',paths);
                var next=s with {Options=map,Folder=paths[0]};
                if(next.Patterns.Length==0) next=next.SetOptions(("capture.filename.patterns","default"));
                return next with {HistoryHours=Math.Clamp(old?next.Int("sch.autodel.time"):setup.Hours,0,999),DeleteHistory=old?next.On("sch.autodel.action"):setup.Delete};
            case "AuthSettings":
                if(old)
                {
                    if(data.Length>1048576) throw new InvalidDataException("Oversized authentication file.");
                    var policy=Encoding.UTF8.GetString(data);
                    _=new GroupAccess(policy);
                    notes.Add("Imported V299 users and rules for HTTPS. Trusted IP bypasses are disabled. The Windows access key stays in effect.");
                    return s.SetOptions(("security.groups",State.Seal(policy)));
                }
                if(!trusted) { notes.Add("Only a Windows backup from this installation can restore the access key. Kept existing login."); return s; }
                var login=data[0]=='{'?Decode<LoginBackup>(data):null;
                var encrypted=login?.Access??Decode<string>(data);
                try
                {
                    var access=State.Reveal(encrypted);
                    if(access.Length!=48 || !access.All(Uri.IsHexDigit)) throw new InvalidDataException("Invalid key.");
                    if(login!=null)
                    {
                        State.Reveal(login.Password);
                        _=new GroupAccess(State.Reveal(login.Groups??""));
                        s=s.SetOptions(("security.username",login.Username),("security.password",login.Password),
                            ("security.groups",login.Groups??""),("security.authentication",login.Enabled?"1":"0"));
                    }
                    return s with {Access=encrypted};
                }
                catch(CryptographicException) { notes.Add("Access key belongs to another installation. Kept existing login."); return s; }
            default:throw new InvalidDataException();
        }
    }
    // Shared by the Classic migration form and the compatible HTTP API.
    internal static async Task<LegacyResponse> ImportLegacy(Store store,byte[] data,Func<Task<Dictionary<string,string>>> detect)
    {
        var legacyReader=new Legacy(data);
        var (_,devices)=legacyReader.Load();
        var imported=legacyReader.Timers();
        var found=devices.Count>0 ? await detect() : new Dictionary<string,string>();
        var tuners=devices.Where(found.ContainsKey).Distinct().ToList();
        int added=0;
        var skipped=new HashSet<string>();
        store.Update(s=>{
            var next=tuners.Count>0 ? s with {Tuners=tuners} : s;
            var jobs=s.Jobs.ToList();
            foreach(var job in imported.Where(j=>j.Pending))
            {
                if(!s.Channels.ContainsKey(job.Show.Channel)) { skipped.Add(job.Show.Channel); continue; }
                if(!jobs.Any(j=>j.Show.Channel==job.Show.Channel&&j.Start==job.Start)) jobs.Add(job);
            }
            next=next with {Jobs=jobs,Archive=s.Archive.Concat(imported.Where(j=>!j.Pending)).DistinctBy(j=>(j.Show.Channel,j.Start,j.Show.Title)).ToList()};
            Classic.ValidateBackup(next);
            added=next.Jobs.Count-s.Jobs.Count;
            return next;
        });
        return new LegacyResponse(added,skipped,tuners.Count);
    }
    async Task<IResult> ImportLegacyFile()
    {
        if(upload==null || upload.Length==0 || upload.Length>96*1024*1024)
            throw new InvalidDataException("Choose a Times.sof or CaptureDevices.sof file (up to 96 MiB).");
        using var stream=upload.OpenReadStream();
        var bytes=new byte[(int)upload.Length];
        await stream.ReadExactlyAsync(bytes);
        var result=await ImportLegacy(store,bytes,devices);
        var notes=new[]{"Added "+result.Added+" timers.","Matched "+result.Tuners+" tuners.",
            "Missing channels: "+(result.Skipped.Count==0?"none":string.Join(", ",result.Skipped.Order()))};
        return Html(Template("SettingsLoad",("result",string.Concat(notes.Select(n=>Row(H(n)))))));
    }
    async Task<IResult> LoadBackup()
    {
        if(upload==null || upload.Length==0) throw new InvalidDataException("Choose a TV Scheduler Pro settings ZIP.");
        var selected=SelectedGroups();
        var parts=new List<(string key,byte[] bytes,bool old,bool trusted)>();
        var notes=new List<string>();
        using var stream=upload.OpenReadStream();
        using var archive=new ZipArchive(stream,ZipArchiveMode.Read);
        if(archive.Entries.Count>128) throw new InvalidDataException("Too many ZIP entries.");
        long left=96*1024*1024;
        foreach(string k in selected)
        {
            var files=archive.Entries.Where(e=>e.FullName.Equals("Windows/"+k+".json",StringComparison.OrdinalIgnoreCase)||e.Name.Equals(Groups[k],StringComparison.OrdinalIgnoreCase)).ToArray();
            if(files.Length==0){notes.Add(k+" missing, left unchanged.");continue;}
            if(files.Length!=1|| files[0].Length>left) throw new InvalidDataException("Duplicate or oversized group "+k);
            using var src=files[0].Open();
            var bytes=new byte[(int)files[0].Length];
            await src.ReadExactlyAsync(bytes);
            if(src.ReadByte()!=-1) throw new InvalidDataException("ZIP length mismatch.");
            left-=bytes.Length;
            bool old=!files[0].Name.EndsWith(".json",StringComparison.OrdinalIgnoreCase);
            bool trusted=false;
            if(!old && archive.GetEntry("Windows/"+k+".proof") is {Length: >0 and <2048} proof)
            {
                using var input=proof.Open();
                var token=new byte[(int)proof.Length];
                await input.ReadExactlyAsync(token);
                try { trusted=State.Reveal(Encoding.UTF8.GetString(token))==k+Convert.ToHexString(SHA256.HashData(bytes)); }
                catch(CryptographicException) { }
            }
            parts.Add((k,bytes,old,trusted));
        }
        if(parts.Count==0) throw new InvalidDataException("No selected groups were found. Nothing was changed.");
        var before=S;
        if(before.Jobs.Any(Running)) throw new InvalidOperationException("Wait for recordings to finish before restoring.");
        var next=before;
        foreach(var part in parts)
        {
            try
            {
                var updated=ApplyPart(next,part.key,part.bytes,part.old,notes,part.trusted);
                if(!ReferenceEquals(updated,next)) notes.Add(part.key+" loaded.");
                next=updated;
            }
            catch(Exception e) when(e is not OutOfMemoryException)
            { throw new InvalidDataException("Could not load "+part.key+". No changes made. "+e.Message); }
        }
        try { ValidateBackup(next); }
        catch(NullReferenceException) { throw new InvalidDataException("Missing backup fields."); }
        store.Update(current=>ReferenceEquals(before,current)?next:throw new InvalidOperationException("Schedule changed. Retry restore."),true);
        if(next.Access!=before.Access) File.WriteAllText(Path.Combine(Store.Root,"access.txt"),State.Reveal(next.Access));
        if(parts.Any(p=>p.key is "Channels" or "ChannelMapping" or "AutoAdd" or "MatchList"))
        {
            try { guide.Reload(apply:false); } catch(Exception e) { notes.Add("Guide refresh failed. "+e.Message); }
        }
        return Html(Template("SettingsLoad",("result",string.Concat(notes.Select(n=>Row(H(n)))))));
    }
    internal static void ValidateBackup(State next)
    {
        if(next.IgnoredShows.Any(p=>p?.Title==null||p.Channel==null)||next.Jobs.Any(j=>j.Show.Channel==null||j.Status==null||j.File==null||j.Parts?.Any(p=>p?.File==null||p.Reason==null)==true||j.Pattern==null||j.TaskName==null||j.Before is <0 or >720||j.After<0)||
           next.Rules.Any(r=>r.CheckType is <0 or >2||r.Additional?.Any(string.IsNullOrWhiteSpace)==true||r.Channel==null||r.TaskName==null||r.Pattern==null)||next.Tasks.Values.Any(t=>t?.Command==null)||
           next.Agents.Values.Concat(next.Mapping.Values).Concat(next.Watch).Concat(next.Matches).Concat(next.Ignored).Any(v=>v==null))
            throw new InvalidDataException("Incomplete backup data.");
        if(next.Jobs.Any(j=>j.Pending&&!next.Channels.ContainsKey(j.Show.Channel)))
            throw new InvalidDataException("A pending recording needs a missing channel. Restore matching channels and schedules together.");
        if(next.Criteria.Values.Any(v=>v==null||v.Any(c=>c?.Attributes==null||c.Text==null)) || next.Options.Values.Any(v=>v==null))
            throw new InvalidDataException("Invalid settings data.");
    }
}
