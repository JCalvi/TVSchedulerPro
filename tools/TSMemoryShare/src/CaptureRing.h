#pragma once
#include "SharedMem.h"
#include "../../CaptureIO.h"

namespace CaptureRing {
    const int block=188*16;
    inline LONG64 snapshot(volatile LONG64* address){
        return InterlockedCompareExchange64(address,0,0);
    }
    inline LONG64 head(SHARED_DATA* ring){
        const LONG64 stamp=snapshot(&ring->published);
        const DWORD offset=static_cast<DWORD>(stamp);
        if(stamp<0 || static_cast<LONG64>(offset)>=shareDataSize)return -1;
        return (stamp>>32)*shareDataSize+offset;
    }
    inline bool publish(SHARED_DATA* ring,const BYTE* bytes,LONG length){
        LONG64 start=head(ring);
        if(start<0 || !bytes || length<=0 || length>shareDataSize)return false;
        const LONG64 end=start+length;
        const int pos=int(start%shareDataSize);
        const int first=length<shareDataSize-pos?length:shareDataSize-pos;
        InterlockedExchange64(ring->reservation(),end);
        memcpy(ring->data()+pos,bytes,first);
        if(length>first)memcpy(ring->data(),bytes+first,length-first);
        InterlockedExchange64(&ring->published,((end/shareDataSize)<<32)|(end%shareDataSize));
        return true;
    }

    enum Result { empty, copied, overrun, invalid };
    inline Result read(SHARED_DATA* ring,LONG64& cursor,BYTE* dest,int& used){
        const LONG64 end=head(ring);
        if(end<0 || cursor<0 || cursor>end)return invalid;
        LONG64 available=end-cursor;
        used=available>=shareDataSize?100:int(available*100/shareDataSize);
        if(available<block)return empty;
        if(available<=shareDataSize){
            const int pos=int(cursor%shareDataSize);
            const int first=block<shareDataSize-pos?block:shareDataSize-pos;
            memcpy(dest,ring->data()+pos,first);
            if(first<block)memcpy(dest+first,ring->data(),block-first);
            // Do not deliver a sample overwritten during either part of the copy.
            if(snapshot(ring->reservation())-cursor<=shareDataSize){
                cursor+=block;
                return copied;
            }
        }
        // Keep the oldest intact packets with 1/8 ring headroom. Preserve the
        // reader's TS packet phase even though capacity is not divisible by 188.
        LONG64 skip=snapshot(ring->reservation())-cursor-LONG64(shareDataSize)*7/8;
        if(skip<=0)return invalid;
        cursor+=((skip+187)/188)*188;
        return overrun;
    }
}
