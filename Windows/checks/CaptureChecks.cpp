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
#include "../../tools/TSMemoryShare/src/TransportSelector.h"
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
    assert(factory && SUCCEEDED(CLSIDFromString(L"{04CBCC68-DD26-4005-92CD-E73817624836}",&cls)));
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
inline void selectorChecks() {
    const unsigned long first[] = {0, 18, 256, 512};
    const unsigned long second[] = {0, 18, 257, 513};
    const unsigned long invalid[] = {0, 8191};
    TransportSelector a,b,full;
    assert(!a.configure(invalid,2));
    assert(a.configure(first,4) && b.configure(second,4));
    bool lost=false;
    unsigned char input[TransportSelector::block],out[sizeof input];
    // Two simultaneous services, shared tables and a section-shaped payload.
    // No unframed map or bytes from the other service may reach either file.
    for(int round=0;round<128;++round) {
        for(int i=0;i<16;i++) {
            unsigned char* p=input+i*188;
            std::memset(p,round,188);
            int slot=(i/2)%4; unsigned long pid=(i&1)?second[slot]:first[slot];
            p[0]=0x47; p[1]=static_cast<unsigned char>(pid>>8);
            p[2]=static_cast<unsigned char>(pid); p[3]=0x10|(i&15);
            p[4]=0; p[5]=2; p[6]=0xb0; p[7]=72;
        }
        for(int which=0;which<2;++which) {
            std::memcpy(out,input,sizeof input);
            int length=which ? b.filter(out,lost) : a.filter(out,lost);
            int expected=0;
            for(int i=0;i<16;i++) {
                if((i%8)>=4 && (i&1)!=which) continue;
                assert(std::memcmp(out+expected,input+188*i,188)==0);
                expected+=188;
            }
            assert(!lost && length==expected);
        }
        std::memcpy(out,input,sizeof input);
        assert(full.filter(out,lost)==sizeof input && !std::memcmp(out,input,sizeof input));
    }
    // A ring reader may join in the middle of a packet. Check every phase.
    for(int phase=1;phase<188;++phase) {
        a.reset();
        std::memset(out,0,phase);
        std::memcpy(out+phase,input,sizeof out-phase);
        assert(a.filter(out,lost)==12*188);
        std::memcpy(out,input+sizeof input-phase,phase);
        std::memcpy(out+phase,input,sizeof out-phase);
        assert(a.filter(out,lost)==12*188 && !lost);
        assert(!std::memcmp(out,input,188));
    }
    // Reset after an overrun must discard any old partial packet.
    a.reset();
    std::memcpy(out,input,sizeof input);
    out[4*188]=0;
    assert(a.filter(out,lost)==11*188 && lost);
    assert(!std::memcmp(out+4*188,input+6*188,188));
}

// Start the actual Windows consumer, including source, graph and disk writer.
// An identical block is published repeatedly because the reader joins at head.
void verifiedMuxChecks(){
    char name[96],dir[MAX_PATH],path[MAX_PATH],command[1024];
    sprintf_s(name,"Local\\TVSP-mux-%lu",GetCurrentProcessId());
    assert(createSharedMemory(name)==0);
    assert(GetTempPathA(MAX_PATH,dir) && GetTempFileNameA(dir,"mux",0,path));
    sprintf_s(command,"dist\\win\\StreamConsumer.exe %s 1335 881 882 1 2 \"%s\" -pmt=0,16,17,18,19,20,880,881,882,884",name,path);
    BYTE block[CaptureRing::block]={};
    const int pids[]={0,880,881,882,884,18,900,8191};
    std::vector<BYTE> expected;
    for(int i=0;i<16;i++){
        int pid=pids[i%8];
        BYTE* p=block+188*i;
        memset(p,i,188);
        p[0]=0x47; p[1]=BYTE(pid>>8); p[2]=BYTE(pid); p[3]=BYTE(0x10|i);
        if(pid==880){p[1]|=0x40; p[4]=0; p[5]=2; p[6]=0xb0; p[7]=0x48;}
        if(pid!=900 && pid!=8191)expected.insert(expected.end(),p,p+188);
    }
    STARTUPINFOA startup={};
    startup.cb=sizeof startup;
    PROCESS_INFORMATION child={};
    assert(CreateProcessA(NULL,command,NULL,NULL,FALSE,0,NULL,NULL,&startup,&child));
    CloseHandle(child.hThread);
    char stopName[96];
    sprintf_s(stopName,"Global\\$ExitEvent(%x)$",child.dwProcessId);
    HANDLE stop=NULL;
    for(int i=0;i<500;i++){
        assert(WaitForSingleObject(child.hProcess,0)==WAIT_TIMEOUT);
        assert(CaptureRing::publish(getSharedMemory(),block,sizeof block));
        assert(SetEvent(sharedDataReady()));
        if(!stop)stop=OpenEventA(EVENT_MODIFY_STATE,FALSE,stopName);
        Sleep(20);
        if(stop && i>=25){
            HANDLE info=CreateFileA((std::string(path)+".info").c_str(),GENERIC_READ,
                FILE_SHARE_READ|FILE_SHARE_WRITE,NULL,OPEN_EXISTING,0,NULL);
            if(info!=INVALID_HANDLE_VALUE){
                LONGLONG position=0; DWORD got=0;
                BOOL ok=ReadFile(info,&position,sizeof position,&got,NULL);
                CloseHandle(info);
                if(ok && got==sizeof position && position>=32768)break;
            }
        }
    }
    assert(stop && SetEvent(stop));
    CloseHandle(stop);
    assert(WaitForSingleObject(child.hProcess,15000)==WAIT_OBJECT_0);
    DWORD code=1;
    assert(GetExitCodeProcess(child.hProcess,&code) && code==0);
    CloseHandle(child.hProcess);
    closeSharedMemory();
    HANDLE file=CreateFileA(path,GENERIC_READ,FILE_SHARE_READ,NULL,OPEN_EXISTING,0,NULL);
    assert(file!=INVALID_HANDLE_VALUE);
    DWORD size=GetFileSize(file,NULL),got=0;
    assert(size>=32768 && size<=500*sizeof block && size%expected.size()==0);
    std::vector<BYTE> recorded(size);
    assert(ReadFile(file,recorded.data(),size,&got,NULL) && got==size);
    for(size_t i=0;i<size;i+=expected.size())
        assert(!memcmp(recorded.data()+i,expected.data(),expected.size()));
    CloseHandle(file);
    assert(DeleteFileA(path));
}

int main(){
    assert(SUCCEEDED(CoInitializeEx(NULL,COINIT_MULTITHREADED)));
    selectorChecks();verifiedMuxChecks();
    ioChecks();ringChecks();concurrentReaders();progressBenchmark();writerChecks();
    CoUninitialize();
    puts("Capture checks passed: verified mux output, short write, disk full, zero progress, ring wrap, two readers, overrun, event, DirectShow write and truncation");
}
