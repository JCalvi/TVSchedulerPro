using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Xml.Xsl;

sealed partial class Classic
{
    static readonly string[] Sheets=["epg-Calvi.xsl","epg-Horizontal.xsl","epg-Vertical.xsl"];
    static readonly Lazy<XslCompiledTransform> Horizontal=new(()=>Sheet("epg-Horizontal")), Vertical=new(()=>Sheet("epg-Vertical"));
    static string[] Themes=>Directory.GetDirectories(Path.Combine(Root,"themes"))
        .Where(p=>File.Exists(Path.Combine(p,"xsl","kb-root.xsl"))).Select(p=>Path.GetFileName(p))
        .Where(n=>Regex.IsMatch(n,"^[a-zA-Z0-9_-]+$")).Order().ToArray();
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
        var xsl=Q("xsl")=="kb-buttons"?"kb-buttons":"kb-root";
        return KView(xsl,XElement.Load(Path.Combine(Root,"themes",theme,"xml",xml+".xml")));
    }
    static string Checked(bool on)=>on?"checked":"";
    bool Flag(string key)=>Q(key) is "true" or "1" or "on";
    string Bit(string key)=>Flag(key)?"1":"0";
    int Number(string key,int min,int max)
    {
        int n=N(key,int.MinValue);
        return n>=min&&n<=max?n:throw new InvalidDataException($"Enter {min} to {max} for {key}.");
    }
    static readonly (string key,string label,int def,int max)[] General=[
        ("schedule.buffer.start","Start buffer (minutes)",5,720),
        ("schedule.buffer.end","End buffer for auto-add (minutes)",10,720),
        ("schedule.buffer.end.epg","End buffer for EPG schedules (minutes)",10,720),
        ("schedule.wake.system","Wake before capture (seconds)",120,3600),
        ("schedule.extend","Extend recording by (minutes)",5,720),
        ("schedule.duration","Manual recording length (minutes)",1,9999)];
    async Task<IResult> OptionsPage()
    {
        var s=S;
        switch(Action)
        {
            case "02":return Html(Template("serverproperties",("usingCAPTCHA","false"),("properties",string.Concat(General.Select(p=>
                Row(p.label,$"<input type='number' min='0' max='{p.max}' required name='{p.key}' value='{s.Int(p.key,p.def)}'>"))))));
            case "03":return Change(Sys+"?action=02",()=>store.Update(x=>x.SetOptions(General.Select(p=>(p.key,Number(p.key,p.key is "schedule.duration" or "schedule.extend"?1:0,p.max).ToString())).ToArray())));
            case "19":return Html(Template("ShowThemes",("agentString",H(agent)),("themeList",Options(Themes,s.Get("path.theme","calvi"))),
                ("epg_themeList",Options(Sheets,s.Get("path.theme.epg",Sheets[0]))),("themeMappings",string.Concat(s.Agents.Select(p=>
                Row(H(p.Key),H(p.Value),$"<a href='?action=37&amp;agent={U(p.Key)}'>Remove</a>")))))
                .Replace("</body>","<center><a href='/servlet/ApplyTransformRes?xml=null&amp;xsl=kb-root'>Open keyboard interface</a></center></body>"));
            case "20":case "36":case "37":return Change(Sys+"?action=19",()=>store.Update(x=>{
                var name=Q("agent").Trim();
                if(Action!="37"&&!Themes.Contains(Q("theme"))) throw new InvalidDataException("Unknown keyboard theme.");
                if(Action=="20")
                {
                    if(!Sheets.Contains(Q("epg_theme"))) throw new InvalidDataException("Unknown EPG theme.");
                    return x.SetOptions(("path.theme",Q("theme")),("path.theme.epg",Q("epg_theme")));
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
        string RowsFor(string[] items,string action)=>string.Concat(items.Select((p,i)=>{
            string Link(string op)=>$"<a href='?action={action}&amp;i={i}&amp;op={op}'>{op}</a> ";
            return Row(H(p),(i>0?Link("Up"):"")+(i+1<items.Length?Link("Down"):"")+(items.Length>1?Link("Remove"):""));
        }));
        if(Action=="27") return Html(Template("CapturePaths",("title","Capture Paths"),("capturePaths",RowsFor(s.Paths,"28")),
            ("fileNamePatterns",RowsFor(s.Patterns,"30")),("minSpaceSoft",s.Int("capture.minspacesoft",500)),("minSpaceHard",s.Int("capture.minspacehard",100)),
            ("DeleteToFreeSpace",Checked(s.On("capture.deletetofreespace"))),("IncludeThisCapture",Checked(s.On("capture.includecalculatedusage"))),
            ("AverageDataRate",s.Int("capture.averagedatarate",6000000)),("AutoSelectType",Option("0","Most Free Space",!s.On("capture.autoselectmethod"))+Option("1","First With Enough Space",s.On("capture.autoselectmethod"))))
            .Replace("openDetails('/servlet/SystemDataRes?action=31')","location.href='?action=31'"));
        if(Action=="31"&&!post) return Html(Page("Add capture path","<form method='post'>Local folder <input name='path' size='60' required> <input type='submit' value='Add'></form>"));
        return Change(Sys+"?action=27",()=>store.Update(x=>{
            if(Action=="35") return x.SetOptions(("capture.minspacesoft",Number("minSpaceSoft",0,int.MaxValue).ToString()),
                ("capture.minspacehard",Number("minSpaceHard",0,int.MaxValue).ToString()),("capture.averagedatarate",Number("AverageDataRate",1,int.MaxValue).ToString()),
                ("capture.deletetofreespace",Bit("DeleteToFreeSpace")),("capture.autoselectmethod",Bit("AutoSelectType")),("capture.includecalculatedusage",Bit("IncludeThisCapture")));
            bool path=Action is "28" or "31";
            var list=(path?x.Paths:x.Patterns).ToList();
            if(Action is "31" or "29")
            {
                var v=Q(path?"path":"pattern").Trim();
                if(v==""||v.Contains(';')||list.Contains(v,StringComparer.OrdinalIgnoreCase)) throw new InvalidDataException("Enter a unique value.");
                if(path && (!State.Local(v)||!Directory.Exists(v))) throw new InvalidDataException("Select an existing local directory.");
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
