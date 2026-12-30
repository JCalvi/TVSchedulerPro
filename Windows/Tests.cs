using System.Xml.Linq;

static class Tests
{
    static void TestWebIndex(State state,Action<bool,string> check)
    {
        var root=Directory.CreateTempSubdirectory("tvsp-web-index-");
        try
        {
            var folder=root.CreateSubdirectory("captures").FullName;
            var sample=(state with {Folder=folder,Jobs=[],Archive=[],Managed=[]}).SetOptions(
                ("capture.path",folder),("capture_epnfo.path.details","same"),("capture.path.details","same"),("capture_art.path.details","none"));
            var old=DateTime.UtcNow.AddMinutes(-5);
            for(int i=0;i<320;i++)
            {
                var path=Path.Combine(folder,$"Example{i}.ts");
                File.WriteAllBytes(path,[1,2,3]);
                File.SetLastWriteTimeUtc(path,old);
                if(i==319)continue;
                File.WriteAllText(path+".xml","<capture><ws_channel>ABC HD</ws_channel></capture>");
                File.WriteAllText(Path.ChangeExtension(path,".nfo"),"<episodedetails><title>Original</title></episodedetails>");
            }
            var index=new PvrCatalogue.WebIndex(root.FullName);
            check(index.Read(sample)==null,"Web request never initiates a cold scan");
            var media=Path.Combine(folder,"Example0.ts");
            using(var writer=File.Open(media,FileMode.Open,FileAccess.Write,FileShare.None))
            {
                var work=Task.Run(()=>index.Refresh(sample,[],false));
                while(!work.IsCompleted)
                {
                    check(index.Read(sample) is null or {Length:320},"Reader sees only complete catalogues");
                    Thread.Sleep(1);
                }
                var cold=work.GetAwaiter().GetResult();
                check(cold.OpenChecks==0&&cold.Parsed==638&&index.Read(sample)?.Length==320,
                    "Cold web index uses directory metadata without opening recordings");
                bool refused=false;
                try{PvrCatalogue.DeleteEntry(sample,index.Read(sample)!.Single(x=>x.Path==media));}
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException){refused=true;}
                check(refused&&File.Exists(media),"Display data cannot authorise deleting a locked recording");
            }
            var restarted=new PvrCatalogue.WebIndex(root.FullName);
            var warm=restarted.Refresh(sample,[],false);
            check(warm.Parsed==0&&warm.Reused==638&&warm.OpenChecks==0,"Restart reuses persisted sidecars");
            check(restarted.Read(sample.SetOptions(("capture.path",root.FullName)))==null,"Changed roots hide previous view");
            var nfo=Path.ChangeExtension(media,".nfo");
            var stamp=File.GetLastWriteTimeUtc(nfo);
            File.WriteAllText(nfo,"<episodedetails><title>Modified</title></episodedetails>");
            File.SetLastWriteTimeUtc(nfo,stamp);
            var changed=restarted.Refresh(sample,[nfo],false);
            check(changed.Parsed==1&&restarted.Read(sample)!.Single(e=>e.Path==media).Recording.Title=="Modified",
                "Explicit sidecar event invalidates unchanged size and date");
            File.Delete(media);
            restarted.Refresh(sample,[media],false);
            check(restarted.Read(sample)?.Length==319,"Web refresh drops deleted files");
            File.WriteAllText(Path.Combine(root.FullName,"recordings-v1.cache"),"{broken");
            var recovered=new PvrCatalogue.WebIndex(root.FullName);
            check(recovered.Refresh(sample,[],false).Parsed==636&&recovered.Read(sample)?.Length==319,
                "Damaged cache is disposable and rebuilt from live files");
            check(recovered.Refresh(sample,[],true).Parsed==636,"Watcher reset discards cached metadata");
        }
        finally{root.Delete(true);}
    }
    static void TestLivePmt(Channel gem,Action<bool,string> check)
    {
        // Same service and PID changes as the Melbourne 9 Gem capture.
        static byte[] Section(byte[] data)
        {
            data[2]=(byte)(data.Length-3);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(data.Length-4),LiveProgramme.Crc(data.AsSpan(0,data.Length-4)));
            return data;
        }
        static byte[] Packet(int pid)
        {
            var data=new byte[188];
            data[0]=0x47;data[1]=(byte)(pid>>8);data[2]=(byte)pid;data[3]=0x10;
            return data;
        }
        byte[] table=Section([2,0xb0,0,4,0x34,0xc1,0,0,0xe0,128,0xf0,0,
            0x1b,0xe2,0,0xf0,0,6,0xe2,198,0xf0,3,0x6a,1,0,6,0xe2,64,0xf0,2,0x56,0,0,0,0,0]);
        int cc=0;
        using var data=new MemoryStream();
        LiveProgramme.WriteSection(data,0,LiveProgramme.MakePat(9,0,1076,260),ref cc);
        LiveProgramme.WriteSection(data,260,table,ref cc);
        data.Write(Packet(521));data.Write(Packet(740));data.Write(Packet(128));data.Write(Packet(576));
        static Channel? Resolve(Channel saved,byte[] bytes)
        {
            var reader=new LiveProgramme(saved,recording:true);
            reader.Filter(bytes.AsSpan(0,97));
            reader.Filter(bytes.AsSpan(97));
            return reader.RecordingSelection();
        }
        foreach(var mode in new[]{1,2,3})
        {
            var saved=gem with {Mode=mode,AudioType=1};
            check(Resolve(saved,data.ToArray())==(saved with {Video=512,Audio=710,AudioType=2}),
                "recording PMT selects 9 Gem and corrects audio type in mode "+mode);
        }
        // 9 Life (1075) is present, but another service never sends its PMT.
        using var lifeData=new MemoryStream();
        byte[] lifePat=Section([0,0xb0,0,0,9,0xc1,0,0,4,0x30,0xe1,2,4,0x33,0xe1,4,0,0,0,0]);
        var lifeTable=(byte[])table.Clone();lifeTable[4]=0x33;
        LiveProgramme.WriteSection(lifeData,0,lifePat,ref cc);
        LiveProgramme.WriteSection(lifeData,260,Section(lifeTable),ref cc);
        lifeData.Write(Packet(512));
        var life=new LiveProgramme(gem with {Name="9 Life",Mode=2,ProgramId=1075},recording:true);
        life.Filter(lifeData.ToArray());
        check(life.RecordingSelection() is {} choice &&
            life.MuxArgument(choice)=="-pmt=0,16,17,18,19,20,128,260,512,576,710",
            "9 Life TS-Mux includes PCR, PMT, video, text and AC3 despite missing unrelated PMT");
        var filter=new LiveProgramme(gem,7);
        check(filter.Filter(data.ToArray()).Length==4*188&&!filter.Payload&&filter.PidOverride!=null,
            "stale PIDs excluded, PCR and teletext do not signal live readiness");
        check(filter.Filter(Packet(710)).Length==188&&filter.Payload&&filter.Filter(Packet(512)).Length==188&&
            filter.SelectedService==1076&&gem.Video==521&&gem.Audio==740,"9 Gem live PMT override including private AC3, saved values unchanged");
        using var update=new MemoryStream();
        table[5]=0xc3;table[14]=1;
        LiveProgramme.WriteSection(update,260,Section(table),ref cc);
        filter.Filter(update.ToArray());
        check(filter.Filter(Packet(512)).Length==0&&filter.Filter(Packet(513)).Length==188&&filter.Payload,"track PMT changes during playback");
        var corrupt=data.ToArray();corrupt[188+5+13]^=1;
        check(new LiveProgramme(gem).Filter(corrupt).Length==0,"corrupt PMT cannot override saved PIDs");
        check(Resolve(gem,corrupt)==null,"recording rejects bad PMT CRC");
        var radio=Section([2,0xb0,0,4,0x34,0xc1,0,0,0xe2,198,0xf0,0,3,0xe2,198,0xf0,0,0,0,0,0]);
        using var sound=new MemoryStream();
        LiveProgramme.WriteSection(sound,0,LiveProgramme.MakePat(9,0,1076,260),ref cc);
        LiveProgramme.WriteSection(sound,260,radio,ref cc);
        sound.Write(Packet(710));
        check(Resolve(gem with {Video=-1},sound.ToArray()) is {Video:-1,Audio:710,AudioType:1},"recording audio-only service");
        check(Resolve(gem,sound.ToArray())==null,"recording never silently loses requested video");
        var audioOnly=new LiveProgramme(gem with {Video=-1});
        check(audioOnly.Filter(sound.ToArray()).Length==3*188&&audioOnly.Payload,"audio-only PMT fallback");
        using var competing=new MemoryStream();
        var pat=Section([0,0xb0,0,0,9,0xc1,0,0,4,0x34,0xe1,4,4,0x36,0xe1,6,0,0,0,0]);
        LiveProgramme.WriteSection(competing,0,pat,ref cc);
        var alias=(byte[])table.Clone();alias[4]=0x36;alias[14]=9;alias[19]=228;
        LiveProgramme.WriteSection(competing,262,Section(alias),ref cc);
        competing.Write(Packet(521));
        LiveProgramme.WriteSection(competing,260,table,ref cc);
        competing.Write(Packet(513));
        check(Resolve(gem,competing.ToArray()) is {ProgramId:1076,Video:513,Audio:710},"recording prioritises service over recycled PIDs");
        var legacyGem=gem with {ProgramId=999};
        check(Resolve(legacyGem,competing.ToArray()) is {ProgramId:1078,Video:521,Audio:740},"unique recording alias");
        using var ambiguous=new MemoryStream();
        LiveProgramme.WriteSection(ambiguous,0,pat,ref cc);
        LiveProgramme.WriteSection(ambiguous,262,alias,ref cc);
        var duplicate=(byte[])alias.Clone();duplicate[4]=0x34;
        LiveProgramme.WriteSection(ambiguous,260,Section(duplicate),ref cc);
        try {Resolve(legacyGem,ambiguous.ToArray());check(false,"ambiguous alias accepted");}
        catch(InvalidDataException){check(true,"ambiguous recording aliases rejected");}
        var exact=new LiveProgramme(gem);
        check(exact.Filter(competing.ToArray()).Length==3*188&&exact.SelectedService==1076&&exact.Payload,
            "advertised service wins even when another PMT matches both old PIDs first");
    }

    static void TestTrayUpdate(Action<bool,string> Check)
    {
        const string updateName="TVSchedulerPro-Setup-x64.exe";
        byte[] package=[1,2,3];
        var packageHash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(package));
        var sourceSha=new string('a',40);
        var releaseJson=$$"""
            {"tag_name":"v1.0.245","target_commitish":"{{sourceSha}}","draft":false,"prerelease":false,"body":"Notes",
             "assets":[{"name":"{{updateName}}","size":3,"digest":"sha256:{{packageHash}}"},{"name":"SHA256SUMS.txt","size":188}]}
            """;
        static TrayUpdate.Release ReadRelease(string json)
        {
            using var doc=System.Text.Json.JsonDocument.Parse(json);
            return TrayUpdate.Parse(doc.RootElement);
        }
        var update=ReadRelease(releaseJson);
        var manifest=packageHash+"  "+updateName+"\r\n";
        Check(update.Version>new Version(1,0,99) && update.Version==new Version(1,0,245) &&
            update.Notes=="Notes" && TrayUpdate.Checksum(update,package,manifest).Length==32,"stable tray release and SHA-256");
        foreach(var invalid in new[]{releaseJson.Replace("false","true"),releaseJson.Replace("v1.0.245","v1.0.245/other"),
            releaseJson.Replace(sourceSha,"main"),releaseJson.Replace("size\":3","size\":90000000")})
        {
            try { ReadRelease(invalid);throw new Exception("Invalid release accepted"); }
            catch(InvalidDataException) { }
        }
        foreach(var bad in new[]{manifest+manifest,manifest.Replace(updateName,"other.exe"),manifest.Replace(packageHash,new string('0',64))})
        {
            try { TrayUpdate.Checksum(update,package,bad);throw new Exception("Invalid manifest accepted"); }
            catch(InvalidDataException) { }
        }
        try { TrayUpdate.Checksum(update,[3,2,1],manifest);throw new Exception("Changed installer accepted"); }
        catch(InvalidDataException) { }
        Check(TrayUpdate.BlockReason(1,-1)!=null && TrayUpdate.BlockReason(0,10)!=null &&
            TrayUpdate.BlockReason(-1,-1)!=null && TrayUpdate.BlockReason(0,-1)==null &&
            TrayUpdate.BlockReason(0,11)==null,"tray upgrade recording guard");
    }

    static void CheckIntegrity(Job job)
    {
        var dir=Directory.CreateTempSubdirectory("tvsp-parts-");
        try
        {
            var first=Path.Combine(dir.FullName,"first.ts");
            var second=Path.Combine(dir.FullName,"second.ts");
            File.WriteAllText(first,"one");
            File.WriteAllText(second,"two");
            var cut=job.Start.AddMinutes(10);
            File.SetLastWriteTimeUtc(first,cut.UtcDateTime);
            var running=job with {Status="Recording",File=first,CaptureStarted=job.Start};
            var retry=CaptureHistory.Interrupted(running,cut,"signal lost");
            var resume=retry with {Status="Recording",File=second,CaptureStarted=cut.AddMinutes(2)};
            var result=CaptureHistory.Completed(resume,job.End);
            if(result.Status!="Partial"||result.Pending||result.Parts?.Length!=2||
               result.Parts[0].File!=first||result.Parts[1].File!=second||!result.Error.Contains("120 seconds")||
               !result.Error.Contains("signal lost")||!Classic.ScheduleStatus(result).Contains("Partial")||
               !File.Exists(first)||!File.Exists(second))throw new Exception("Partial recording timeline");
            if(CaptureHistory.Completed(running,job.End).Status!="Finished"||
                CaptureHistory.Interrupted(running,job.End,"late failure").Status!="Partial"||
                CaptureHistory.Terminal(retry,"Missed","").Status!="Partial")
                throw new Exception("Terminal recording classification");
            var db=new Store(dir.FullName);
            db.Update(s=>s with {Jobs=[resume]});
            var recovered=new Store(dir.FullName).Current.Jobs.Single();
            if(recovered.Status!="Waiting"||recovered.Parts?.Length!=2||recovered.Parts[0].File!=first||
                CaptureHistory.Terminal(recovered,"Missed","").Status!="Partial")
                throw new Exception("Partial history across service restart");
            var folder=Path.Combine(dir.FullName,"volume");
            var file=Path.Combine(folder,"retained.ts");
            var expired=new SavedFile(file,DateTimeOffset.UtcNow.AddDays(-1),3,File.GetLastWriteTimeUtc(first));
            var tracked=new State {Managed=[expired]};
            int warnings=0;
            if(tracked.Purge(warning:(_,_)=>warnings++).Managed.Count!=1||warnings!=1)
                throw new Exception("Lost tracking while directory unavailable");
            Directory.CreateDirectory(folder);
            if(tracked.Purge().Managed.Count!=0)throw new Exception("Confirmed missing recording still tracked");
            File.Copy(first,file);
            File.SetLastWriteTimeUtc(file,expired.Modified);
            if(tracked.Purge().Managed.Count!=0||File.Exists(file))throw new Exception("Expiry did not resume");
            File.WriteAllText(file,"replacement");
            if(tracked.Purge().Managed.Count!=1||!File.Exists(file))throw new Exception("Changed recording deleted");
            var throttle=new RetentionWarnings();
            if(!throttle.Due("drive",0)||throttle.Due("drive",1)||!throttle.Due("other",1)||!throttle.Due("drive",3600000))
                throw new Exception("Retention warning throttling");
        }
        finally { dir.Delete(true); }
    }

    static void CheckRecovery(State sample)
    {
        var root=Directory.CreateTempSubdirectory("tvsp-recovery-");
        try
        {
            string file=Path.Combine(root.FullName,"schedule.json");
            void Require(bool ok) { if(!ok)throw new Exception("Schedule recovery regression"); }
            void Refuse()
            {
                try { _=new Store(root.FullName); }
                catch(InvalidDataException) { return; }
                throw new Exception("Replaced damaged or missing profile");
            }
            File.WriteAllText(file,"{\"Folder\":\"C:\\\\Recordings\"}");
            var db=new Store(root.FullName);
            Require(db.Current.Folder==@"C:\Recordings");
            db.Update(_=>sample with {HistoryHours=1});
            db.Update(s=>s with {HistoryHours=2});
            db.Update(s=>s with {HistoryHours=3},true);
            Require(File.ReadAllText(file+".before-restore")==File.ReadAllText(file+".bak"));
            var stamp=DateTime.UtcNow.AddDays(-1);
            File.SetLastWriteTimeUtc(file,stamp);
            var written=File.GetLastWriteTimeUtc(file);
            db=new Store(root.FullName);
            Require(db.Current.HistoryHours==3&&db.RecoveryWarning==null&&File.GetLastWriteTimeUtc(file)==written);
            File.WriteAllText(file,"{broken");
            db=new Store(root.FullName);
            Require(db.Current.HistoryHours==2&&db.RecoveryWarning!=null&&new Store(root.FullName).Current.HistoryHours==2);
            Require(File.ReadAllText(Directory.GetFiles(root.FullName,"schedule.json.corrupt-*").Single())=="{broken");
            File.Delete(file);
            File.WriteAllText(file+".bak","{\"Jobs\":null,\"Channels\":{}}");
            db=new Store(root.FullName);
            Require(db.Current.HistoryHours==1&&db.RecoveryWarning!.Contains(".bak2")&&File.Exists(file));
            db.Update(s=>s with {HistoryHours=4});
            File.Delete(file);
            Require(new Store(root.FullName).Current.HistoryHours==1);
            foreach(var name in new[]{file,file+".bak",file+".bak2"})File.WriteAllText(name,"null");
            Refuse();
            Require(new[]{file,file+".bak",file+".bak2"}.All(f=>File.ReadAllText(f)=="null"));
            foreach(var name in Directory.GetFiles(root.FullName))File.Delete(name);
            File.WriteAllText(Path.Combine(root.FullName,"access.txt"),"existing profile");
            Refuse();
            Require(!File.Exists(file));
        }
        finally { root.Delete(true); }
    }

    public static void Run()
    {
        TestTrayUpdate(Check);
        static void Check(bool pass,string name)
        {
            if(!pass) throw new Exception("Failed: "+name);
            Console.WriteLine("Passed: "+name);
        }
        static bool Connect(Listener listener,string peer,string host,bool https=false,string? destination=null)
        {
            var ctx=new DefaultHttpContext();
            ctx.Connection.RemoteIpAddress=System.Net.IPAddress.Parse(peer);
            if(https)ctx.Connection.LocalIpAddress=System.Net.IPAddress.Parse(destination??(listener.Address==""?"127.0.0.1":listener.Address));
            ctx.Request.Scheme=https?"https":"http";
            ctx.Request.Host=new HostString(host);
            return listener.Allows(ctx);
        }
        var localOnly=new Listener();
        Check(localOnly.LocalPort==8420 && Connect(localOnly,"::1","LOCALHOST:8420") &&
            !Connect(localOnly,"192.168.1.2","localhost:8420") && !Connect(localOnly,"127.0.0.1","example.org") &&
            !Connect(localOnly,"192.168.1.2","192.168.1.10",true),"local loopback and Host policy");
        var lanPolicy=new Listener(Address:"192.168.1.10",WebRules:["192.168.1.0/24 = RRR","10.0.0.2 = WWR"]);
        Check(Connect(lanPolicy,"192.168.1.254",lanPolicy.Address,true) && Connect(lanPolicy,"10.0.0.2",lanPolicy.Address,true)
            && !Connect(lanPolicy,"192.168.2.1",lanPolicy.Address,true) && !Connect(lanPolicy,"10.0.0.20",lanPolicy.Address,true)
            && !Connect(lanPolicy,"192.168.1.2","localhost",true) && !Connect(lanPolicy,"192.168.1.2",lanPolicy.Address)
            && !Listener.RemotePage("/api/pvr/v1/channels") && !Listener.RemotePage("/servlet/SystemDataRes"),"LAN subnet, address and route restrictions");
        var webPolicy=new Listener(Address:lanPolicy.Address,
            WebRules:["192.168.1.8 = off","192.168.* = read","192.168.1.* = full","192.168.2.0/24 = list"]);
        WebLevel Rights(string ip)=>webPolicy.WebAccessFor(System.Net.IPAddress.Parse(ip));
        Check(new Listener(Address:lanPolicy.Address).WebAccessFor(System.Net.IPAddress.Parse("192.168.1.2"))==WebLevel.Off &&
            Rights("192.168.1.8")==WebLevel.Off && Rights("192.168.1.9")==WebLevel.Full &&
            Rights("::ffff:192.168.2.3")==WebLevel.List && Rights("192.168.3.1")==WebLevel.Read &&
            Rights("10.0.0.2")==WebLevel.Off && Listener.RemotePage(Classic.RemoteRoute) &&
            !Listener.RemotePage("/servlet/FileManagementDataRes"),"Most specific web group, default deny");
        Check(Connect(webPolicy,"192.168.1.9",webPolicy.Address,true) &&
            !Connect(webPolicy,"192.168.1.8",webPolicy.Address,true) &&
            !Connect(webPolicy,"10.0.0.2",webPolicy.Address,true) &&
            !Connect(new Listener(Address:webPolicy.Address),"192.168.1.9",webPolicy.Address,true),
            "Web access alone controls HTTPS admission including explicit blocks and empty rules");
        string[] notedRules=["# LAN devices = notes only","192.168.* = read # Local network","","192.168.1.* = full # Admin",
            "192.168.1.8 = off # Blocked", " # 10.0.0.2 = WWW","100.102.111.104 = WWW # Work Laptop # VPN"];
        var noted=Listener.FromJson(Contracts.Text(new Listener(Address:lanPolicy.Address,WebRules:notedRules)));
        Check(noted.WebRules!.SequenceEqual(notedRules) &&
            noted.WebAccessFor(System.Net.IPAddress.Parse("192.168.1.9"))==WebLevel.Full &&
            noted.WebAccessFor(System.Net.IPAddress.Parse("192.168.1.8"))==WebLevel.Off &&
            noted.WebAccessFor(System.Net.IPAddress.Parse("192.168.3.1"))==WebLevel.Read &&
            noted.WebAccessFor(System.Net.IPAddress.Parse("100.102.111.104"))==WebLevel.Full &&
            noted.WebAccessFor(System.Net.IPAddress.Parse("10.0.0.2"))==WebLevel.Off &&
            !Connect(new Listener(Address:lanPolicy.Address,WebRules:["# 192.168.* = WWW","  "]),"192.168.1.9",lanPolicy.Address,true),
            "Web rule notes round-trip, preserve precedence and never grant access");
        var unified=Listener.FromJson("""
            {"Address":"192.168.1.10","Clients":["192.168.1.0/24","10.0.0.0/8"],
             "WebRules":["192.168.* = WWW","192.168.1.5 = ---","192.168.1.6 = RRR","10.1.2.3 = WWR"]}
            """);
        var roundTrip=Listener.FromJson(Contracts.Text(unified));
        Check(!Contracts.Text(unified).Contains("\"Clients\"") &&
            roundTrip.WebAccessFor(System.Net.IPAddress.Parse("192.168.1.4"))==WebLevel.Full &&
            roundTrip.WebAccessFor(System.Net.IPAddress.Parse("192.168.1.6"))==WebLevel.Read &&
            !Connect(roundTrip,"192.168.1.5",roundTrip.Address,true) &&
            !Connect(roundTrip,"192.168.2.4",roundTrip.Address,true) &&
            Connect(roundTrip,"10.1.2.3",roundTrip.Address,true) &&
            !Connect(roundTrip,"10.1.2.4",roundTrip.Address,true),"Old client and web rules retain their intersection after save");
        var mixed=WebLevel.Parse("W,W,R");
        Check(mixed==WebLevel.Parse("wwr") && Listener.AllowsWeb(mixed,"/settings.html","GET") &&
            !Listener.AllowsWeb(mixed,"/servlet/SystemDataRes","POST") &&
            Listener.AllowsWeb(mixed,Classic.RemoteRoute,"POST") &&
            !Listener.AllowsWeb(WebLevel.Parse("WR-"),Classic.RemoteRoute,"POST") &&
            !Listener.AllowsWeb(WebLevel.Parse("-R-"),"/servlet/ScheduleDataRes","GET") &&
            Listener.AllowsWeb(WebLevel.Parse("RW-"),Classic.RemoteRoute,"POST") &&
            !Listener.AllowsWeb(WebLevel.Parse("RW-"),"/servlet/ScheduleDataRes","POST") &&
            !Listener.AllowsWeb(WebLevel.Parse("W--"),Classic.RemoteRoute,"GET"),"Independent web sections");
        foreach(var rule in new[]{"192.168.* = RRW","192.168.* = W,,R","192.168.* = WR","192.168.*.1 = full","192.168.1.* = admin","192.168.1.0/24 = read","* = full",
            "192.168.1.0/24 = read # duplicate","192.168.* = RRW # invalid rights","malformed # 192.168.* = WWW","192.168.* = # missing rights"})
        {
            try { _=new Listener(WebRules:["192.168.1.* = full",rule]); Check(false,"invalid or duplicate web rule accepted"); }
            catch(InvalidDataException) {}
        }
        Check(!Listener.AllowsWeb(WebLevel.Off,"/session","POST") &&
            Listener.AllowsWeb(WebLevel.Read,"/session","POST") &&
            !Listener.AllowsWeb(WebLevel.Read,"/servlet/ScheduleDataRes","POST") &&
            Listener.AllowsWeb(WebLevel.Schedule,"/servlet/ScheduleDataRes","POST") &&
            !Listener.AllowsWeb(WebLevel.Schedule,"/settings.html","GET") &&
            Listener.AllowsWeb(WebLevel.Full,"/servlet/SystemDataRes","POST") &&
            !Listener.AllowsWeb(WebLevel.Full,"/launch","GET") &&
            !Classic.BrowseAction("/servlet/EpgDataRes","16") &&
            Classic.BrowseAction("/servlet/EpgDataRes","06"),"Web permissions separate viewing, scheduling and administration");
        var multi=new Listener(Address:"192.168.1.10",AdditionalAddresses:["100.100.2.3"],WebRules:["192.168.1.0/24 = RRR","100.111.2.4 = WWW"]);
        Check(Connect(multi,"100.111.2.4","100.100.2.3:8443",true,"100.100.2.3")
            && Connect(multi,"192.168.1.11","192.168.1.10:8443",true)
            && !Connect(multi,"100.111.2.5","100.100.2.3:8443",true,"100.100.2.3")
            && !Connect(multi,"100.111.2.4","192.168.1.10",true,"100.100.2.3")
            && !Connect(multi,"100.111.2.4","10.0.0.1",true,"10.0.0.1"),"LAN and VPN destination and client checks");
        Check(Connect(multi,"100.111.2.4",Environment.MachineName.ToUpperInvariant()+":8443",true,"100.100.2.3")
            && Connect(multi,"192.168.1.11",Listener.ComputerName,true)
            && !Connect(multi,"100.111.2.5",Listener.ComputerName,true,"100.100.2.3")
            && !Connect(multi,"192.168.1.11",Listener.ComputerName,true,"10.1.1.1")
            && !Connect(multi,"192.168.1.11",Listener.ComputerName+".invalid",true)
            && !Connect(multi,"127.0.0.1",Listener.ComputerName),"computer name only on enabled HTTPS addresses for allowed peers");
        using(var generated=Listener.CreateCertificate(multi.Addresses()))
            Check(generated.MatchesHostname(Listener.ComputerName,false,false) && multi.Addresses().All(ip=>generated.MatchesHostname(ip,false,false)) &&
                !generated.MatchesHostname("10.0.0.1",false,false),"HTTPS certificate covers the computer name and both selected IPs");
        var homeLan=new Listener(Address:lanPolicy.Address,WebRules:["192.168. = RRR"]);
        Check(Connect(homeLan,"192.168.250.3",homeLan.Address,true) && !Connect(homeLan,"192.169.0.1",homeLan.Address,true),"home subnet shorthand");
        foreach(var invalidSubnet in new[]{"0.0.0.0/0","192.168.1.1/24","192.168.*.1","10.0.0.0/33"})
        {
            try { _=new Listener(Address:lanPolicy.Address,WebRules:[invalidSubnet+" = WWW"]); Check(false,"invalid LAN rule accepted"); }
            catch(InvalidDataException) {}
        }
        // Synthetic Java serialization stream with one HashMap entry and two Date blocks.
        var bytes=Convert.FromHexString("aced0005737200116a6176612e7574696c2e486173684d61700000000000000000030000787077080000001000000001740001317372000c5363686564756c654974656d000000000000000002000549000573746174654c00076368616e6e656c7400124c6a6176612f6c616e672f537472696e673b4c000866696c654e616d657400124c6a6176612f6c616e672f537472696e673b4c0009737461727454696d657400104c6a6176612f7574696c2f446174653b4c000873746f7054696d657400104c6a6176612f7574696c2f446174653b7870000000007400034142437400044e6577737372000e6a6176612e7574696c2e4461746500000000000000000300007870770800000000000f4240787372000e6a6176612e7574696c2e4461746500000000000000000300007870770800000000002ab9807878");
        var request=new DefaultHttpContext().Request;
        request.Path="/servlet/ScheduleDataRes";
        request.QueryString=new QueryString("?action=04");
        var policy=new GroupAccess("user=editors:test:pass\nrule=editors:/servlet/ScheduleDataRes:action=04");
        Check(!policy.Allowed(request).GetAwaiter().GetResult(),"protected V299 group rule");
        request.Headers.Authorization="Basic "+Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("test:pass"));
        Check(policy.Allowed(request).GetAwaiter().GetResult(),"authorised V299 group");
        Check(new Legacy(bytes).Timers().Count==1,"legacy job migration");
        var futureBytes=bytes.ToArray();
        var future=DateTimeOffset.UtcNow.AddDays(2);
        var dateOffset=Convert.FromHexString("770800000000000f4240");
        var endOffset=Convert.FromHexString("770800000000002ab980");
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(futureBytes.AsSpan(futureBytes.AsSpan().IndexOf(dateOffset)+2,8),future.ToUnixTimeMilliseconds());
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(futureBytes.AsSpan(futureBytes.AsSpan().IndexOf(endOffset)+2,8),future.AddMinutes(30).ToUnixTimeMilliseconds());
        var migrationFolder=Directory.CreateTempSubdirectory();
        try
        {
            var migrationStore=new Store(migrationFolder.FullName);
            Task<Dictionary<string,string>> NoDevices()=>Task.FromResult(new Dictionary<string,string>());
            var missing=Classic.ImportLegacy(migrationStore,futureBytes,NoDevices).GetAwaiter().GetResult();
            Check(missing.Added==0&&missing.Skipped.Contains("ABC"),"individual import reports missing channels");
            migrationStore.Update(s=>s with {Channels=new(){["ABC"]=new Channel("ABC",226500,7,21,512,650,1,-1)}});
            var first=Classic.ImportLegacy(migrationStore,futureBytes,NoDevices).GetAwaiter().GetResult();
            var duplicate=Classic.ImportLegacy(migrationStore,futureBytes,NoDevices).GetAwaiter().GetResult();
            Check(first.Added==1&&duplicate.Added==0&&migrationStore.Current.Jobs.Count==1,"individual import adds pending timer once");
        }
        finally { migrationFolder.Delete(true); }
        var timer=new Legacy(bytes).Load().Shows.Single();
        Check(timer.Channel=="ABC" && timer.Title=="News" && timer.End-timer.Start==TimeSpan.FromMinutes(30),"legacy timer");
        try { new Legacy(bytes[..^1]).Load(); throw new Exception("Accepted truncated backup"); }
        catch(InvalidDataException) { }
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
        Check(scan==channel && channel.Mode==-1,"legacy XML and scan agree");
        var gem=new Channel("9 Gem",191625,7,1076,521,740,2,-1);
        var broadcast=gem with {Name="9GemHD Melbourne",Video=512,Audio=710,Mode=2};
        var otherGem=broadcast with {ProgramId=1078,Video=600};
        var updatedGem=Classic.PidMatch(gem,[otherGem,broadcast]);
        Check(updatedGem==(gem with {Video=512,Audio=710}),"PID rescan matches tuning and service, preserves name and mode");
        Check(Classic.PidMatch(gem,[otherGem])==null&&Classic.PidMatch(gem,[broadcast,broadcast])==null&&
            Classic.PidMatch(gem,[broadcast with {Audio=-1}])==null&&Classic.PidMatch(gem,[broadcast with {Frequency=177500}])==null,
            "PID rescan skips missing, ambiguous, incomplete and wrong-frequency results");
        var gemState=new State {Channels={{gem.Name,gem}},Mapping={{"guide",gem.Name}}};
        var updates=new[]{Classic.PidChange(gem,updatedGem!)};
        var applied=Classic.ApplyPids(gemState,updates);
        Check(applied.Channels.Count==1&&applied.Channels[gem.Name]==updatedGem&&applied.Mapping["guide"]==gem.Name,"PID update preserves mapping");
        bool staleRejected=false;
        try {Classic.ApplyPids(applied,updates);} catch(InvalidDataException){staleRejected=true;}
        Check(staleRejected,"stale PID changes rejected");
        var now=DateTimeOffset.Parse("2026-12-15T07:00:00Z");
        var state=new State {Channels={{"ABC",channel}}, Rules=[new("ABC","News",2,10)]};
        var guide=Import.Guide(XElement.Parse("""
            <tv><channel id="abc.au"><display-name>ABC</display-name></channel>
            <programme channel="abc.au" start="20261215190000 +1100" stop="20261215193000 +1100">
            <title>News</title></programme></tv>
            """),state);
        Check(guide.Single().Start==now.AddHours(1),"Melbourne daylight saving XMLTV offset");
        // Exercise the same source-generated contract and disk-loading path as
        // an installed recorder upgrading from before occurrence suppression.
        CheckRecovery(state);
        var stateJson=Contracts.Text(state);
        Check(stateJson.Contains("\"Suppressed\":[]"),"suppression list is serialized");
        var legacyStateJson=stateJson.Replace("\"Suppressed\":[],","").Replace(",\"Suppressed\":[]","");
        Check(!legacyStateJson.Contains("\"Suppressed\":"),"legacy fixture omits suppression list");
        var nullStateJson=stateJson.Replace("\"Suppressed\":[]","\"Suppressed\":null");
        foreach(var oldStateJson in new[]{legacyStateJson,nullStateJson})
        {
            var upgradeRoot=Directory.CreateTempSubdirectory("tvsp-upgrade-");
            try
            {
                File.WriteAllText(Path.Combine(upgradeRoot.FullName,"schedule.json"),oldStateJson);
                var upgraded=new Store(upgradeRoot.FullName);
                Check(upgraded.Current.Suppressed.Count==0&&upgraded.Current.Channels.ContainsKey("ABC")&&upgraded.Current.Rules.Count==1,
                    "upgrade preserves settings and normalizes missing or null occurrence suppression");
                upgraded.Update(s=>s.ApplyRules(guide,now));
                Check(upgraded.Current.Jobs.Count==1,"upgraded EPG can apply Auto-Add");
                var show=guide.Single();
                upgraded.Update(s=>PvrApi.Add(s,new(PvrApi.ChannelId(channel),"Manual recording",
                    show.End.ToUnixTimeSeconds(),show.End.AddMinutes(5).ToUnixTimeSeconds(),0,0),[],now));
                Check(upgraded.Current.Jobs.Count==2,"upgraded PVR permits manual recordings");
                var auto=upgraded.Current.Jobs.First(j=>j.Repeat==5);
                upgraded.Update(s=>s.DeleteSchedule(auto.Id,now));
                Check(new Store(upgradeRoot.FullName).Current.Suppressed.Any(x=>x.Start==auto.Show.Start),
                    "upgraded state persists occurrence suppression");
            }
            finally {upgradeRoot.Delete(true);}
        }
        Check(PvrApi.Channels(state).Single().Id==PvrApi.ChannelId(channel),"PVR stable channel identity");
        var pvrGuide=PvrApi.Guide(state,guide,PvrApi.ChannelId(channel),now.ToUnixTimeSeconds(),now.AddHours(2).ToUnixTimeSeconds());
        Check(pvrGuide.Single().Title=="News" && pvrGuide.Single().Start==guide.Single().Start.ToUnixTimeSeconds(),"PVR UTC EPG");
        Check(PvrApi.Guide(state,guide,PvrApi.ChannelId(channel),now.AddHours(3).ToUnixTimeSeconds(),now.AddHours(4).ToUnixTimeSeconds()).Length==0,"PVR EPG time range");
        var detailed=guide.Single() with {Subtitle="Episode subtitle",Description="Full plot",Episode="1.2"};
        var pvrTimer=PvrApi.Add(state,new(PvrApi.ChannelId(channel),detailed.Title,
            detailed.Start.AddMinutes(5).ToUnixTimeSeconds(),detailed.End.ToUnixTimeSeconds(),0,0),[detailed],now).Jobs.Single();
        Check(pvrTimer.Show.Subtitle==detailed.Subtitle&&pvrTimer.Show.Description==detailed.Description&&
            pvrTimer.Show.Episode==detailed.Episode&&pvrTimer.Show.Start==detailed.Start.AddMinutes(5),"PVR Record now retains EPG metadata and requested window");
        var pvrRunning=pvrTimer with {Status="Recording",File="active.ts"};
        var pvrStopTime=pvrRunning.Start.AddMinutes(1);
        var pvrStopped=PvrApi.Cancel(state with {Jobs=[pvrRunning]},PvrApi.TimerId(pvrRunning),pvrStopTime).Jobs.Single();
        Check(pvrStopped.Pending&&pvrStopped.Status=="Recording"&&pvrStopped.End==pvrStopTime&&pvrStopped.Show.End==pvrRunning.Show.End,
            "PVR stop requests finalization without cancelling the active capture or changing programme metadata");
        var pvrFinished=state with {Jobs=[pvrStopped with {Status="Finished"}]};
        Check(ReferenceEquals(pvrFinished,PvrApi.Cancel(pvrFinished,PvrApi.TimerId(pvrRunning),pvrStopTime)),
            "PVR repeated stop after finalization is harmless");
        var pvrDup=PvrApi.Add(state with {Jobs=[pvrTimer]},new(PvrApi.ChannelId(channel),detailed.Title,
            detailed.Start.AddMinutes(6).ToUnixTimeSeconds(),detailed.End.ToUnixTimeSeconds(),0,0),[detailed],now);
        Check(pvrDup.Jobs.Count==1,"PVR overlapping instant requests for one programme are deduplicated");
        var pvrEdited=PvrApi.Edit(state with {Jobs=[pvrTimer]},PvrApi.TimerId(pvrTimer),
            new(PvrApi.ChannelId(channel),pvrTimer.Show.Title,pvrTimer.Show.Start.ToUnixTimeSeconds(),pvrTimer.Show.End.AddMinutes(5).ToUnixTimeSeconds(),0,3),now).Jobs.Single();
        Check(pvrEdited.Id==pvrTimer.Id&&pvrEdited.After==3&&pvrEdited.Show.End==pvrTimer.Show.End.AddMinutes(5),"PVR timer edits preserve identity");
        var pvrActiveEdited=PvrApi.Edit(state with {Jobs=[pvrRunning]},PvrApi.TimerId(pvrRunning),
            new(PvrApi.ChannelId(channel),pvrRunning.Show.Title,pvrRunning.Show.Start.ToUnixTimeSeconds(),pvrRunning.Show.End.AddMinutes(5).ToUnixTimeSeconds(),0,0),now).Jobs.Single();
        Check(pvrActiveEdited.Show.End==pvrRunning.Show.End&&pvrActiveEdited.End==pvrRunning.Show.End.AddMinutes(5),
            "PVR active extension preserves original programme and updates capture deadline");
        var pvrRecurring=pvrTimer with {Repeat=1};
        var pvrSkipped=PvrApi.Cancel(state with {Jobs=[pvrRecurring]},PvrApi.TimerId(pvrRecurring),now);
        Check(pvrSkipped.Jobs.Single().Status=="Skipped"&&pvrSkipped.Advance(now).Jobs.Any(x=>x.Pending&&x.Repeat==1),"PVR skip preserves recurring schedule");
        var series=pvrRecurring with {Status="Finished",Before=2,After=7};
        Job Collision(int days)
        {
            var at=new DateTimeOffset(series.Show.Start.LocalDateTime.AddDays(days));
            return new Job(Guid.NewGuid(),series.Show with {Start=at,End=at+(series.Show.End-series.Show.Start)},0,0);
        }
        var booked=Collision(1);
        var advanced=(state with {Jobs=[series,booked,Collision(2)]}).Advance(now);
        var continued=advanced.Jobs.Single(j=>j.Repeat==1);
        Check(advanced.Jobs.Count==4&&advanced.Jobs.Contains(booked)&&continued.Show.Start==Collision(3).Show.Start&&
            continued.Before==2&&continued.After==7&&ReferenceEquals(advanced,advanced.Advance(now)),
            "recurrence survives consecutive one-off collisions and retains both buffers");
        Check((state with {Jobs=[series with {Status="Cancelled"}]}).Advance(now).Jobs.Count==1,
            "cancelled series stays cancelled");
        var pvrAuto=pvrTimer with {Repeat=5,Show=detailed};
        var pvrRemoved=(state with {Jobs=[pvrAuto]}).DeleteSchedule(pvrAuto.Id,now);
        Check(pvrRemoved.Jobs.Count==0&&pvrRemoved.Suppressed.Any(x=>x.Channel==detailed.Channel&&x.Start==detailed.Start),
            "Deleted Auto-Add occurrence remains suppressed after removal");
        var pvrRescan=(pvrRemoved with {Rules=[new(detailed.Channel,detailed.Title,0,0)]}).ApplyRules([detailed],now);
        Check(pvrRescan.Jobs.Count==0,"Cancelled Auto-Add occurrence is not recreated by a rescan");
        var replacementShow=detailed with {Title="Replacement programme"};
        var replacementRescan=(pvrRemoved with {Rules=[new(detailed.Channel,replacementShow.Title,0,0)]}).ApplyRules([replacementShow],now);
        Check(replacementRescan.Jobs.Any(x=>x.Pending&&x.Show.Title==replacementShow.Title),"Cancellation does not suppress a different programme at the same time");
        Check(ReferenceEquals(pvrRemoved,PvrApi.Cancel(pvrRemoved,PvrApi.TimerId(pvrAuto),now)),"Repeated delete of removed timer is harmless");
        var exampleTiming=new PvrCatalogue.CacheTiming(true,4,25,600,1150,200,100,20,150,120,25,4,73,30,25,"invalidated");
        var slowDiagnostic=PvrCatalogue.SlowWebDiagnostic("/servlet/FileManagementDataRes",1250,exampleTiming);
        Check(PvrCatalogue.SlowWebDiagnostic("/servlet/FileManagementDataRes",1000,exampleTiming)==null &&
            PvrCatalogue.SlowWebDiagnostic("/servlet/FileManagementDataRes",999,exampleTiming)==null &&
            slowDiagnostic!=null && slowDiagnostic.Contains("total 1250.0 ms") &&
            slowDiagnostic.Contains("catalogue 1150.0 ms (refresh)") && slowDiagnostic.Contains("metadata 600.0 ms") &&
            slowDiagnostic.Contains("cache lock wait 200.0 ms") && slowDiagnostic.Contains("outside catalogue 100.0 ms") &&
            slowDiagnostic.Contains("parsed 4, reused 25") &&
            slowDiagnostic.Contains("reason invalidated") && slowDiagnostic.Contains("enumeration 100.0 ms (4 directories, 73 files)") &&
            slowDiagnostic.Contains("directory safety 20.0 ms") && slowDiagnostic.Contains("eligibility 150.0 ms (including file open 120.0 ms, 30 checks)") &&
            slowDiagnostic.Contains("artwork 25.0 ms") && slowDiagnostic.Contains("file identities reused 25") &&
            PvrCatalogue.SlowWebDiagnostic("/servlet/FileManagementDataRes",1100,null)!.Contains("catalogue not used"),
            "Recordings diagnostic threshold and timing breakdown");
        TestWebIndex(state,Check);
        var catalogueRoot=Directory.CreateTempSubdirectory("tvsp-pvr-");
        try
        {
            var sub=Directory.CreateDirectory(Path.Combine(catalogueRoot.FullName,"sub"));
            var media=Path.Combine(sub.FullName,"Legacy.ts");
            var pending=Path.Combine(sub.FullName,"Active.ts");
            var locked=Path.Combine(sub.FullName,"Locked.ts");
            var art=Path.Combine(sub.FullName,"Legacy.jpg");
            foreach(var path in new[]{media,pending,locked,art})
            {
                File.WriteAllBytes(path,[1,2,3]);
                File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddMinutes(-5));
            }
            File.WriteAllText(Path.ChangeExtension(media,".nfo"),new XElement("episodedetails",
                new XElement("title","Legacy programme"),new XElement("showtitle","TV Recordings"),
                new XElement("tagline","The episode"),new XElement("runtime",60),
                new XElement("studio","ABC"),new XElement("plot","The plot"),
                new XElement("thumb",art)).ToString());
            var capture=state with {Folder=catalogueRoot.FullName,Jobs=[new(Guid.NewGuid(),detailed,0,0,Status:"Recording",File:pending)]};
            capture=capture.SetOptions(("capture.path",catalogueRoot.FullName+";"+sub.FullName),("capture_epnfo.path.details","same"));
            using var writer=File.Open(locked,FileMode.Open,FileAccess.Write,FileShare.ReadWrite);
            var rows=PvrCatalogue.Scan(capture);
            Check(rows.Length==1&&rows[0].Recording.Title=="Legacy programme"&&rows[0].Recording.Series=="Legacy programme"&&
                rows[0].Recording.EpisodeTitle=="The episode"&&rows[0].Recording.Duration==3600&&
                rows[0].Recording.Artwork==art&&rows[0].Recording.ChannelId==PvrApi.ChannelId(channel),
                "PVR legacy discovery, NFO metadata, overlapping roots and active/locked exclusions");
            Check(PvrCatalogue.Scan(capture).Single().Id==rows[0].Id&&capture.Managed.Count==0,"PVR stable identity without retention ownership");
            var firstSnapshot=PvrCatalogue.Snapshot(capture,out var cold,true);
            Check(PvrCatalogue.CurrentFile(capture,firstSnapshot.Single(),new FileInfo(media)),
                "Remote catalogue validates untracked completed recordings");
            Check(!PvrCatalogue.CurrentFile(capture with {Jobs=[..capture.Jobs,new(Guid.NewGuid(),detailed,0,0,Status:"Recording",File:media)]},
                firstSnapshot.Single(),new FileInfo(media)),"Remote catalogue rejects recordings that became active");
            PvrCatalogue.Invalidate();
            var reusedSnapshot=PvrCatalogue.Snapshot(capture,out var warm);
            Check(cold.Refresh&&cold.Parsed==1&&warm.Refresh&&warm.Parsed==0&&warm.Reused==1&&
                reusedSnapshot.SequenceEqual(firstSnapshot),"PVR unchanged NFO is reused after catalogue invalidation");
            Check(warm.Reason=="invalidated"&&warm.Directories==2&&warm.Files==5&&cold.OpenChecks==2&&warm.OpenChecks==1&&warm.IdentitiesReused==1&&
                warm.EligibilityMs>=warm.OpenMs,"PVR overlapping roots enumerate once, only the previously locked file needs another open");
            PvrCatalogue.Invalidate([sub.FullName]);
            Check(PvrCatalogue.Snapshot(capture,out var folderChange).Length==1&&folderChange.OpenChecks==2,
                "PVR directory changes recheck previously verified descendants");
            PvrCatalogue.Invalidate();
            var recordingAgain=capture with {Jobs=[..capture.Jobs,new(Guid.NewGuid(),detailed,0,0,Status:"Recording",File:media)]};
            Check(PvrCatalogue.Snapshot(recordingAgain,out var activeAgain).Length==0&&activeAgain.OpenChecks==1,
                "PVR active capture overrides previous eligibility");
            PvrCatalogue.Invalidate();
            Check(PvrCatalogue.Snapshot(capture,out var completedAgain).Length==1&&completedAgain.OpenChecks==2,
                "PVR previously active media must pass a new sharing check");
            using(var reopened=File.Open(media,FileMode.Open,FileAccess.Write,FileShare.ReadWrite))
            {
                PvrCatalogue.Invalidate();
                Check(PvrCatalogue.Snapshot(capture,out var silent).Length==1&&silent.OpenChecks==1,
                    "PVR discovery reuses unchanged completed media until notified");
                bool writerRefused=false;
                try{PvrCatalogue.DeleteEntry(capture,firstSnapshot.Single());}catch(Exception e) when(e is IOException or InvalidDataException){writerRefused=true;}
                Check(writerRefused&&File.Exists(media),"PVR cached discovery cannot authorise deletion during writing");
                PvrCatalogue.Invalidate([media]);
                Check(PvrCatalogue.Snapshot(capture,out var blocked).Length==0&&blocked.OpenChecks==2,
                    "PVR unchanged file reopened for writing is excluded after a media notification");
            }
            PvrCatalogue.Invalidate();
            Check(PvrCatalogue.Snapshot(capture).Single().Id==rows[0].Id,"PVR closed recording is rediscovered");
            File.Delete(art);
            PvrCatalogue.Invalidate([art]);
            Check(PvrCatalogue.Snapshot(capture).Single().Recording.Artwork=="","PVR removed artwork is not retained across refresh");
            File.WriteAllBytes(art,[1,2,3]);
            PvrCatalogue.Invalidate([art]);
            Check(PvrCatalogue.Snapshot(capture).Single().Recording.Artwork==art,"PVR replacement artwork is rediscovered");
            PvrCatalogue.Invalidate(resetMetadata:true);
            Check(PvrCatalogue.Snapshot(capture,out var reset).Single().Id==rows[0].Id&&reset.Reason=="metadata reset"&&reset.Parsed==1&&reset.OpenChecks==2,
                "PVR metadata resets are diagnosed without losing recording identity");
            var nfoPath=Path.ChangeExtension(media,".nfo");
            var oldStamp=File.GetLastWriteTimeUtc(nfoPath);
            File.WriteAllText(nfoPath,File.ReadAllText(nfoPath).Replace("The episode","New episode"));
            File.SetLastWriteTimeUtc(nfoPath,oldStamp);
            PvrCatalogue.Invalidate([nfoPath]);
            Check(PvrCatalogue.Snapshot(capture,out var changed).Single().Recording.EpisodeTitle=="New episode"&&
                changed.Parsed==1&&changed.OpenChecks==1,"PVR watcher invalidates changed metadata even with preserved timestamps");
            var finished=new Job(Guid.NewGuid(),detailed,0,0,Status:"Finished",File:media);
            var withHistory=capture with {Jobs=[..capture.Jobs,finished]};
            var addedTimer=withHistory with {Jobs=[..withHistory.Jobs,new(Guid.NewGuid(),detailed,0,0)]};
            Check(!RecordingEvents.FinishedHistoryChanged(withHistory,addedTimer)&&
                RecordingEvents.FinishedHistoryChanged(addedTimer,addedTimer.DeleteSchedule(finished.Id,now)),
                "Future timers do not invalidate recording history; removal of finished metadata does");
            using(var playing=File.Open(media,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                bool refused=false;
                try{PvrCatalogue.DeleteEntry(capture,rows[0]);}catch(Exception e) when(e is IOException or InvalidDataException){refused=true;}
                Check(refused&&File.Exists(media),"PVR cannot delete a playing recording");
            }
            var deletedLegacy=PvrCatalogue.DeleteEntry(capture,rows[0]);
            Check(!File.Exists(media)&&deletedLegacy.Managed.Count==0,"PVR explicit legacy deletion without automatic retention ownership");
            Check(!PvrCatalogue.CurrentFile(capture,rows[0],new FileInfo(media)),"Remote catalogue rejects removed files");
            Check(PvrCatalogue.Scan(capture).Length==0,"PVR removed recording disappears");
            var dated=Path.Combine(sub.FullName,"(2025-03-28 22-12) Hard Quiz.ts");
            File.WriteAllBytes(dated,[1,2,3]);
            File.SetLastWriteTimeUtc(dated,DateTime.UtcNow.AddMinutes(-5));
            var fallback=PvrCatalogue.Scan(capture).Single().Recording;
            Check(fallback.Title=="Hard Quiz"&&fallback.Series=="Hard Quiz"&&
                DateTimeOffset.FromUnixTimeSeconds(fallback.Start).LocalDateTime==new DateTime(2025,3,28,22,12,0),
                "PVR dated filename fallback groups missing NFO by programme and keeps recording date");
            var snapshot=PvrCatalogue.Snapshot(capture,true);
            File.AppendAllText(dated,"changed");
            bool staleRefused=false;
            try{PvrCatalogue.DeleteEntry(capture,snapshot.Single());}catch(Exception e) when(e is IOException or InvalidDataException){staleRefused=true;}
            Check(staleRefused&&File.Exists(dated),"PVR refuses stale recording deletion");
            Check(!PvrCatalogue.CurrentFile(capture,snapshot.Single(),new FileInfo(dated)),"Remote catalogue rejects changed file revisions");
            File.SetLastWriteTimeUtc(dated,DateTime.UtcNow.AddMinutes(-5));
            PvrCatalogue.Invalidate();
            var modifiedRecording=PvrCatalogue.Snapshot(capture,out var changedFile).Single();
            Check(changedFile.OpenChecks==2&&changedFile.IdentitiesReused==0&&modifiedRecording.Id==snapshot.Single().Id&&
                modifiedRecording.Recording.Revision!=snapshot.Single().Recording.Revision,
                "PVR changed media has a new revision but retains its stable identity");
            File.Delete(dated);
            Check(PvrCatalogue.Snapshot(capture).Length==1,"PVR catalogue stays cached until a change notification");
            PvrCatalogue.Invalidate();
            Check(PvrCatalogue.Snapshot(capture).Length==0,"PVR change invalidates catalogue without polling");
        }
        finally {catalogueRoot.Delete(true);}
        var wakeState=state with {Jobs=[new(Guid.NewGuid(),guide.Single(),2,10)]};
        var imminent= wakeState.Jobs.Single() with {Before=50};
        var dueJobs=state with {Jobs=[imminent,imminent with {Id=Guid.NewGuid()}]};
        Check(Recorder.GuideReservations(wakeState,now,[],[])==0,"distant recording leaves tuners free");
        Check(Recorder.GuideReservations(dueJobs,now,[],[])==1,"reserve one tuner for shared frequency ten minutes ahead");
        Check(Recorder.GuideReservations(dueJobs,now,[],[channel.Mux])==0,"existing feed covers upcoming recordings");
        Check(WakeTimer.NextWake(wakeState,now)==now.AddMinutes(58).AddSeconds(-45),"V299 wake lead and recording buffer");
        Recorder.VerifyReservations(imminent).GetAwaiter().GetResult();
        var retryJob=imminent with {Before=65,RetryAt=now.AddMinutes(2)};
        var retryState=wakeState with {Jobs=[retryJob]};
        Check(WakeTimer.NextWake(retryState,now)==now.AddSeconds(75),"wake before a retry after the original start");
        Check(WakeTimer.NextWake(retryState with {Jobs=[retryJob with {RetryAt=now.AddSeconds(15)}]},now)==now.AddSeconds(15),"imminent retry");
        Check(WakeTimer.NextWake(retryState with {Jobs=[retryJob with {RetryAt=retryJob.End}]},now)==null &&
            WakeTimer.NextWake(retryState.SetOptions(("schedule.wake.system","0")),now)==null,"expired or disabled retry timer");
        var powerWork=new WorkItem(Power:true);
        Check(TaskQueue.Blocked(wakeState,"Custom",powerWork,now,true)&&
            !TaskQueue.Blocked(wakeState,"Custom",powerWork,now,false)&&
            TaskQueue.Blocked(retryState,"Custom",powerWork,now,false),"defer power through playback and recording retries");
        Check(TaskQueue.Blocked(wakeState,"Hibernate",new(),now,true)&&
            !TaskQueue.Blocked(wakeState,"Hibernate",new(Power:false),now,true)&&
            !TaskQueue.Blocked(retryState,"Hibernate report",new(),now,true)&&
            TaskQueue.Blocked(wakeState,"Report",new(Gap:60),now,false),"legacy power names, explicit overrides and ordinary gap");
        var morning=new DateTimeOffset(new DateTime(2026,12,15,8,0,0,DateTimeKind.Local));
        var dueSlot=morning.LocalDateTime;
        Check(!Listings.ImportDue(dueSlot.AddMinutes(-1),dueSlot,default,default),"no early EPG");
        Check(!Listings.ImportDue(dueSlot,dueSlot,dueSlot,DateTime.MaxValue),"no repeat after success");
        Check(Listings.ImportDue(dueSlot.AddHours(1),dueSlot.AddHours(1),dueSlot,DateTime.MaxValue),"changed EPG slot");
        Check(!Listings.ImportDue(dueSlot,dueSlot,dueSlot,dueSlot.AddMinutes(5)) &&
            Listings.ImportDue(dueSlot.AddMinutes(5),dueSlot,dueSlot,dueSlot.AddMinutes(5)),"EPG retry delay");
        var imports=state.SetOptions(("guide.enabled","1"),("guide.source.schedule","1:08:30"),("schedule.wake.system","60"));
        const string finishedPath=@"D:\Documents\Videos\Recordings\Captures\(2026-12-20 18-05) Grand Designs.ts";
        Check(Mail.Subject("capfinished")=="TV Scheduler Pro - Capture Finished" &&
            Mail.CaptureFinishedBody("Grand Designs",finishedPath)=="Title:  Grand Designs\r\nFilename: "+finishedPath,
            "capture finished email subject and separate title and filename lines");
        var startupEmail=Mail.StartupReport(imports,morning);
        Check(Mail.Subject("serverstarted").Contains("TV Scheduler Pro Windows "+Mail.ServerVersion) &&
            Mail.Subject("serverstarted").Contains(Environment.MachineName) &&
            startupEmail.Contains("08:00:00") && startupEmail.Contains("Daily at 08:30") &&
            startupEmail.Contains(Mail.ServerVersion) && Mail.Subject("EPG Update Report")=="TV Scheduler Pro - EPG Update Report","startup email details");
        Check(WakeTimer.NextWake(imports,morning)==morning.AddMinutes(29),"scheduled XMLTV wake");
        Check(WakeTimer.NextWake(imports,morning.AddHours(1))==morning.AddDays(1).AddMinutes(29),"next day XMLTV wake");
        Check(WakeTimer.NextWake(imports.SetOptions(("schedule.wake.system","0")),morning)==null,"zero disables wake");
        Check(WakeTimer.NextWake(imports.SetOptions(("guide.enabled","0")),morning)==null,"disabled imports never wake");
        Check(WakeTimer.NextWake(imports.SetOptions(("guide.watch","1")),morning)==null,"watching external XMLTV does not wake");
        using(var wake=new WakeTimer(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance))
        {
            var start=DateTimeOffset.UtcNow.AddHours(1);
            var test=wakeState.Jobs.Single();
            var scheduled=test with {Show=test.Show with {Start=start,End=start.AddMinutes(30)}};
            wake.Refresh(wakeState with {Jobs=[scheduled]});
            Check(wake.Armed==scheduled.Start.AddSeconds(-45),"Windows timer armed");
            wake.Refresh(wakeState with {Jobs=[scheduled with {Before=5}]});
            Check(wake.Armed==start.AddMinutes(-5).AddSeconds(-45),"Windows timer rearmed after buffer edit");
            wake.Refresh(state);
            Check(wake.Armed==null,"Windows timer cancelled");
        }
        foreach(var old in new[]{"0","1"})
        foreach(var watchFlag in new[]{"0","1"})
            Check(Mail.ReportEnabled(state.SetOptions(("email.send.epgloaded",old),("email.send.xmltv",watchFlag)))==(old=="1"||watchFlag=="1"),"EPG email compatibility");
        var firstScan=new ScanReport();
        var secondScan=new ScanReport();
        state=state.ApplyRules(guide,now,firstScan).ApplyRules(guide,now,secondScan);
        Check(firstScan.Added.Count==1 && secondScan.Added.Count==0 && secondScan.Existing==1,"auto-add scan results");
        var job=state.Jobs.Single();
        var moved=job.Show with {Start=job.Show.Start.AddHours(1),End=job.Show.End.AddHours(1)};
        // A move is confirmed by replacement data for the old slot. An uncovered slot is ambiguous.
        var replacementSlot=job.Show with {Title="Other programme"};
        var refreshed=state.ApplyRules([replacementSlot,moved],now);
        var gapReport=new ScanReport();
        var otherChannel=channel with {Name="Second"};
        var twoChannels=state with {Channels=new() {["ABC"]=channel,["Second"]=otherChannel}};
        var missingChannel=twoChannels.ApplyRules([job.Show with {Channel="Second"}],now,gapReport);
        Check(missingChannel.Jobs.Single()==job&&gapReport.Protected==1&&gapReport.Removed==0&&
            gapReport.Summary(1).Contains("ABC"),"partial feed keeps absent channel timers and reports them");
        var earlier=replacementSlot with {Start=now,End=job.Show.Start};
        var later=replacementSlot with {Start=moved.Start,End=moved.End};
        Check(state.ApplyRules([earlier],now).Jobs.Single()==job&&
            state.ApplyRules([earlier,later],now).Jobs.Single()==job,"protect shortened feeds and internal gaps");
        Check(state.ApplyRules([replacementSlot],now).Jobs.Count==0&&
            (state with {Rules=[]}).ApplyRules([],now,rulesChanged:true).Jobs.Count==0,
            "covered cancellation and explicit rule removal remain effective");
        CheckIntegrity(job);
        Check(refreshed.Jobs.Single().Show==moved && (refreshed with {Rules=[]}).ApplyRules([moved],now,rulesChanged:true).Jobs.Count==0,"reschedule and remove obsolete timers");
        Check(state.ApplyRules([],now)==state && state.ApplyRules(guide,now).Jobs.Single().Id==job.Id,"protect empty feeds and stable IDs");
        Check(job.Start==now.AddMinutes(58) && job.End==now.AddMinutes(100),"deduplication and padding");
        var interrupted=CaptureHistory.Interrupted(job with {Status="Recording"},now,"test");
        Check(interrupted.Status=="Waiting" && interrupted.RetryAt>now && CaptureHistory.Interrupted(job,job.End,"test").Status=="Failed","restart within recording window");
        var monitor=new ProgressWatch(0);
        Check(!monitor.Stalled(59999,0,null) && monitor.Stalled(60000,0,null) &&
            !monitor.Stalled(65000,64000,null) && !monitor.Stalled(125000,64000,1000) &&
            monitor.Stalled(185000,64000,1000),"Missing, live and frozen recording progress");
        var metrics=new CaptureMetrics();
        metrics.Observe("BUFFER:Buffer 10% full, peak 72%");
        metrics.Observe("WARNING:Buffer overrun, skipped 240 TS packets, resuming");
        metrics.Observe("DISK:peak=380 slow=2 close=5 bytes=30080");
        Check(metrics.Peak==100 && metrics.Overruns==1 && metrics.Skipped==240 && metrics.Summary.Contains("380 ms") &&
            new State().BufferMiB==50 && state.SetOptions(("capture.ring.mib","96")).BufferMiB==96 &&
            state.SetOptions(("capture.ring.mib","9999")).BufferMiB==50,"Capture metrics and bounded tuner buffer");
        var ts=new TransportCheck();
        byte[] packet=new byte[188]; packet[0]=0x47;
        foreach(int cc in new[]{15,0,1,3}) { packet[3]=(byte)(16+cc); ts.Packet(packet); }
        Check(ts.Errors==1 && ts.Packets==4 && ts.ContinuityErrors==1,"TS continuity wrap and loss");
        // Synthetic PAT/PMT: configured service id differs from actual service
        // but AV PIDs identify the selected programme. Include unrelated TS.
        var liveChannel=new Channel("Test",219500,7,1585,514,672,1,2);
        var liveFilter=new LiveProgramme(liveChannel);
        byte[] livePat=LiveProgramme.MakePat(1,0,1591,262);
        Check(LiveProgramme.Crc(livePat)==0,"live PAT CRC");
        byte[] livePmt=[2,0xb0,23,0x06,0x37,0xc1,0,0,0xe2,2,0xf0,0,0x1b,0xe2,2,0xf0,0,4,0xe2,0xa0,0xf0,0,0,0,0,0];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(livePmt.AsSpan(livePmt.Length-4),LiveProgramme.Crc(livePmt.AsSpan(0,livePmt.Length-4)));
        using var mux=new MemoryStream();
        int patCount=0,pmtCount=0;
        LiveProgramme.WriteSection(mux,0,livePat,ref patCount);
        LiveProgramme.WriteSection(mux,262,livePmt,ref pmtCount);
        byte[] av=new byte[188];av[0]=0x47;av[1]=2;av[2]=2;av[3]=0x10;
        mux.Write(av);av[2]=3;mux.Write(av);
        var raw=mux.ToArray();
        var firstLive=liveFilter.Filter(raw.AsSpan(0,137));
        var restLive=liveFilter.Filter(raw.AsSpan(137));
        Check(firstLive.Length==0&&restLive.Length==3*188&&liveFilter.SelectedService==1591,"live split read, alias PID selection, unrelated PID omitted");
        var retune=new LiveProgramme(liveChannel,1);
        Check(retune.Filter(raw).Length==0&&!retune.Payload,"discard previous transport even with identical PIDs");
        using var nextMux=new MemoryStream();
        LiveProgramme.WriteSection(nextMux,0,LiveProgramme.MakePat(2,0,1591,262),ref patCount);
        LiveProgramme.WriteSection(nextMux,262,livePmt,ref pmtCount);
        nextMux.Write(raw.AsSpan(2*188));
        Check(retune.Filter(nextMux.ToArray()).Length==3*188&&retune.Payload&&retune.Transport==2,"accept fresh transport after retune");
        var invalid=new LiveProgramme(liveChannel with {Video=515});
        Check(invalid.Filter(raw).Length==0,"live rejects wrong programme PIDs");
        TestLivePmt(gem,Check);
        var temp=Directory.CreateTempSubdirectory();
        try
        {
            var db=new Store(temp.FullName);
            var sample=job with {Before=5,Pattern="default",Show=job.Show with {
                Title="Muster Dogs: Where Are They Now?",Start=new DateTimeOffset(new DateTime(2026,12,16,13,5,0,DateTimeKind.Local))}};
            var naming=state.SetOptions(("capture.filename.patterns","default;(%y-%m-%d %h-%M) %n;%n"));
            var first=naming.ReserveRecording(temp.FullName,sample,"ts");
            Check(Path.GetFileName(first)=="(2026-12-16 13-00) Muster Dogs- Where Are They Now-.ts","V299 buffered filename and punctuation");
            File.WriteAllText(first,"original");
            var second=naming.ReserveRecording(temp.FullName,sample,"ts");
            Check(second==Path.ChangeExtension(first,null)+"-1.ts" && File.ReadAllText(first)=="original","number only collisions without overwriting");
            var nested=naming.ReserveRecording(temp.FullName,sample with {Pattern=@"%n\%n S%yE%m%d",Show=sample.Show with {Title="Hard Quiz"}},"ts");
            Check(nested==Path.Combine(temp.FullName,"Hard Quiz","Hard Quiz S2026E1216.ts"),"nested capture pattern");
            db.Update(_=>state);
            db.Set(job.Id,j=>j with {Status="Recording"});
            db=new Store(temp.FullName);
            Check(db.Current.Jobs.Single().Status=="Waiting","interrupted recording recovery");
            db.Set(job.Id,j=>j with {Status="Cancelled"});
            Check(!db.Current.ApplyRules(guide,now).Jobs.Single().Pending,"cancelled auto-add stays cancelled");
        }
        finally { temp.Delete(true); }
    }

    public static async Task Helpers()
    {
        if((await Graph.Query("device","-test")).Length!=2 || (await Graph.Query("scan","-test")).Length==0)
            throw new Exception("Native discovery test failed");
        try
        {
            await using var invalid=await Graph.Start("StreamConsumer",CancellationToken.None,
                "test",1075,512,710,2,2,"invalid.ts","-pmt=0,16,17,18,19,20,260,512");
            throw new Exception("Invalid TS-Mux map accepted");
        }
        catch(IOException e) when(e.Message.Contains("Invalid TS-Mux service map")&&e.Message.Contains("exit -7")) {}
        var producer=await Graph.Start("StreamProducer",CancellationToken.None,"-test");
        try
        {
            var consumer=await Graph.Start("StreamConsumer",CancellationToken.None,"-test");
            await consumer.DisposeAsync();
            if(!consumer.Clean) throw new Exception("Native consumer shutdown failed");
        }
        finally { await producer.DisposeAsync(); }
        if(!producer.Clean) throw new Exception("Native producer shutdown failed");
        Console.WriteLine("Native helper protocol passed");
    }
}

