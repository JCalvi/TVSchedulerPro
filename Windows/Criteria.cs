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
                            a[key+"_hour"]=Number(key+"_hour",0,a["span_type"]=="0"?(side=="to"?24:23):999).ToString();
                            int maxMinute=a["span_type"]=="0" && a[key+"_hour"]=="24"?0:59;
                            a[key+"_min"]=Number(key+"_min",0,maxMinute).ToString();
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
            if(Action=="40" && Flag("popup"))
                return Html("<script>if(window.opener){window.opener.location.reload();window.close()}</script>Text match updated.");
            return Go(Auto+"?action=08&name="+U(target));
        }
        string url=Auto+"?action=criteria&amp;name="+U(name);
        string Val(string k)=>current?.Attributes.GetValueOrDefault(k,"0")??"0";
        string Input(string k)=>$"<input type='number' min='0' name='{k}' value='{H(Val(k))}' style='width:5em'>";
        string Time(string k)=>Input(k+"_hour")+":"+Input(k+"_min");
        string Pick(string k,params string[] values)=>$"<select name='{k}'>"+string.Concat(values.Select((v,i)=>Option(i.ToString(),v,Val(k)==i.ToString())))+"</select>";
        string Item(Criterion c,int i)
        {
            var remove=Icon(Auto+"?action=13&name="+U(name)+"&index="+i,"delete","Delete");
            var edit=c.Kind=="TEXT"
                ? $"<a href='?action=39&amp;name={U(name)}&amp;index={i}' onclick=\"editTextType('{U(name)}',{i});return false\"><img src='/images/edit.png' width='24' height='24' border='0' alt='Edit'></a>"
                : Icon(Auto+"?action=criteria&name="+U(name)+"&i="+i,"edit","Edit");
            var control=current!=null && index==i ? c.Kind switch {
                "SPAN"=>Pick("span_type","Start time","Duration")+" From "+Time("span_from")+" to "+Time("span_to"),
                "DAYS"=>string.Concat(Week.Select(d=>$"<label><input type='checkbox' name='{d}' {Checked(Val(d)=="true")}>{d}</label> ")),
                "FLAG"=>Pick("flagID",FlagNames)+"<select name='value'>"+Options(["true","false"],Val("value"))+"</select>",
                _=>""
            }:"";
            var label=control==""?Describe(c):$"<form method='post' action='{url}&amp;i={i}'><input type='hidden' name='kind' value='{H(c.Kind)}'>{control}<button name='op' value='save'>Update</button></form>";
            return $"<tr><td>{label}</td><td nowrap>{remove} {edit}</td></tr>";
        }
        string results="";
        if(Flag("show"))
        {
            var matches=guide.Shows.Where(p=>p.End>DateTimeOffset.Now && snapshot.MatchesShow(name,p)).OrderBy(p=>p.Start).ToList();
            results=$"<p>{matches.Count} matches</p><table>"+string.Concat(matches.Select(p=>Row(Popup(p,p.Title),H(p.Channel),H(p.Start.LocalDateTime))))+"</table>";
        }
        return Html(Template("epg-matchListEdit",("title","Edit Epg Auto-Add Match List"),("name",H(name)),("URLname",U(name)),
            ("matchItems",string.Concat(list.Select(Item))),("searchResult",results)));
    }

    static readonly string[] TextFields=["Title","Description","Channel","Category","Subtitle","Title, Subtitle Or Description","Actor"];
    static readonly string[] FlagNames=["Repeat","Live","Wide Screen","High Definition","Closed Captions","Premiere"];
    static string Describe(Criterion c)
    {
        int Num(string k)=>int.TryParse(c.Attributes.GetValueOrDefault(k),out var n)?n:0;
        bool Yes(string k)=>bool.TryParse(c.Attributes.GetValueOrDefault(k),out var yes)&&yes;
        string Time(string k)=>$"<b>{Num(k+"_hour"):00}:{Num(k+"_min"):00}</b>";
        string[] modes=["Case","No Case","RegEx"];
        return c.Kind switch {
            "TEXT"=>$"TEXT : ({H(c.Text)}) in the {TextFields.ElementAtOrDefault(Num("field"))?.ToLowerInvariant()} must {(Yes("exists")?"":"NOT ")}exist ({modes.ElementAtOrDefault(Num("flags"))})",
            "SPAN"=>$"SPAN : From {Time("span_from")} to {Time("span_to")} Type <b>{Num("span_type")}</b> ({(Num("span_type")==0?"Start":"Duration")})",
            "FLAG"=>$"FLAG : {FlagNames.ElementAtOrDefault(Num("flagID"))} = {(Yes("value")?"TRUE":"FALSE")}",
            "DAYS"=>"DAYS : "+string.Join(", ",Week.Where(Yes).Select(d=>char.ToUpperInvariant(d[0])+d[1..])),
            _=>"Unknown Type"
        };
    }
    IResult EditText(State state)
    {
        int i=N("index",-1);
        var c=state.Criteria.GetValueOrDefault(Q("name"))?.ElementAtOrDefault(i);
        if(c?.Kind!="TEXT") throw new InvalidDataException("Reload this match list.");
        string Choices(string key,params string[] labels)=>string.Concat(labels.Select((label,j)=>Option(j.ToString(),label,c.Attributes.GetValueOrDefault(key)==j.ToString())));
        return Html(Template("epg-matchListEditText",("title","Edit Text Match"),("name",H(Q("name"))),("index",i),("textValue",H(c.Text)),
            ("fieldOptionData",Choices("field",TextFields)),("flagOtpionData",Choices("flags","Case Sensitive","Case Insensitive","RegEx")),
            ("existsOptionData",Option("true","Exists",c.Attributes["exists"]=="true")+Option("false","Not Exists",c.Attributes["exists"]=="false")))
            .Replace("</form>","<input type='hidden' name='popup' id='popup' value='0'><script>if(window.opener)document.getElementById('popup').value='1'</script></form>"));
    }
    IResult TextInserter(State state)
    {
        static string Links(IEnumerable<string> values)
        {
            var links=values.Where(v=>v.Length>0).Distinct().Order(StringComparer.OrdinalIgnoreCase)
                .Select(v=>$"<a href='#' onclick=\"addText(encodeURIComponent(this.textContent));return false\">{H(v)}</a>");
            return string.Join(", ",links.DefaultIfEmpty("none"));
        }
        return Html(Template("epg-textInsert",("channels",Links(state.Channels.Keys)),
            ("categories",Links(guide.Shows.SelectMany(p=>p.Categories??[p.Category]))),("programs",Links(guide.Shows.Select(p=>p.Title))))
            .Replace("unescape(String(text).replace(lsRegExp, \" \"))","decodeURIComponent(text)"));
    }
}
