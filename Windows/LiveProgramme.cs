using System.Buffers.Binary;

// Passive PAT/PMT parsing from the full multiplex. No DirectShow consumer,
// no serial table requests. Emit only one service, with a rebuilt PAT.
// Programme IDs from legacy scans can be stale: verify configured AV PIDs.
sealed class LiveProgramme(Channel channel,int rejectTransport=-1)
{
    const int Packet=188;
    readonly Dictionary<int,int> services=new();
    readonly Dictionary<int,Psi> tables=new(){{0,new()}};
    readonly HashSet<int> selectedPids=new();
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
            if((packet[3]&0x10)!=0&&(pid==channel.Video||pid==channel.Audio||
                (channel.Video<=0&&channel.Audio<=0)))Payload=true;
            output.Write(packet);
        }
    }
    void ReadPat(byte[] s,MemoryStream output)
    {
        if(s.Length<12||s[0]!=0||!Valid(s)||(s[5]&1)==0)return;
        int incoming=(s[3]<<8)|s[4];
        if(incoming==rejectTransport)return;
        if(Transport>=0&&Transport!=incoming)throw new IOException("Unexpected transport change");
        Transport=transport=incoming;
        patVersion=s[5]&0x3e;
        for(int i=8;i+4<=s.Length-4;i+=4)
        {
            int service=(s[i]<<8)|s[i+1],pid=((s[i+2]&31)<<8)|s[i+3];
            if(service==0||pid<16||pid>=8191)continue;
            services[service]=pid;
            if(!tables.ContainsKey(pid))tables[pid]=new();
        }
        if(selected>=0)
        {
            if(services.TryGetValue(selected,out var pid)&&pid!=selectedPmt)
            {selected=-1;selectedPmt=-1;selectedPids.Clear();pat=pmt=null;return;}
            pat=MakePat(transport,patVersion,selected,selectedPmt);
            WriteSection(output,0,pat,ref patCc);
            if(pmt!=null)WriteSection(output,selectedPmt,pmt,ref pmtCc);
        }
    }
    void ReadPmt(int pid,byte[] s,MemoryStream output)
    {
        if(s.Length<16||s[0]!=2||!Valid(s)||(s[5]&1)==0||s[6]!=0||s[7]!=0)return;
        int service=(s[3]<<8)|s[4];
        if(!services.TryGetValue(service,out var advertised)||advertised!=pid)return;
        int pcr=((s[8]&31)<<8)|s[9],info=((s[10]&15)<<8)|s[11];
        int i=12+info,end=s.Length-4;
        if(i>end)return;
        var streams=new HashSet<int>();
        while(i+5<=end)
        {
            int elementary=((s[i+1]&31)<<8)|s[i+2],size=((s[i+3]&15)<<8)|s[i+4];
            if(i+5+size>end)return;
            streams.Add(elementary);i+=5+size;
        }
        if(i!=end||streams.Count==0)return;
        bool configured=channel.Video>0||channel.Audio>0;
        bool av=(!configured||((channel.Video<=0||streams.Contains(channel.Video))&&(channel.Audio<=0||streams.Contains(channel.Audio))));
        // If the configured service is an alias, the real programme can be
        // found by its AV PIDs. Never switch to another programme mid-stream.
        if(selected>=0&&service!=selected)return;
        if(!av||(!configured&&service!=channel.ProgramId))return;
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
    sealed class Psi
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
