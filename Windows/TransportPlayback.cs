// Some captures contain standalone DVB programme maps inserted every so
// often between 8 KiB writes, even in the middle of a transport packet.
// Validate the sections AND the recovered packet grid before skipping bytes.
// Only the playback pipe is filtered. The source handle stays read-only.
internal static class TransportPlayback
{
    const int Block = 8192, Packet = 188;

    static bool Aligned(ReadOnlySpan<byte> bytes,int sync) =>
        bytes.Length > sync+2*Packet && bytes[sync]==0x47 &&
        bytes[sync+Packet]==0x47 && bytes[sync+2*Packet]==0x47;

    static bool ValidCrc(ReadOnlySpan<byte> section)
    {
        uint crc=uint.MaxValue;
        foreach(byte b in section)
        {
            crc ^= (uint)b << 24;
            for(int bit=0;bit<8;bit++)
                crc=(crc<<1)^((crc&0x80000000)!=0 ? 0x04c11db7u : 0u);
        }
        return crc==0;
    }

    static int InsertedBytes(ReadOnlySpan<byte> bytes,int sync)
    {
        if (Aligned(bytes,sync)) return 0;
        int offset=0;
        while(bytes.Length-offset>=16)
        {
            var map=bytes[offset..];
            if(map[0]!=2 || (map[1]&0xf0)!=0xb0) break;
            int length=3+((map[1]&15)<<8)+map[2];
            if(length<16 || length>1024 || length>map.Length || !ValidCrc(map[..length])) break;
            offset+=length;
            if(Aligned(bytes[offset..],sync)) return offset;
        }
        return 0;
    }

    internal static async Task CopyAsync(Stream input,Stream output,CancellationToken token)
    {
        byte[] buffer=new byte[Block];
        int sync=0;
        bool first=true;
        while(true)
        {
            int size=await input.ReadAtLeastAsync(buffer,Block,false,token);
            if(size==0) return;
            if(first && !Aligned(buffer.AsSpan(0,size),0))
            {
                // Preserve M2TS, 204-byte packets and unknown formats.
                await output.WriteAsync(buffer.AsMemory(0,size),token);
                await input.CopyToAsync(output,65536,token);
                return;
            }
            int skip=first ? 0 : InsertedBytes(buffer.AsSpan(0,size),sync);
            first=false;
            if(skip>0)
            {
                // Complete this logical block before testing the next boundary.
                Buffer.BlockCopy(buffer,skip,buffer,0,size-skip);
                size-=skip;
                size+=await input.ReadAtLeastAsync(buffer.AsMemory(size),Block-size,false,token);
            }
            await output.WriteAsync(buffer.AsMemory(0,size),token);
            if(size<Block) return;
            sync=(sync+Packet-Block%Packet)%Packet;
        }
    }
}
