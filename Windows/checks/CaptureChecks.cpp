#include <windows.h>
#include <dshow.h>
#include <atlbase.h>
#include <cassert>
#include <vector>
#include <thread>
#include <atomic>
#include <chrono>
#include <string>
#include "../../tools/TSMemoryShare/src/CaptureRing.h"
#pragma comment(lib,"ole32.lib")
#pragma comment(lib,"strmiids.lib")

void ioChecks(){
    BYTE data[12]={};
    LONGLONG pos=0;
    auto partial=[&](const BYTE* p,DWORD count,DWORD* written){
        assert(p==data+pos);*written=count>5?5:count;return TRUE;
    };
    assert(CaptureIO::writeAll(partial,data,12,pos)==0 && pos==12);
    pos=0;
    auto full=[&](const BYTE*,DWORD,DWORD* written){
        if(pos==0){*written=3;return TRUE;}
        SetLastError(ERROR_DISK_FULL);return FALSE;
    };
    assert(CaptureIO::writeAll(full,data,12,pos)==ERROR_DISK_FULL && pos==3);
    assert(CaptureIO::writeAll([](const BYTE*,DWORD,DWORD* n){*n=0;return TRUE;},data,12,pos)==ERROR_WRITE_FAULT && pos==3);
    assert(FAILED(CaptureIO::resize(INVALID_HANDLE_VALUE,1,"expected test failure")));
}

void ringChecks(){
    using namespace CaptureRing;
    char name[96];
    sprintf_s(name,"Local\\TVSP-check-%lu",GetCurrentProcessId());
    assert(createSharedMemory(name)==0);
    auto ring=getSharedMemory();
    LONG64 a=0,b=0;
    BYTE src[block],out[block];
    for(int i=0;i<block;i++)src[i]=BYTE(i);
    int used=0;
    assert(read(ring,a,out,used)==empty);
    assert(!publish(ring,src,shareDataSize+1));
    assert(!publish(ring,src,-1));
    assert(publish(ring,src,block));
    assert(read(ring,a,out,used)==copied && memcmp(out,src,block)==0);
    assert(read(ring,b,out,used)==copied && a==b);
    for(int tail:{block,187,1}){
        a=shareDataSize-tail;
        ring->published=a;
        assert(publish(ring,src,block));
        assert(head(ring)==shareDataSize+block-tail);
        assert(read(ring,a,out,used)==copied && !memcmp(src,out,block));
    }
    a=0;
    ring->published=3LL<<32;
    *ring->reservation()=3LL*shareDataSize;
    assert(read(ring,a,out,used)==overrun && used==100 && a%188==0);
    assert(read(ring,a,out,used)==copied && used==87);
    a=head(ring)-block;
    *ring->reservation()=a+shareDataSize+1;
    assert(read(ring,a,out,used)==overrun);
    assert(ResetEvent(sharedDataReady()));
    std::thread wake([]{Sleep(20);assert(SetEvent(sharedDataReady()));});
    assert(WaitForSingleObject(sharedDataReady(),1000)==WAIT_OBJECT_0);
    wake.join();
    closeSharedMemory();
}

void concurrentReaders(){
    using namespace CaptureRing;
    char name[96];
    sprintf_s(name,"Local\\TVSP-stress-%lu",GetCurrentProcessId());
    assert(SetEnvironmentVariableA("TVSP_RING_MIB","16"));
    assert(createSharedMemory(name)==0 && shareDataSize==16*1024*1024);
    // Reattach as a consumer with no size hint.
    HANDLE keep=OpenFileMappingA(FILE_MAP_READ,FALSE,name);
    HANDLE ready=NULL;
    assert(keep && DuplicateHandle(GetCurrentProcess(),sharedDataReady(),GetCurrentProcess(),&ready,0,FALSE,DUPLICATE_SAME_ACCESS));
    closeSharedMemory();
    assert(SetEnvironmentVariableA("TVSP_RING_MIB",NULL));
    assert(openSharedMemory(name)==0 && shareDataSize==16*1024*1024);
    auto ring=getSharedMemory();
    constexpr int blocks=20000;
    std::atomic<int> consumed{0};
    std::atomic<bool> primed{false},finished{false};
    auto verify=[](const BYTE* bytes,LONG64 offset){
        for(int j=0;j<block;j+=188){
            LONG64 seq;
            memcpy(&seq,bytes+j+1,sizeof seq);
            assert(bytes[j]==0x47 && seq==(offset+j)/188);
        }
    };
    std::thread fast([&]{
        BYTE bytes[block];LONG64 cursor=0; int used=0;
        for(int i=0;i<blocks;){
            auto result=read(ring,cursor,bytes,used);
            if(result==empty){std::this_thread::yield();continue;}
            assert(result==copied);
            verify(bytes,cursor-block);
            consumed=++i;
        }
    });
    std::thread slow([&]{
        BYTE bytes[block];LONG64 cursor=0; int used=0;
        while(read(ring,cursor,bytes,used)==empty)std::this_thread::yield();
        assert(cursor==block);verify(bytes,0);primed=true;
        while(!finished)Sleep(1);
        assert(read(ring,cursor,bytes,used)==overrun && cursor%188==0);
        assert(read(ring,cursor,bytes,used)==copied);
        verify(bytes,cursor-block);
    });
    BYTE bytes[block]={};
    auto start=std::chrono::steady_clock::now();
    for(int i=0;i<blocks;i++){
        while((i && !primed) || i-consumed.load()>=1024)std::this_thread::yield();
        for(int j=0;j<block;j+=188){
            bytes[j]=0x47;
            LONG64 seq=LONG64(i)*16+j/188;
            memcpy(bytes+j+1,&seq,sizeof seq);
        }
        assert(publish(ring,bytes,block));
    }
    finished=true;fast.join();slow.join();
    printf("Concurrent ring: %d packets verified, slow reader recovered, %.1f ms\n",blocks*16,
        std::chrono::duration<double,std::milli>(std::chrono::steady_clock::now()-start).count());
    closeSharedMemory();CloseHandle(ready);CloseHandle(keep);
}

