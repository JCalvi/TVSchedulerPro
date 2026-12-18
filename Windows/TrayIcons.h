#pragma once
#include <windows.h>
#include <string>

namespace TrayIcons {
    constexpr int count=36;
    inline HICON load(const std::wstring& folder,int i){
        std::wstring name=i==0?L"stopped":i==1?L"running":i<9?L"capturing":i<20?L"pending":L"sleep";
        int suffix=i<2?0:i<9?i-2:i<20?i-9:i-20;
        if(suffix)name+=std::to_wstring(suffix);
        // Match v299's LoadIcon sizing. Let Explorer scale from the system
        // icon size instead of giving it a pre-shrunk 16 px bitmap.
        return static_cast<HICON>(LoadImageW(nullptr,(folder+name+L".ico").c_str(),
            IMAGE_ICON,0,0,LR_LOADFROMFILE|LR_DEFAULTSIZE));
    }
}
