#include "../TrayIcons.h"
#include <cstdio>
#pragma comment(lib,"user32.lib")
#pragma comment(lib,"gdi32.lib")

int main(){
    const int width=GetSystemMetrics(SM_CXICON),height=GetSystemMetrics(SM_CYICON);
    for(int i=0;i<TrayIcons::count;i++){
        HICON icon=TrayIcons::load(L"..\\tools\\Tray\\src\\",i);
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
    std::printf("Verified %d tray icons at system size %dx%d\n",TrayIcons::count,width,height);
}
