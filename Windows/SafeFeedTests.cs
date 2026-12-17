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
        Console.WriteLine("SafeXMLTV HTTP fixture, gzip, cache, source maps, service IDs and adjustment precedence passed");
    }
}
