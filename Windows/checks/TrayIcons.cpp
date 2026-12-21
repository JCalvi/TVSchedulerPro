#include "../TrayIcons.h"
#include "../TrayMenu.h"
#include <cstdio>
#include <cwchar>
#pragma comment(lib,"user32.lib")
#pragma comment(lib,"gdi32.lib")

int main(){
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
