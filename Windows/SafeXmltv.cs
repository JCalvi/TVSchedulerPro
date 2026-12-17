using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Text.RegularExpressions;

// Staging only. No guide, timer, task or tuner mutations belong here.
sealed partial class Classic
{
    const string SafeRoute="/servlet/SafeXMLTV";
    static readonly object SafeGate=new();
    static readonly string[] SafeRules="exclude prereplace postreplace repeatexclude repeattag tzdetect overrunners channelpairs".Split(' ');
    static readonly string[] SafeOther="charset repeatpruneml dcredits resolvex validate timezone tzoffset xmlfile mapfile matchfile repeatfile captures".Split(' ');
    static readonly (string key,string title,int initial)[] SafeNumbers=[
        ("maxdays","Days ahead",7),("mindays","Start window (days)",1),("xmldays","Cache days",7),("minprog","Minimum programmes",10),
        ("repmaxgapmin","Gap repair (min)",30),("repmaxgappct","Gap repair (%)",50),("repmaxolapmin","Overlap repair (min)",10),("repmaxolappct","Overlap repair (%)",50),
        ("mindur","Minimum duration (min)",1),("maxdur","Maximum duration (min)",725),("mround","Match rounding (min)",5),("seconds","Seconds",1),
        ("remmaxolappct","Remove overlap (%)",80),("remmaxoltmpct","Similar title overlap (%)",50),("tzdetectlowerlimit","Minimum offset (min)",60),
        ("tzdetectupperlimit","Maximum offset (min)",120),("tzlookaheadmaximum","Timezone lookahead",40),("xmlroll","XML rollover",23),("logdays","Log days",7),("logroll","Log rollover",23)];
    static readonly string[] SafeKeys=["location","sources",..SafeNumbers.Select(n=>n.key),..SafeOther,..SafeRules];
    static XElement SafeRead(IFormFile file,string root)
    {
        if(file.Length is <=0 or >1048576)throw new InvalidDataException("Choose an XML file up to 1 MB.");
        using var stream=file.OpenReadStream();
        using var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=1048576});
        var xml=XDocument.Load(reader).Root;
        if(xml==null||xml.Name!=root)throw new InvalidDataException($"Expected a {root} document.");
        return xml;
    }
    static string[] SafeSplit(string line)
    {
        var f=line.Split("::",StringSplitOptions.TrimEntries);
        if(f.Length!=8 || f.Any(v=>v.Length is 0 or >200 || v.Contains(';') || v.Any(char.IsControl)) ||
           !int.TryParse(f[1],out int seconds)||seconds<0 || !int.TryParse(f[2],out int tries)||tries<0 ||
           !new[]{"SubTitle","Description","Match","Empty"}.Contains(f[4],StringComparer.OrdinalIgnoreCase) ||
           !new[]{"Full","Process"}.Contains(f[5],StringComparer.OrdinalIgnoreCase) ||
           !Regex.IsMatch(f[6],@"^[+-](?:[01][0-9]|2[0-3])[0-5][0-9]$") ||
           !new[]{"NC","TUC","TLC","TTC"}.Contains(f[7],StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid SafeXMLTV source. Check its name, timeout, attempts, computer, method, mode, offset and format.");
        return f;
    }
    static string[][] SafeCheck(XElement config)
    {
        if(config.HasAttributes || config.Elements().Any(e=>e.HasElements || e.HasAttributes || !SafeKeys.Contains(e.Name.ToString()) || config.Elements(e.Name).Count()!=1))
            throw new InvalidDataException("Unexpected or duplicate SafeXMLTV settings. Select a SafeXMLTV 11.5 config.xml.");
        var rows=((string?)config.Element("sources")??"").Split(";;",StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Select(SafeSplit).ToArray();
        if(rows.Length is <1 or >64 || rows.Select(row=>row[0]).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=rows.Length)
            throw new InvalidDataException("Provide 1 to 64 sources with distinct names.");
        if(string.IsNullOrWhiteSpace((string?)config.Element("location")))throw new InvalidDataException("Enter a location.");
        foreach(var (key,title,_) in SafeNumbers)
            if(config.Element(key) is XElement el && (!int.TryParse(el.Value,out int number)||number<0||(key.EndsWith("pct") && number>100)))
                throw new InvalidDataException($"Invalid value for {title}.");
        return rows;
    }

    static XElement SafeMap(IFormFile file,string source)
    {
        var map=SafeRead(file,"channelmap");
        if(!map.HasElements || map.Elements().Any(e=>string.IsNullOrWhiteSpace((string?)e.Element("name"))||string.IsNullOrWhiteSpace((string?)e.Element("source"))))
            throw new InvalidDataException($"Invalid channel map for {source}. Each entry needs name and source.");
        return new XElement("map",new XAttribute("for",source),map);
    }
    static XElement SafeHistory(IFormFile file)
    {
        if(file.Length>4194304)throw new InvalidDataException("Repeat history exceeds 4 MB.");
        using var input=new StreamReader(file.OpenReadStream(),Encoding.Latin1,true);
        var items=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while(input.ReadLine() is string line)
        {
            if(string.IsNullOrWhiteSpace(line))continue;
            if(!line.Contains('#')||line.Length>4096)throw new InvalidDataException("Expected title#subtitle entries in repeatlist.txt.");
            items.Add(line.Trim());
        }
        if(items.Count==0)throw new InvalidDataException("Repeat history is empty.");
        return new XElement("history",new XAttribute("count",items.Count),string.Join("\n",items));
    }

    IResult SafeSetup(HttpRequest request)
    {
        if(request.IsHttps)return Results.StatusCode(403);
        var path=Path.Combine(store.DataDirectory,"safexmltv.xml");
        XElement Read()=>File.Exists(path)?XElement.Load(path):new XElement("profile");
        XElement profile;
        lock(SafeGate)profile=Read();
        var revision=(string?)profile.Attribute("revision")??"";
        var config=profile.Element("safexmltv_config")??new XElement("safexmltv_config");
        if(post && Action=="preview")
        {
            config=SafeRead(upload??throw new InvalidDataException("Select config.xml."),"safexmltv_config");
            SafeCheck(config);
        }
        else if(post)
        {
            if(Action!="save"||!request.HasFormContentType||Q("revision")!=revision)
                throw new InvalidDataException("Settings changed. Reload SafeXMLTV before saving.");
            var form=request.Form;
            var updated=new XElement("profile",new XAttribute("revision",Guid.NewGuid()));
            config=new XElement("safexmltv_config");
            foreach(var key in SafeKeys.Where(k=>k!="sources"))
                config.Add(new XElement(key,Q("cfg_"+key).ReplaceLineEndings("\n").Trim()));
            var lines=new List<string>();
            foreach(var id in form["row"])
            {
                if(id==null||!int.TryParse(id,out _))throw new InvalidDataException("Invalid source row.");
                var values=Enumerable.Range(0,8).Select(i=>Q($"s{id}_{i}").Trim()).ToArray();
                if(values.Any(v=>v.Contains("::")||v.Contains(';')))throw new InvalidDataException("Source values cannot contain :: or ;.");
                lines.Add(string.Join("::",values));
                var name=values[0];
                var mapUpload=form.Files.GetFile("map"+id);
                if(mapUpload is {Length:>0})updated.Add(SafeMap(mapUpload,name));
                else if(!form.ContainsKey("clear"+id))
                    updated.Add(profile.Elements("map").FirstOrDefault(m=>(string?)m.Attribute("for")==name));
            }
            config.Add(new XElement("sources",string.Join(";;\n",lines)));
            SafeCheck(config);
            updated.Add(config);
            if(form.Files.GetFile("history") is {Length:>0} history)updated.Add(SafeHistory(history));
            else if(!form.ContainsKey("clearHistory"))updated.Add(profile.Element("history"));
            lock(SafeGate)
            {
                if(((string?)Read().Attribute("revision")??"")!=revision)throw new InvalidDataException("Another window saved changes. Reload SafeXMLTV.");
                var tmp=path+".tmp";
                try
                {
                    updated.Save(tmp,SaveOptions.DisableFormatting);
                    File.Move(tmp,path,true);
                }
                finally { File.Delete(tmp); }
            }
            return Go(SafeRoute+"?saved=1");
        }
        return Html(SafeScreen(config,profile,revision,post));
    }

    string SafeScreen(XElement config,XElement profile,string revision,bool preview)
    {
        string Value(string key,string fallback="")=>config.Element(key)?.Value.Trim()??fallback;
        var rows=config.HasElements?SafeCheck(config):Array.Empty<string[]>();
        string Row(string id,string[] f)
        {
            string Input(int i,string label,string type="text")=>
                $"<input aria-label='{label}' name='s{id}_{i}' type='{type}' {(type=="number"?"min='0'":"")} required maxlength='200' value='{H(f[i])}'>";
            string Pick(int i,string label,params string[] choices)=>
                $"<select aria-label='{label}' name='s{id}_{i}'>"+string.Concat(choices.Select(v=>Option(v,v,v.Equals(f[i],StringComparison.OrdinalIgnoreCase))))+"</select>";
            var map=profile.Elements("map").FirstOrDefault(m=>(string?)m.Attribute("for")==f[0])?.Element("channelmap");
            var count=map?.Elements().Count()??0;
            return $"""
                <tr>
                <td><input type="hidden" name="row" value="{id}"><span class="position"></span></td>
                <td>{Input(0,"Source name")}
                <details><summary>Options · {count} channel{(count==1?"":"s")} mapped</summary>
                <label>Computer {Input(3,"Computer")}</label>
                <label>Mode {Pick(5,"Mode","Full","Process")}</label>
                <label>Offset {Input(6,"Offset")}</label>
                <label>Format {Pick(7,"Format","NC","TUC","TLC","TTC")}</label>
                <label>Channel map <input type="file" name="map{id}" accept=".xml"></label>
                <label><input type="checkbox" name="clear{id}"> Clear saved map</label>
                </details></td>
                <td>{Input(1,"Timeout","number")}</td><td>{Input(2,"Attempts","number")}</td>
                <td>{Pick(4,"Merge method","SubTitle","Description","Match","Empty")}</td>
                <td><button type="button" data-do="up" aria-label="Move up">↑</button>
                <button type="button" data-do="down" aria-label="Move down">↓</button>
                <button type="button" data-do="remove">Remove</button></td></tr>
                """;
        }
        var items=string.Concat(rows.Select((row,i)=>Row(i.ToString(),row)));
        var template=Row("INDEX",["","600","1","+All","SubTitle","Full","+0000","NC"]);
        var numbers=string.Concat(SafeNumbers.Select(n=>$"<label>{n.title}<input type='number' min='0' required name='cfg_{n.key}' value='{H(Value(n.key,n.initial.ToString()))}'></label>"));
        var other=string.Concat(SafeOther.Select(k=>$"<label>{k}<input name='cfg_{k}' value='{H(Value(k))}'></label>"));
        var rules=string.Concat(SafeRules.Select(k=>$"<label>{k}<textarea rows='4' name='cfg_{k}'>{H(Value(k))}</textarea></label>"));
        var repeats=(int?)profile.Element("history")?.Attribute("count")??0;
        var status=preview?"Import preview · Check the sources and rules before saving.":Q("saved")=="1"?"SafeXMLTV settings saved.":revision==""?"No configuration saved.":"Saved configuration";
        var body=$"""
            <div class="bar pageHeading"><h1>SafeXMLTV</h1>{Tool(Epg+"?action=16","source","EPG Data Source Settings")}</div>
            <div id="safeSetup">
            <section>{Band("settings","Configuration")}
            <div class="pad"><strong role="status">{status}</strong>
            <p>Setup only. Your current EPG source stays active. Saving does not download listings, run scans or change schedules.</p>
            <form method="post" action="{SafeRoute}?action=preview" enctype="multipart/form-data" class="flex">
            <label>SafeXMLTV 11.5 config.xml <input name="file" type="file" accept=".xml" required></label>
            <button type="submit">Preview import</button></form></div></section>
            <form method="post" action="{SafeRoute}?action=save" enctype="multipart/form-data" id="safeEdit">
            <input name="revision" type="hidden" value="{revision}">
            <section class="dataList">{Band("source",$"Sources · {rows.Length}")}
            <div class="pad bar"><label>Location <input name="cfg_location" required value="{H(Value("location","melbourne"))}"></label>
            <button type="button" id="safeAdd">Add source</button></div>
            <div class="scroll"><table class="standardTable"><thead><tr><th>Order</th><th>Source</th><th>Timeout (s)</th><th>Attempts</th><th>Merge by</th><th>Actions</th></tr></thead>
            <tbody id="safeRows">{items}</tbody></table></div>
            <div class="pad">Set attempts to 0 to disable a source. A timeout of 0 means no limit. Import each channelmap.xml under its source. Removing or renaming a source drops its saved map.</div></section>
            <template id="safeTemplate">{template}</template>
            <section>{Band("epg","Guide processing")}<div class="pad safeGrid">{numbers}</div></section>
            <section class="pad"><details><summary>Replacement rules, repeat filters and overruns</summary><div class="safeGrid">{rules}</div></details></section>
            <section class="pad"><details><summary>Legacy options and paths</summary><div class="safeGrid">{other}</div></details></section>
            <section class="pad"><label>Repeat history · {repeats} saved entries <input type="file" name="history" accept=".txt"></label>
            <label><input type="checkbox" name="clearHistory"> Clear saved history</label>
            <p>Choose repeatlist.txt to replace history. Saving replaces the profile and retains maps for matching source names unless cleared or replaced.</p></section>
            <div class="formFooter">{(S.On("security.captcha")?Challenge("safexmltv"):"")}
            <a href="{SafeRoute}">Discard changes</a><button type="submit" class="primary">Save configuration</button></div>
            </form></div>
            """;
        return Screen("SafeXMLTV",body,SafeAssets);
    }

    const string SafeAssets="""
        <style>
        #safeSetup .safeGrid{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,235px),1fr));gap:14px}
        #safeSetup details .safeGrid{margin-top:16px;grid-template-columns:repeat(auto-fit,minmax(min(100%,380px),1fr))}
        #safeSetup .safeGrid label,#safeSetup td details label{display:grid;gap:5px}
        #safeSetup td details label{margin-top:10px}
        #safeSetup td details label:has([type=checkbox]){display:block}
        #safeSetup td{vertical-align:top}
        #safeSetup summary{cursor:pointer;color:var(--accent);font-weight:600}
        #safeSetup td summary{font-size:13px}
        #safeSetup .standardTable th{white-space:nowrap;overflow-wrap:normal}
        #safeSetup .standardTable th:first-child{width:76px}
        #safeSetup .standardTable th:nth-child(2){width:36%}
        #safeSetup .standardTable th:last-child{width:202px}
        #safeSetup td:nth-child(2){min-width:265px}
        #safeSetup td summary{margin-top:3px}
        #safeSetup .standardTable td{padding-block:8px}
        #safeSetup .standardTable td details{margin:0;padding:0}
        #safeSetup td select{max-width:100%}
        #safeSetup td input[type=number]{width:92px}
        #safeSetup input,#safeSetup textarea{min-width:0;max-width:100%}
        #safeSetup td input[type=text],#safeSetup textarea{width:100%}
        #safeSetup textarea{font:14px monospace;background:var(--paper);color:var(--ink);border:1px solid var(--line);padding:8px;border-radius:6px}
        #safeSetup button{white-space:nowrap}
        #safeSetup td:last-child{white-space:nowrap}
        #safeSetup .formFooter{margin:16px 0;border-radius:12px;flex-wrap:wrap}
        </style>
        <script>
        document.addEventListener('DOMContentLoaded',()=>{
          const rows=document.getElementById('safeRows'), template=document.getElementById('safeTemplate')
          let index=rows.children.length
          function refresh(){
            const count=rows.children.length
            rows.closest('section').querySelector('h2').lastChild.textContent='Sources · '+count
            document.getElementById('safeAdd').disabled=count>=64
            for(const [i,row] of Array.from(rows.children).entries()){
              row.querySelector('.position').textContent=i+1
              row.querySelector('[data-do=up]').disabled=i===0
              row.querySelector('[data-do=down]').disabled=i===count-1
            }
          }
          document.getElementById('safeAdd').onclick=()=>{
            const row=template.content.firstElementChild.cloneNode(true)
            for(const el of row.querySelectorAll('[name]'))el.name=el.name.replace('INDEX',index)
            row.querySelector('[name=row]').value=index++
            rows.append(row);refresh();row.querySelector('input[type=text]').focus()
          }
          rows.onclick=e=>{
            const op=e.target.dataset.do,row=e.target.closest('tr')
            if(op==='up')rows.insertBefore(row,row.previousElementSibling)
            if(op==='down')rows.insertBefore(row.nextElementSibling,row)
            if(op==='remove')row.remove()
            if(op)refresh()
          }
          refresh()
        })
        </script>
        """;
}
