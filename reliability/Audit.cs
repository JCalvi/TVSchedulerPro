using System.Diagnostics;
using System.Text.Json;

// Test executable only. No service, installed helpers, credentials or real power transitions.
internal static class Audit
{
    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }

    static void Report(string name,string result,object? details=null)
    {
        var line=JsonSerializer.Serialize(new {
            utc=DateTimeOffset.UtcNow,commit=Environment.GetEnvironmentVariable("GITHUB_SHA"),
            name,result,details
        });
        Console.WriteLine(line);
        File.AppendAllText("stage4-results.jsonl",line+Environment.NewLine);
        if(result!="sample" && Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is string file)
            File.AppendAllText(file,$"- **{result}** {name}\n");
    }

    static async Task<int> Main(string[] args)
    {
        if(args is ["helper",var mode])return Helper(mode);
        if(args is ["writer"])return Writer();
        if(args is not ["5" or "30" or "120"])return 2;
        var duration=TimeSpan.FromMinutes(int.Parse(args[0]));
        int failures=0;
        async Task Run(string name,Func<string,Task> test)
        {
            var timer=Stopwatch.StartNew();
            Report(name,"start");
            try
            {
                var root=Directory.CreateTempSubdirectory("tvsp-audit-");
                try { await test(root.FullName); }
                finally { root.Delete(true); }
                Report(name,"pass",new {timer.ElapsedMilliseconds});
            }
            catch(Exception e)
            {
                Report(name,"fail",new {timer.ElapsedMilliseconds,error=e.ToString()});
                failures++;
            }
        }
        await Run("Interrupted writer and recording restart",Crash);
        await Run("Damaged profiles and blocked saves",Profiles);
        await Run("Low space and disconnected storage",Storage);
        await Run("Daylight saving boundaries",Daylight);
        await Run("Large catalogue cold and cached scans",Catalogue);
        await Run("Helper failure, stall and cancellation",Helpers);
        await Run($"Scheduling and resource soak ({args[0]} minutes)",dir=>Soak(dir,duration));
        Report("Stage 4",failures==0?"pass":"fail",new {failures});
        return failures==0?0:1;
    }

    static Job Sample(DateTimeOffset now)=>new(Guid.NewGuid(),
        new Show("Audit","Synthetic programme",now.AddMinutes(-1),now.AddHours(1),""),0,0);

    // Parent supplies a fresh working directory. Leave a torn next write alongside
    // the last committed state, then let the parent terminate this process.
    static int Writer()
    {
        var dir=Environment.CurrentDirectory;
        if(!Path.GetFileName(dir).StartsWith("tvsp-audit-")||Directory.EnumerateFileSystemEntries(dir).Any())return 3;
        var db=new Store(dir);
        var output=Path.Combine(dir,"part.ts");
        File.WriteAllText(output,"kept");
        var job=Sample(DateTimeOffset.UtcNow) with {Status="Recording",File=output};
        db.Update(s=>s with {Folder=dir,Jobs=[job]});
        using var temp=File.Create("schedule.json.tmp");
        temp.Write("{\"Jobs\":["u8);
        temp.Flush(true);
        Console.WriteLine("committed");
        Console.Out.Flush();
        Thread.Sleep(30000);
        return 4;
    }

    static async Task Crash(string dir)
    {
        using var child=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,"writer"){
            WorkingDirectory=dir,UseShellExecute=false,RedirectStandardOutput=true
        })!;
        try
        {
            Require(await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15))=="committed",
                "Child did not confirm durable state");
        }
        finally
        {
            if(!child.HasExited)child.Kill();
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
        var first=new Store(dir).Current.Jobs.Single();
        var second=new Store(dir).Current.Jobs.Single();
        Require(first.Id==second.Id && second.Status=="Waiting" && second.Parts?.Length==1 &&
            File.ReadAllText(second.Parts[0].File)=="kept","Lost or duplicated interrupted segment");
        var next=Path.Combine(dir,"resumed.ts");
        File.WriteAllText(next,"resumed");
        var result=CaptureHistory.Completed(second with {Status="Recording",File=next},second.End);
        Require(result.Status=="Partial"&&result.Parts?.Length==2,"Interrupted capture reported complete");
    }

    static Task Profiles(string dir)
    {
        var path=Path.Combine(dir,"schedule.json");
        var db=new Store(dir);
        db.Update(s=>s with {Jobs=[Sample(DateTimeOffset.UtcNow)],HistoryHours=11});
        using(var busy=File.Open(path+".tmp",FileMode.Create,FileAccess.Write,FileShare.None))
        {
            try { db.Update(s=>s with {HistoryHours=99}); throw new Exception("Locked save succeeded"); }
            catch(IOException) {}
            Require(db.Current.HistoryHours==11 && new Store(dir).Current.HistoryHours==11,"Uncommitted state visible");
        }
        foreach(int n in new[]{12,13})db.Update(s=>s with {HistoryHours=n});
        File.WriteAllText(path,"{");
        File.WriteAllText(path+".bak","{}");
        var restored=new Store(dir);
        Require(restored.RecoveryWarning!=null && restored.Current.HistoryHours==11 &&
            restored.Current.Jobs.Single().Id==db.Current.Jobs.Single().Id &&
            Directory.GetFiles(dir,"*.corrupt-*").Length==2,"Backup recovery lost schedule or evidence");
        foreach(var suffix in new[]{"",".bak",".bak2"})File.WriteAllText(path+suffix,"{");
        try { _=new Store(dir); throw new Exception("Invalid profile silently reset"); }
        catch(InvalidDataException) {}
        Require(File.ReadAllText(path)=="{","Damaged profile overwritten");
        return Task.CompletedTask;
    }

    static Task Storage(string dir)
    {
        var db=new Store(dir);
        var folder=Directory.CreateDirectory(Path.Combine(dir,"volume")).FullName;
        var config=(new State {Folder=folder}).SetOptions(("capture.minspacehard","2147483647"));
        try { config.RecordingPath(db,Sample(DateTimeOffset.UtcNow),"ts"); throw new Exception("Hard space limit ignored"); }
        catch(IOException e) when(e.Message.Contains("hard free space")) {}
        Require(!Directory.EnumerateFiles(folder).Any(),"Reserved output despite low space");
        var path=Path.Combine(folder,"retained.ts");
        File.WriteAllText(path,"old");
        var entry=new SavedFile(path,DateTimeOffset.UtcNow.AddDays(-1),3,File.GetLastWriteTimeUtc(path));
        var tracked=config with {Managed=[entry]};
        var offline=folder+"-offline";
        Directory.Move(folder,offline);
        int warnings=0;
        var pending=tracked.Purge(warning:(_,_)=>warnings++);
        Require(warnings==1&&pending.Managed.Count==1,"Offline retention entry lost");
        Directory.Move(offline,folder);
        using(var busy=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            Require(pending.Purge().Managed.Count==1,"Locked recording forgotten");
        File.WriteAllText(path,"replacement");
        Require(pending.Purge().Managed.Count==1&&File.ReadAllText(path)=="replacement","Replacement deleted");
        File.WriteAllText(path,"old");
        File.SetLastWriteTimeUtc(path,entry.Modified);
        Require(pending.Purge().Managed.Count==0&&!File.Exists(path),"Expiry did not recover");
        return Task.CompletedTask;
    }

    static Task Daylight(string dir)
    {
        // Melbourne's repeated and skipped hours. Use explicit XMLTV offsets
        // so the test never changes the Windows runner's local time zone.
        var first=Import.Time("20260405023000 +1100");
        var second=Import.Time("20260405023000 +1000");
        Require(second-first==TimeSpan.FromHours(1),"Autumn broadcasts collapsed");
        var before=Import.Time("20261004015900 +1000");
        var after=Import.Time("20261004030000 +1100");
        Require(after-before==TimeSpan.FromMinutes(1),"Spring gap added an hour");
        var db=new Store(dir);
        Job At(DateTimeOffset start)=>new(Guid.NewGuid(),new Show("Audit","DST",start,start.AddMinutes(10),""),0,0);
        db.Update(s=>s with {Jobs=[At(first),At(second),At(after)]});
        var state=new Store(dir).Current;
        Require(WakeTimer.NextWake(state,first.AddMinutes(15))==second.AddSeconds(-45) &&
            WakeTimer.NextWake(state,before)==after.AddSeconds(-45),"Wake selected the wrong broadcast");
        return Task.CompletedTask;
    }

    static Task Catalogue(string dir)
    {
        const int size=2000;
        var folder=Directory.CreateDirectory(Path.Combine(dir,"captures")).FullName;
        var state=(new State {Folder=folder}).SetOptions(("capture.path",folder),
            ("capture_epnfo.path.details","same"),("capture.path.details","same"),("capture_art.path.details","none"));
        var old=DateTime.UtcNow.AddMinutes(-10);
        for(int i=0;i<size;i++)
        {
            var media=Path.Combine(folder,$"Example{i}.ts");
            File.WriteAllBytes(media,[1,2,3]);
            File.SetLastWriteTimeUtc(media,old);
            File.WriteAllText(Path.ChangeExtension(media,".nfo"),"<episodedetails><title>Example</title></episodedetails>");
        }
        var clock=Stopwatch.StartNew();
        var index=new PvrCatalogue.WebIndex(dir);
        var cold=index.Refresh(state,[],false);
        long coldMs=clock.ElapsedMilliseconds;
        Require(cold.OpenChecks==0&&cold.Parsed==size&&index.Read(state)?.Length==size,"Incomplete cold index or opened media");
        clock.Restart();
        var restarted=new PvrCatalogue.WebIndex(dir);
        var warm=restarted.Refresh(state,[],false);
        Report("Catalogue","sample",new {size,coldMs,warmMs=clock.ElapsedMilliseconds,warm.Reused,warm.Parsed,warm.OpenChecks});
        Require(warm.OpenChecks==0&&warm.Parsed==0&&warm.Reused==size&&restarted.Read(state)?.Length==size,
            "Persistent catalogue lost entries or repeated media checks");
        return Task.CompletedTask;
    }

    // Speak the native helper's stdout protocol to the actual Graph supervisor.
    static int Helper(string mode)
    {
        if(mode=="fail"){ Console.WriteLine("ERROR:audit-start-failure"); return 7; }
        if(mode=="hang"){ Thread.Sleep(30000); return 8; }
        string name="TVSP-Audit-"+Guid.NewGuid().ToString("N");
        using var stop=new EventWaitHandle(false,EventResetMode.ManualReset,name);
        Console.WriteLine("STOP_EVENT:"+name);
        Console.WriteLine("GRAPH_RUNNING");
        if(mode=="fault")Console.WriteLine("ERROR:audit-stream-failure");
        Console.Out.Flush();
        return stop.WaitOne(TimeSpan.FromSeconds(30))?0:9;
    }

    static async Task Cycle(bool fault)
    {
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var graph=await Graph.Start("Stage4",deadline.Token,"helper",fault?"fault":"ok");
        using var child=Process.GetProcessById(graph.Id);
        try
        {
            await graph.WaitReady(deadline.Token);
            if(fault)
            {
                while(graph.Failure=="")await Task.Delay(20,deadline.Token);
                Require(graph.Failure=="audit-stream-failure","Lost helper error");
            }
        }
        finally { await graph.DisposeAsync(); }
        Require(child.HasExited && graph.Clean==!fault,"Unexpected helper shutdown result");
    }

    static async Task Helpers(string dir)
    {
        var bin=AppContext.BaseDirectory;
        var win=Directory.CreateDirectory(Path.Combine(bin,"win")).FullName;
        foreach(var path in Directory.GetFiles(bin))
            if(Path.GetExtension(path) is ".dll" or ".json" || Path.GetFileName(path)=="Stage4.exe")
                File.Copy(path,Path.Combine(win,Path.GetFileName(path)),true);
        try
        {
            await using var bad=await Graph.Start("Stage4",CancellationToken.None,"helper","fail");
            throw new Exception("Failed helper accepted");
        }
        catch(IOException e) when(e.Message.Contains("audit-start-failure")) {}
        using var cancel=new CancellationTokenSource();
        var stalled=Graph.Start("Stage4",cancel.Token,"helper","hang");
        try
        {
            await Cycle(true);
            await Cycle(false);
            Require(!stalled.IsCompleted,"Stalled startup ended unexpectedly");
        }
        finally
        {
            cancel.Cancel();
            try
            {
                await using var unexpected=await stalled.WaitAsync(TimeSpan.FromSeconds(12));
                throw new Exception("Cancelled startup accepted");
            }
            catch(OperationCanceledException) when(cancel.IsCancellationRequested) {}
        }
        var watch=new ProgressWatch(0);
        Require(!watch.Stalled(5000,0,100)&&!watch.Stalled(64999,0,100)&&watch.Stalled(65000,0,100)
            && !watch.Stalled(66000,66000,100),"Incorrect frozen stream detection");
    }

    static async Task Soak(string dir,TimeSpan duration)
    {
        var db=new Store(dir);
        var job=Sample(DateTimeOffset.UtcNow);
        await Recorder.VerifyReservations(job);
        await Cycle(false);
        using var proc=Process.GetCurrentProcess();
        (int handles,long bytes) SampleResources(int cycles)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            proc.Refresh();
            Report("Resources","sample",new {cycles,proc.HandleCount,proc.PrivateMemorySize64,managed=GC.GetTotalMemory(false)});
            return (proc.HandleCount,proc.PrivateMemorySize64);
        }
        var start=SampleResources(0);
        var timer=Stopwatch.StartNew();
        int count=0;
        var next=TimeSpan.FromSeconds(30);
        while(timer.Elapsed<duration)
        {
            var now=DateTimeOffset.UtcNow;
            var retry=Sample(now) with {RetryAt=now.AddMinutes(2)};
            var power=new WorkItem(Power:true);
            db.Update(s=>s with {Jobs=[retry],Folder=dir});
            var saved=new Store(dir).Current;
            Require(saved.Jobs.Single().Id==retry.Id && WakeTimer.NextWake(saved,now)==now.AddSeconds(75),
                "Wrong wake time after reopening retry");
            Require(TaskQueue.Blocked(saved,"Audit",power,now,false),"Sleep allowed during retry");
            var idle=saved with {Jobs=[]};
            Require(TaskQueue.Blocked(idle,"Audit",power,now,true)&&!TaskQueue.Blocked(idle,"Audit",power,now,false),
                "Playback power hold or release failed");
            await Task.WhenAll(Cycle(false),Cycle(count%2==0));
            count++;
            if(timer.Elapsed>=next)
            {
                SampleResources(count);
                next=timer.Elapsed+TimeSpan.FromSeconds(30);
            }
            await Task.Delay(1000);
        }
        var end=SampleResources(count);
        Require(count>=duration.TotalMinutes*3,"Too few completed soak cycles");
        Require(end.handles-start.handles<=64,"Handle count grew by more than 64");
        Require(end.bytes-start.bytes<=128L*1024*1024,"Private memory grew by more than 128 MiB");
    }
}
