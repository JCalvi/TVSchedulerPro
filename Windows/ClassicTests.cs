using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
sealed partial class Classic
{
    static void VerifyPlaybackFilter()
    {
        static byte[] Filter(byte[] data)
        {
            using var input=new MemoryStream(data);
            using var output=new MemoryStream();
            TransportPlayback.CopyAsync(input,output,default).GetAwaiter().GetResult();
            return output.ToArray();
        }

        byte[] clean=new byte[188*120];
        for(int i=0;i<clean.Length;i+=188) clean[i]=0x47;
        byte[] map=Convert.FromHexString("02B0170001C10000E100F0001BE100F0000FE101F0002F44B99B");
        byte[] damaged=[..clean[..8192],..map,..map,..clean[8192..16384],..map,..clean[16384..]];
        if(!Filter(damaged).SequenceEqual(clean)) throw new Exception("Split transport packet recovery");
        damaged[8192+10]^=1;
        if(!Filter(damaged).SequenceEqual(damaged)) throw new Exception("Invalid map CRC accepted");
        map.CopyTo(clean,8192);
        if(!Filter(clean).SequenceEqual(clean)) throw new Exception("Aligned transport payload modified");
    }

#if NATIVE_PREVIEW
    // On the disposable runner exercise both private channels without
    // launching a user-controlled executable from the elevated test process.
    static async Task VerifyTrayTransport()
    {
        using var identity=System.Security.Principal.WindowsIdentity.GetCurrent();
        var user=identity.User!;
        string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "OneDrive","HTPC","Command","filters","Encoders","ffmpeg","ffmpeg.exe");
        var target=PlaybackHelper.Resolve(file);
        if(target.Profile!=user || PlaybackHelper.Find(file)!=null)
            throw new Exception("Profile helper must require its own tray");
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var token=timeout.Token;
        async Task Respond(byte mode)
        {
            using var notice=Tray.Server(UserPlayback.Channel(user),false,true);
            await notice.WaitForConnectionAsync(token);
            byte[] id=new byte[16];
            await notice.ReadExactlyAsync(id,token);
            var prefix="TVSP-"+new Guid(id).ToString("N");
            using var input=new System.IO.Pipes.NamedPipeClientStream(".",prefix+"-in",System.IO.Pipes.PipeDirection.In,System.IO.Pipes.PipeOptions.Asynchronous);
            using var output=new System.IO.Pipes.NamedPipeClientStream(".",prefix+"-out",System.IO.Pipes.PipeDirection.Out,System.IO.Pipes.PipeOptions.Asynchronous);
            await Task.WhenAll(input.ConnectAsync(token),output.ConnectAsync(token));
            var header=new byte[5];
            await input.ReadExactlyAsync(header,token);
            var bytes=new byte[Encoding.UTF8.GetByteCount(file)];
            await input.ReadExactlyAsync(bytes,token);
            if(header[0]!=mode || BitConverter.ToInt32(header,1)!=bytes.Length || Encoding.UTF8.GetString(bytes)!=file)
                throw new Exception("Unexpected FFmpeg request");
            if(mode==0)await output.WriteAsync(Encoding.UTF8.GetBytes("ffmpeg version N-12345"),token);
            else await input.CopyToAsync(output,65536,token);
        }
        var response=Respond(0);
        if(!UserPlayback.Available(user))throw new Exception("Tray unavailable");
        var version=await UserPlayback.Version(target,token);
        await response;
        if(version!="N-12345")throw new Exception("Tray version response lost");
        var packets=new byte[188*2048];
        new Random(123).NextBytes(packets);
        foreach(byte mode in new byte[]{1,2})
        {
            response=Respond(mode);
            await using var link=await UserPlayback.Connect(target,mode,token);
            using var received=new MemoryStream();
            var read=link.Output.CopyToAsync(received,65536,token);
            await link.Input.WriteAsync(packets,token);
            await link.Input.DisposeAsync();
            await Task.WhenAll(response,read);
            if(!received.ToArray().SequenceEqual(packets))throw new Exception("Tray stream mismatch");
        }
    }
