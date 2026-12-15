using System.Xml.Linq;

static class Tests
{
    public static void Run()
    {
        static void Check(bool pass,string name)
        {
            if(!pass) throw new Exception("Failed: "+name);
            Console.WriteLine("Passed: "+name);
        }
        var channel=Import.Legacy(XElement.Parse("""
            <channel name="ABC"><frequency>226500</frequency><bandwidth>7</bandwidth>
            <program_id>21</program_id><video_id>512</video_id><audio_id type="1">650</audio_id>
            <capture_type>-1</capture_type></channel>
            """));
        channel.Validate();
        var scan=Import.Scan(XElement.Parse("""
            <item><name>ABC</name><id>21</id>
            <stream><id>512</id><type>0</type></stream>
            <stream><id>650</id><type>1</type></stream></item>
            """),226500,7);
        Check(scan==channel && channel.Mode==2,"legacy XML and scan agree");
        var now=DateTimeOffset.Parse("2026-12-15T07:00:00Z");
        var state=new State {Channels={{"ABC",channel}}, Rules=[new("ABC","News",2,10)]};
        var guide=Import.Guide(XElement.Parse("""
            <tv><channel id="abc.au"><display-name>ABC</display-name></channel>
            <programme channel="abc.au" start="20261215190000 +1100" stop="20261215193000 +1100">
            <title>News</title></programme></tv>
            """),state);
        Check(guide.Single().Start==now.AddHours(1),"Melbourne daylight saving XMLTV offset");
        state=state.ApplyRules(guide,now).ApplyRules(guide,now);
        var job=state.Jobs.Single();
        Check(job.Start==now.AddMinutes(58) && job.End==now.AddMinutes(100),"deduplication and padding");
        var temp=Directory.CreateTempSubdirectory();
        try
        {
            var db=new Store(temp.FullName);
            db.Update(_=>state);
            db.Set(job.Id,j=>j with {Status="Recording"});
            db=new Store(temp.FullName);
            Check(db.Current.Jobs.Single().Status=="Waiting","interrupted recording recovery");
            db.Set(job.Id,j=>j with {Status="Cancelled"});
            Check(!db.Current.ApplyRules(guide,now).Jobs.Single().Pending,"cancelled auto-add stays cancelled");
        }
        finally { temp.Delete(true); }
    }
}
