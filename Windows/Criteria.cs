sealed partial class Classic
{
    static readonly string[] Week=["sun","mon","tue","wed","thur","fri","sat"];
    IResult CriteriaPage()
    {
        string name=Q("name");
        if(string.IsNullOrWhiteSpace(name)) throw new InvalidDataException("Enter a match list name.");
        var snapshot=S;
        var list=snapshot.Criteria.GetValueOrDefault(name)??[];
        int index=N("i",-1);
        var current=list.ElementAtOrDefault(index);
        if(post)
        {
            var copy=list.ToList();
            var target=name;
            if(Q("op")=="rename")
            {
                target=Q("newName").Trim();
                if(target==""||snapshot.Matches.Contains(target)||snapshot.Criteria.ContainsKey(target)||snapshot.Rules.Any(r=>r.Names().Contains(target)))
                    throw new InvalidDataException("Choose an unused name.");
            }
            else
            {
                if(index>=0 && current==null) throw new InvalidDataException("Reload this match list.");
                if(index>=0) copy.RemoveAt(index);
                if(Q("op")!="remove")
                {
                    var kind=Q("kind");
                    Dictionary<string,string> a=new();
                    string text="";
                    if(kind=="TEXT")
                    {
                        text=Q("term");
                        if(text=="") throw new InvalidDataException("Enter search text.");
                        a["field"]=Number("field",0,6).ToString();
                        a["exists"]=Q("exists");
                        a["flags"]=Number("flags",0,2).ToString();
                        if(a["flags"]=="2") _=new System.Text.RegularExpressions.Regex(text);
                    }
                    else if(kind=="FLAG") { a["flagID"]=Number("flagID",0,5).ToString(); a["value"]=Q("value"); }
                    else if(kind=="DAYS") foreach(var day in Week) a[day]=Flag(day)?"true":"false";
                    else if(kind=="SPAN")
                    {
                        a["span_type"]=Number("span_type",0,1).ToString();
                        foreach(string side in new[]{"from","to"})
                        {
                            var key="span_"+side;
                            a[key+"_hour"]=Number(key+"_hour",0,a["span_type"]=="0"?23:999).ToString();
                            a[key+"_min"]=Number(key+"_min",0,59).ToString();
                        }
                    }
                    else throw new InvalidDataException("Unknown match type.");
                    copy.Insert(index<0?copy.Count:index,new(kind,text,a));
                }
            }
            string Rename(string n)=>n==name?target:n;
            var map=new Dictionary<string,List<Criterion>>(snapshot.Criteria);
            map.Remove(name);
            map[target]=copy;
            var next=snapshot with {Criteria=map,Matches=snapshot.Matches.Append(name).Select(Rename).Distinct().ToList(),
                Watch=snapshot.Watch.Select(Rename).ToList(),Rules=snapshot.Rules.Select(r=>r with {Title=Rename(r.Title),Additional=r.Additional?.Select(Rename).ToArray()}).ToList()};
            store.Update(s=>s==snapshot?next.ApplyRules(guide.Shows,DateTimeOffset.Now):throw new InvalidOperationException("Reload this list."));
            return Go(Auto+"?action=criteria&name="+U(target));
        }
        string url=Auto+"?action=criteria&amp;name="+U(name);
        string Val(string k,string fallback="0")=>current?.Attributes.GetValueOrDefault(k,fallback)??fallback;
        string Pick(string k,params string[] values)=>$"<select name='{k}'>"+string.Concat(values.Select((v,i)=>Option(i.ToString(),v,Val(k)==i.ToString())))+"</select>";
        string Yes(string k)=>$"<select name='{k}'>"+Option("true","Yes",Val(k,"true")=="true")+Option("false","No",Val(k)=="false")+"</select>";
        string Input(string k)=>$"<input type='number' min='0' name='{k}' value='{H(Val(k))}' style='width:5em'>";
        string Time(string k)=>Input(k+"_hour")+":"+Input(k+"_min");
        string rows=string.Concat(list.Select((c,i)=>Row(H(c.Kind),H(c.Text),H(string.Join(" ",c.Attributes.Select(p=>p.Key+"="+p.Value))),
            $"<a href='{url}&amp;i={i}'>Edit</a> <form method='post' action='{url}&amp;i={i}' onsubmit=\"return confirm('Remove this condition?')\"><button name='op' value='remove'>Remove</button></form>")));
        return Html(Page("Match List — "+H(name),$"""
            <a href="?action=05">Match Lists</a>
            <form method="post"><input name="newName" value="{H(name)}"><button name="op" value="rename">Rename</button></form>
            <table>{rows}</table><form method="post">
            Condition <select name="kind">{Options(["TEXT","FLAG","DAYS","SPAN"],current?.Kind??"TEXT")}</select>
            <p>Text <input name="term" value="{H(current?.Text)}"> {Pick("field","Title","Description","Channel","Category","Subtitle","Combined","Actor")}
            {Pick("flags","Exact","Ignore case","Regular expression")} Exists {Yes("exists")}</p>
            <p>Flag {Pick("flagID","Repeat","Live","Widescreen","HD","Subtitles","Premiere")} {Yes("value")}</p>
            <p>{string.Concat(Week.Select(d=>RadioDay(d,Val(d)=="true")))}</p>
            <p>{Pick("span_type","Start time","Duration")} From {Time("span_from")} to {Time("span_to")}</p>
            <button name="op" value="save">{(current==null?"Add":"Update")} condition</button></form>
            """));
        static string RadioDay(string d,bool on)=>$"<label><input type='checkbox' name='{d}' {Checked(on)}>{d}</label> ";
    }
}