#endif

    public static void Verify()
    {
        VerifyPlaybackFilter();
        var powerTasks=TaskXml("""<tasks><task name="Hibernate"/><task name="Custom"><powerTask>true</powerTask></task><task name="Sleep"><powerTask>false</powerTask></task></tasks>"""u8.ToArray());
        if(powerTasks["Hibernate"].Power!=null||powerTasks["Custom"].Power!=true||powerTasks["Sleep"].Power!=false||powerTasks.Values.Any(t=>t.Enabled))
            throw new Exception("Power task XML compatibility");
        if(Listener.FromJson("{}").FirewallScope!=null || Listener.FirewallNetwork("")!="LocalSubnet" ||
            Listener.FirewallNetwork("192.168.1.0/24")!="192.168.1.0/24")
            throw new Exception("Firewall defaults or subnet");
        foreach(var badScope in new[]{"0.0.0.0/0","192.168.1.9/24","::/64","Any","*","10.0.0.0/8,Any"})
        {
            try { Listener.FirewallNetwork(badScope); throw new Exception("Accepted firewall scope "+badScope); }
            catch(InvalidDataException) { }
        }
        const string profile=@"C:\Users\Calvi";
        if(!PlaybackHelper.InProfile(@"C:\Users\Calvi\OneDrive\HTPC\Command\filters\Encoders\ffmpeg\ffmpeg.exe",profile) ||
           PlaybackHelper.InProfile(@"C:\Users\CalviOther\ffmpeg.exe",profile) ||
           PlaybackHelper.InProfile(@"C:\Users\Calvi\..\Elsewhere\ffmpeg.exe",profile) ||
           PlaybackHelper.InProfile(@"\\host\share\ffmpeg.exe",profile))
            throw new Exception("Profile FFmpeg boundary");
#if NATIVE_PREVIEW
        if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true")VerifyTrayTransport().GetAwaiter().GetResult();
#endif
        if(PlaybackHelper.ParseVersion("ffmpeg version 7.1.6-full_build Copyright\r\nconfiguration",0)!="7.1.6-full_build")
            throw new Exception("Unexpected FFmpeg version");
        if(PlaybackHelper.ParseVersion("ffmpeg version N-124406-gb5c7c7d273-20260507 Copyright (c) 2000-2026 the FFmpeg developers",0)!="N-124406-gb5c7c7d273-20260507")
            throw new Exception("Nightly FFmpeg version was lost");
        foreach(var (banner,exitCode) in new[]{("ffprobe version 7.1",0),("ffmpeg version",0),("ffmpeg version 7.1",1)})
        {
            try { PlaybackHelper.ParseVersion(banner,exitCode);throw new Exception("Invalid FFmpeg response accepted"); }
            catch(InvalidDataException) {}
        }
        if(!PlaybackHelper.ValidPath(@"C:\Program Files\FFmpeg\bin\ffmpeg.exe") ||
            !PlaybackHelper.ValidPath(@"C:\Command\filters\Encoders\ffmpeg\ffmpeg.exe") ||
            PlaybackHelper.ValidPath(@"C:\tools\..\ffmpeg.exe") ||
            PlaybackHelper.ValidPath(@"C:\tools:stream\ffmpeg.exe") ||
            PlaybackHelper.ValidPath(@"\\server\share\ffmpeg.exe") ||
            PlaybackHelper.ValidPath("ffmpeg.exe") || PlaybackHelper.ValidPath(@"C:\Tools\other.exe"))
            throw new Exception("Unsafe helper resolution");
        var temp=Directory.CreateTempSubdirectory();
        try
        {
            var db=new Store(temp.FullName);
            var guide=new Listings(db,NullLogger<Listings>.Instance);
            var recorder=new Recorder(db,NullLogger<Recorder>.Instance);
            var ui=new Classic(db,guide,recorder,()=>Task.FromResult(new Dictionary<string,string>()));
            void Check(string html,params string[] values)
            {
                foreach(var v in values) if(!html.Contains(v,StringComparison.OrdinalIgnoreCase))
                    throw new Exception("Missing classic HTML: "+v);
            }
            Check(Producers([new Recorder.ProducerInfo(123,"Test & tuner",226500,7,"Running",["News <live>","Quiz"])]),"News &lt;live&gt;","PID 123","Quiz");
            var sample=new State {Mapping=new() {["a"]="One",["b"]="Two"},Channels=new() {["One"]=new Channel("One",226500,7,1,512,650,1,2)}};
            CheckSafeFeeds(temp.FullName,sample).GetAwaiter().GetResult();
            var changed=SaveMapping(sample,["a","b","c"],"a","One","c","One");
            if(!changed.Keys.SequenceEqual(["c","b"]))throw new Exception("Mapping edit reordered channels");
            Check(ui.Status(),"TV Scheduler Pro System Status","Wake timer","No running captures","No pending schedules");
            Check(ui.NowNext(DateTimeOffset.Now),"No EPG items");
            var importedRules=RulesXml(Encoding.UTF8.GetBytes("<auto-add><item enabled='true'><matchList><matchListName>News</matchListName><matchListName>Evening</matchListName></matchList><autoDel enabled='true' keepFor='9'/><existingCheckType>2</existingCheckType></item></auto-add>"));
            if(importedRules.Count!=1||importedRules[0].Names().Count()!=2||importedRules[0].KeepDays!=9||importedRules[0].CheckType!=2) throw new Exception("V299 compound import");
            var export=new State {Rules=[new Rule("ABC","Example",2,5,ExcludeRepeats:true)]};
            var restored=RulesXml(Encoding.UTF8.GetBytes(MatchXml(export,true).ToString())).Single();
            var definitions=MatchesXml(Encoding.UTF8.GetBytes(MatchXml(export,false).ToString()));
            if(definitions.Criteria[restored.Title].Count!=3)throw new Exception("V299 XML export");
            // Generating a real challenge writes protected keys under ProgramData.
            // The authenticated Edge test covers enabled challenges after service startup.
            foreach(var name in new[]{"serverproperties","settings-data","TaskEdit","ImportForm"})
            {
                Check(Raw("templates/"+name),"$challenge$");
                var form=ui.Template(name);
                if(form.Contains("name='answer'") || form.Contains("name='challenge'") ||
                   form.Contains("sessionID") || form.Contains("SecurityImage") || form.Contains("$challenge$"))
                    throw new Exception("Unexpected security fields in "+name);
            }
            var general=ui.GeneralPage();
            if(general.Contains("ffmpegPath"))throw new Exception("Unexpected playback settings");
            Check(general,"name='action' value='03'","class='helpIcon' aria-label='Help for ");
            foreach(var (template,count) in new[]{("itemdetails",1),("epg-matchListEdit",4),("epg-matchListEditText",1)})
            {
                var markup=ui.Template(template);
                if(markup.Split("<button type=\"button\" class=\"helpIcon\" aria-label=\"").Length!=count+1 ||
                   markup.Split("showHelp('").Length!=count+1)
                    throw new Exception("Unexpected help controls in "+template);
            }
            Check(ui.PlaybackPage(),"name='action' value='playback'","ffmpegPath","browseFFmpeg","checkFFmpeg","ffmpegStatus");
            ui.remoteWeb=true;
            if(ui.GeneralPage().Contains("ffmpegPath") ||
                Listener.AllowsWeb(WebLevel.Full,"/ffmpeg-version","POST") ||
                Listener.AllowsWeb(WebLevel.Full,"/ffmpeg-file","POST"))
                throw new Exception("Playback helper configuration must stay local");
            ui.remoteWeb=false;
            foreach(var section in General)
            {
                Check(general,section.title);
                foreach(var setting in section.rows) Check(general,setting.Key);
            }
            Check(ui.Calendar(),"calendarTitle","calendarToday");
            Check(ui.ScheduleList(),"No Schedule Items","Show Overlaps");
            Check(Raw("settings"),"System Options and Settings");
            var now=DateTimeOffset.Now;
            var show=new Show("ABC & One","News <live>",now.AddMinutes(-1),now.AddMinutes(29),"Studio");
            guide.Shows.Add(show);
            db.Update(s=>(s with {Channels=new(){[show.Channel]=new Channel(show.Channel,226500,7,1,2,3,1,2)}}).Add(show,0,0));
            var config=(db.Current with {Jobs=[]}).SetOptions(("schedule.padding.version","2"),("schedule.buffer.end","9"),
                ("schedule.buffer.end.epg","3"),("guide.item.igmatch.inexact","1"),("guide.item.igtol.start","2"),
                ("capture.path.details","same"),("capture_epnfo.path.details","same"),("capture_tvnfo.path.details","same"));
            var longShow=show with {End=show.Start.AddMinutes(130)};
            var timer=config.AddGuide(longShow).Jobs.Single();
            if(timer.After!=15||timer.Before!=5||!config.ToggleIgnored(show).IsIgnored(show with {Title=show.Title+" Extended",
                Start=show.Start.AddMinutes(1),End=show.End.AddMinutes(1)})) throw new Exception("Guide options");
            config.SaveDetails(timer with {File=Path.Combine(temp.FullName,"sample.ts")},NullLogger.Instance);
            foreach(var f in new[]{"sample.ts.xml","sample.nfo","tvshow.nfo"})
                System.Xml.Linq.XElement.Load(Path.Combine(temp.FullName,f));
            {
                var root=Directory.CreateDirectory(Path.Combine(temp.FullName,"episode-test")).FullName;
                var art=Directory.CreateDirectory(Path.Combine(root,"art")).FullName;
                var meta=config.SetOptions(("capture.path",root),("capture_art.path.details",art));
                var sampleShow=show with {Title="Law & Order",Subtitle="First / Second",Directors="Jane, John"};
                var media=Path.Combine(root,"episode.ts");
                File.WriteAllText(media,"test");
                meta.SaveDetails(timer with {Show=sampleShow,File=media},NullLogger.Instance);
                var captureXml=System.Xml.Linq.XElement.Load(media+".xml");
                if((string?)captureXml.Element("epg_subtitle")!=sampleShow.Subtitle)throw new Exception("Capture XML");
                string episodeFile=Path.ChangeExtension(media,".nfo");
                var jpg=Path.Combine(art,"LawOrder.jpg");
                File.WriteAllBytes(jpg,[]);
                var artOutcomes=new List<string>();
                void ArtResult(string group,string path,string before,string after,string reason)=>artOutcomes.Add(group+" "+after);
                if(!meta.RefreshArtwork(default,ArtResult).StartsWith("1 updated") || !meta.RefreshArtwork(default,ArtResult).StartsWith("0 updated")
                    || !artOutcomes.SequenceEqual(new[]{"Updated "+jpg,"Unchanged "+jpg}))
                    throw new Exception("Artwork refresh");
                var episode=System.Xml.Linq.XElement.Load(episodeFile);
                if((string?)episode.Element("thumb")!=jpg || episode.Elements("director").Count()!=2 ||
                    (string?)episode.Element("tagline")!=sampleShow.Subtitle)throw new Exception("Episode NFO");
                {
                    var catalyst=Path.Combine(root,"(2021-08-10 20-27) Catalyst.ts");
                    var sidecar=Path.ChangeExtension(catalyst,".nfo");
                    var imagePath=Path.Combine(art,"Catalyst.jpg");
                    File.WriteAllText(catalyst,"test");
                    File.WriteAllBytes(imagePath,[]);
                    File.WriteAllBytes(Path.Combine(art,"TV Recordings.jpg"),[]);
                    var legacy=new System.Xml.Linq.XElement("episodedetails",
                        new System.Xml.Linq.XElement("showtitle","TV Recordings"),
                        new System.Xml.Linq.XElement("title","Episode"),
                        new System.Xml.Linq.XElement("thumb",imagePath));
                    legacy.Save(sidecar);
                    var originalNfo=File.ReadAllText(sidecar);
                    artOutcomes.Clear();
                    meta.RefreshArtwork(default,ArtResult);
                    if(!artOutcomes.Contains("Unchanged "+imagePath)||File.ReadAllText(sidecar)!=originalNfo)
                        throw new Exception("Existing Catalyst image must be recognised");
                    legacy.Element("thumb")?.Remove();
                    legacy.Save(sidecar);
                    meta.RefreshArtwork(default);
                    if((string?)System.Xml.Linq.XElement.Load(sidecar).Element("thumb")!=imagePath)
                        throw new Exception("Use dated recording filename for generic collection");
                    legacy.SetElementValue("title","Catalyst");
                    legacy.SetElementValue("thumb",Path.Combine(art,"TV Recordings.jpg"));
                    legacy.Save(sidecar);
                    meta.RefreshArtwork(default);
                    var corrected=System.Xml.Linq.XElement.Load(sidecar);
                    if((string?)corrected.Element("thumb")!=imagePath || (string?)corrected.Element("showtitle")!="TV Recordings")
                        throw new Exception("Keep the collection and use the programme thumbnail");
                    var legacyArt=Path.Combine(art,"JohnsLawOrder(AU).jpg");
                    File.WriteAllBytes(legacyArt,[]);
                    legacy.SetElementValue("title","John's Law & Order! (AU)");
                    legacy.Element("thumb")?.Remove();
                    legacy.Save(sidecar);
                    meta.RefreshArtwork(default);
                    if((string?)System.Xml.Linq.XElement.Load(sidecar).Element("thumb")!=legacyArt)
                        throw new Exception("v299 programme punctuation handling");
                    var scriptImage=Path.Combine(art,"JohnsLawOrder.jpg");
                    File.WriteAllBytes(scriptImage,[]);
                    legacy.SetElementValue("title","John's Law and Order-2");
                    legacy.Element("thumb")?.Remove();
                    legacy.Save(sidecar);
                    meta.RefreshArtwork(default);
                    if((string?)System.Xml.Linq.XElement.Load(sidecar).Element("thumb")!=scriptImage)
                        throw new Exception("Combined v299 ws_name and xml2nfo stripping");
                    File.Delete(sidecar);
                    File.Delete(catalyst);
                }
                RememberEpisode(root,sampleShow);
                RememberEpisode(root,sampleShow);
                RememberEpisode(root,show with {Subtitle=""});
                var history=System.Xml.Linq.XElement.Load(Path.Combine(root,"safexmltv.xml")).Element("history")!;
                if((int?)history.Attribute("count")!=3 || !history.Value.Contains("law&order#firstsecond"))throw new Exception("Recording history");
                var cleanup=meta.SetOptions((MetadataCleanup.Option,"1"));
                void SweepAt(int hours)=>MetadataCleanup.Sweep(cleanup,root,now.AddHours(hours),()=>cleanup,default);
                bool Both()=>File.Exists(media+".xml")&&File.Exists(episodeFile);
                File.Delete(media);
                MetadataCleanup.Deleted(meta,media);
                if(!Both())throw new Exception("Cleanup must be opt-in");
                SweepAt(0);
                SweepAt(23);
                if(!Both())throw new Exception("Metadata deleted during grace period");
                File.WriteAllText(media,"restored");
                SweepAt(24);
                File.Delete(media);
                SweepAt(48);
                if(!Both())throw new Exception("Restoring recording did not reset grace");
                var offline=cleanup.SetOptions(("capture.path",root+";"+Path.Combine(root,"offline")));
                MetadataCleanup.Sweep(offline,root,now.AddHours(73),()=>offline,default);
                if(!Both())throw new Exception("Cleanup ran with unavailable storage");
                SweepAt(74);
                if(File.Exists(media+".xml")||File.Exists(episodeFile)||!File.Exists(jpg)||
                   !File.Exists(Path.Combine(root,"tvshow.nfo"))||!File.Exists(Path.Combine(root,"safexmltv.xml")))
                    throw new Exception("External metadata cleanup boundaries");
                var split=cleanup.SetOptions(("capture.path.details",Path.Combine(root,"XML")));
                File.WriteAllText(media,"test");
                split.SaveDetails(timer with {Show=sampleShow,File=media},NullLogger.Instance);
                var capturePath=Path.Combine(root,"XML","episode.ts.xml");
                if(!File.Exists(capturePath)||!File.Exists(episodeFile))throw new Exception("Separate metadata folder");
                File.Delete(media);
                MetadataCleanup.Deleted(split,media);
                if(File.Exists(capturePath)||File.Exists(episodeFile))throw new Exception("Immediate metadata cleanup");
                Console.WriteLine("Recording metadata cleanup, restoration, unavailable storage and 24 hour grace passed");
                Directory.Delete(root,true);
            }
            Console.WriteLine("General settings, EPG padding, ignored title tolerances and XML/NFO output passed");
            Check(ui.NowNext(now),"News &lt;live&gt;","ABC%20%26%20One","<progress","No listing");
            var following=show with {Title="Next item",Start=show.End,End=show.End.AddMinutes(30)};
            guide.Shows.Insert(0,following);
            Check(ui.NowNext(now),"News &lt;live&gt;","Next item");
            var boundary=ui.NowNext(show.End);
            Check(boundary,"Next item","No listing");
            if(boundary.Contains("News &lt;live&gt;"))throw new Exception("Expired programme displayed");
            guide.Shows.Remove(following);
            Check(ui.Grid(),"News &lt;live&gt;","/css/category.css","showTitle");
            Check(ui.ScheduleList(),"Pending Schedules","News &lt;live&gt;");
            Check(ui.Edit(),"ABC &amp; One");
            Check(ui.Search(),"qsearch");
            Check(ui.Programme(show),"News &lt;live&gt;");
            // Old backups can still contain a retired guide layout. Always render Calvi.
            foreach(var theme in new[]{"epg-Horizontal.xsl","epg-Vertical.xsl"})
            {
                db.Update(s=>s.SetOptions(("path.theme.epg",theme),("capture.path",temp.FullName)));
                Check(ui.Grid(),"News &lt;live&gt;","/css/category.css","showTitle");
            }
            Check(ui.Keyboard(),"kb-buttons");
            ui.fields["xml"]="root";
            ui.fields["xsl"]="kb-buttons";
            Check(ui.Keyboard(),"Program Guide");
            var path=db.Current.RecordingPath(db,db.Current.Jobs.Single() with {Pattern="%c/%n %m%M",PathIndex=0},"ts");
            if(!path.EndsWith(".ts")||path.Contains('<')) throw new Exception("Capture pattern");
            File.WriteAllText(path,"fixture");
            var file=new FileInfo(path);
            SavedFile savedFile=new(path,DateTimeOffset.MaxValue,file.Length,file.LastWriteTimeUtc);
            var files=new State {Managed=[savedFile],Folder=temp.FullName};
            if(Subfolder(files,temp.FullName)||!Subfolder(files,file.DirectoryName!))throw new Exception("Recording folder boundary");
            files.Purge(Path.GetPathRoot(path),long.MaxValue);
            if(!File.Exists(path)) throw new Exception("Removed protected recording");
            var remote=new Classic(db,guide,recorder,()=>Task.FromResult(new Dictionary<string,string>()));
            var https=new DefaultHttpContext();
            https.Request.Scheme="https";
            db.Update(s=>s with {Managed=[savedFile]});
            remote.fields["id"]=RecordingId(PvrCatalogue.Snapshot(db.Current,true).Single(e=>e.Path.Equals(path,StringComparison.OrdinalIgnoreCase)));
            IResult TryRemote(WebLevel level,string action,bool send=false)
            {
                remote.webLevel=level;
                remote.fields["action"]=action;
                remote.post=send;
                return remote.RemoteRecordings(https);
            }
            void Denied(WebLevel level,string action,bool send,int code)
            {
                if(TryRemote(level,action,send) is not IStatusCodeHttpResult result || result.StatusCode!=code)
                    throw new Exception($"Unexpected recording access: {level} {action}");
            }
            Denied(WebLevel.Off,"",false,403);
            Denied(WebLevel.List,"playing",false,403);
            Denied(WebLevel.Read,"playing",true,405);
            Denied(WebLevel.Read,"playing",false,403);
            https.Request.Headers["X-TVSP-Playback"]="1";
            if(TryRemote(WebLevel.Read,"playing") is not IStatusCodeHttpResult pulse || pulse.StatusCode!=204)
                throw new Exception("Playback activity rejected");
            if(OperatingSystem.IsWindows())
            {
                using var marker=EventWaitHandle.OpenExisting(@"Global\TVSPWindows-RemotePlayback");
                if(!marker.WaitOne(0))throw new Exception("Missing remote playback sleep protection");
            }
            Denied(WebLevel.List,"stream",false,403);
            Denied(WebLevel.Read,"stream",true,405);
            https.Request.Scheme="http";
            Denied(WebLevel.Full,"playing",false,403);
            Denied(WebLevel.Full,"stream",false,403);
            https.Request.Scheme="https";
            Denied(WebLevel.List,"play",false,403);
            Denied(WebLevel.List,"download",false,403);
            Denied(WebLevel.Read,"delete",true,403);
            Denied(WebLevel.Full,"delete",false,405);
            Denied(WebLevel.List,"tasks",false,403);
            Denied(WebLevel.Read,"tasks",false,403);
            Denied(WebLevel.Parse("WRR"),"task",true,403);
            Denied(WebLevel.Full,"task",false,405);
            Denied(WebLevel.Full,"tasks",true,405);
            Denied(WebLevel.Parse("WWR"),"task",true,404);
            if(TryRemote(WebLevel.Read,"play") is not Microsoft.AspNetCore.Http.HttpResults.FileStreamHttpResult video ||
                !video.EnableRangeProcessing)throw new Exception("Remote playback unavailable");
            video.FileStream.Dispose();
            remote.fields["id"]="invalid";
            Denied(WebLevel.Read,"playing",false,404);
            Denied(WebLevel.Read,"stream",false,404);
            Denied(WebLevel.Full,"delete",true,404);
            remote.fields["id"]=RecordingId(PvrCatalogue.Snapshot(db.Current,true).Single(e=>e.Path.Equals(path,StringComparison.OrdinalIgnoreCase)));
            File.AppendAllText(path,"changed");
            Denied(WebLevel.Read,"playing",false,404);
            Denied(WebLevel.Read,"stream",false,404);
            Denied(WebLevel.Full,"delete",true,404);
            if(!File.Exists(path))throw new Exception("Deleted changed recording");
            file.Refresh();
            savedFile=savedFile with {Size=file.Length,Modified=file.LastWriteTimeUtc};
            db.Update(s=>s with {Managed=[savedFile]});
            remote.fields["id"]=RecordingId(PvrCatalogue.Snapshot(db.Current,true).Single(e=>e.Path.Equals(path,StringComparison.OrdinalIgnoreCase)));
            Denied(WebLevel.Parse("WRR"),"delete",true,403);
            TryRemote(WebLevel.Parse("WWR"),"delete",true);
            if(File.Exists(path)||db.Current.Managed.Count!=0)throw new Exception("Remote deletion failed");
            File.WriteAllText(path,"fixture");
            file.Refresh();
            savedFile=savedFile with {Size=file.Length,Modified=file.LastWriteTimeUtc};
            var expired=files with {Managed=[savedFile with {Expires=DateTimeOffset.Now.AddDays(-1)}]};
            if(expired.Purge().Managed.Count!=0||File.Exists(path)) throw new Exception("Expired file was retained");
            Console.WriteLine("File retention and protected recording checks passed");
            ui.fields.Clear();
            async Task Restore(bool corrupt)
            {
                using var stream=new MemoryStream();
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true))
                {
                    void Add(string key,byte[] bytes)
                    {
                        ui.fields[key]="true";
                        using var output=zip.CreateEntry(Groups[key]).Open();
                        output.Write(bytes);
                    }
                    Add("WatchList",Encoding.UTF8.GetBytes("<watch-list><item>Evening</item></watch-list>"));
                    Add("MatchList",Encoding.UTF8.GetBytes("<match-list><MatchList name='Evening'><MatchListItem type='0'><TEXT field='0' exists='true' flags='1'>news*</TEXT></MatchListItem></MatchList></match-list>"));
                    Add("AgentMapping",Convert.FromHexString("aced0005737200116a6176612e7574696c2e486173684d6170000000000000000003000078707708000000100000000174000757696e646f777374000563616c766978"));
                    // JC.299 ServerProperties.sof: Java HashMap with schedule.overlap=1 and schedule.aachan=0.
                    Add("SystemProp",Convert.FromHexString(
                        "aced0005737200116a6176612e7574696c2e486173684d61700507dac1c31660d103000246000a6c6f6164466163746f724900097468726573686f6c6478703f4000000000000c77080000001000000002"+
                        "7400107363686564756c652e6f7665726c61707400013174000f7363686564756c652e61616368616e7400013078"));
                    if(corrupt) Add("Tasks",Encoding.UTF8.GetBytes("<invalid>"));
                }
                stream.Position=0;
                ui.upload=new FormFile(stream,0,stream.Length,"file","Settings.zip");
                await ui.LoadBackup();
            }
            var oldMail=new Dictionary<string,string>{{"email.server","obsolete.example.test"},{"email.from","obsolete@example.test"}};
            var currentMail=db.Current.SetOptions(("email.server.address","current.example.test"),("email.server.port","587"),("email.auth.password","sealed"));
            ImportLegacyEmail(currentMail,oldMail,[]);
            if(oldMail.ContainsKey("email.server")||oldMail.ContainsKey("email.from")||oldMail["email.server.address"]!="current.example.test"||
                oldMail["email.auth.password"]!="sealed")throw new Exception("Legacy settings replaced current mail configuration");
            var original=db.Current;
            try { Restore(true).GetAwaiter().GetResult(); throw new Exception("Accepted invalid ZIP"); }
            catch(InvalidDataException) { }
            if(!ReferenceEquals(original,db.Current)) throw new Exception("Partial restore");
            ui.fields.Clear();
            Restore(false).GetAwaiter().GetResult();
            var saved=new Store(temp.FullName).Current;
            Check(ui.GeneralPage(),"name='schedule.overlap' value='1' checked>","name='schedule.aachan' value='1' >");
            if(saved.Get("schedule.overlap")!="1"||saved.Get("schedule.aachan")!="0"||saved.On(MetadataCleanup.Option))
                throw new Exception("JC.299 settings import");
            if(!saved.MatchesShow("Evening",show)||saved.Agents["Windows"]!="calvi"||saved.Watch.Single()!="Evening"||saved.Jobs.Count!=1||
                !File.Exists(Path.Combine(temp.FullName,"schedule.json.before-restore"))) throw new Exception("Selective restore");
            var folder=Directory.CreateDirectory(Path.Combine(temp.FullName,"feed")).FullName;
            string feed=Path.Combine(folder,"listings.xmltv");
            var xml=$"<tv><programme channel='ABC &amp; One' start='{DateTime.UtcNow.AddHours(1):yyyyMMddHHmmss} +0000' stop='{DateTime.UtcNow.AddHours(2):yyyyMMddHHmmss} +0000'><title>Watch test</title></programme></tv>";
            File.WriteAllText(feed,xml);
            db.Update(s=>(s with {Jobs=[],Rules=[new Rule(show.Channel,"Watch test",0,0)]}).SetOptions(
                ("guide.source.file",folder),("guide.source.type","0"),("guide.watch","1"),("email.send.xmltv","0")));
            if(guide.CheckExternal()||!guide.CheckExternal()||guide.CheckExternal()||db.Current.Jobs.Count!=1)
                throw new Exception("Watched folder did not scan exactly once");
            var restarted=new Listings(db,NullLogger<Listings>.Instance);
            restarted.Reload(apply:false);
            if(restarted.CheckExternal()||restarted.CheckExternal())throw new Exception("Duplicate import after restart");
            File.WriteAllText(feed,"<tv>");
            restarted.CheckExternal();
            try { restarted.CheckExternal();throw new Exception("Incomplete download accepted"); }
            catch(System.Xml.XmlException) {}
            File.WriteAllText(feed,"<tv/>");
            restarted.CheckExternal();
            try { restarted.CheckExternal();throw new Exception("Empty guide accepted"); }
            catch(InvalidDataException) {}
            if(restarted.Shows.Single().Title!="Watch test"||db.Current.Jobs.Count!=1)throw new Exception("Lost previous guide");
            File.WriteAllText(feed,xml.Replace("Watch test","Recovered"));
            if(restarted.CheckExternal()||!restarted.CheckExternal()||restarted.Shows.Single().Title!="Recovered")
                throw new Exception("Watch recovery failed");
            Console.WriteLine("XMLTV folder, restart deduplication, incomplete and empty download recovery passed");
            Console.WriteLine("Legacy ZIP, malformed group rollback and settings persistence passed");
            Console.WriteLine("Alternative guide layouts, keyboard interface and filename pattern passed");
            Console.WriteLine("Classic status, calendar, schedules, grid, search and programme templates passed");
        }
        finally { temp.Delete(true); }
    }
}