partial class Recorder
{
    internal static async Task VerifyReservations(Job sample)
    {
        var root=Directory.CreateTempSubdirectory();
        try
        {
            using var recorder=new Recorder(new Store(root.FullName),Microsoft.Extensions.Logging.Abstractions.NullLogger<Recorder>.Instance);
            var hold=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                recorder.BeginOpening(sample,(1,7),"slow",async ()=>{ await hold.Task; return null; });
                recorder.BeginOpening(sample with {Id=Guid.NewGuid()},(2,7),"failed",()=>throw new IOException("simulated tuner failure"));
                recorder.BeginOpening(sample with {Id=Guid.NewGuid()},(3,7),"fast",()=>Task.FromResult<Session?>(null));
                if(recorder.Available("SLOW")||recorder.Available("fast"))throw new Exception("Opening tuner offered twice");
                var timeout=TimeSpan.FromSeconds(10);
                try { await recorder.opening[(2,7)].Work.WaitAsync(timeout); }
                catch(IOException) {}
                await recorder.opening[(3,7)].Work.WaitAsync(timeout);
                await recorder.CollectStarts(false);
                if(recorder.opening.Count!=1||recorder.Available("slow")||!recorder.Available("failed")||!recorder.Available("fast"))
                    throw new Exception("Slow or failed startup blocked an unrelated tuner");
            }
            finally
            {
                hold.TrySetResult(true);
                await recorder.CollectStarts(true);
            }
            if(recorder.opening.Count!=0)throw new Exception("Shutdown leaked a reservation");
        }
        finally { root.Delete(true); }
    }
}
