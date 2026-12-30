using System.Xml.Linq;
using System.Text;

sealed partial class Classic
{
    // Keep the numeric V299 actions for integrations. Mutations still require POST.
    IResult? NumericAuto(State state)
    {
        string action=Action;
        switch(action)
        {
            case "08": return CriteriaPage();
            case "39": return EditText(state);
            case "07":fields["action"]="deleteMatch";break;
            case "02": case "23": case "27":
                int index=N("index",N("id",-1));
                var rule=state.Rules.ElementAtOrDefault(index)??throw new InvalidDataException("Unknown rule.");
                if(!post)return Results.StatusCode(405);
                if(action=="27"&&rule.Enabled==Flag("enabled"))return Go(Auto+"?action=01");
                fields["index"]=index.ToString();
                fields["rule"]=RuleKey(rule);
                fields["action"]=action=="02"?"delete":action=="27"?"toggle":N("dir",1)==1?"down":"up";
                break;
            case "16":case "17":
                return Change(Auto+"?action=01",()=>store.Update(s=>{
                    int i=N("index",-1);
                    var rules=s.Rules.ToList();
                    var r=rules.ElementAtOrDefault(i)??throw new InvalidDataException("Unknown rule.");
                    string name=Q("name");
                    var names=r.Names().ToList();
                    if(action=="16" && s.Matches.Contains(name)&&!names.Contains(name))names.Add(name);
                    if(action=="17")names.Remove(name);
                    if(names.Count==0)throw new InvalidDataException("Keep at least one match list.");
                    rules[i]=r with {Title=names[0],Additional=names.Skip(1).ToArray()};
                    return (s with {Rules=rules}).ApplyRules(guide.Shows,DateTimeOffset.Now,rulesChanged:true);
                }));
            case "09":case "10":case "11":case "12":case "13":case "32":case "40":
                if(!post)return Results.StatusCode(405);
                fields["op"]=action=="09"?"rename":action=="13"?"remove":"save";
                fields["i"]=action is "13" or "40"?Q("index"):"-1";
                if(action=="09"){fields["newName"]=Q("name");fields["name"]=Q("oldname");}
                fields["kind"]=action switch {"11"=>"SPAN","12"=>"DAYS","32"=>"FLAG",_=>"TEXT"};
                fields["term"]=Q("searchText",Q("text"));
                fields["value"]=Flag("flagValue")?"true":"false";
                fields["exists"]=Q("exists","true");
                return CriteriaPage();
            default:return null;
        }
        return AutoPage();
    }

    static XElement MatchXml(State s,bool rules)
    {
        var map=new Dictionary<string,List<Criterion>>(s.Criteria);
        foreach(var name in s.Matches)map.TryAdd(name,[]);
        var items=new XElement("auto-add");
        int id=0;
        foreach(var rule in s.Rules)
        {
            id++;
            var names=new List<string>();
            foreach(var name in rule.Names())
            {
                var terms=map.TryGetValue(name,out var source)?source.ToList():
                    [new Criterion("TEXT",name,new(){{"exists","true"},{"field","0"},{"flags","1"}})];
                string key=name;
                if(rule.Channel!="*"||rule.ExcludeRepeats)
                {
                    key=$"{name} (TVSP {id})";
                    while(map.ContainsKey(key))key+="_";
                    if(rule.Channel!="*")terms.Add(new("TEXT",rule.Channel,new(){{"exists","true"},{"field","2"},{"flags","0"}}));
                    if(rule.ExcludeRepeats)terms.Add(new("FLAG","",new(){{"flagID","0"},{"value","false"}}));
                }
                map[key]=terms;
                names.Add(key);
            }
            items.Add(new XElement("item",A("id",id),A("enabled",rule.Enabled),A("captureType",rule.Mode),
                new XElement("matchList",names.Select(n=>new XElement("matchListName",n))),
                new XElement("postTask",rule.TaskName),new XElement("fileNamePattern",rule.Pattern),
                new XElement("autoDel",A("enabled",rule.KeepDays>0),A("keepFor",rule.KeepDays>0?rule.KeepDays:s.KeepDefault)),
                new XElement("buffer",A("start",rule.Before),A("end",rule.After)),
                new XElement("capturePathIndex",rule.PathIndex),new XElement("existingCheckType",rule.CheckType)));
        }
        if(rules)return items;
        return new XElement("match-list",map.Select(p=>new XElement("MatchList",A("name",p.Key),
            p.Value.Select(c=>new XElement("MatchListItem",A("type",c.Kind switch {"TEXT"=>0,"SPAN"=>1,"DAYS"=>2,"FLAG"=>3,_=>throw new InvalidDataException("Unknown criterion")}),
                new XElement(c.Kind,c.Attributes.Select(a=>A(a.Key,a.Value)),c.Text))))));
    }
    static IResult DownloadRules(State state,bool rules)=>Results.File(Encoding.UTF8.GetBytes(MatchXml(state,rules).ToString()),"application/xml",rules?"EpgAutoAdd.xml":"MatchList.xml");
}
