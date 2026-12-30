using System.IO.Compression;
using System.Text.Json;

static class CaptureHistory
{
    static readonly object Gate=new();
    static string PathFor(Guid id)=>Path.Combine(Store.Root,"Logs",id.ToString("N")+".log");
    public static void Write(Guid id,string text)
    {
        try
        {
            lock(Gate)
            {
                var path=PathFor(id);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.AppendAllText(path,$"{DateTimeOffset.Now:O} {text}\n");
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine(e.Message); }
    }
    public static string[] Lines(Guid id)
    {
        lock(Gate) return File.Exists(PathFor(id))?File.ReadAllLines(PathFor(id)):[];
    }
    // Persist closed attempts before another reservation can replace Job.File.
    static Job ClosePart(Job job,DateTimeOffset now,string reason)
    {
        var start=job.CaptureStarted??job.Start;
        var end=now<job.End?now:job.End;
        string path="";
        if(job.File!="")
        {
            try
            {
                var f=new FileInfo(job.File);
                if(f.Length>0)
                {
                    path=job.File;
                    var modified=new DateTimeOffset(f.LastWriteTimeUtc);
                    if(reason!=""&&modified>=start&&modified<end)end=modified;
                }
            }
            catch(FileNotFoundException) { }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            {
                // The volume may have disappeared. Keep the path for diagnosis.
                path=job.File;
                reason=(reason+" Output could not be verified.").Trim();
                end=start;
            }
        }
        if(end<start)end=start;
        return job with {Parts=[..(job.Parts??[]),new CapturePart(path,start,end,reason)],CaptureStarted=null};
    }
    public static Job Restart(Job job,DateTimeOffset now)=>
        ClosePart(job,now,"Interrupted during previous run") with {Status="Waiting",Error="Interrupted during previous run",RetryAt=null};
    public static Job Interrupted(Job job,DateTimeOffset now,string reason)
    {
        if(!job.Pending)return job;
        return Retry(ClosePart(job,now,reason) with {Status="Waiting"},now.AddSeconds(5),reason);
    }
    public static Job Retry(Job job,DateTimeOffset retry,string reason)
    {
        if(job.Status=="Starting")job=ClosePart(job,DateTimeOffset.Now,reason);
        else if(!job.Interrupted && job.File=="")
            job=ClosePart(job,DateTimeOffset.Now,reason);
        return retry<job.End ? job with {Status="Waiting",RetryAt=retry,Error=reason}
            : Terminal(job,"Failed",reason);
    }
    public static Job Terminal(Job job,string fallback,string reason)=>
        job.HasData ? job with {Status="Partial",Error=Describe(job),RetryAt=null}
            : job with {Status=fallback,Error=reason,RetryAt=null};
    public static Job Completed(Job job,DateTimeOffset now)=>
        job.Interrupted ? Terminal(ClosePart(job,now,""),"Failed","No usable output")
            : job with {Status="Finished",Error="",RetryAt=null,CaptureStarted=null};
    public static string Describe(Job job)
    {
        var parts=job.Parts??[];
        var seconds=parts.Where(p=>p.File!="").Sum(p=>Math.Max(0,(p.Stopped-p.Started).TotalSeconds));
        var missing=Math.Max(0,(job.End-job.Start).TotalSeconds-seconds);
        return $"{parts.Count(p=>p.Reason!="")} interruption(s), approximately {missing:F0} seconds missing. "+
            string.Join(" / ",parts.Where(p=>p.Reason!="").Select(p=>p.Reason).Distinct());
    }
    public static string[] Timeline(Job job)=>(job.Parts??[]).Select(p=>
        $"{p.Started:O} to {p.Stopped:O}  {(p.File==""?"No data":p.File)}  {p.Reason}").ToArray();
    public static byte[] Zip(Job j)
    {
        using var stream=new MemoryStream();
        using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true))
        {
            void Add(string name,string body)
            {
                using var writer=new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(body);
            }
            Add("schedule.json",JsonSerializer.Serialize(j,new Contracts(new JsonSerializerOptions{WriteIndented=true}).Job));
            if(j.Interrupted)Add("segments.txt",string.Join("\n",Timeline(j)));
            Add("recording.log",string.Join(Environment.NewLine,Lines(j.Id)));
            Add("signal.csv","Time,Locked,Strength,Quality\n"+string.Join("\n",Lines(j.Id).Where(l=>l.Contains(" SIGNAL_DATA:")).Select(l=>l.Replace(" SIGNAL_DATA:",","))));
        }
        return stream.ToArray();
    }
}

// MPEG-TS continuity counters advance on payload packets only.
sealed class ProgressWatch(long started)
{
    long changed=started,checkedAt=started,last;
    public bool Due(long now)
    {
        if(now-checkedAt<5000)return false;
        checkedAt=now;
        return true;
    }
    public bool Stalled(long now,long heartbeat,long? position)
    {
        if(position is long value && value>last){last=value;changed=now;}
        return now-Math.Max(changed,heartbeat)>=60000;
    }
}

