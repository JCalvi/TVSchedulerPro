#pragma once
#include <windows.h>
#include <stdio.h>

// The host drains this pipe throughout the graph lifetime, including Stop.
inline void captureMessage(const char* text) {
    DWORD sent=0;
    WriteFile(GetStdHandle(STD_OUTPUT_HANDLE),text,(DWORD)strlen(text),&sent,NULL);
}

namespace CaptureIO {
    inline HRESULT error(const char* operation,DWORD code) {
        if(!code) code=ERROR_WRITE_FAULT;
        char message[240];
        sprintf_s(message,"ERROR:Disk %s failed (Win32 %lu%s)\r\n",operation,code,
            code==ERROR_DISK_FULL || code==ERROR_HANDLE_DISK_FULL?", disk full":"");
        captureMessage(message);
        return HRESULT_FROM_WIN32(code);
    }

    // Keep the confirmed offset even if a later portion fails.
    template<class Writer>
    DWORD writeAll(Writer write,const BYTE* bytes,DWORD length,LONGLONG& position) {
        while(length) {
            DWORD done=0;
            if(!write(bytes,length,&done)){
                DWORD code=GetLastError();
                return code?code:ERROR_WRITE_FAULT;
            }
            if(!done || done>length)return ERROR_WRITE_FAULT;
            position+=done;
            bytes+=done;
            length-=done;
        }
        return ERROR_SUCCESS;
    }
    inline HRESULT write(HANDLE file,const BYTE* bytes,DWORD length,LONGLONG& position,const char* operation) {
        DWORD code=writeAll([file](const BYTE* p,DWORD size,DWORD* done){
            return WriteFile(file,p,size,done,NULL);
        },bytes,length,position);
        return code?error(operation,code):S_OK;
    }
    // The handle is synchronous. Supply offset zero on every sample instead
    // of doing a separate seek. A short write resumes at its confirmed offset.
    inline HRESULT progress(HANDLE file,LONGLONG confirmed){
        LONGLONG offset=0;
        DWORD code=writeAll([&](const BYTE* p,DWORD size,DWORD* done){
            OVERLAPPED at={};
            at.Offset=static_cast<DWORD>(offset);
            return WriteFile(file,p,size,done,&at);
        },reinterpret_cast<const BYTE*>(&confirmed),sizeof confirmed,offset);
        return code?error("publish progress",code):S_OK;
    }
    inline HRESULT seek(HANDLE file,LONGLONG offset,const char* operation) {
        LARGE_INTEGER to;
        to.QuadPart=offset;
        return SetFilePointerEx(file,to,NULL,FILE_BEGIN)?S_OK:error(operation,GetLastError());
    }
    inline HRESULT resize(HANDLE file,LONGLONG length,const char* operation) {
        HRESULT hr=seek(file,length,operation);
        if(FAILED(hr))return hr;
        return SetEndOfFile(file)?S_OK:error(operation,GetLastError());
    }
}
