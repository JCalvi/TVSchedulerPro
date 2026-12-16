#define UNICODE
#define _UNICODE
#define NOMINMAX
#include <windows.h>
#include <shellapi.h>
#include <shobjidl.h>
#include <powrprof.h>
#include <wrl/client.h>
#include <strsafe.h>
#include <string>
#include <atomic>
#pragma comment(lib,"shell32.lib")
#pragma comment(lib,"user32.lib")
#pragma comment(lib,"advapi32.lib")
#pragma comment(lib,"powrprof.lib")

namespace {
constexpr wchar_t title[]=L"TV Scheduler Pro Windows";
constexpr wchar_t prefs[]=L"Software\\TVSPWindows\\Tray";
constexpr UINT callback=WM_APP+10;
std::atomic<int> port{8421},active{-1},minutes{-1},failures{0};
NOTIFYICONDATAW icon={};
UINT restart;
bool installed=false,keepAwake=false,block=false;
int last=-1,errors=-1;
DWORD click=1,twice=1;
std::wstring icons;
HICON images[4]={};

DWORD read(const wchar_t* key,DWORD fallback) {
    DWORD value=0,size=sizeof(value);
    return RegGetValueW(HKEY_CURRENT_USER,prefs,key,RRF_RT_REG_DWORD,nullptr,&value,&size)==ERROR_SUCCESS?value:fallback;
}
void save(const wchar_t* key,DWORD value) {
    RegSetKeyValueW(HKEY_CURRENT_USER,prefs,key,REG_DWORD,&value,sizeof(value));
}
void open(const wchar_t* page) {
    auto url=L"http://127.0.0.1:"+std::to_wstring(port.load())+page;
    ShellExecuteW(nullptr,L"open",url.c_str(),nullptr,nullptr,SW_SHOWNORMAL);
}
void show(HWND window,bool balloon=false) {
    int n=active.load(),due=minutes.load(),failed=failures.load();
    std::wstring status=n<0?L"Service unavailable":n>0?L"Recording ("+std::to_wstring(n)+L")":
        due<0?L"Running":L"Next recording in "+std::to_wstring(due)+L" min";
    if(keepAwake) status+=L" - Power override";
    if(balloon) {
        MessageBoxW(window,status.c_str(),title,MB_OK|MB_ICONINFORMATION);
        return;
    }
    bool imminent=n>=0 && due>=0 && due<=5;
    bool prevent=keepAwake && (n>0 || imminent);
    if(prevent!=block){
        SetThreadExecutionState(ES_CONTINUOUS|(prevent?ES_SYSTEM_REQUIRED:0));
        if(prevent) ShutdownBlockReasonCreate(window,L"TV Scheduler Pro is recording or about to record.");
        else ShutdownBlockReasonDestroy(window);
        block=prevent;
    }
    auto image=images[n<0?0:n>0?1:imminent?2:3];
    if(!image) image=LoadIconW(nullptr,IDI_APPLICATION);
    wchar_t tip[128];
    StringCchPrintfW(tip,128,L"%s (%d) - %s",title,port.load(),status.c_str());
    const wchar_t* note=nullptr;
    if(n>=0 && last>=0) {
        if(failed>errors)note=L"Recording failed, missed or in conflict. Check Schedules.";
        else if(n>last)note=L"Recording started";
        else if(n<last)note=L"Recording stopped";
    }
    last=n; errors=failed;
    if(!installed||note||wcscmp(icon.szTip,tip)!=0) {
        icon.uFlags=NIF_ICON|NIF_MESSAGE|NIF_TIP;
        icon.hIcon=image;
        StringCchCopyW(icon.szTip,128,tip);
        if(note){
            icon.uFlags|=NIF_INFO;
            icon.dwInfoFlags=NIIF_INFO;
            StringCchCopyW(icon.szInfoTitle,64,title);
            StringCchCopyW(icon.szInfo,256,note);
        }
        installed=Shell_NotifyIconW(installed?NIM_MODIFY:NIM_ADD,&icon)!=FALSE;
    }
}
void command(HWND w,UINT id) {
    switch(id) {
        case 1:show(w,true);break;
        case 2:open(L"/");break;
        case 3:open(L"/servlet/EpgDataRes?action=12");break;
        case 4:open(L"/servlet/ScheduleDataRes");break;
        case 5:open(L"/servlet/ApplyTransformRes?xml=null&xsl=kb-root");break;
        case 6:open(L"/settings.html");break;
        case 7:ShellExecuteW(w,L"open",L"services.msc",nullptr,nullptr,SW_SHOWNORMAL);break;
        case 8:DestroyWindow(w);break;
        case 9:{
            wchar_t exe[32768];
            GetModuleFileNameW(nullptr,exe,32768);
            ShellExecuteW(w,L"runas",exe,L"--copy-key",nullptr,SW_HIDE);
            break;
        }
        case 11:case 12:case 13:click=id-10;save(L"Default",click);break;
        case 14:twice=!twice;save(L"DoubleClick",twice);break;
        case 15:keepAwake=!keepAwake;save(L"Override",keepAwake);show(w);break;
        case 16:case 17:
            if(active.load()!=0 || (minutes.load()>=0 && minutes.load()<=5)){
                MessageBoxW(w,L"Check the service and upcoming recordings before sleeping.",title,MB_ICONWARNING);break;
            }
            if(MessageBoxW(w,L"Sleep this computer now? Check any other recorders first.",title,MB_YESNO|MB_DEFBUTTON2)==IDYES)
                if(!SetSuspendState(id==17,FALSE,FALSE)) MessageBoxW(w,L"Windows could not enter the requested power state.",title,MB_ICONWARNING);
            break;
    }
}
void menu(HWND w){
    HMENU root=CreatePopupMenu(),defaults=CreatePopupMenu(),power=CreatePopupMenu();
    AppendMenuW(root,MF_STRING|MF_GRAYED,0,title);
    AppendMenuW(root,MF_SEPARATOR,0,nullptr);
    const wchar_t* labels[]={L"Show Status",L"Open Main Page",L"Open EPG Page",L"Schedules",L"Keyboard Interface",L"System Settings",L"Services"};
    for(int i=0;i<7;i++)AppendMenuW(root,MF_STRING,i+1,labels[i]);
    AppendMenuW(root,MF_STRING,9,L"Copy Access Key...");
    for(DWORD i=1;i<=3;i++)AppendMenuW(defaults,MF_STRING|(click==i?MF_CHECKED:0),10+i,labels[i-1]);
    AppendMenuW(defaults,MF_SEPARATOR,0,nullptr);
    AppendMenuW(defaults,MF_STRING|(twice?MF_CHECKED:0),14,L"Double Click");
    AppendMenuW(root,MF_POPUP,reinterpret_cast<UINT_PTR>(defaults),L"Default Action");
    AppendMenuW(root,MF_STRING|(keepAwake?MF_CHECKED:0),15,L"Power Override");
    AppendMenuW(power,MF_STRING,16,L"Sleep S3");
    AppendMenuW(power,MF_STRING,17,L"Hibernate S4");
    AppendMenuW(root,MF_POPUP,reinterpret_cast<UINT_PTR>(power),L"Force Sleep");
    AppendMenuW(root,MF_SEPARATOR,0,nullptr);
    AppendMenuW(root,MF_STRING,8,L"Close Tray Icon");
    SetMenuDefaultItem(root,click,FALSE);
    POINT p; GetCursorPos(&p);
    SetForegroundWindow(w);
    UINT id=TrackPopupMenu(root,TPM_RETURNCMD|TPM_RIGHTBUTTON,p.x,p.y,0,w,nullptr);
    DestroyMenu(root);
    PostMessageW(w,WM_NULL,0,0);
    command(w,id);
}
LRESULT CALLBACK procedure(HWND w,UINT msg,WPARAM a,LPARAM b){
    if(msg==restart && restart!=0){installed=false;show(w);return 0;}
    switch(msg){
        case WM_TIMER:show(w);return 0;
        case callback:
            if(b==WM_RBUTTONUP)menu(w);
            if(b==(twice?WM_LBUTTONDBLCLK:WM_LBUTTONUP))command(w,click);
            if(b==NIN_BALLOONUSERCLICK)command(w,4);
            return 0;
        case WM_QUERYENDSESSION:return !block;
        case WM_DESTROY:
            Shell_NotifyIconW(NIM_DELETE,&icon);
            if(block)ShutdownBlockReasonDestroy(w);
            SetThreadExecutionState(ES_CONTINUOUS);
            PostQuitMessage(0);return 0;
    }
    return DefWindowProcW(w,msg,a,b);
}
DWORD WINAPI selectFolder(void* result) {
    if(FAILED(CoInitializeEx(nullptr,COINIT_APARTMENTTHREADED))) return 1;
    {
        Microsoft::WRL::ComPtr<IFileOpenDialog> dialog;
        if(SUCCEEDED(CoCreateInstance(__uuidof(FileOpenDialog),nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(dialog.GetAddressOf())))){
            dialog->SetTitle(L"TV Scheduler Pro Windows - Choose recording folder");
            dialog->SetOptions(FOS_PICKFOLDERS|FOS_FORCEFILESYSTEM|FOS_PATHMUSTEXIST|FOS_DONTADDTORECENT);
            Microsoft::WRL::ComPtr<IShellItem> folder;
            if(SUCCEEDED(dialog->Show(nullptr)) && SUCCEEDED(dialog->GetResult(&folder)))
                folder->GetDisplayName(SIGDN_FILESYSPATH,static_cast<PWSTR*>(result));
        }
    }
    CoUninitialize();
    return 0;
}
}
extern "C" PWSTR ChooseFolder(){
    PWSTR result=nullptr;
    HANDLE thread=CreateThread(nullptr,0,selectFolder,&result,0,nullptr);
    if(thread){WaitForSingleObject(thread,INFINITE);CloseHandle(thread);}
    return result;
}
extern "C" void SetTrayStatus(int p,int n,int due,int failed){
    port=p;minutes=due;failures=failed;active=n;
}
extern "C" int RunTray(){
    FreeConsole();
    wchar_t file[32768];
    GetModuleFileNameW(nullptr,file,32768);
    icons=std::wstring(file);
    icons=icons.substr(0,icons.rfind(L'\\')+1)+L"win\\";
    const wchar_t* names[]={L"stopped",L"capturing",L"pending",L"running"};
    for(int i=0;i<4;i++)
        images[i]=static_cast<HICON>(LoadImageW(nullptr,(icons+names[i]+L".ico").c_str(),IMAGE_ICON,16,16,LR_LOADFROMFILE));
    click=read(L"Default",1);
    if(click<1||click>3)click=1;
    twice=read(L"DoubleClick",1);
    keepAwake=read(L"Override",1)!=0;
    WNDCLASSW wc={};
    wc.lpfnWndProc=procedure;
    wc.hInstance=GetModuleHandleW(nullptr);
    wc.lpszClassName=L"TVSPWindowsTray";
    if(!RegisterClassW(&wc))return 1;
    restart=RegisterWindowMessageW(L"TaskbarCreated");
    HWND w=CreateWindowW(wc.lpszClassName,title,0,0,0,0,0,nullptr,nullptr,wc.hInstance,nullptr);
    if(!w)return 1;
    icon.cbSize=sizeof(icon);icon.hWnd=w;icon.uID=1;icon.uCallbackMessage=callback;
    show(w);
    SetTimer(w,1,1000,nullptr);
    MSG msg;
    while(GetMessageW(&msg,nullptr,0,0)>0){TranslateMessage(&msg);DispatchMessageW(&msg);}
    for(auto h:images)if(h)DestroyIcon(h);
    return 0;
}

