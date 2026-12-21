#pragma once
#include <windows.h>
#include <initializer_list>

namespace TrayDisplay {
inline void enable(){
    if(!SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2))
        SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE);
}

struct Item { int id,x,y,width,height; };
struct Dialog {
    HFONT font=nullptr;
    void clear(){
        if(font)DeleteObject(font);
        font=nullptr;
    }
    // Coordinates describe the client area at 96 DPI. Size the caption and
    // borders separately so the last button always fits inside the window.
    void layout(HWND w,UINT dpi,int width,int height,std::initializer_list<Item> items,const RECT* suggested){
        auto px=[dpi](int value){return MulDiv(value,dpi,96);};
        RECT r={0,0,px(width),px(height)};
        AdjustWindowRectExForDpi(&r,static_cast<DWORD>(GetWindowLongPtrW(w,GWL_STYLE)),FALSE,
            static_cast<DWORD>(GetWindowLongPtrW(w,GWL_EXSTYLE)),dpi);
        int cx=r.right-r.left,cy=r.bottom-r.top;
        MONITORINFO monitor={sizeof(MONITORINFO)};
        auto screen=suggested?MonitorFromRect(suggested,MONITOR_DEFAULTTONEAREST):
            MonitorFromWindow(w,MONITOR_DEFAULTTONEAREST);
        GetMonitorInfoW(screen,&monitor);
        RECT area=monitor.rcWork;
        // On a scaled TV keep the buttons on screen by shortening the
        // scrollable release notes, leaving at least three lines.
        int shrink=0;
        if(GetDlgItem(w,11) && height==330 && cy>area.bottom-area.top){
            shrink=cy-(area.bottom-area.top);
            if(shrink>px(140))shrink=px(140);
            cy-=shrink;
        }
        int x=suggested?suggested->left:area.left+(area.right-area.left-cx)/2;
        int y=suggested?suggested->top:area.top+(area.bottom-area.top-cy)/2;
        if(y+cy>area.bottom)y=area.bottom-cy;
        if(y<area.top)y=area.top;
        SetWindowPos(w,nullptr,x,y,cx,cy,SWP_NOZORDER|SWP_NOACTIVATE);

        NONCLIENTMETRICSW metrics={sizeof(NONCLIENTMETRICSW)};
        HFONT next=nullptr;
        if(SystemParametersInfoForDpi(SPI_GETNONCLIENTMETRICS,sizeof(metrics),&metrics,0,dpi))
            next=CreateFontIndirectW(&metrics.lfMessageFont);
        for(auto item:items){
            HWND child=GetDlgItem(w,item.id);
            if(next)SendMessageW(child,WM_SETFONT,reinterpret_cast<WPARAM>(next),FALSE);
            int top=px(item.y),h=px(item.height);
            if(item.id==11)h-=shrink;
            if(item.id==IDOK || item.id==IDCANCEL)top-=shrink;
            MoveWindow(child,px(item.x),top,px(item.width),h,TRUE);
        }
        if(next){clear();font=next;}
        RedrawWindow(w,nullptr,nullptr,RDW_INVALIDATE|RDW_ALLCHILDREN);
    }
    void update(HWND w,UINT dpi,const RECT* pos=nullptr){
        layout(w,dpi,522,330,{{10,16,16,490,46},{11,16,64,490,202},
            {IDOK,236,282,166,32},{IDCANCEL,412,282,94,32}},pos);
    }
    void warning(HWND w,UINT dpi,const RECT* pos=nullptr){
        layout(w,dpi,476,106,{{10,8,16,460,32},{IDYES,40,55,180,32},{IDNO,260,55,150,32}},pos);
    }
};
}
