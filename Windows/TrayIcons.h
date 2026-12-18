#pragma once
#include <windows.h>
#include <string>

namespace TrayIcons {
    constexpr int count=36;
    inline int pixels(UINT dpi){
        return MulDiv(16,static_cast<int>(dpi),96);
    }
    inline int taskbarPixels(){
        // The hidden owner window can have a different DPI from Explorer.
        const HWND bar=FindWindowW(L"Shell_TrayWnd",nullptr);
        UINT dpi=bar?GetDpiForWindow(bar):0;
        if(!dpi){
            auto previous=SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_SYSTEM_AWARE);
            dpi=GetDpiForSystem();
            if(previous)SetThreadDpiAwarenessContext(previous);
        }
        return pixels(dpi?dpi:96);
    }
    inline HICON load(const std::wstring& folder,int i,int size){
        std::wstring name=i==0?L"stopped":i==1?L"running":i<9?L"capturing":i<20?L"pending":L"sleep";
        int suffix=i<2?0:i<9?i-2:i<20?i-9:i-20;
        if(suffix)name+=std::to_wstring(suffix);
        return static_cast<HICON>(LoadImageW(nullptr,(folder+name+L".ico").c_str(),
            IMAGE_ICON,size,size,LR_LOADFROMFILE));
    }
}