extern "C" int CopyKey(const wchar_t* key){
    if(!key || wcslen(key)!=48){
        MessageBoxW(nullptr,L"Cannot read the access key. Check that the service has started.",title,MB_ICONERROR);
        return 1;
    }
    if(MessageBoxW(nullptr,L"Copy the local recorder access key to the clipboard? Paste it only in the TV Scheduler Pro sign-in page.",title,MB_YESNO|MB_ICONQUESTION)!=IDYES)return 0;
    HWND owner=CreateWindowW(L"STATIC",L"",0,0,0,0,0,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr);
    bool success=false;
    if(owner && OpenClipboard(owner)){
        SIZE_T bytes=(wcslen(key)+1)*sizeof(wchar_t);
        HGLOBAL data=GlobalAlloc(GMEM_MOVEABLE,bytes);
        void* buffer=data?GlobalLock(data):nullptr;
        if(buffer){
            memcpy(buffer,key,bytes);
            GlobalUnlock(data);
            if(EmptyClipboard())success=SetClipboardData(CF_UNICODETEXT,data)!=nullptr;
        }
        if(!success && data)GlobalFree(data);
        CloseClipboard();
    }
    if(owner)DestroyWindow(owner);
    if(!success)MessageBoxW(nullptr,L"Unable to copy the access key.",title,MB_ICONERROR);
    return success?0:1;
}
