using System.Text;
using System.Xml.Linq;

sealed partial class Classic
{
    static string Upload(string html,string route,string label)
    {
        var form=$$"""
            <div class="uploadPanel"><form class="{{(label=="XMLTV"?"xmltvUpload":"fileUpload")}}" onsubmit="sendFile(event)"><label>{{label}} <input type="file" required></label>
            <input type="submit" value="{{(label=="XMLTV"?"Load XMLTV":"Import")}}"></form></div>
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
    // A listing authorises actions on that exact file snapshot, without adding
    // older recordings to the scheduler's automatic retention list.
    static readonly byte[] fileKey=System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    static string FileStamp(FileInfo f,bool play)=>Convert.ToHexString(System.Security.Cryptography.HMACSHA256.HashData(fileKey,
        Encoding.UTF8.GetBytes(play?$"stream|{f.FullName}|{f.CreationTimeUtc.Ticks}":$"{f.FullName}|{f.CreationTimeUtc.Ticks}|{f.LastWriteTimeUtc.Ticks}|{f.Length}")));
    const string PlayScript="""
        <script>
        document.addEventListener('click',async event=>{
          const button=event.target.closest('button[data-play]');
          if(!button || button.disabled)return;
          button.disabled=true;
          try {
            const result=await fetch(button.dataset.play,{method:'POST'});
            if(result.status===204)return;
            if(result.status===503)alert('Start the TV Scheduler Pro Windows tray and try again.');
            else if(result.status===422)alert('Windows could not open the recording. Check folder permissions and the default app for this file type.');
            else alert('Recording unavailable. Refresh the file list and try again.');
          } catch { alert('Could not contact the recorder.'); }
          finally { button.disabled=false; }
        });
        </script>
        """;
    internal static bool Media(FileInfo f)=>f.Extension.ToLowerInvariant() is ".ts" or ".tp" or ".mpg" or ".mpeg" or ".dvr-ms" or ".rec" or ".pva" or ".avi" or ".mpv" or ".mpa" or ".mp4" or ".mkv" or ".m2ts";
    static bool CaptureFolder(DirectoryInfo folder,string[] roots)
    {
        var parents=new Stack<DirectoryInfo>();
        for(var d=folder;d!=null;d=d.Parent)
        {
            parents.Push(d);
            if(roots.Contains(Path.TrimEndingDirectorySeparator(d.FullName),StringComparer.OrdinalIgnoreCase))
                return parents.All(p=>p.Exists && (p.Attributes & FileAttributes.ReparsePoint)==0);
        }
        return false;
    }
    IResult Files(HttpContext? ctx=null)
    {
        long started=System.Diagnostics.Stopwatch.GetTimestamp();
        const string route="/servlet/FileManagementDataRes";
        var state=S;
        var roots=state.Paths.Where(State.Local).Select(Path.GetFullPath).Select(p=>Path.TrimEndingDirectorySeparator(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var masks=RecordingMasks(state);
        var known=state.Managed.ToLookup(x=>x.File,StringComparer.OrdinalIgnoreCase);
        var sort=Q("sort",ctx?.Request.Cookies["tvsp-files"]??"newest");
        if(sort is not ("oldest" or "az" or "za"))sort="newest";
        if(ctx!=null && Q("sort")!="")ctx.Response.Cookies.Append("tvsp-files",sort,new CookieOptions{MaxAge=TimeSpan.FromDays(365),SameSite=SameSiteMode.Strict});
        string Location(string directory)=>route+"?path="+U(directory)+"&sort="+sort;
        bool Visible(FileInfo f)=>masks.Contains(f.Extension)&&(f.Attributes&(FileAttributes.Hidden|FileAttributes.ReparsePoint|FileAttributes.Directory))==0;
        bool Tracked(FileInfo f)=>known[f.FullName].Any(x=>x.Size==f.Length && x.Modified==f.LastWriteTimeUtc);
        bool Busy(FileInfo f)=>S.Jobs.Any(j=>Running(j)&&f.FullName.Equals(j.File,StringComparison.OrdinalIgnoreCase));
        string FileArgs(FileInfo f,bool play=false)=>"&file="+U(f.FullName)+"&stamp="+FileStamp(f,play)+"&sort="+sort;
        if(Action is "01" or "02" or "task" or "play")
        {
            if((Action is "01" or "task" or "play")&&!post)return Results.StatusCode(405);
            if(!State.Local(Q("file")))return Results.NotFound();
            var file=new FileInfo(Q("file"));
            if(file.Directory==null || !CaptureFolder(file.Directory,roots))return Results.NotFound();
            var destination=Location(file.DirectoryName!);
            bool Valid()
            {
                file.Refresh();
                return file.Exists && Visible(file) && (ctx==null?Tracked(file):
                    (Media(file)||Tracked(file)) && FileStamp(file,Action=="play")==Q("stamp"));
            }
            if(!Valid())return Results.NotFound();
            if(Action=="play")
            {
                if(!state.OnDefaultPlay || !Media(file))return Results.NotFound();
                return new Playback(file.FullName);
            }
            if(Busy(file))throw new InvalidDataException("Recording in progress. Wait for it to finish.");
            if(Action=="02")
            {
                var tasks=string.Concat(state.Tasks.Where(t=>t.Value.Enabled).OrderBy(t=>t.Key).Select(t=>
                    $"<tr><td class='itemheading'><a class='noUnder' href='{H(route+"?action=task&task="+U(t.Key)+FileArgs(file))}'>{H(t.Key)}</a></td></tr>"));
                return Html(Template("CommandList",("filename",H(file.Name)),("backURL",H(destination)),
                    ("commandList",tasks==""?Row("No enabled tasks."):tasks)));
            }
            if(Action=="task")return Change(destination,()=>{
                if(state.Tasks.GetValueOrDefault(Q("task"))?.Enabled!=true)throw new InvalidDataException("Task unavailable.");
                _=TaskQueue.Start(store,Q("task"),file.FullName);
            });
            return Change(destination,()=>{
                if(Busy(file)||!Valid())throw new InvalidDataException("Recording changed. No file deleted.");
                var revision=PvrCatalogue.Revision(file);
                PvrCatalogue.DeleteFile(store,file.FullName,revision);
            });
        }
        var dir=Q("path",Q("dir"));
        if(dir=="" && roots.Length==1 && !Flag("locations") && Directory.Exists(roots[0]))dir=roots[0];
        string FolderLink(string folder,string title)=>$"<strong><a class='noUnder' href='{H(Location(folder))}'>{H(title)}</a></strong>";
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
            var pathRows=string.Concat(roots.Order(StringComparer.OrdinalIgnoreCase).Select(PathRow));
            if(keyboard)return Html(Layout("<tr><td class='itemheading' nowrap><strong>Capture Paths</strong></td></tr>",pathRows));
            var result=Html(Screen("Capture Paths","<div class='bar pageHeading'><h1>Capture Paths</h1></div><section class='dataList'><div class='scroll'><table class='standardTable captureFolders'><thead><tr><th>Folder</th></tr></thead><tbody>"+(pathRows==""?"<tr><td class='emptyState'>No capture paths configured</td></tr>":pathRows)+"</tbody></table></div></section>"));
            PvrCatalogue.WebTiming(ctx,started);
            return result;
        }
        if(!State.Local(dir))return Results.NotFound();
        var folder=new DirectoryInfo(dir);
        var full=Path.TrimEndingDirectorySeparator(folder.FullName);
        bool rootPath=roots.Contains(full,StringComparer.OrdinalIgnoreCase);
        var back=rootPath?route+"?locations=1":Location(folder.Parent?.FullName??"");
        var choices=Option("newest","Newest first",sort=="newest")+Option("oldest","Oldest first",sort=="oldest")+
            Option("az","Name A–Z",sort=="az")+Option("za","Name Z–A",sort=="za");
        var header=$"""
            <tr><td><strong><a class='noUnder' href='{H(back)}'><img src='/images/back.png' align='absmiddle' width='24' height='24' border='0'> Back</a></strong></td>
            <td colspan='2' align='right' nowrap><form style='margin:0' method='get' action='{route}'>
            <input type='hidden' name='path' value='{H(full)}'><label>Sort <select name='sort' onchange='this.form.submit()'>{choices}</select></label></form></td></tr>
            """;
        try
        {
            if(!CaptureFolder(folder,roots))return Results.NotFound();
            var folders=folder.GetDirectories().Where(d=>(d.Attributes&(FileAttributes.Hidden|FileAttributes.ReparsePoint))==0)
                .OrderBy(d=>d.Name,StringComparer.OrdinalIgnoreCase);
            var links=string.Concat(folders.Select(d=>$"<tr><td colspan='{(keyboard?3:5)}'>{FolderLink(d.FullName,d.Name)}</td></tr>"));
            PvrCatalogue.CacheTiming timing=default;
            var metadata=keyboard?null:PvrCatalogue.WebSnapshot(state,ctx,out timing).ToDictionary(e=>e.Path,e=>e.Recording,StringComparer.OrdinalIgnoreCase);
            var rows=new StringBuilder();
            var files=folder.GetFiles().Where(Visible);
            var comparer=StringComparer.OrdinalIgnoreCase;
            var ordered=sort switch {
                "az"=>files.OrderBy(f=>f.Name,comparer),
                "za"=>files.OrderByDescending(f=>f.Name,comparer),
                "oldest"=>files.OrderBy(f=>f.LastWriteTimeUtc).ThenBy(f=>f.Name,comparer),
                _=>files.OrderByDescending(f=>f.LastWriteTimeUtc).ThenBy(f=>f.Name,comparer)};
            foreach(var f in ordered)
            {
                string link="";
                if(Media(f)||Tracked(f))
                {
                    var args=FileArgs(f);
                    if(!Busy(f))
                        link=Icon(route+"?action=01"+args,"delete","Delete recording")+" "+Icon(route+"?action=02"+args,"RunTask","Run Task");
                    if(state.OnDefaultPlay && Media(f))
                        link+=$" <button type='button' style='background:none;border:0;padding:0;cursor:pointer;vertical-align:middle' data-play='{H(route+"?action=play"+FileArgs(f,true))}' title='Play in default Windows app'><img src='/images/play.png' width='24' height='24' alt='Play Now'></button>";
                }
                if(!keyboard && link!="")link=$"<span class='recordingActions'>{link}</span>";
                if(keyboard)rows.Append($"<tr><td nowrap width='95%' class='separator'>{H(f.Name)}</td><td nowrap class='separator'>{f.Length/1024:N0} KB</td><td nowrap class='separator'>{link}</td></tr>");
                else
                {
                    var info=metadata?.GetValueOrDefault(f.FullName);
                    var detail=info?.EpisodeTitle??"";
                    var name=$"<span title='{H(info?.Description??"")}'>{H(f.Name)}</span>";
                    if(detail!="")name+=$"<small class='recordingEpisode'>{H(detail)}</small>";
                    var channel=info?.Channel??"";
                    rows.Append($"<tr><td class='separator recordingName'>{name}</td><td class='separator recordingChannel'>{H(channel)}</td><td class='separator recordingDuration'>{H(RecordingDuration(info))}</td><td class='separator recordingSize'>{f.Length/1024:N0} KB</td><td class='separator'>{link}</td></tr>");
                }
            }
            var fileRows=state.Int("filebrowser.dirsattop",1)==1?links+rows:rows.ToString()+links;
            if(keyboard)return Html(Layout(header+PlayScript,fileRows));
            if(fileRows=="")fileRows="<tr><td colspan='5' class='emptyState'>No recordings in this folder.</td></tr>";
            var result=Html(Screen("Recorded Files",$"""
                <div id="recordingsHeading" class="bar pageHeading"><h1>Recorded Files</h1><form class="headingForm flex" method="get" action="{route}">
                <input type="hidden" name="path" value="{H(full)}"><label>Sort <select name="sort" onchange="this.form.submit()">{choices}</select></label></form></div>
                <a class="recordingsBack" href="{H(back)}"><img src="/images/back.png" width="23" height="23" alt="">Back</a>
                <section class="dataList"><div class="scroll"><table class="standardTable recordingTable"><colgroup><col><col style="width:180px"><col style="width:100px"><col style="width:145px"><col style="width:130px"></colgroup>
                <thead><tr><th>File Name</th><th>Channel</th><th>Duration</th><th>Size</th><th>Actions</th></tr></thead><tbody>{fileRows}</tbody></table></div></section>
                """,PlayScript));
            PvrCatalogue.WebTiming(ctx,started,timing);
            return result;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException)
        {
            return Html(Layout(header,Row("Folder unavailable")));
        }
    }
    string SettingsBackupPage()
    {
        var html=Template("settings-data",("usingCAPTCHA","false"))
                .Replace("System Setup Data","System Setup Data (includes email settings)")
                .Replace("document.saveForm.Schedules.checked == false","document.saveForm.Schedules.checked == false && document.saveForm.AuthSettings.checked == false")
                .Replace("like to load form the settings file.","like to load from the settings file.")
                .Replace("Then enter the security ID and click", "Selected groups replace existing settings. Use a trusted backup and click")
                .Replace("name=\"file\"","name=\"file\" accept=\".zip\" required")
                .Replace("<br><br><br><br><br><br>","");
        var migration=$$"""
            <tr><td colspan="2"><img src="/images/import.png" width="24" height="24" alt="">
            <span class="areaTitle">Import individual legacy files</span></td></tr>
            <tr><td>Import Channels.xml first. Times.sof adds pending timers and imports history.
            CaptureDevices.sof selects matching installed tuners.</td></tr>
            <tr><td class="backupControls">
            <form name="legacyImport" action="{{Sys}}?action=legacyImport" method="post" enctype="multipart/form-data">
              <label>Times.sof or CaptureDevices.sof <input type="file" name="file" accept=".sof" required></label>
              <div class="formFooter">{{(S.On("security.captcha")?Challenge("legacyImport"):"")}}<input type="submit" value="Import SOF"></div>
            </form></td></tr>
            """;
        return html.Insert(html.LastIndexOf("</table>",StringComparison.OrdinalIgnoreCase),migration);
    }
    async Task<IResult> SystemPage()
    {
        switch(Action)
        {
            case "01":return Results.Text($"{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(S)}-{guide.Shows.GetHashCode()}-{DateTime.Now:yyyyMMddHHmm}");
            case "04":return Html(await Cards());
            case "40":return Html(Producers(await recorder.Producers()));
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
            case "45":return Html(SettingsBackupPage());
            case "legacyImport":return post?await ImportLegacyFile():Results.StatusCode(405);
            case "38" when post:return SaveBackup();
            case "39" when post:return await LoadBackup();
            case "":return Html(Template("systeminfo",("sysinfo","<table>"+Row("Computer",H(Environment.MachineName))+Row("Operating System",H(Environment.OSVersion))+Row("Architecture",H(System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture))+Row("Processors",Environment.ProcessorCount.ToString())+Row("Memory in use",H(Environment.WorkingSet/1048576+" MB"))+Row("Guide entries",guide.Shows.Count.ToString())+Row("Guide error",H(guide.Error))+Row("Schedules",S.Jobs.Count.ToString())+Row("Recordings",S.Jobs.Count(Running).ToString())+Row("Archive",S.Archive.Count.ToString())+Row(".NET",H(Environment.Version))+Row("Capture Devices",S.Tuners.Count.ToString())+Row("Channels",S.Channels.Count.ToString())+Row("Capture Path",H(S.Folder))+"</table>"))
                .Replace("<a class=\"noUnder\" href=\"/servlet/SystemDataRes?action=11\"><strong>Show Java Environment</strong></a><br>",""));
            default:return await OptionsPage();
        }
    }
    async Task<string> Cards()
    {
        bool ids=Q("showid")=="true";
        var selected=S.Tuners;
        var rows=new StringBuilder();
        var available=new StringBuilder();
        Dictionary<string,string> detected=[];
        var error="";
        try { detected=await devices(); } catch(IOException ex) { error=H(ex.Message); }
        for(int i=0;i<selected.Count;i++)
        {
            var id=selected[i];
            string Button(string action,string name,string label)=>Icon($"{Sys}?action={action}&tunerID={i}",name,label);
            rows.Append(Row(i.ToString(),H(detected.GetValueOrDefault(id,id))+(ids?" ("+H(id)+")":"")+(detected.ContainsKey(id)?"":" <img src='/images/exclaim.png' width='22' height='24' alt='Missing device'>"),
                "<div class='rowActions'>"+Button("14","delete","Remove")+(i>0?Button("15","up01","Move up"):"<span></span>")+(i+1<selected.Count?Button("16","down01","Move down"):"<span></span>")+"</div>"));
        }
        if(selected.Count==0) rows.Append("<tr><td colspan='3'>No devices selected</td></tr>");
        foreach(var (id,name) in detected.Where(d=>!selected.Contains(d.Key)))
            available.Append(Row("",H(name)+(ids?" ("+H(id)+")":""),"<div class='rowActions'>"+Icon(Sys+"?action=13&tunerID="+U(id),"add","Add")+"</div>"));
        if(available.Length==0)available.Append("<tr><td colspan='3'>No additional devices available</td></tr>");
        string Table(string title,string contents)=>"<section class='dataList'>"+Band("cardsetup",title)+
            "<div class='scroll'><table class='standardTable deviceTable'><colgroup><col style='width:72px'><col><col style='width:150px'></colgroup><thead><tr><th>Order</th><th>Device</th><th>Actions</th></tr></thead><tbody>"+contents+"</tbody></table></div></section>";
        var body="<div class='bar pageHeading'><h1>Device Selection</h1>"+Tool(Sys+"?action=04&showid="+(!ids).ToString().ToLowerInvariant(),"info",ids?"Hide IDs":"Show IDs")+"</div>"+
            (S.Jobs.Any(Running)?"<section class='pad'>A capture is running. Device changes are unavailable until it finishes.</section>":"")+
            (error==""?"":"<section class='pad'>"+error+"</section>")+Table("Currently Selected Devices",rows.ToString())+
            Table("Devices Available But Not Selected",available.ToString())+
            "<section>"+Band("help","Device information")+"<div class='pad'>Use the arrows to change tuner priority. Remove or add devices using the action icons. Show IDs to inspect unique device identifiers. Missing devices are marked with a warning icon.</div></section>";
        return Screen("Device Selection",body);
    }
    string Locations()
    {
        var data=Acma.Current(store.DataDirectory);
        var message=Q("acma");
        var update=Action=="01"?$"""
            <form method="post" action="{Chan}?action=updateStations" class="pad" style="display:flex;align-items:center;flex-wrap:wrap;gap:12px" onsubmit="this.querySelector('button').disabled=true;this.querySelector('button').textContent='Checking ACMA…'">
              <div style="flex:1 1 260px"><strong>Australian transmitter list</strong><br><small>{H(Acma.Description(data))}</small></div>
              <button type="submit">Update frequency list</button>
              {(message==""?"":$"<div role='status' style='width:100%'>{H(message)}</div>")}
            </form>
            <details class="pad"><summary>Scan a specific frequency</summary>
              <form method="post" action="{Chan}?action=04" class="flex">
                <label>Frequency (kHz) <input type="number" name="freq" value="177500" min="1" required></label>
                <label>Bandwidth (MHz) <input type="number" name="band" value="7" min="1" required></label>
                <button type="submit">Scan frequency</button>
              </form>
            </details>
            <details class="pad"><summary>Import ACMA ZIP manually</summary>
              <p>Download <strong>Broadcast Transmitter Excel</strong> from the <a href="https://www.acma.gov.au/list-transmitters-licence-broadcast" target="_blank" rel="noopener noreferrer">ACMA transmitter list</a>. Use the publication date shown on that page.</p>
              <form method="post" enctype="multipart/form-data" action="{Chan}?action=importStations" style="display:flex;align-items:center;flex-wrap:wrap;gap:12px">
                <input aria-label="ACMA ZIP" type="file" name="file" accept=".zip" required>
                <label>Published <input type="date" name="published" required></label>
                <button type="submit">Import ZIP</button>
              </form>
            </details>
            """:"";
        int country=N("country"),region=N("region");
        var title=Action switch {"01"=>"Select country","02"=>"Select region",_=>"Select station"};
        var prefix=Action switch {"01"=>"country.","02"=>$"region.{country}.",_=>$"station.{country}.{region}."};
        var back=Action switch {"01"=>Chan,"02"=>Chan+"?action=01",_=>$"{Chan}?action=02&country={country}"};
        var backLabel=Action switch {"01"=>"Channel setup","02"=>"Select country",_=>"Select region"};
        var countryName=data.GetValueOrDefault($"country.{country}","");
        var regionName=data.GetValueOrDefault($"region.{country}.{region}","");
        var context=Action switch {"01"=>"Channel scan","02"=>countryName,_=>countryName+" / "+regionName};
        var rows=new StringBuilder();
        var counts=Action=="01"?data.Keys.Where(k=>k.StartsWith("region.")).GroupBy(k=>k.Split('.')[1]).ToDictionary(g=>g.Key,g=>g.Count()):null;
        foreach(var (key,name) in data.Where(k=>k.Key.StartsWith(prefix) && (Action!="03"||k.Key.EndsWith(".name"))))
        {
            if(!int.TryParse(key[prefix.Length..].Split('.')[0],out var i))continue;
            if(Action=="03")
            {
                if(!int.TryParse(data.GetValueOrDefault(prefix+i+".freq"),out var freq)||
                   !int.TryParse(data.GetValueOrDefault(prefix+i+".band"),out var band))continue;
                rows.Append($"<button class='locationRow' type='submit' formaction='{Chan}?action=04&amp;freq={freq}&amp;band={band}'><span>{H(name)}</span><small>{freq} kHz · {band} MHz</small><strong>Scan</strong></button>");
                continue;
            }
            var url=Action=="01"?$"?action=02&country={i}":$"?action=03&country={country}&region={i}";
            int count=counts?.GetValueOrDefault(i.ToString())??0;
            var detail=counts==null?"":$"<small>{count} {(count==1?"region":"regions")}</small>";
            rows.Append($"<a class='locationRow' href='{H(url)}'><span>{H(name)}</span>{detail}<i aria-hidden='true'></i></a>");
        }
        string tools=Action switch {
            "02"=>"<input id='locationSearch' type='search' placeholder='Find a region' aria-label='Find a region'>",
            "03" when rows.Length>0=>$"<button class='primary' type='submit' formaction='{Chan}?action=07&amp;country={country}&amp;region={region}'>Scan all stations</button>",
            _=>""
        };
        return Screen(title,$$"""
            <a hidden href="{{H(back)}}"><img src="/images/back.png" alt="">{{backLabel}}</a>
            <section class="locationPicker" aria-labelledby="locationTitle">
              {{update}}
              <form method="post" id="locationForm">
                <input type="hidden" name="listVersion" value="{{H(data.GetValueOrDefault("acma.published","bundled"))}}">
                <div class="locationTop">
                  <div><small>{{H(context)}} · Step {{N("action")}} of 3</small><h1 id="locationTitle">{{title}}</h1></div>
                  {{tools}}
                </div>
                <div class="locationRows">{{rows}}</div>
                <p class="pad" role="status" id="locationNote" {{(rows.Length>0?"hidden":"")}}>No locations available.</p>
              </form>
            </section>
            <script>
              (()=>{
                const search=document.getElementById('locationSearch');
                const note=document.getElementById('locationNote');
                const rows=document.querySelectorAll('.locationRow');
                function filter(){
                  const q=search.value.trim().toLowerCase();
                  let count=0;
                  for(const row of rows){
                    row.hidden=!row.textContent.toLowerCase().includes(q);
                    if(!row.hidden)count++;
                  }
                  note.textContent='No regions match your search.';
                  note.hidden=count>0;
                }
                if(search){
                  search.addEventListener('input',filter);
                  window.addEventListener('pageshow',filter);
                }
                const form=document.getElementById('locationForm');
                form.onsubmit=e=>{
                  if(!e.submitter||form.hasAttribute('aria-busy')){e.preventDefault();return}
                  form.setAttribute('aria-busy','true');
                  note.hidden=false;
                  note.textContent='Scanning…';
                  e.submitter.textContent='Scanning…';
                };
                window.addEventListener('pageshow',()=>{
                  if(form.hasAttribute('aria-busy'))location.reload();
                });
              })();
            </script>
            """);
    }
    static XElement ChannelXml(Channel c)=>new("channel",A("name",c.Name),new XElement("frequency",c.Frequency),
        new XElement("bandwidth",c.Bandwidth),new XElement("program_id",c.ProgramId),new XElement("video_id",c.Video),
        new XElement("audio_id",A("type",c.AudioType),c.Audio),new XElement("capture_type",c.Mode));
    async Task<IResult> Channels()
    {
        var channels=S.Channels;
        switch(Action)
        {
            case "importStations":case "updateStations":
                if(!post)return Results.StatusCode(405);
                string resultText;
                try {resultText=await Acma.Refresh(store.DataDirectory,CancellationToken.None,
                    Action=="importStations"?upload??throw new InvalidDataException("Select an ACMA ZIP."):null,Q("published"));}
                catch(Exception ex)
                {
                    Console.Error.WriteLine("ACMA update failed: "+ex.Message);
                    resultText=ex is InvalidDataException ? ex.Message : "Frequency update failed. Existing frequencies retained.";
                }
                return Go(Chan+"?action=01&acma="+U(resultText));
            case "01":case "02":case "03":return Html(Locations());
            case "08":return await ScanPids();
            case "applyPids":return Change(Chan,()=>store.Update(s=>ApplyPids(s,
                fields.Where(k=>k.Key.StartsWith("pid",StringComparison.Ordinal)).Select(k=>k.Value))));
            case "04":case "07":
                if(!post) return Html(Page("Channel Scan","<form method='post'><input type='submit' value='Scan'></form>"));
                var stations=Acma.Current(store.DataDirectory);
                if(Action=="07" && Q("listVersion")!="" && Q("listVersion")!=stations.GetValueOrDefault("acma.published","bundled"))
                    return Go(Chan+"?action=01&acma="+U("Frequency list changed. Select your region again."));
                var prefix=$"station.{N("country")}.{N("region")}.";
                var targets=Action switch {
                    "04"=>new[]{(N("freq"),N("band"))},
                    _=>stations.Where(p=>p.Key.StartsWith(prefix) && p.Key.EndsWith(".freq"))
                        .Select(p=>(int.Parse(p.Value),int.Parse(stations[p.Key[..^4]+"band"]))).Distinct().ToArray()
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
                return Html(Template("channels",("channels",rows)).Replace("</body>",PidPanel(channels.Values)+"</body>",StringComparison.OrdinalIgnoreCase));
        }
    }
}
