using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

// One decoder per transport. Never join service numbers across different multiplexes.
sealed class BroadcastGuide(IEnumerable<KeyValuePair<string,Channel>> channels)
{
    readonly Dictionary<int,string[]> services=channels.GroupBy(c=>c.Value.ProgramId)
        .ToDictionary(g=>g.Key,g=>g.Select(c=>c.Key).ToArray());
    readonly LiveProgramme.Psi sections=new();
    readonly HashSet<(int service,int table,int version,int number)> seen=[];
    readonly byte[] stream=new byte[188*2+65536];
    int retained;
    internal readonly Dictionary<(string Name,DateTime Start),XElement> Events=new();

    internal void Push(ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(stream.AsSpan(retained));
        int length=retained+bytes.Length,at=0;
        while(at+188<=length)
        {
            if(stream[at]!=0x47 || (at+188<length && stream[at+188]!=0x47)){at++;continue;}
            var packet=stream.AsSpan(at,188);
            if((packet[1]&0x9f)==0 && packet[2]==0x12 && (packet[3]&0xc0)==0)
                foreach(var section in sections.Push(packet))ReadSection(section);
            at+=188;
        }
        retained=length-at;
        stream.AsSpan(at,retained).CopyTo(stream);
    }

    static int Bcd(byte b)=>b%16>9 || b/16>9?-1:b/16*10+b%16;
    static int Seconds(ReadOnlySpan<byte> b)
    {
        int h=Bcd(b[0]),m=Bcd(b[1]),s=Bcd(b[2]);
        return h<0 || m is <0 or >59 || s is <0 or >59?-1:h*3600+m*60+s;
    }
    static string Text(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length==0)return "";
        var encoding=bytes[0] switch {0x15=>Encoding.UTF8,0x11=>Encoding.BigEndianUnicode,_=>Encoding.Latin1};
        if(bytes[0]<32)bytes=bytes[Math.Min(bytes.Length,bytes[0]==0x10?3:1)..];
        return new string(encoding.GetString(bytes).Replace('\u008a',' ').Where(c=>XmlConvert.IsXmlChar(c)&&!char.IsControl(c)).ToArray()).Trim();
    }
    static string Stamp(DateTime date)=>date.ToString("yyyyMMddHHmmss",CultureInfo.InvariantCulture)+" +0000";
    void ReadSection(ReadOnlySpan<byte> s)
    {
        // Present/following and schedule for the actual transport, current version only.
        if(s.Length<18 || (s[0]!=0x4e && s[0] is <0x50 or >0x5f) || (s[5]&1)==0 || LiveProgramme.Crc(s)!=0)return;
        int service=BinaryPrimitives.ReadUInt16BigEndian(s[3..]);
        if(!services.TryGetValue(service,out var names)||!seen.Add((service,s[0],s[5],s[6])))return;
        int end=s.Length-4;
        for(int pos=14;pos+12<=end;)
        {
            var ev=s[pos..];
            int n=((ev[10]&15)<<8)+ev[11];
            pos+=12+n;
            if(pos>end)return;
            int seconds=Seconds(ev[4..]),duration=Seconds(ev[7..]);
            if(seconds is <0 or >=86400 || duration<=0)continue;
            var start=new DateTime(1858,11,17,0,0,0,DateTimeKind.Utc)
                .AddDays(BinaryPrimitives.ReadUInt16BigEndian(ev[2..])).AddSeconds(seconds);
            if(start.AddSeconds(duration)<=DateTime.UtcNow)continue;
            string title="",summary="";
            var extended=new SortedDictionary<int,string>();
            var descriptors=ev.Slice(12,n);
            while(descriptors.Length>=2)
            {
                int tag=descriptors[0],size=descriptors[1];
                if(size+2>descriptors.Length)break;
                var d=descriptors.Slice(2,size);
                descriptors=descriptors[(2+size)..];
                if(tag==0x4d && size>=5 && d[3]+5<=size)
                {
                    int len=d[3];
                    title=Text(d.Slice(4,len));
                    if(5+len+d[4+len]<=size)summary=Text(d.Slice(5+len,d[4+len]));
                }
                if(tag==0x4e && size>=6 && 6+d[4]<=size && 6+d[4]+d[5+d[4]]<=size)
                    extended[d[0]>>4]=Text(d.Slice(6+d[4],d[5+d[4]]));
            }
            if(title.Length==0)continue;
            string description=(summary+" "+string.Concat(extended.Values)).Trim();
            foreach(var name in names)
            {
                if(Events.Count>=100000)throw new InvalidDataException("Broadcast event limit reached.");
                if(Events.TryGetValue((name,start),out var old) && (old.Element("desc")?.Value.Length??0)>=description.Length)continue;
                Events[(name,start)]=new XElement("programme",new XAttribute("channel","dvb:"+name),
                    new XAttribute("start",Stamp(start)),new XAttribute("stop",Stamp(start.AddSeconds(duration))),
                    new XElement("title",title),new XElement("desc",description));
            }
        }
    }
}