sealed class CaptureMetrics
{
    public long Skipped,Overruns;
    public int Peak;
    string disk="disk timing unavailable";
    public void Observe(string line)
    {
        static long Field(string text,string key)
        {
            int i=text.IndexOf(key,StringComparison.Ordinal);
            if(i<0)return 0;
            var value=text.AsSpan(i+key.Length);
            int end=value.IndexOfAny(' ','%');
            return long.TryParse(end<0?value:value[..end],out long result)?result:0;
        }
        if(line.StartsWith("WARNING:Buffer overrun, skipped "))
        {
            Overruns++;
            Skipped+=Field(line,"skipped ");
            Peak=100;
        }
        else if(line.StartsWith("BUFFER:") || line.StartsWith("WARNING:Buffer "))
            Peak=Math.Max(Peak,(int)Field(line,"peak "));
        else if(line.StartsWith("DISK:"))
            disk=$"write peak {Field(line,"peak=")} ms · slow writes {Field(line,"slow=")} · close {Field(line,"close=")} ms";
    }
    public string Summary=>$"Overruns {Overruns} · skipped input packets {Skipped} · buffer peak {Peak}% · {disk}";
}

sealed class TransportCheck
{
    readonly int[] last=Enumerable.Repeat(-1,8192).ToArray();
    public long Errors,Packets,ContinuityErrors;
    public void Packet(ReadOnlySpan<byte> p)
    {
        if(p.Length!=188||p[0]!=0x47){ Errors++;return; }
        int pid=(p[1]&31)*256+p[2],cc=p[3]&15;
        if(pid==8191)return;
        Packets++;
        if((p[1]&128)!=0 || (p[3]&48)==0){Errors++;last[pid]=-1;return;}
        if((p[3]&32)!=0 && p[4]>0 && (p[5]&128)!=0)last[pid]=-1;
        if((p[3]&16)==0)return;
        if(last[pid]>=0 && cc!=last[pid] && cc!=(last[pid]+1)%16){ Errors++;ContinuityErrors++; }
        last[pid]=cc;
    }
    public static async Task Analyse(Job job,CancellationToken token,string quality)
    {
        try
        {
            using var input=new FileStream(job.File,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,65536,FileOptions.Asynchronous|FileOptions.SequentialScan);
            var check=new TransportCheck();
            var buffer=new byte[188*2048];
            long previous=0;
            int n;
            while((n=await input.ReadAtLeastAsync(buffer,buffer.Length,false,token))>0)
            {
                for(int i=0;i+188<=n;i+=188) check.Packet(buffer.AsSpan(i,188));
                if(check.Packets-previous>=1000000)
                {
                    CaptureHistory.Write(job.Id,$"TS packets={check.Packets} errors={check.Errors}");
                    previous=check.Packets;
                }
            }
            CaptureHistory.Write(job.Id,$"TS complete packets={check.Packets} errors={check.Errors}");
            CaptureHistory.Write(job.Id,$"Quality: {quality} · TS errors {check.Errors} (continuity {check.ContinuityErrors})");
        }
        catch(Exception e) { CaptureHistory.Write(job.Id,"Quality: "+quality+" · TS analysis stopped "+e.Message); }
    }
}

sealed partial class Classic
{
    static string SignalChart(string[] lines)
    {
        var points=lines.Where(l=>l.Contains(" SIGNAL_DATA:")).Select(l=>l.Split(" SIGNAL_DATA:")[1].Split(','))
            .Where(a=>a.Length==3).TakeLast(720).ToArray();
        if(points.Length==0)return "";
        string Plot(int field,string color)=>"<polyline fill='none' stroke='"+color+"' points='"+string.Join(" ",points.Select((p,i)=>
            $"{i*600/Math.Max(1,points.Length-1)},{100-Math.Clamp(int.TryParse(p[field],out var v)?v:0,0,100)}"))+"'/>";
        return "<p>Signal strength (yellow) and quality (white), 0–100</p><svg viewBox='0 0 600 100' width='600' style='background:#375293'>"+Plot(1,"yellow")+Plot(2,"white")+"</svg>";
    }
    IResult ArchivePage()
    {
        const string route="/servlet/ArchiveDataRes";
        if(Action=="remove" && Guid.TryParse(Q("id"),out var id))
            return Change(route,()=>store.Update(s=>s with {Archive=s.Archive.Where(j=>j.Id!=id).ToList()}));
        return Html(Template("ArchiveList",("ArchiveList",string.Concat(S.Archive.OrderByDescending(j=>j.Start).Select(j=>
            Row(H(j.Start.LocalDateTime),H(j.Show.Channel),H(j.Show.Title),H(j.Status),Icon(Sch+"?action=07&id="+j.Id,"log","Recording log"),
            Icon(route+"?action=remove&id="+j.Id,"delete","Remove archive entry")))))));
    }
}
