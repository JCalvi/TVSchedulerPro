#include "../TrayIcons.h"
#include "../TrayMenu.h"
#include "../TrayDisplay.h"
#include <cstdio>
#include <cwchar>
#pragma comment(lib,"user32.lib")
#pragma comment(lib,"gdi32.lib")

int main(){
    TrayDisplay::enable();
    if(GetAwarenessFromDpiAwarenessContext(GetThreadDpiAwarenessContext())!=DPI_AWARENESS_PER_MONITOR_AWARE)return 1;
    for(DWORD selected:{1u,2u,3u,4u,6u}){
        HMENU root=CreatePopupMenu(),defaults=CreatePopupMenu();
        TrayMenu::actions(root,defaults,selected);
        wchar_t text[64]={};
        if(!TrayMenu::valid(selected)||TrayMenu::valid(5)||GetMenuItemCount(defaults)!=5||
           !GetMenuStringW(root,10,text,64,MF_BYCOMMAND)||std::wcscmp(text,L"Check for Updates..."))return 1;
        for(UINT id:{3u,4u,6u})
            if(GetMenuState(root,id,MF_BYCOMMAND)!=UINT(-1))return 1;
        for(UINT id:{1u,2u,3u,4u,6u}){
            UINT state=GetMenuState(defaults,20+id,MF_BYCOMMAND);
            if(state==UINT(-1)||bool(state&MF_CHECKED)!=(id==selected))return 1;
        }
        DestroyMenu(defaults);
        DestroyMenu(root);
    }
    const int sizes[]={16,20,24,32,40,48,64};
    const UINT dpis[]={96,120,144,192,240,288,384};
    if(TrayIcons::taskbarPixels()<=0)return 1;
    // Exercise actual Windows font selection and window placement without
    // requiring physical displays configured for each scale.
    HWND panel=CreateWindowExW(WS_EX_CONTROLPARENT,L"STATIC",L"",WS_CAPTION|WS_SYSMENU,
        0,0,540,370,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr);
    if(!panel)return 1;
    for(int id:{10,11,IDOK,IDCANCEL,IDYES,IDNO})
        if(!CreateWindowW(L"STATIC",L"",WS_CHILD,0,0,0,0,panel,
            reinterpret_cast<HMENU>(static_cast<INT_PTR>(id)),GetModuleHandleW(nullptr),nullptr))return 1;
    TrayDisplay::Dialog dialog;
    for(UINT dpi:dpis){
        dialog.update(panel,dpi);
        RECT edit{},close{};
        if(!dialog.font || !GetWindowRect(GetDlgItem(panel,11),&edit) ||
           !GetWindowRect(GetDlgItem(panel,IDCANCEL),&close) ||
           edit.right-edit.left!=MulDiv(490,dpi,96) || edit.bottom>=close.top ||
           close.bottom-close.top!=MulDiv(32,dpi,96))return 1;
        dialog.warning(panel,dpi);
        RECT yes{},no{};
        if(!GetWindowRect(GetDlgItem(panel,IDYES),&yes) || !GetWindowRect(GetDlgItem(panel,IDNO),&no) ||
            yes.right>=no.left || yes.right-yes.left!=MulDiv(180,dpi,96))return 1;
    }
    DestroyWindow(panel);
    dialog.clear();
    for(int scale=0;scale<7;scale++){
    const int width=sizes[scale],height=width;
    if(TrayIcons::pixels(dpis[scale])!=width)return 1;
    for(int i=0;i<TrayIcons::count;i++){
        HICON icon=TrayIcons::load(L"Artwork\\tray\\",i,width);
        ICONINFO info={};
        BITMAP bitmap={};
        bool ok=icon && GetIconInfo(icon,&info) && info.hbmColor &&
            GetObjectW(info.hbmColor,sizeof(bitmap),&bitmap) &&
            bitmap.bmWidth==width && bitmap.bmHeight==height;
        if(info.hbmColor)DeleteObject(info.hbmColor);
        if(info.hbmMask)DeleteObject(info.hbmMask);
        if(icon)DestroyIcon(icon);
        if(!ok){
            std::fprintf(stderr,"Tray icon %d: expected %dx%d, loaded %ldx%ld\n",
                i,width,height,bitmap.bmWidth,bitmap.bmHeight);
            return 1;
        }
    }
    std::printf("Verified %d tray icons at size %dx%d\n",TrayIcons::count,width,height);
    }
}