partial class Recorder
{
    string? guideTuner;
    CancellationTokenSource? guideCancel;
    Task? guideScan;

    static async Task ReadGuideMux(BroadcastGuide decoder,Channel channel,string tuner,CancellationToken token)
    {
        await using var graph=await Graph.Start("StreamProducer",token,channel.Frequency,channel.Bandwidth,tuner);
        using var ring=new LiveRing(graph.Share);
        var buffer=new byte[65536];
        long deadline=Environment.TickCount64+30000;
        while(Environment.TickCount64<deadline && !graph.Exited)
        {
            token.ThrowIfCancellationRequested();
            int count=ring.Read(buffer);
            if(count==0)await Task.Delay(10,token);
            else decoder.Push(buffer.AsSpan(0,count));
        }
    }
    // Each mapping key is the EPG data channel. The value selects the physical service.
    internal static IEnumerable<KeyValuePair<string,Channel>> MappedServices(State state)
    {
        foreach(var (guide,tuned) in state.Mapping)
            if(state.Channels.TryGetValue(tuned,out var channel) && channel.ProgramId>0)
                yield return new(guide,channel);
    }

    internal async Task<byte[]> ScanGuide(State state,CancellationToken ct,Action<int,int,int>? progress=null)
    {
        var tv=new XElement("tv");
        var programmes=new List<XElement>();
        var services=MappedServices(state).ToArray();
        if(services.Length==0)throw new InvalidDataException("Map TVSP channels to EPG data channels before scanning.");
        var frequencies=services.GroupBy(x=>x.Value.Mux).ToArray();
        int completed=0;
        foreach(var mux in frequencies)
        {
            progress?.Invoke(completed,frequencies.Length,mux.First().Value.Frequency);
            var decoder=new BroadcastGuide(mux);
            using var cancel=CancellationTokenSource.CreateLinkedTokenSource(ct);
            cancel.CancelAfter(TimeSpan.FromSeconds(55));
            Task scan;
            await access.WaitAsync(ct);
            try
            {
                if(guideScan!=null)throw new InvalidDataException("A broadcast scan is already running.");
                var tuner=Free();
                if(tuner==null || store.Current.Jobs.Any(j=>j.Pending && !active.ContainsKey(j.Id) && j.Start<=DateTimeOffset.Now.AddSeconds(65) && j.End>DateTimeOffset.Now))
                    throw new InvalidDataException("No spare tuner or a recording is due. Retry later.");
                guideTuner=tuner;
                guideCancel=cancel;
                guideScan=scan=Task.Run(()=>ReadGuideMux(decoder,mux.First().Value,tuner,cancel.Token));
            }
            finally { access.Release(); }
            try {await scan;}
            catch(Exception ex) when(!ct.IsCancellationRequested && ex is IOException or OperationCanceledException or System.ComponentModel.Win32Exception)
            {
                log.LogWarning(ex,"Cannot read broadcast guide at {Frequency}",mux.Key.Item1);
            }
            finally
            {
                await access.WaitAsync();
                try {guideTuner=null;guideCancel=null;guideScan=null;}
                finally {access.Release();}
            }
            ct.ThrowIfCancellationRequested();
            foreach(var channel in mux)
                tv.Add(new XElement("channel",new XAttribute("id","dvb:"+channel.Key),new XElement("display-name",channel.Key)));
            programmes.AddRange(decoder.Events.Values);
            completed++;
        }
        progress?.Invoke(completed,frequencies.Length,0);
        if(programmes.Count==0)throw new InvalidDataException("No broadcast guide events received. Check the tuners, channels and signal.");
        tv.Add(programmes);
        var bytes=Encoding.UTF8.GetBytes(tv.ToString(SaveOptions.DisableFormatting));
        if(bytes.Length>64*1024*1024)throw new InvalidDataException("Broadcast guide exceeds 64 MB.");
        return bytes;
    }
}
