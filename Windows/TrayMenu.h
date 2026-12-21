#pragma once
#include <windows.h>
#include <initializer_list>

namespace TrayMenu {
// Preserve the stored action IDs. Submenu commands use a separate range
// from Double Click, Power Override and the sleep options.
constexpr DWORD choices[]={1,2,3,4,6};
inline bool valid(DWORD action){
    for(auto id:choices)if(id==action)return true;
    return false;
}
inline void actions(HMENU root,HMENU defaults,DWORD click){
    const wchar_t* labels[]={L"Show Status",L"Open Main Page",L"Open EPG Page",L"Schedules",L"Keyboard Interface",L"System Settings",L"Services"};
    for(int id:{1,2,5,7})AppendMenuW(root,MF_STRING,id,labels[id-1]);
    AppendMenuW(root,MF_STRING,9,L"Copy Access Key...");
    AppendMenuW(root,MF_STRING,10,L"Check for Updates...");
    AppendMenuW(root,MF_SEPARATOR,0,nullptr);
    for(auto id:choices)
        AppendMenuW(defaults,MF_STRING|(click==id?MF_CHECKED:0),20+id,labels[id-1]);
}
}
