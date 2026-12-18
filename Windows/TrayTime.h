#pragma once
#include <string>

namespace TrayTime {
    inline std::wstring recording(int minutes) {
        if(minutes<=60) return std::to_wstring(minutes)+L" min";
        std::wstring result;
        if(minutes>=1440) result=std::to_wstring(minutes/1440)+L"d ";
        return result+std::to_wstring(minutes/60%24)+L"h "+std::to_wstring(minutes%60)+L"m";
    }

    inline std::wstring power(int seconds) {
        std::wstring result;
        if(seconds>=60) result=std::to_wstring(seconds/60)+L"m ";
        return result+std::to_wstring(seconds%60)+L"s";
    }
}
