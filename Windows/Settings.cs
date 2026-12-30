using Microsoft.AspNetCore.DataProtection;
using System.Text.RegularExpressions;
using System.Xml.Linq;

record WorkItem(string Command="",bool Enabled=false,int Delay=0,bool Idle=false,int Concurrent=1,int Gap=0,bool Remove=false,bool? Power=null);
record Criterion(string Kind,string Text,Dictionary<string,string> Attributes)
{
    static readonly string[] Days=["sun","mon","tue","wed","thur","fri","sat"];
    public static Criterion From(XElement e)=>new(e.Name.LocalName,e.Value,e.Attributes().ToDictionary(a=>a.Name.LocalName,a=>a.Value));
    public bool Test(Show s)
    {
        int Num(string key)=>int.TryParse(Attributes.GetValueOrDefault(key),out var i)?i:0;
        bool Yes(string key)=>string.Equals(Attributes.GetValueOrDefault(key),"true",StringComparison.OrdinalIgnoreCase);
        if(Kind=="DAYS") return Yes(Days[(int)s.Start.LocalDateTime.DayOfWeek]);
        if(Kind=="SPAN")
        {
            int a=Num("span_from_hour")*60+Num("span_from_min"),b=Num("span_to_hour")*60+Num("span_to_min");
            bool Inside(DateTimeOffset time)
            {
                var t=time.LocalDateTime.TimeOfDay.TotalMinutes;
                return a<=b?t>=a&&t<=b:t>=a||t<=b;
            }
            var length=(s.End-s.Start).TotalMinutes;
            return Num("span_type")==0?Inside(s.Start):length>=a && (b==0||length<=b);
        }
        if(Kind=="FLAG") return s.Flags!=null && s.Flags.Contains(Num("flagID"))==Yes("value");
        if(Kind!="TEXT") return false;
        string[] values=Num("field") switch {0=>new[]{s.Title},1=>[s.Description],2=>[s.Channel],3=>s.Categories is {Length:>0}?s.Categories:[s.Category],4=>[s.Subtitle],
            5=>[s.Title+s.Subtitle+s.Description],6=>s.Actors.Split(", "),_=>Array.Empty<string>()};
        bool Match(string v)
        {
            var comp=Num("flags")==1?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
            if(Num("flags")==2) return Regex.IsMatch(v,@"\A(?:"+Text+@")\z",RegexOptions.None,TimeSpan.FromMilliseconds(50));
            string term=Text.Trim('*');
            if(Text.StartsWith('*')) return Text.EndsWith('*')?v.Contains(term,comp):v.EndsWith(term,comp);
            return Text.EndsWith('*')?v.StartsWith(term,comp):v.Equals(Text,comp);
        }
        try { return values.Any(Match)==Yes("exists"); }
        catch(Exception e) when(e is RegexMatchTimeoutException or ArgumentException) { return false; }
    }
}
partial record State
{
    public Dictionary<string,string> Options {get;init;}=new();
    public Dictionary<string,string> Agents {get;init;}=new();
    public Dictionary<string,WorkItem> Tasks {get;init;}=new();
    public Dictionary<string,List<Criterion>> Criteria {get;init;}=new();
    public string Access {get;init;}="";
    public string Get(string key,string fallback="")=>Options.GetValueOrDefault(key,fallback);
    [System.Text.Json.Serialization.JsonIgnore]
    public int BufferMiB { get { int size=Int("capture.ring.mib",50);return size is >=16 and <=256?size:50; } }
    public int Int(string key,int fallback=0)=>int.TryParse(Get(key),out int n)?n:fallback;
    public bool On(string key)=>Get(key) is "1" or "true";
    public string[] Paths=>Get("capture.path",Folder).Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
    public string[] Patterns=>Get("capture.filename.patterns","default").Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
    public bool MatchesShow(string name,Show show)=>Criteria.TryGetValue(name,out var conditions)?
        conditions.Count>0 && conditions.All(c=>c.Test(show)):name.Equals(show.Title,StringComparison.OrdinalIgnoreCase);
    public State SetOptions(params (string key,string value)[] fields)
    {
        var map=new Dictionary<string,string>(Options);
        foreach(var (k,v) in fields) map[k]=v;
        return this with {Options=map};
    }
    public static readonly string[] Secrets=["email.auth.password","guide.source.http.pwd","proxy.server.pwd"];
    static readonly Lazy<IDataProtector> Vault=new(()=>DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(Store.Root,"keys")),
        b=>b.ProtectKeysWithDpapi()).CreateProtector("TVSP.Windows.v1"));
    public static string Seal(string text)=>text==""?"":Vault.Value.Protect(text);
    public static string Reveal(string text)=>text==""?"":Vault.Value.Unprotect(text);
    public static bool Local(string path)=>Regex.IsMatch(path,@"^[A-Za-z]:[\\/]") && !path[2..].Contains(':') && !path.Contains(';');
}
