using System.Xml.Linq;

sealed partial class Classic
{
    const string LogoPicker="""
                    <script>
                    document.getElementById('browseLogos').onclick=async function() {
                      const message=document.getElementById('logoStatus');
                      this.disabled=true;
                      message.textContent='Opening Windows folder picker…';
                      try {
                        const response=await fetch('/capture-folder',{method:'POST'});
                        const result=await response.json();
                        if(!response.ok||!result.available)throw Error();
                        if(result.path)document.getElementById('logoFolder').value=result.path;
                        message.textContent=result.path?'Choose Apply Settings to save this folder.':'Selection cancelled.';
                      } catch {
                        message.textContent='Paste a local folder path or start the TV Scheduler Pro tray app to browse.';
                      } finally {this.disabled=false}
                    };
                    </script>
                    """;
    // Keep the stored calvi ID for existing installations and agent mappings.
    static readonly string[] Themes=["calvi","estuary"];
    static string ThemeLabel(string theme)=>theme=="estuary"?"Estuary":"Classic";
    string KeyboardTheme()
    {
        var theme=S.Agents.OrderByDescending(p=>p.Key.Length).FirstOrDefault(p=>agent.Contains(p.Key,StringComparison.OrdinalIgnoreCase)).Value??S.Get("path.theme");
        if(!Themes.Contains(theme)) theme="calvi";
        return theme;
    }
    string Keyboard()
    {
        var theme=KeyboardTheme();
        var xml=Q("xml") switch {"root"=>"root","sys-settings"=>"sys-settings",_=>"null"};
        // Older launcher URLs request kb-root. Render the home buttons directly.
        if(Q("xsl")!="kb-buttons") xml="root";
        var doc=XElement.Load(Path.Combine(Root,"themes","calvi","xml",xml+".xml"));
        if(xml=="root")foreach(var button in doc.Elements("button").Where(b=>(string?)b.Attribute("name")=="File Manager"))button.SetAttributeValue("name","Recordings");
        if(theme=="estuary"&&xml=="root")return EstuaryHome(doc);
        return KView("kb-buttons",doc);
    }
    static string Checked(bool on)=>on?"checked":"";
    bool Flag(string key)=>Q(key) is "true" or "1" or "on";
    string Bit(string key)=>Flag(key)?"1":"0";
    int Number(string key,int min,int max)
    {
        int n=N(key,int.MinValue);
        return n>=min&&n<=max?n:throw new InvalidDataException($"Enter {min} to {max} for {key}.");
    }
    async Task<IResult> OptionsPage()
    {
        var s=S;
        switch(Action)
        {
            case "02":return Html(GeneralPage());
            case "03":
                if(!post)return Results.StatusCode(405);
                if(fields.ContainsKey("ffmpegPath"))return Results.StatusCode(403);
                return Change(Sys+"?action=02",SaveGeneral);
            case "playback":
                if(remoteWeb)return Results.StatusCode(403);
                if(!post)return Html(PlaybackPage());
                if(!fields.ContainsKey("ffmpegPath"))return Results.BadRequest();
                var helper=Q("ffmpegPath").Trim();
                if(helper!="" && helper!=s.FFmpegPath)
                {
                    var check=await PlaybackHelper.Check(helper,CancellationToken.None);
                    if(!check.Valid)throw new InvalidDataException(check.Message);
                }
                return Change(Sys+"?action=playback",()=>store.Update(current=>current with {FFmpegPath=helper}));
            case "19":
                var themeOptions=string.Concat(Themes.Select(id=>Option(id,ThemeLabel(id),id==s.Get("path.theme","calvi"))));
                var mappings=string.Concat(s.Agents.Select(p=>Row(H(p.Key),H(ThemeLabel(p.Value)),
                    Tool(Sys+"?action=37&agent="+U(p.Key),"delete","Remove"))));
                if(mappings=="")mappings="<tr><td colspan='3' class='emptyState'>No browser theme mappings configured.</td></tr>";
                return Html(Screen("Theme & Appearance",$"""
                    <div class="bar pageHeading"><h1>Theme &amp; Appearance</h1>{Tool("/servlet/ApplyTransformRes?xml=null&xsl=kb-root","settings","Show Theme Interface","primary")}</div>
                    <section>{Band("settings","Theme Settings")}
                    <form method="post" action="{Sys}"><input type="hidden" name="action" value="20">
                    <table class="standardTable themeSettingsTable"><tbody>
                    <tr><td>Default Keyboard Theme</td><td><select name="theme">{themeOptions}</select></td></tr>
                    <tr><td><label for="logoFolder">Channel logo folder</label></td><td>
                    <input type="text" name="logoFolder" id="logoFolder" style="width:min(100%,400px)" placeholder="D:\TV\Logos" value="{H(s.Get("estuary.logos",""))}">
                    <button type="button" id="browseLogos">Browse Folder</button>
                    <div id="logoStatus" role="status"></div>
                    <small>Use a local folder on the recorder. Match the channel name, e.g. 9 Gem.png (PNG, JPG, JPEG or WebP). Leave blank for text only.</small>
                    </td></tr>
                    </tbody></table><div class="formFooter"><input type="submit" class="primary" value="Apply Settings"></div></form></section>
                    {LogoPicker}
                    <section class="dataList">{Band("settings","Browser Agent to Theme Mapping",HelpButton("mappingGuide","Browser agent mapping help"))}
                    <div class="scroll"><table class="standardTable themeMappingTable"><colgroup><col><col style="width:22%"><col style="width:125px"></colgroup>
                    <thead><tr><th>Agent String</th><th>Theme</th><th>Actions</th></tr></thead><tbody>{mappings}</tbody></table></div>
                    <form class="formFooter themeMappingForm" method="post" action="{Sys}"><input type="hidden" name="action" value="36">
                    <input type="text" name="agent" aria-label="Browser agent" required value="{H(agent)}">
                    <select name="theme" aria-label="Keyboard theme">{themeOptions}</select>
                    <input type="submit" class="primary" value="Add Mapping"></form></section>
                    <dialog id="mappingGuide" class="infoDialog taskHelp" aria-labelledby="mappingTitle"><h2 id="mappingTitle">Browser agent mapping help</h2><div class="pad">
                    <p>Map a browser user agent to a keyboard theme for phones, portable devices or other browsers. The text field is initially populated with the current browser's user agent.</p>
                    <p>A mapping can use a substring such as Firefox. Matching is case-insensitive, with the longest matching substring taking priority. Select a theme and add the mapping, then use Show Theme Interface to test it.</p>
                    </div><button type="button" onclick="this.closest('dialog').close()">Close</button></dialog>
                    """));
            case "20":case "36":case "37":return Change(Sys+"?action=19",()=>store.Update(x=>{
                var name=Q("agent").Trim();
                if(Action!="37"&&!Themes.Contains(Q("theme"))) throw new InvalidDataException("Unknown keyboard theme.");
                if(Action=="20")
                {
                    var old=x.Get("estuary.logos","");
                    var folder=Q("logoFolder",old).Trim().Trim('"');
                    if(folder!="" && folder!=old) folder=CaptureDirectory(folder).FullName;
                    return x.SetOptions(("path.theme",Q("theme")),("estuary.logos",folder));
                }
                if(name=="") throw new InvalidDataException("Enter a browser agent.");
                var map=new Dictionary<string,string>(x.Agents);
                if(Action=="36") map[name]=Q("theme"); else map.Remove(name);
                return x with {Agents=map};
            }));
            case "41":case "42":case "43":return await EmailPage();
            case "27":case "28":case "29":case "30":case "31":case "35":return PathPage();
            default:return TaskPage();
        }
    }
    string PathChoices(int index)=>Radio("path",-1,"AutoSelect",index<0||index>=S.Paths.Length)+string.Concat(S.Paths.Select((p,i)=>Radio("path",i,p,index==i)));
    string PatternChoices(string pattern)=>string.Concat(S.Patterns.Select(p=>Radio("namePattern",p,p,p==pattern)));
    string TaskChoices(string task)=>string.Concat(S.Tasks.Keys.Prepend("none").Select(t=>Radio("task",t,t,t==(task==""?"none":task))));
    int Retention()=>Flag("autoDel")?Number("keepfor",1,999):0;
    IResult PathPage()
    {
        var s=S;
        var now=DateTimeOffset.Now;
        var example=new Show("Chan10","My Program",now,now.AddHours(1),"","Category","Sub Name");
        string RowsFor(string[] items,string action)=>string.Concat(items.Select((p,i)=>{
            string Link(string op,string image,int size)=>Icon(Sys+$"?action={action}&i={i}&op={op}",image,op,size,p);
            const string blank="<span></span>";
            var buttons=items.Length<2?"":Link("Remove","delete",24)+" "+
                (i>0?Link("Up","up01",24):blank)+" "+(i+1<items.Length?Link("Down","down01",24):blank);
            var detail=action=="28"?CaptureSpace(p):State.ExpandPattern(p,example);
            return $"<tr><td>{H(p)}</td><td>{H(detail)}</td><td><span class='rowActions'>{buttons}</span></td></tr>";
        }));
        if(Action=="27")
        {
            string Setting(string label,string field,string units="")=>
                $"<label><span>{label}</span>{field}<small>{units}</small></label>";
            string Numeric(string key,int value,int min=0)=>
                $"<input type='number' name='{key}' value='{value}' min='{min}' max='2147483647' required>";
            string Check(string key,bool value)=>$"<input type='checkbox' name='{key}' value='1' {Checked(value)}>";
            bool first=s.On("capture.autoselectmethod");
            var method="<select name='AutoSelectType'>"+Option("0","Most Free Space",!first)+Option("1","First With Enough Space",first)+"</select>";
            var body=$"""
                <div class="bar pageHeading"><h1>Paths and Names</h1>
                <div class="flex">{HelpButton("pathGuide","Path settings and filename codes")}{Tool(Sys+"?action=31","add","Add Path","primary")}</div></div>
                <section class="dataList">{Band("capture","Capture Paths")}
                <table><thead><tr><th>Folder</th><th>Available space</th><th>Actions</th></tr></thead>
                <tbody>{RowsFor(s.Paths,"28")}</tbody></table></section>
                <section>{Band("multipath","Multiple Path Settings")}
                <form class="spaceSettings pad" action="?action=35" method="post">
                {Setting("Minimum free space (soft)",Numeric("minSpaceSoft",s.Int("capture.minspacesoft",500)),"MB")}
                {Setting("Minimum free space (hard)",Numeric("minSpaceHard",s.Int("capture.minspacehard",100)),"MB")}
                {Setting("Delete to free space",Check("DeleteToFreeSpace",s.On("capture.deletetofreespace")))}
                {Setting("AutoSelect type",method)}
                {Setting("Include proposed capture",Check("IncludeThisCapture",s.On("capture.includecalculatedusage")))}
                {Setting("Capture data rate",Numeric("AverageDataRate",s.Int("capture.averagedatarate",6000000),1),"bits per second")}
                <div><input class="primary" type="submit" value="Update"></div>
                </form></section>
                <section class="dataList">{Band("pattern","File Name Patterns")}
                <table><thead><tr><th>Pattern</th><th>Example</th><th>Actions</th></tr></thead>
                <tbody>{RowsFor(s.Patterns,"30")}</tbody></table>
                <form class="pad flex" name="newPattern" action="?action=29" method="post">
                <label for="pattern">Add new pattern</label><input id="pattern" name="pattern" required><input class="primary" type="submit" value="Add">
                </form></section>
                <dialog id="pathGuide" class="infoDialog" aria-labelledby="pathTitle">
                  <h2 id="pathTitle">Path settings and filename codes</h2>
                  <div class="pad pathHelp">{Raw("templates/CapturePaths")}</div>
                  <button type="button" onclick="this.closest('dialog').close()">Close</button>
                </dialog>
                """;
            return Html(Screen("Paths and Names",body));
        }
        if(Action=="31"&&!post) return Html(CaptureBrowser());
        return Change(Sys+"?action=27",()=>store.Update(x=>{
            if(Action=="35") return x.SetOptions(("capture.minspacesoft",Number("minSpaceSoft",0,int.MaxValue).ToString()),
                ("capture.minspacehard",Number("minSpaceHard",0,int.MaxValue).ToString()),("capture.averagedatarate",Number("AverageDataRate",1,int.MaxValue).ToString()),
                ("capture.deletetofreespace",Bit("DeleteToFreeSpace")),("capture.autoselectmethod",Bit("AutoSelectType")),("capture.includecalculatedusage",Bit("IncludeThisCapture")));
            bool path=Action is "28" or "31";
            var list=(path?x.Paths:x.Patterns).ToList();
            if(Action is "31" or "29")
            {
                var v=Q(path?"path":"pattern").Trim();
                if(!path && v.IndexOfAny([':', '*', '?', '"', '<', '>', '|'])>=0)throw new InvalidDataException("Invalid filename pattern.");
                if(v==""||v.Contains(';')||list.Contains(v,StringComparer.OrdinalIgnoreCase)) throw new InvalidDataException("Enter a unique value.");
                if(path)
                {
                    v=CaptureDirectory(v).FullName;
                    if(list.Any(p=>Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)).Equals(v,StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidDataException("This capture path is already listed.");
                }
                list.Add(v);
            }
            else
            {
                int i=Number("i",0,list.Count-1),to=i+(Q("op")=="Up"?-1:1);
                if(Q("op")=="Remove"&&list.Count>1) list.RemoveAt(i);
                else if(to>=0&&to<list.Count) (list[i],list[to])=(list[to],list[i]);
            }
            if(!path) return x.SetOptions(("capture.filename.patterns",string.Join(';',list)));
            int Move(int i)=>i<0||i>=x.Paths.Length?-1:list.IndexOf(x.Paths[i]);
            return x.SetOptions(("capture.path",string.Join(';',list))) with {Folder=list[0],
                Jobs=x.Jobs.Select(j=>j with {PathIndex=Move(j.PathIndex)}).ToList(),Rules=x.Rules.Select(r=>r with {PathIndex=Move(r.PathIndex)}).ToList()};
        }));
    }
}