void progressBenchmark(){
    WCHAR path[MAX_PATH],dir[MAX_PATH];
    assert(GetTempPathW(MAX_PATH,dir) && GetTempFileNameW(dir,L"tsp",0,path));
    HANDLE file=CreateFileW(path,GENERIC_WRITE,FILE_SHARE_READ,NULL,CREATE_ALWAYS,FILE_ATTRIBUTE_NORMAL,NULL);
    assert(file!=INVALID_HANDLE_VALUE);
    double times[2]={};
    for(int run=0;run<10;run++){
        const int mode=(run/2+run)%2;
        auto start=std::chrono::steady_clock::now();
        for(LONGLONG i=1;i<=5000;i++){
            LONGLONG pos=i*3008,offset=0;
            if(mode)assert(SUCCEEDED(CaptureIO::progress(file,pos)));
            else{
                assert(SUCCEEDED(CaptureIO::seek(file,0,"benchmark")));
                assert(SUCCEEDED(CaptureIO::write(file,reinterpret_cast<BYTE*>(&pos),8,offset,"benchmark")));
            }
        }
        if(run>=2)times[mode]+=std::chrono::duration<double,std::milli>(std::chrono::steady_clock::now()-start).count();
    }
    assert(CloseHandle(file) && DeleteFileW(path));
    printf("Progress benchmark (20000 updates each): seek+write %.2f ms, positioned write %.2f ms\n",times[0],times[1]);
}

// Exercise the shipped DirectShow writer without registering filters or tuning.
void writerChecks(){
    HMODULE module=LoadLibraryW(L"dist\\win\\FileWriter.ax");
    assert(module);
    auto factory=reinterpret_cast<HRESULT (STDAPICALLTYPE*)(REFCLSID,REFIID,LPVOID*)>(GetProcAddress(module,"DllGetClassObject"));
    CLSID cls;
    assert(factory && SUCCEEDED(CLSIDFromString(L"{F29F52D4-7C92-4b7c-B8AC-479767AFDF7C}",&cls)));
    CComPtr<IClassFactory> creator;
    assert(SUCCEEDED(factory(cls,IID_PPV_ARGS(&creator))));
    CComPtr<IFileSinkFilter> sink;
    assert(SUCCEEDED(creator->CreateInstance(NULL,IID_PPV_ARGS(&sink))));
    CComQIPtr<IBaseFilter> filter(sink);
    assert(filter);
    WCHAR file[MAX_PATH],dir[MAX_PATH];
    assert(GetTempPathW(MAX_PATH,dir) && GetTempFileNameW(dir,L"tsp",0,file));
    assert(SUCCEEDED(sink->SetFileName(file,NULL)));
    assert(SUCCEEDED(filter->Pause()));
    CComPtr<IEnumPins> pins;
    CComPtr<IPin> pin;
    assert(SUCCEEDED(filter->EnumPins(&pins)) && pins->Next(1,&pin,NULL)==S_OK);
    CComQIPtr<IMemInputPin> input(pin);
    CComPtr<IMemAllocator> alloc;
    assert(input && SUCCEEDED(alloc.CoCreateInstance(CLSID_MemoryAllocator)));
    ALLOCATOR_PROPERTIES request={1,3008,1,0},actual={};
    assert(SUCCEEDED(alloc->SetProperties(&request,&actual)) && SUCCEEDED(alloc->Commit()));
    CComPtr<IMediaSample> sample;
    assert(SUCCEEDED(alloc->GetBuffer(&sample,NULL,NULL,0)));
    BYTE* bytes=NULL;
    assert(SUCCEEDED(sample->GetPointer(&bytes)));
    memset(bytes,0x47,3008);
    assert(SUCCEEDED(sample->SetActualDataLength(3008)));
    assert(input->Receive(sample)==S_OK);
    std::wstring info=std::wstring(file)+L".info";
    HANDLE progress=CreateFileW(info.c_str(),GENERIC_READ,FILE_SHARE_WRITE|FILE_SHARE_READ,NULL,OPEN_EXISTING,0,NULL);
    assert(progress!=INVALID_HANDLE_VALUE);
    for(int i=1;i<=8;i++){
        if(i>1)assert(input->Receive(sample)==S_OK);
        LONGLONG position=0;DWORD got=0;
        assert(SUCCEEDED(CaptureIO::seek(progress,0,"read progress")));
        assert(ReadFile(progress,&position,8,&got,NULL) && got==8 && position==i*3008);
    }
    CloseHandle(progress);
    assert(SUCCEEDED(filter->Stop()));
    WIN32_FILE_ATTRIBUTE_DATA details={};
    assert(GetFileAttributesExW(file,GetFileExInfoStandard,&details) && details.nFileSizeLow==8*3008 && !details.nFileSizeHigh);
    assert(DeleteFileW(file));
    sample.Release();alloc->Decommit();
}
int main(){
    assert(SUCCEEDED(CoInitializeEx(NULL,COINIT_MULTITHREADED)));
    ioChecks();ringChecks();concurrentReaders();progressBenchmark();writerChecks();
    CoUninitialize();
    puts("Capture checks passed: short write, disk full, zero progress, ring wrap, two readers, overrun, event, DirectShow write and truncation");
}
