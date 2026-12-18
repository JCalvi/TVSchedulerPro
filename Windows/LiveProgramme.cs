using System.Buffers.Binary;

// Passive PAT/PMT parsing from the full multiplex. No DirectShow consumer,
// no serial table requests. Emit only one service, with a rebuilt PAT.
// Prefer the advertised service. Legacy PID aliases require a complete PAT without it.
sealed class LiveProgramme(Channel channel,int rejectTransport=-1,bool recording=false)
{
    const int Packet=188;
    readonly Dictionary<int,int> services=new();
    readonly Dictionary<int,Psi> tables=new(){{0,new()}};
    readonly HashSet<int> selectedPids=new();
    readonly HashSet<int> media=new();
    // Recording probes never publish packets. Only allow a legacy service alias
    // after all current PAT entries have been examined and exactly one matches.
    readonly Dictionary<int,Channel?> candidates=new();
    readonly Dictionary<int,int[]> muxPids=new();
    internal string MuxArgument(Channel selectedChannel)
    {
        if(!recording||selectedChannel.Mode!=2||RecordingSelection()!=selectedChannel||
           !muxPids.TryGetValue(selectedChannel.ProgramId,out var pids)||pids.Length>256)
            throw new InvalidDataException("Missing or invalid TS-Mux service map");
        return "-pmt="+string.Join(",",pids);
    }
    internal Channel? RecordingSelection()
    {
        if(services.ContainsKey(channel.ProgramId))return candidates.GetValueOrDefault(channel.ProgramId);
        if(lastSection<0||patSections.Count!=lastSection+1||candidates.Count!=services.Count)return null;
        var matches=candidates.Values.Where(c=>c!=null).Take(2).ToArray();
        if(matches.Length>1)throw new InvalidDataException("Ambiguous recording service. Check the channel service ID.");
        return matches.Length==1?matches[0]:null;
    }
    readonly HashSet<int> patSections=new();
    int lastSection=-1;
    public string? PidOverride {get;private set;}
    byte[] tail=[];
    byte[]? pat,pmt;
    int selected=-1,selectedPmt=-1,transport,patVersion,patCc,pmtCc;
    bool locked;
    public int Transport {get;private set;}=-1;
    public bool Synced=>locked;
    public bool Payload {get;private set;}
    public int SelectedService=>selected;
    public byte[] Filter(ReadOnlySpan<byte> data)
    {
        var bytes=new byte[tail.Length+data.Length];
        tail.CopyTo(bytes,0);data.CopyTo(bytes.AsSpan(tail.Length));
        using var output=new MemoryStream(bytes.Length+Packet*4);
        int offset=0;
        while(offset+Packet<=bytes.Length)
        {
            if(!locked||bytes[offset]!=0x47)
            {
                locked=false;
                // Require two consecutive sync intervals before trusting alignment.
                if(offset+2*Packet>=bytes.Length)break;
                if(bytes[offset]!=0x47||bytes[offset+Packet]!=0x47||bytes[offset+2*Packet]!=0x47){offset++;continue;}
                locked=true;
            }
            Process(bytes.AsSpan(offset,Packet),output);
            offset+=Packet;
        }
        tail=bytes.AsSpan(offset).ToArray();
        return output.ToArray();
    }
    void Process(ReadOnlySpan<byte> packet,MemoryStream output)
    {
        if((packet[1]&0x80)!=0)return;
        int pid=((packet[1]&31)<<8)|packet[2];
        if(tables.TryGetValue(pid,out var table))
        {
            foreach(var section in table.Push(packet))
            {
                if(pid==0)ReadPat(section,output);
                else ReadPmt(pid,section,output);
            }
            return;
        }
        if(selected>=0&&selectedPids.Contains(pid))
        {
            if(media.Contains(pid)&&(packet[3]&0x10)!=0&&
                ((packet[3]&0x20)==0||packet[4]<183))Payload=true;
            output.Write(packet);
        }
    }
    void ReadPat(byte[] s,MemoryStream output)
    {
        if(s.Length<12||s[0]!=0||!Valid(s)||(s[5]&1)==0)return;
        int incoming=(s[3]<<8)|s[4];
        if(incoming==rejectTransport)return;
        if(Transport>=0&&Transport!=incoming)throw new IOException("Unexpected transport change");
        if(s[6]>s[7]||(s.Length-12)%4!=0)return;
        Transport=transport=incoming;
        int version=s[5]&0x3e;
        if(version!=patVersion||lastSection!=s[7])
        {
            services.Clear();
            candidates.Clear();muxPids.Clear();
            patSections.Clear();
            foreach(var key in tables.Keys.Where(k=>k!=0).ToArray())tables.Remove(key);
            lastSection=s[7];
            patVersion=version;
        }
        patSections.Add(s[6]);
        for(int i=8;i+4<=s.Length-4;i+=4)
        {
            int service=(s[i]<<8)|s[i+1],pid=((s[i+2]&31)<<8)|s[i+3];
            if(service==0||pid<16||pid>=8191)continue;
            if(services.TryGetValue(service,out var oldPid)&&oldPid!=pid)candidates.Remove(service);
            services[service]=pid;
            if(!tables.ContainsKey(pid))tables[pid]=new();
        }
        if(selected>=0)
        {
            bool present=services.TryGetValue(selected,out var pid);
            if((present&&pid!=selectedPmt)||(!present&&patSections.Count==lastSection+1)||
                (selected!=channel.ProgramId&&services.ContainsKey(channel.ProgramId)))
            {
                selected=selectedPmt=-1;
                selectedPids.Clear();media.Clear();Payload=false;PidOverride=null;pat=pmt=null;
                return;
            }
            if(!present)return;
            pat=MakePat(transport,patVersion,selected,selectedPmt);
            WriteSection(output,0,pat,ref patCc);
            if(pmt!=null)WriteSection(output,selectedPmt,pmt,ref pmtCc);
        }
    }
    // DVB AC-3 and enhanced AC-3 commonly use private PES with an audio descriptor.
    static int PrivateAudioType(ReadOnlySpan<byte> descriptors)
    {
        while(descriptors.Length>=2)
        {
            int size=2+descriptors[1];
            if(size>descriptors.Length)return 0;
            if(descriptors[0] is 0x6a or 0x7a)return 2;
            if(descriptors[0] is 0x7b or 0x7c)return 3;
            descriptors=descriptors[size..];
        }
        return 0;
    }
    void ReadPmt(int pid,byte[] s,MemoryStream output)
    {
        if(s.Length<16||s[0]!=2||!Valid(s)||(s[5]&1)==0||s[6]!=0||s[7]!=0)return;
        int service=(s[3]<<8)|s[4];
        if(!services.TryGetValue(service,out var advertised)||advertised!=pid)return;
        if(selected>=0&&service!=selected)return;
        bool exact=service==channel.ProgramId;
        if(!exact&&(services.ContainsKey(channel.ProgramId)||patSections.Count!=lastSection+1))return;
        if(pmt!=null&&selectedPmt==pid&&s.AsSpan().SequenceEqual(pmt))
        {
            WriteSection(output,pid,s,ref pmtCc);
            return;
        }
        int pcr=((s[8]&31)<<8)|s[9],info=((s[10]&15)<<8)|s[11];
        int i=12+info,end=s.Length-4;
        if(i>end)return;
        var streams=new HashSet<int>();
        var video=new HashSet<int>();
        var audio=new HashSet<int>();
        var tracks=recording?new Dictionary<int,int>():null;
        while(i+5<=end)
        {
            int elementary=((s[i+1]&31)<<8)|s[i+2],size=((s[i+3]&15)<<8)|s[i+4];
            if(i+5+size>end||elementary<16||elementary>=8191||tables.ContainsKey(elementary))return;
            int type=s[i];
            if(type is 1 or 2 or 0x10 or 0x1b or 0x24 or 0x42)video.Add(elementary);
            else
            {
                int codec=type switch {
                    3 or 4 or 0x0f or 0x11=>1,
                    0x81 or 0x87=>2,
                    6=>PrivateAudioType(s.AsSpan(i+5,size)),
                    _=>0
                };
                if(codec!=0)audio.Add(elementary);
                if(tracks!=null&&codec is 1 or 2)tracks[elementary]=codec;
            }
            streams.Add(elementary);i+=5+size;
        }
        if(i!=end||streams.Count==0)return;
        bool configured=channel.Video>0||channel.Audio>0;
        bool match=(channel.Video<=0||video.Contains(channel.Video))&&
                   (channel.Audio<=0||audio.Contains(channel.Audio));
        if(tracks!=null)
        {
            candidates[service]=null; muxPids.Remove(service);
            if(!exact&&(!configured||!match))return;
            if(channel.Video>0&&video.Count==0||channel.Audio>0&&tracks.Count==0)return;
            int v=video.Contains(channel.Video)?channel.Video:video.FirstOrDefault(-1);
            int a=tracks.ContainsKey(channel.Audio)?channel.Audio:
                tracks.Keys.FirstOrDefault(k=>tracks[k]==channel.AudioType,tracks.Keys.FirstOrDefault(-1));
            if(v<0&&a<0)return;
            // Reuse this CRC-checked PMT for TS-Mux. Keep every track, a
            // separate PCR clock, the PMT itself and the usual DVB tables.
            if(channel.Mode==2)
            {
                if(pcr<8191)streams.Add(pcr);
                streams.Add(pid);
                streams.UnionWith([0,16,17,18,19,20]);
                muxPids[service]=streams.Order().ToArray();
            }
            candidates[service]=channel with {ProgramId=service,Video=v,Audio=a,AudioType=tracks.GetValueOrDefault(a,-1)};
            return;
        }
        if(!exact&&(!configured||!match))return;
        if(video.Count+audio.Count==0)return;
        // Preserve the entire PMT and all tracks. Only media payload proves readiness.
        media.Clear();media.UnionWith(video);media.UnionWith(audio);
        Payload=false;
        PidOverride=match?null:$"video [{string.Join(",",video)}], audio [{string.Join(",",audio)}]";
        bool first=selected<0;
        selected=service;selectedPmt=pid;
        selectedPids.Clear();selectedPids.UnionWith(streams);
        if(pcr<8191)selectedPids.Add(pcr);
        pmt=s;
        if(first){pat=MakePat(transport,patVersion,service,pid);WriteSection(output,0,pat,ref patCc);}
        WriteSection(output,pid,s,ref pmtCc);
    }
    internal static uint Crc(ReadOnlySpan<byte> bytes)
    {
        uint crc=0xffffffff;
        foreach(byte b in bytes){crc^=(uint)b<<24;for(int bit=0;bit<8;bit++)crc=(crc&0x80000000)!=0?(crc<<1)^0x04c11db7:crc<<1;}
        return crc;
    }
    static bool Valid(byte[] s)=>Crc(s)==0;
    internal static byte[] MakePat(int ts,int version,int service,int pid)
    {
        byte[] s=[0,0xb0,13,(byte)(ts>>8),(byte)ts,(byte)(0xc1|version),0,0,(byte)(service>>8),(byte)service,(byte)(0xe0|(pid>>8)),(byte)pid,0,0,0,0];
        BinaryPrimitives.WriteUInt32BigEndian(s.AsSpan(s.Length-4),Crc(s.AsSpan(0,s.Length-4)));
        return s;
    }
    internal static void WriteSection(MemoryStream output,int pid,byte[] section,ref int cc)
    {
        Span<byte> packet=stackalloc byte[Packet];
        int at=0;
        while(at<section.Length)
        {
            packet.Fill(0xff);
            bool first=at==0;
            packet[0]=0x47;packet[1]=(byte)((pid>>8)|(first?0x40:0));packet[2]=(byte)pid;
            packet[3]=(byte)(0x10|(cc++&15));
            int start=4;
            if(first)packet[start++]=0;
            int n=Math.Min(Packet-start,section.Length-at);
            section.AsSpan(at,n).CopyTo(packet[start..]);
            output.Write(packet);at+=n;
        }
    }
    internal sealed class Psi
    {
        readonly byte[] data=new byte[4096];
        int used,wanted,cc=-1;
        void Reset(){used=wanted=0;}
        public List<byte[]> Push(ReadOnlySpan<byte> packet)
        {
            List<byte[]> sections=[];
            int control=(packet[3]>>4)&3;
            if(control is 0 or 2)return sections;
            int start=4;
            if(control==3)start+=1+packet[4];
            if(start>=Packet){Reset();return sections;}
            int next=packet[3]&15;
            if(next==cc)return sections;
            if(cc>=0&&next!=((cc+1)&15))Reset();
            cc=next;
            bool first=(packet[1]&0x40)!=0;
            var payload=packet[start..];
            if(first)
            {
                int pointer=payload[0];payload=payload[1..];
                if(pointer>payload.Length){Reset();return sections;}
                if(used>0)Append(payload[..pointer],sections,false);
                Reset();Append(payload[pointer..],sections,true);
            }
            else if(used>0)Append(payload,sections,true);
            return sections;
        }
        void Append(ReadOnlySpan<byte> bytes,List<byte[]> sections,bool allowNew)
        {
            foreach(byte b in bytes)
            {
                if(used==0&&(!allowNew||b==0xff))break;
                data[used++]=b;
                if(used==3)
                {
                    wanted=3+((data[1]&15)<<8)+data[2];
                    if(wanted<4||wanted>data.Length){Reset();break;}
                }
                if(wanted>0&&used==wanted){sections.Add(data.AsSpan(0,used).ToArray());Reset();if(!allowNew)break;}
            }
        }
    }
}
