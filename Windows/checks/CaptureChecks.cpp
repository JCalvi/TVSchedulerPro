#include <windows.h>
#include <dshow.h>
#include <atlbase.h>
#include <cassert>
#include <vector>
#include <thread>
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
    ring->reservedEnd=3LL*shareDataSize;
    assert(read(ring,a,out,used)==overrun && used==100 && a%188==0);
    assert(read(ring,a,out,used)==copied && used==87);
    a=head(ring)-block;
    ring->reservedEnd=a+shareDataSize+1;
    assert(read(ring,a,out,used)==overrun);
    assert(ResetEvent(sharedDataReady()));
    std::thread wake([]{Sleep(20);assert(SetEvent(sharedDataReady()));});
    assert(WaitForSingleObject(sharedDataReady(),1000)==WAIT_OBJECT_0);
    wake.join();
    closeSharedMemory();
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
    assert(input->Receive(sample)==S_OK && input->Receive(sample)==S_OK);
    std::wstring info=std::wstring(file)+L".info";
    HANDLE progress=CreateFileW(info.c_str(),GENERIC_READ,FILE_SHARE_WRITE|FILE_SHARE_READ,NULL,OPEN_EXISTING,0,NULL);
    if(progress!=INVALID_HANDLE_VALUE){
        LONGLONG position=0;DWORD got=0;
        assert(ReadFile(progress,&position,8,&got,NULL) && got==8 && position==6016);
        CloseHandle(progress);
    }
    assert(SUCCEEDED(filter->Stop()));
    WIN32_FILE_ATTRIBUTE_DATA details={};
    assert(GetFileAttributesExW(file,GetFileExInfoStandard,&details) && details.nFileSizeLow==6016 && !details.nFileSizeHigh);
    assert(DeleteFileW(file));
    sample.Release();alloc->Decommit();
}
int main(){
    assert(SUCCEEDED(CoInitializeEx(NULL,COINIT_MULTITHREADED)));
    ioChecks();ringChecks();writerChecks();
    CoUninitialize();
    puts("Capture checks passed: short write, disk full, zero progress, ring wrap, two readers, overrun, event, DirectShow write and truncation");
}
