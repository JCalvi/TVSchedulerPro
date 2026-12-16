using System.Text;
using System.Xml.Linq;

sealed partial class Classic
{
    static string Upload(string html,string route,string label)
    {
        var form=$$"""
            <center><form onsubmit="sendFile(event)"><label>{{label}} <input type="file" required></label>
            <input type="submit" value="Import"></form></center>
            <script>async function sendFile(e){
              e.preventDefault();
              const r=await fetch('/{{route}}',{method:'POST',body:e.target.querySelector('input').files[0]});
              if(r.ok) location.reload(); else alert(await r.text());
            }</script>
            """;
        return html.Replace("</body>",form+"</body>");
    }
    static HashSet<string> RecordingMasks(State state)=>state.Get("filebrowser.masks",State.Masks).Split([',',';'],StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)
            .Select(x=>"."+x.TrimStart('*','.')).ToHashSet(StringComparer.OrdinalIgnoreCase);
    IEnumerable<FileInfo> RecordingFiles()
    {
        var masks=RecordingMasks(S);
        var listed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in S.Managed)
        {
            var f=new FileInfo(item.File);
            if(f.Exists && masks.Contains(f.Extension) && listed.Add(f.FullName)) yield return f;
        }
        foreach(var dir in S.Paths.Where(Directory.Exists))
            foreach(var f in new DirectoryInfo(dir).EnumerateFiles().OrderByDescending(f=>f.LastWriteTime))
                if(masks.Contains(f.Extension) && listed.Add(f.FullName)) yield return f;
    }
    IResult Files()
    {
        const string route="/servlet/FileManagementDataRes";
        if(Action=="task")return Change(route,()=>{
            var saved=S.Managed.SingleOrDefault(f=>f.File==Q("file"))??throw new InvalidDataException("Unknown file.");
            var info=new FileInfo(saved.File);
            if(!info.Exists||info.LinkTarget!=null||info.Length!=saved.Size||info.LastWriteTimeUtc!=saved.Modified||S.Tasks.GetValueOrDefault(Q("task"))?.Enabled!=true)
                throw new InvalidDataException("File or task unavailable.");
            _=TaskQueue.Start(store,Q("task"),saved.File);
        });
        if(Action=="01")
        {
            var target=S.Managed.SingleOrDefault(f=>f.File==Q("file"))??throw new InvalidDataException("Unknown recording.");
            return Change(route,()=>store.Update(s=>{
                var f=new FileInfo(target.File);
                if(!s.Managed.Contains(target)||!f.Exists||f.LinkTarget!=null||f.Length!=target.Size||f.LastWriteTimeUtc!=target.Modified)
                    throw new InvalidDataException("Recording changed. No file deleted.");
                f.Delete();
                return s with {Managed=s.Managed.Where(x=>x!=target).ToList()};
            }));
        }
        var known=S.Managed.ToDictionary(x=>x.File,StringComparer.OrdinalIgnoreCase);
        if(Action=="play")
        {
            // Only locally tracked completed recordings may be streamed by the service.
            if(!S.OnDefaultPlay||!known.TryGetValue(Q("file"),out var entry)) return Results.NotFound();
            var f=new FileInfo(entry.File);
            if(!f.Exists||f.LinkTarget!=null||entry.Size!=f.Length||entry.Modified!=f.LastWriteTimeUtc) return Results.NotFound();
            return Results.File(f.FullName,f.Extension==".ts"?"video/mp2t":"video/mpeg",enableRangeProcessing:true);
        }
        var state=S;
        var dir=Q("path",Q("dir"));
        var roots=state.Paths.Select(Path.GetFullPath).Select(p=>Path.TrimEndingDirectorySeparator(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        string FolderLink(string folder,string title)=>$"<strong><a class='noUnder' href='{route}?path={U(folder)}'>{H(title)}</a></strong>";
        string Layout(string header,string rows)=>Template("FileList",("tableHeader",header),("fileList",rows));
        if(dir=="")
        {
            string PathRow(string root)
            {
                string free="Unavailable";
                try
                {
                    if(Directory.Exists(root))
                    {
                        long mb=new DriveInfo(Path.GetPathRoot(root)!).AvailableFreeSpace/1048576;
                        free=$"{mb:N0} MB Free";
                    }
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException) { }
                return "<tr><td>"+FolderLink(root,$"{root} ({free})")+"</td></tr>";
            }
            return Html(Layout("<tr><td class='itemheading' nowrap><strong>Capture Paths</strong></td></tr>",
                string.Concat(roots.Order(StringComparer.OrdinalIgnoreCase).Select(PathRow))));
        }
        if(!Path.IsPathFullyQualified(dir))return Results.NotFound();
        var folder=new DirectoryInfo(dir);
        var full=Path.TrimEndingDirectorySeparator(folder.FullName);
        bool rootPath=roots.Contains(full,StringComparer.OrdinalIgnoreCase);
        // Check the configured ancestor before accessing any user-supplied path.
        var parents=new Stack<DirectoryInfo>();
        for(var d=folder;!roots.Contains(Path.TrimEndingDirectorySeparator(d.FullName),StringComparer.OrdinalIgnoreCase);)
        {
            parents.Push(d);
            if(d.Parent==null)return Results.NotFound();
            d=d.Parent;
        }
        var back=rootPath?$"<strong><a class='noUnder' href='{route}'>..</a></strong>":FolderLink(folder.Parent!.FullName,"..");
        var header=$"<tr><td colspan='3'>{back}</td></tr>";
        try
        {
            if(parents.Any(d=>!d.Exists || (d.Attributes & FileAttributes.ReparsePoint)!=0) || !folder.Exists)
                return Html(Layout(header,Row("Folder unavailable")));
            var folders=folder.GetDirectories().Where(d=>(d.Attributes&(FileAttributes.Hidden|FileAttributes.ReparsePoint))==0)
                .OrderBy(d=>d.Name,StringComparer.OrdinalIgnoreCase);
            var links=string.Concat(folders.Select(d=>$"<tr><td colspan='3'>{FolderLink(d.FullName,d.Name)}</td></tr>"));
            var masks=RecordingMasks(state);
            var rows=new StringBuilder();
            foreach(var f in folder.GetFiles().Where(f=>masks.Contains(f.Extension)&&(f.Attributes&(FileAttributes.Hidden|FileAttributes.ReparsePoint))==0)
                .OrderBy(f=>f.Name,StringComparer.OrdinalIgnoreCase))
            {
                string link="";
                if(known.ContainsKey(f.FullName))
                {
                    link=Icon(route+"?action=01&file="+U(f.FullName),"delete","Delete recording");
                    foreach(var task in state.Tasks.Where(t=>t.Value.Enabled))
                        link+=Icon(route+"?action=task&task="+U(task.Key)+"&file="+U(f.FullName),"RunTask",task.Key);
                    if(state.OnDefaultPlay) link+=Icon(route+"?action=play&file="+U(f.FullName),"play","Play Now");
                }
                rows.Append($"<tr><td nowrap width='95%' class='separator'>{H(f.Name)}</td><td nowrap class='separator'>{f.Length/1024:N0} KB</td><td nowrap class='separator'>{link}</td></tr>");
            }
            return Html(Layout(header,state.Int("filebrowser.dirsattop",1)==1?links+rows:rows.ToString()+links));
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException)
        {
            return Html(Layout(header,Row("Folder unavailable")));
        }
    }
    async Task<IResult> SystemPage()
    {
        switch(Action)
        {
            case "01":return Results.Text($"{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(S)}-{guide.Shows.GetHashCode()}-{DateTime.Now:yyyyMMddHHmm}");
            case "04":return Html(await Cards());
            case "13":case "14":case "15":case "16":
                var found=Action=="13"?await devices():new Dictionary<string,string>();
                return Change(Sys+"?action=04",()=>store.Update(s=>{
                    if(s.Jobs.Any(Running)) throw new InvalidOperationException("A capture is running.");
                    var list=s.Tuners.ToList();
                    var id=Q("tunerID");
                    int i=N("tunerID",-1);
                    if(Action=="13" && found.ContainsKey(id) && !list.Contains(id)) list.Add(id);
                    else if(i>=0 && i<list.Count)
                    {
                        var target=i+(Action=="15"?-1:1);
                        if(Action=="14") list.RemoveAt(i);
                        else if(target>=0 && target<list.Count) (list[i],list[target])=(list[target],list[i]);
                    }
                    return s with {Tuners=list};
                }));
            case "06":return Html(Template("AutoDelItems",("itemList",string.Concat(S.Managed.Where(f=>f.Expires!=DateTimeOffset.MaxValue).Select(f=>Row(H(f.Modified.ToLocalTime()),H(f.File),H(f.Expires.LocalDateTime),$"<a href='?action=keep&amp;file={U(f.File)}'>Keep</a>")))),("autoDelLog",string.Join("<br>",S.Deletions.Select(x=>H(x))))));
            case "keep":return Change(Sys+"?action=06",()=>store.Update(s=>s with {Managed=s.Managed.Select(f=>f.File==Q("file")?f with {Expires=DateTimeOffset.MaxValue}:f).ToList()}));
            case "45":return Html(Template("settings-data",("usingCAPTCHA","false"))
                .Replace("document.saveForm.Schedules.checked == false","document.saveForm.Schedules.checked == false && document.saveForm.AuthSettings.checked == false")
                .Replace("like to load form the settings file.","like to load from the settings file.")
                .Replace("Then enter the security ID and click", "Selected groups replace existing settings. Use a trusted backup and click")
                .Replace("name=\"file\"","name=\"file\" accept=\".zip\" required")
                .Replace("<br><br><br><br><br><br>",""));
            case "38" when post:return SaveBackup();
            case "39" when post:return await LoadBackup();
            case "":return Html(Template("systeminfo",("sysinfo","<table>"+Row("Computer",H(Environment.MachineName))+Row("Operating System",H(Environment.OSVersion))+Row("Architecture",H(System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture))+Row("Processors",Environment.ProcessorCount.ToString())+Row("Memory in use",H(Environment.WorkingSet/1048576+" MB"))+Row("Guide entries",guide.Shows.Count.ToString())+Row("Guide error",H(guide.Error))+Row("Schedules",S.Jobs.Count.ToString())+Row("Recordings",S.Jobs.Count(Running).ToString())+Row("Archive",S.Archive.Count.ToString())+Row(".NET",H(Environment.Version))+Row("Capture Devices",S.Tuners.Count.ToString())+Row("Channels",S.Channels.Count.ToString())+Row("Capture Path",H(S.Folder))+"</table>")));
            default:return await OptionsPage();
        }
    }
    async Task<string> Cards()
    {
        bool ids=Q("showid")=="true";
        var selected=S.Tuners;
        var rows=new StringBuilder($"<tr><td colspan='3' style='border: 1px solid #FFFFFF;'><table width='100%' border='0' cellpadding='0' cellspacing='0'><tr><td><strong>Currently Selected Devices</strong></td><td align='right'><a style='text-decoration:none;color:white;font-size:12px' href='?action=04&showid={(!ids).ToString().ToLowerInvariant()}'>{(ids?"Hide":"Show")} IDs</a></td></tr></table></td></tr>");
        Dictionary<string,string> detected=[];
        var error="";
        try { detected=await devices(); } catch(IOException e) { error=H(e.Message); }
        for(int i=0;i<selected.Count;i++)
        {
            var id=selected[i];
            string Button(string a,string name,int size)=>Icon($"{Sys}?action={a}&tunerID={i}",name,name,size);
            rows.Append(Row(i.ToString(),": "+H(detected.GetValueOrDefault(id,id))+(ids?" ("+H(id)+")":"")+(detected.ContainsKey(id)?"":" <img src='/images/exclaim.png' width='22' height='24'>"),Button("14","delete",24)+" "+Button("15","up01",7)+" "+Button("16","down01",7)));
        }
        if(selected.Count==0) rows.Append("<tr><td colspan='3'>No devices selected</td></tr>");
        rows.Append("<tr><td colspan='3'><strong>&nbsp;</strong></td></tr><tr><td colspan='3' style='border: 1px solid white;'><strong>Devices Available But Not Selected</strong></td></tr>");
        foreach(var (id,name) in detected.Where(d=>!selected.Contains(d.Key)))
            rows.Append(Row("&nbsp;",H(name),Icon(Sys+"?action=13&tunerID="+U(id),"add","ADD")));
        if(error!="") rows.Append("<tr><td colspan='3'>"+error+"</td></tr>");
        return Template("CardSetup",("cardCount",S.Jobs.Count(Running)),("cardList",rows));
    }
    static readonly Lazy<Dictionary<string,string>> Stations=new(()=>File.ReadLines(Path.Combine(Root,"stationdata.list"))
        .Where(l=>!l.StartsWith('#') && l.Contains('=')).Select(l=>l.Split('=',2)).GroupBy(p=>p[0]).ToDictionary(g=>g.Key,g=>g.Last()[1].Trim()));
    string Locations()
    {
        var data=Stations.Value;
        var prefix=Action=="01"?"country.":Action=="02"?$"region.{N("country")}.":$"station.{N("country")}.{N("region")}.";
        var list=new StringBuilder("<table><tr><td><ul>");
        foreach(var (key,name) in data.Where(k=>k.Key.StartsWith(prefix) && (Action!="03"||k.Key.EndsWith(".name"))))
        {
            if(!int.TryParse(key[prefix.Length..].Split('.')[0],out var i)) continue;
            var url=Action switch {
                "01"=>$"?action=02&country={i}",
                "02"=>$"?action=03&country={N("country")}&region={i}",
                _=>$"?action=04&freq={data.GetValueOrDefault(prefix+i+".freq")}&band={data.GetValueOrDefault(prefix+i+".band")}"
            };
            list.Append($"<li><a class='noUnder' href='{H(url)}'>{H(name)}</a></li>");
        }
        if(Action=="03") list.Append($"<li><a class='noUnder' href='?action=07&country={N("country")}&region={N("region")}'>SCAN ALL</a></li>");
        list.Append("</ul></td></tr></table>");
        return Action switch {"01"=>Template("channel-countrylist",("countries",list)),"02"=>Template("channel-regionlist",("regions",list)),_=>Template("channel-stationlist",("stations",list))};
    }
    static XElement ChannelXml(Channel c)=>new("channel",A("name",c.Name),new XElement("frequency",c.Frequency),
        new XElement("bandwidth",c.Bandwidth),new XElement("program_id",c.ProgramId),new XElement("video_id",c.Video),
        new XElement("audio_id",A("type",c.AudioType),c.Audio),new XElement("capture_type",c.Mode));
    async Task<IResult> Channels()
    {
        var channels=S.Channels;
        switch(Action)
        {
            case "01":case "02":case "03":return Html(Locations());
            case "04":case "07":case "08":
                if(!post) return Html(Page("Channel Scan","<form method='post'><input type='submit' value='Scan'></form>"));
                var prefix=$"station.{N("country")}.{N("region")}.";
                var targets=Action switch {
                    "04"=>new[]{(N("freq"),N("band"))},
                    "07"=>Stations.Value.Where(p=>p.Key.StartsWith(prefix) && p.Key.EndsWith(".freq"))
                        .Select(p=>(int.Parse(p.Value),int.Parse(Stations.Value[p.Key[..^4]+"band"]))).Distinct().ToArray(),
                    _=>channels.Values.Select(c=>c.Mux).Distinct().ToArray()
                };
                var result=new StringBuilder("<form method='post'><input type='hidden' name='action' value='05'><table>");
                int index=0;
                foreach(var (frequency,band) in targets)
                    foreach(var c in await recorder.Scan(frequency,band))
                        result.Append(Row($"<input type='checkbox' name='channel{index++}' value='{H(ChannelXml(c))}' checked>",H(c.Name),frequency.ToString(),c.ProgramId.ToString()));
                return Html(Template("channel-scanresult",("scanresult",result+"</table><input type='submit' value='Add Selected'></form>")));
            case "05":case "11":case "import":
                return Change(Chan,()=>{
                    var input=Action switch {
                        "11"=>new[]{new Channel(Q("name"),N("freq"),N("band"),N("programid"),N("videoid",-1),N("audioid",-1),N("audioType",1),N("captureType",2))},
                        "05"=>fields.Where(k=>k.Key.StartsWith("channel")).Select(k=>Import.Legacy(XElement.Parse(k.Value))).ToArray(),
                        _=>Import.Xml(new MemoryStream(Encoding.UTF8.GetBytes(Q("data")))).Elements("channel").Select(Import.Legacy).ToArray()
                    };
                    store.Update(s=>{
                        var copy=new Dictionary<string,Channel>(s.Channels);
                        foreach(var c in input) { c.Validate(); copy[c.Name]=c; }
                        if(Action=="11" && Q("oldName")!="" && Q("oldName")!=Q("name"))
                        {
                            if(s.Jobs.Any(j=>j.Pending && j.Show.Channel==Q("oldName"))) throw new InvalidDataException("Channel has pending schedules.");
                            copy.Remove(Q("oldName"));
                        }
                        return s with {Channels=copy};
                    });
                    guide.Reload();
                });
            case "06":return Change(Chan,()=>{
                store.Update(s=>{
                    var name=Q("ID",Q("name"));
                    if(s.Jobs.Any(j=>j.Pending && j.Show.Channel==name)) throw new InvalidDataException("Channel has pending schedules.");
                    var copy=new Dictionary<string,Channel>(s.Channels);
                    copy.Remove(name);
                    return s with {Channels=copy,Mapping=s.Mapping.Where(p=>p.Value!=name).ToDictionary(p=>p.Key,p=>p.Value)};
                });
                guide.Reload();
            });
            case "09":
                if(!channels.TryGetValue(Q("ID",Q("name")),out var current)) return Go(Chan);
                return Html(Template("channel-details",("name",H(current.Name)),("chanOldName",H(current.Name)),("frequency",current.Frequency),("bandwidth",current.Bandwidth),
                    ("programid",current.ProgramId),("videopid",current.Video),("audiopid",current.Audio),
                    ("audioType",Option("1","MPEG",current.AudioType==1)+Option("2","AC3",current.AudioType==2)),
                    ("captureType",Option("-1","AutoSelect",current.Mode==-1)+string.Concat(Modes.Select((m,i)=>Option(i.ToString(),m,current.Mode==i))))));
            case "10":return Results.File(Encoding.UTF8.GetBytes(new XElement("channels",channels.Values.Select(ChannelXml)).ToString()),"application/xml","Channels.xml");
            case "12":return Html(Upload(Template("ImportForm",("title","Import Channels"),("action",Chan+"?action=import"),("usingCAPTCHA","false")),"channels","Channels.xml"));
            default:
                var rows=string.Concat(channels.Values.OrderBy(c=>c.Name).Select(c=>
                    $"<tr><td nowrap><span class='channelName'>{H(c.Name)}</span></td>"+
                    $"<td class='channelInfo'>{c.Frequency}</td><td class='channelInfo'>{c.Bandwidth}</td><td class='channelInfo'>{c.ProgramId}</td>"+
                    $"<td class='channelInfo'>{c.Video}</td><td class='channelInfo'>{c.Audio}-{(c.AudioType==2?"AC3":"MPG")}</td>"+
                    $"<td class='channelInfo'>{Modes.ElementAtOrDefault(c.Mode)??"AutoSelect"}</td><td class='channelInfo'> "+
                    Icon(Chan+"?action=06&ID="+U(c.Name),"delete","Delete Channel")+" "+Icon(Chan+"?action=09&ID="+U(c.Name),"edit","Edit Channel")+"</td></tr>"));
                return Html(Template("channels",("channels",rows)));
        }
    }
}
