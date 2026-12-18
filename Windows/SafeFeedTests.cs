using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

sealed partial class Classic
{
    sealed class FeedFixture(byte[] body):HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            if(request.RequestUri!.AbsolutePath=="/start")
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Redirect){Headers={Location=new Uri("/guide",UriKind.Relative)}});
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(body)});
        }
    }
    static async Task CheckSafeFeeds(string directory,State sample)
    {
        // DVB EIT, service 1, tomorrow at noon UTC. Split a transport packet across two ring reads.
        int mjd=(DateTime.UtcNow.Date.AddDays(1)-new DateTime(1858,11,17)).Days;
        byte[] eit=[0x50,0xf0,41,0,1,0xc1,0,0,0,1,0,1,0,0x50,
            0,1,(byte)(mjd>>8),(byte)mjd,0x12,0,0,1,0,0,0x80,14,
            0x4d,12,101,110,103,4,78,101,119,115,3,65,66,67,0,0,0,0];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(eit.AsSpan(eit.Length-4),LiveProgramme.Crc(eit.AsSpan(0,eit.Length-4)));
        const string epg="ABC High Def Melbourne";
        var abc=sample with {Channels=new(){["ABC HD"]=sample.Channels["One"] with {Name="ABC HD"}},Mapping=new(){[epg]="ABC HD"}};
        var services=Recorder.MappedServices(abc).ToArray();
        if(services.Single().Value.Name!="ABC HD" || services.Single().Key!=epg)throw new Exception("Broadcast mapping direction");
        var decoder=new BroadcastGuide(services);
        using var ts=new MemoryStream();
        int cc=0;
        LiveProgramme.WriteSection(ts,18,eit,ref cc);
        LiveProgramme.WriteSection(ts,18,eit,ref cc);
        var packets=ts.ToArray();
        decoder.Push(packets.AsSpan(0,85));
        decoder.Push(packets.AsSpan(85));
        var broadcast=decoder.Events.Single();
        if(broadcast.Key.Name!=epg || (string?)broadcast.Value.Element("title")!="News" ||
            (string?)broadcast.Value.Element("desc")!="ABC" || (string?)broadcast.Value.Attribute("channel")!="dvb:"+epg)
            throw new Exception("DVB EIT scan");
        var testGuide=new XElement("tv",broadcast.Value);
        var dvbData=ReadFeed(Encoding.UTF8.GetBytes(testGuide.ToString()),1,DateTimeOffset.Now,true);
        var provider=new XElement("profile",new XElement("map",new XAttribute("for","IceTV"),
            new XElement("channelmap",new XElement("abc",new XElement("source","ice-id"),new XElement("name",epg)))));
        var mappingEngine=new MergeGuide(new XElement("config"),provider,abc,DateTimeOffset.Now);
        mappingEngine.Add([BroadcastName,"30","1","+All","SubTitle","Full","+0000","TTC"],0,dvbData,CancellationToken.None);
        var iceXml=new XElement(broadcast.Value);
        iceXml.SetAttributeValue("channel","ice-id");
        iceXml.SetElementValue("desc","Extended IceTV description");
        var iceData=ReadFeed(Encoding.UTF8.GetBytes(new XElement("tv",iceXml).ToString()),1,DateTimeOffset.Now,true);
        mappingEngine.Add(["IceTV","30","1","+All","Description","Full","+0000","TTC"],1,iceData,CancellationToken.None);
        var joined=mappingEngine.Finish(CancellationToken.None);
        using var exported=WriteMerged(joined);
        var document=Import.Xml(exported);
        if(mappingEngine.Replaced!=1 || joined.Single().Source!="IceTV" || (string?)document.Element("channel")?.Attribute("id")!=epg ||
            (string?)document.Element("programme")?.Attribute("channel")!=epg || Import.Guide(document,abc).Single().Channel!="ABC HD")
            throw new Exception("Broadcast and provider EPG identity round trip");
        Console.WriteLine("ABC HD -> ABC High Def Melbourne -> merged IceTV -> ABC HD passed");
        Console.WriteLine("Broadcast EIT packet assembly, service lookup and duplicate filtering passed");
        var feed=Encoding.UTF8.GetBytes("""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE tv SYSTEM "xmltv.dtd">
            <tv><channel id="1"><display-name>Station</display-name></channel>
            <programme channel="1" start="20991201180000 +1100" stop="20991201190000 +1100"><title>News</title></programme></tv>
            """);
        using var buffer=new MemoryStream();
        using(var zip=new GZipStream(buffer,CompressionMode.Compress,true))zip.Write(feed);
        using var client=new HttpClient(new FeedFixture(buffer.ToArray()));
        var data=await FetchFeed(client,FeedUri("https://test.example/start"),CancellationToken.None);
        string path=FeedCache(directory,"melbourne","one","test");
        var result=StoreFeed(path,data,1);
        if(result.Shows.Single().Title!="News"||result.Names["1"]!="Station"||
            result.Shows.Single().Start.UtcDateTime.Hour!=7)throw new Exception("Invalid XMLTV data");
        try{StoreFeed(path,data,2);throw new Exception("Short download replaced cache");}catch(InvalidDataException){}
        try{StoreFeed(path,"<tv/>"u8.ToArray(),1);throw new Exception("Empty download replaced cache");}catch(InvalidDataException){}
        if(CachedFeed(path,1,1)?.Shows.Count!=1 || FeedCache(directory,"melbourne","two","test")==path)
            throw new Exception("Source cache isolation");
        File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddDays(-3));
        try{CachedFeed(path,1,1);throw new Exception("Expired cache reused");}catch(InvalidDataException){}
        var source=XElement.Parse("""
            <profile><map for="one"><channelmap><A><source>1</source><name>a</name><offset>-0130</offset></A></channelmap></map>
            <map for="two"><channelmap><B><source>1</source><name>other</name></B></channelmap></map></profile>
            """);
        var link=FeedLinks(source,"one")["1"];
        if(TunedChannel(sample,link.Target)!="One"||FeedLinks(source,"two")["1"].Target!="other"||
            FeedShift(link,30,15)!=-90||FeedShift(new("a",0),30,15)!=30||FeedShift(new("a",0),0,15)!=15)
            throw new Exception("Mapping or offset precedence");
        if(ServiceSuggestion(sample,@"epgscan\abc","1")!="a" || ServiceSuggestion(sample,"xmltv.net","1")!="")
            throw new Exception("EPGScan service mapping");
        var duplicate=sample with { Channels=new(sample.Channels){["Two"]=new Channel("Two",191625,7,1,512,650,1,2)} };
        if(ServiceSuggestion(duplicate,@"epgscan\abc","1")!="")throw new Exception("Ambiguous service assigned");
        if(PublicFeedIp(System.Net.IPAddress.Loopback)||PublicFeedIp(System.Net.IPAddress.IPv6Loopback))
            throw new Exception("Unexpected loopback feed");
        var now=DateTimeOffset.UtcNow;
        var old=new Listing(new Show("One","News",now,now.AddHours(1),"Long description","","Short"),new XElement("programme"),"First",false,0);
        var other=old with {Item=old.Item with {Subtitle="Longer subtitle",Description="Short"},Priority=1};
        if(!PreferListing("SubTitle",old,other) || PreferListing("Description",old,other) ||
            !PreferListing("Description",other,old) || PreferListing("Empty",old,other) ||
            !PreferListing("Empty",null,other) || PreferListing("Match",null,other) ||
            !PreferListing("Match",old,other with {Match=true}) || PreferListing("SubTitle",old with {Match=true},other) ||
            PreferListing("SubTitle",old,old))throw new Exception("SafeXMLTV method or priority");
        var cfg=XElement.Parse("<config><prereplace>News::Late News</prereplace><postreplace>Bulletin::Report</postreplace><exclude>Placeholder</exclude></config>");
        var engine=new MergeGuide(cfg,new XElement("profile"),sample,now);
        var start=now.AddHours(1);
        FeedShow Fixture(string title,int mins)=>new("1",title,start.AddMinutes(mins),start.AddMinutes(mins+58),
            new XElement("programme",new XElement("title",title),new XElement("sub-title","Bulletin")));
        engine.Add([BroadcastName,"600","1","+All","SubTitle","Full","+0000","TTC"],0,
            new FeedData(new(){["1"]="One"},[Fixture("News",0),Fixture("News",60),Fixture("Placeholder",120)]),CancellationToken.None);
        foreach(int days in new[]{0,1})
        {
            var settings=new XElement(cfg);
            settings.SetElementValue("mindays",days);
            var cutoff=new MergeGuide(settings,new XElement("profile"),sample,now);
            cutoff.Add([BroadcastName,"600","1","+All","SubTitle","Full","+0000","TTC"],0,
                new FeedData(new(){["1"]="One"},[Fixture("Current",-75),Fixture("Future",0)]),CancellationToken.None);
            if(cutoff.Finish(CancellationToken.None).Count!=1+days)throw new Exception("Days to keep boundary");
        }
        {
            var paired=duplicate with {Mapping=new(){["a"]="One",["HD"]="Two"}};
            var expected=start.LocalDateTime.AddHours(1).ToString("HHmm",System.Globalization.CultureInfo.InvariantCulture);
            var settings=XElement.Parse($"<config><tzdetect>^News$::{expected}::a</tzdetect><channelpairs>a::HD</channelpairs></config>");
            var pairedEngine=new MergeGuide(settings,new XElement("profile"),paired,now);
            string[] row=["test","30","1","+All","SubTitle","Full","+0000","TTC"];
            pairedEngine.Add(row,0,new FeedData(new(){["1"]="a"},[Fixture("News",0),Fixture("Film",120)]),CancellationToken.None);
            pairedEngine.Add(row,1,new FeedData(new(){["1"]="HD"},[Fixture("Existing",200)]),CancellationToken.None);
            var entries=pairedEngine.Finish(CancellationToken.None);
            if(entries.Count!=4 || entries.Count(x=>x.Item.Title=="News" && x.Item.Start==start.AddHours(1))!=2 ||
                entries.Any(x=>x.Item.Channel=="HD" && x.Item.Title=="Film") ||
                (string?)entries.Single(x=>x.Item.Channel=="HD" && x.Item.Title=="News").Xml.Attribute("channel")!="HD")
                throw new Exception("Reference correction or channel pair overlap protection");
            settings.Element("tzdetect")!.Value+=";;^Film$::"+start.LocalDateTime.AddHours(2).ToString("HHmm",System.Globalization.CultureInfo.InvariantCulture)+"::a";
            var tie=new MergeGuide(settings,new XElement("profile"),paired,now);
            tie.Add(row,0,new FeedData(new(){["1"]="a"},[Fixture("News",0),Fixture("Film",120)]),CancellationToken.None);
            if(tie.Finish(CancellationToken.None).Any(x=>x.Item.Title=="News" && x.Item.Start!=start))
                throw new Exception("Conflicting references shifted the guide");
            Console.WriteLine("Reference time correction, conflicting votes and gap-only channel pairs passed");
        }
        var merged=engine.Finish(CancellationToken.None);
        if(merged.Count!=2 || merged[0].Item.End!=merged[1].Item.Start || merged[0].Item.Title!="Late News" ||
           merged[0].Xml.Element("sub-title")?.Value!="Report" || merged[1].Xml.Element("previously-shown")==null ||
           Import.Guide(new XElement("tv",merged.Select(x=>x.Xml)),sample).Count!=2)
            throw new Exception("SafeXMLTV replacements, timing or repeat flags");
        var fixture=Path.Combine(directory,"safe-fixture");
        Directory.CreateDirectory(fixture);
        cfg.Add(new XElement("location","test"),new XElement("minprog","1"),
            new XElement("sources",BroadcastName+"::60::1::+All::SubTitle::Full::+0000::TTC"));
        new XElement("profile",new XElement("safexmltv_config",cfg.Elements())).Save(Path.Combine(fixture,"safexmltv.xml"));
        StoreFeed(FeedCache(fixture,"test",BroadcastName,""),Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(feed)
            .Replace("20991201180000 +1100",GuideDate(start)).Replace("20991201190000 +1100",GuideDate(start.AddHours(1)))),1);
        using var live=await SafeDownload(fixture,sample,CancellationToken.None);
        // A standalone file is processed independently of the broadcast cache.
        using var standalone=new MemoryStream();
        standalone.Write(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(feed).Replace("20991201180000 +1100",GuideDate(start)).Replace("20991201190000 +1100",GuideDate(start.AddHours(1))).Replace("Station","One").Replace("News","standalone show")));
        SafeProcessFile(fixture,sample,standalone,CancellationToken.None);
        if(Import.Guide(Import.Xml(standalone),sample).Single().Title!="Standalone Show" ||
            Import.Guide(Import.Xml(live),sample).Single().Title!="Late News")
            throw new Exception("SafeXMLTV source isolation");
        if(OperatingSystem.IsWindows())
        {
            var inputA=Path.Combine(fixture,"sourceA.xml");
            var migrated=new XElement("profile");
            var previous=sample.SetOptions(("guide.source.file",inputA),("guide.source.type","0"),("guide.watch","1"));
            if(UpgradeSource(previous,migrated,[]).Length!=1 || LocalFeed(migrated,"Local guide")!=inputA ||
               UpgradeSource(previous,migrated,[[ "Local guide" ]]).Length!=1)
                throw new Exception("Existing EPG source was lost or duplicated");
            Console.WriteLine("EPG Sources upgrade preserves the active file once");
            var inputB=Path.Combine(fixture,"sourceB.xml");
            var output=Path.Combine(fixture,"merged.xml");
            File.WriteAllBytes(inputA,standalone.ToArray());
            File.WriteAllBytes(inputB,Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(standalone.ToArray())
                .Replace(GuideDate(start.AddHours(1)),GuideDate(start.AddHours(2))).Replace(GuideDate(start),GuideDate(start.AddHours(1)))
                .Replace("Standalone Show","Second Show")));
            cfg.SetElementValue("sources","A::60::1::+All::SubTitle::Full::+0000::TTC;;B::60::1::+All::Empty::Full::+0000::TTC");
            var files=new XElement("profile",new XElement("safexmltv_config",cfg.Elements()),
                new XElement("feed",new XAttribute("for","A"),new XAttribute("file",inputA)),
                new XElement("feed",new XAttribute("for","B"),new XAttribute("file",inputB)),
                new XElement("output",new XAttribute("replace",true),inputA),new XElement("output",output));
            files.Save(Path.Combine(fixture,"safexmltv.xml"));
            using var both=await SafeDownload(fixture,sample,CancellationToken.None);
            if(!both.ToArray().SequenceEqual(File.ReadAllBytes(inputA)) || !both.ToArray().SequenceEqual(File.ReadAllBytes(output)) ||
               Import.Guide(Import.Xml(both),sample).Count!=2)throw new Exception("SafeXMLTV multiple file sources or destinations");
            try {WriteOutputs(files,both); throw new Exception("Overwrite not checked");}catch(InvalidDataException){}
            Console.WriteLine("SafeXMLTV two local inputs, in-place output, second destination and overwrite protection passed");
        }
        Console.WriteLine("SafeXMLTV live source and standalone file processing passed");
        Console.WriteLine("SafeXMLTV merge methods, replacements, gap repair and XMLTV round trip passed");
        Console.WriteLine("SafeXMLTV HTTP fixture, gzip, cache, source maps, service IDs and adjustment precedence passed");
    }
}
