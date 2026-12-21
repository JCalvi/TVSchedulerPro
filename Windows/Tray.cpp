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
#include "TrayMenu.h"
#include "TrayPower.h"
#include "TrayTime.h"
#include "TrayIcons.h"
#include "TrayDisplay.h"
#pragma comment(lib,"shell32.lib")
#pragma comment(lib,"user32.lib")
#pragma comment(lib,"gdi32.lib")
#pragma comment(lib,"advapi32.lib")
#pragma comment(lib,"powrprof.lib")

namespace {
constexpr wchar_t title[]=L"TV Scheduler Pro Windows";
constexpr wchar_t prefs[]=L"Software\\TVSPWindows\\Tray";
constexpr UINT callback=WM_APP+10;
std::atomic<int> port{8420},active{-1},minutes{-1},failures{0};
NOTIFYICONDATAW icon={};
UINT restart;
bool disableStartup=false,installed=false,keepAwake=false,block=false;
int last=-1,errors=-1;
DWORD click=1,twice=1;
HICON images[TrayIcons::count]={};
std::wstring iconFolder;
int iconPixels=0;
ULONGLONG nextDpiCheck=0;
HICON statusIcon(int index){
    const auto now=GetTickCount64();
    if(now>=nextDpiCheck){
        nextDpiCheck=now+5000;
        int size=TrayIcons::taskbarPixels();
        if(size!=iconPixels){
            // Explorer keeps a copy. Clear the handle in case Windows reuses it.
            icon.hIcon=nullptr;
            for(auto& h:images){if(h)DestroyIcon(h);h=nullptr;}
            iconPixels=size;
        }
    }
    auto& current=images[index];
    if(!current)current=TrayIcons::load(iconFolder,index,iconPixels);
    return current;
}
TrayPower timer;
DWORD mode=0;
HWND warningWindow=nullptr;
std::atomic<ULONGLONG> refreshed{0};

bool tvspPlan(){
    GUID* scheme=nullptr;
    if(PowerGetActiveScheme(nullptr,&scheme)!=ERROR_SUCCESS)return false;
    wchar_t name[512]={};
    DWORD size=sizeof(name);
    auto result=PowerReadFriendlyName(nullptr,scheme,nullptr,nullptr,reinterpret_cast<PUCHAR>(name),&size);
    LocalFree(scheme);
    return result==ERROR_SUCCESS && wcsstr(name,L"TVSP")!=nullptr;
}
bool legacyRunning(){
    HANDLE shared=OpenFileMappingW(FILE_MAP_READ,FALSE,L"Global\\$TVSchedulerProSHARED$");
    if(!shared)return GetLastError()!=ERROR_FILE_NOT_FOUND;
    CloseHandle(shared);
    return true;
}
bool remotePlaying(){
    // A service-owned event may deny the interactive user SYNCHRONIZE.
    // Only a missing marker confirms that playback has finished.
    HANDLE marker=OpenEventW(SYNCHRONIZE,FALSE,L"Global\\TVSPWindows-RemotePlayback");
    if(!marker)return GetLastError()!=ERROR_FILE_NOT_FOUND;
    CloseHandle(marker);
    return true;
}
TrayDisplay::Dialog warningLayout;
void dismiss(){
    if(warningWindow)DestroyWindow(warningWindow);
    warningWindow=nullptr;
    warningLayout.clear();
}
void resetClock(){timer.reset();dismiss();}
LRESULT CALLBACK prompt(HWND w,UINT msg,WPARAM wp,LPARAM lp){
    if(msg==WM_DPICHANGED){
        warningLayout.warning(w,HIWORD(wp),reinterpret_cast<const RECT*>(lp));
        return 0;
    }
    if(msg==WM_CLOSE || (msg==WM_COMMAND && LOWORD(wp)==IDYES)){
        resetClock();return 0;
    }
    if(msg==WM_COMMAND && LOWORD(wp)==IDNO){
        timer.deadline=0; // Revalidate on next timer tick.
        return 0;
    }
    return DefWindowProcW(w,msg,wp,lp);
}
bool warn(HWND owner){
    if(!warningWindow){
        auto instance=GetModuleHandleW(nullptr);
        WNDCLASSW wc={};
        wc.lpfnWndProc=prompt;
        wc.hInstance=instance;
        wc.hCursor=LoadCursorW(nullptr,IDC_ARROW);
        wc.hbrBackground=(HBRUSH)(COLOR_BTNFACE+1);
        wc.lpszClassName=L"TVSPWindowsSleepPrompt";
        RegisterClassW(&wc);
        int x=(GetSystemMetrics(SM_CXSCREEN)-490)/2,y=(GetSystemMetrics(SM_CYSCREEN)-155)/2;
        warningWindow=CreateWindowExW(WS_EX_TOPMOST|WS_EX_CONTROLPARENT,wc.lpszClassName,title,
            WS_CAPTION|WS_SYSMENU|WS_POPUP,x,y,490,155,owner,nullptr,instance,nullptr);
        if(!warningWindow)return false;
        auto control=[&](LPCWSTR cls,LPCWSTR text,int id,DWORD flags){
            return CreateWindowW(cls,text,WS_CHILD|WS_VISIBLE|flags,0,0,0,0,
                warningWindow,reinterpret_cast<HMENU>(static_cast<INT_PTR>(id)),instance,nullptr);
        };
        if(!control(L"STATIC",L"",10,SS_CENTER) ||
           !control(L"BUTTON",L"Yes, keep working",IDYES,WS_TABSTOP|BS_DEFPUSHBUTTON) ||
           !control(L"BUTTON",L"No",IDNO,WS_TABSTOP))return false;
        warningLayout.warning(warningWindow,GetDpiForWindow(warningWindow));
        ShowWindow(warningWindow,SW_SHOW);
        SetForegroundWindow(warningWindow);
        SetFocus(GetDlgItem(warningWindow,IDYES));
    }
    auto msg=std::wstring(mode==4?L"Hibernating":L"Sleeping")+L" in "+TrayTime::power(timer.remaining)+L". Keep working?";
    return SetDlgItemTextW(warningWindow,10,msg.c_str())!=FALSE;
}
std::wstring sleepText(){
    switch(timer.phase){
        case TrayPower::Offline:return L"Service unavailable";
        case TrayPower::Playback:return L"Disabled by remote playback";
        case TrayPower::Recording:return L"Disabled by Capture";
        case TrayPower::OtherRecorder:return L"Disabled while V299 is running";
        case TrayPower::WrongPlan:return L"Disabled by Power Plan";
        case TrayPower::Counting:case TrayPower::Warn:
            return TrayTime::power(timer.remaining)+(mode==4?L" to hibernate":L" to sleep");
        default:return L"Force Sleep Not Enabled";
    }
}
// Enable the caller's existing shutdown right only for the suspend request.
bool suspendMachine(bool hibernate){
    HANDLE token=nullptr;
    if(!OpenProcessToken(GetCurrentProcess(),TOKEN_QUERY|TOKEN_ADJUST_PRIVILEGES,&token))return false;
    TOKEN_PRIVILEGES request={},previous={};
    request.PrivilegeCount=1;
    request.Privileges[0].Attributes=SE_PRIVILEGE_ENABLED;
    DWORD bytes=0;
    bool ok=false;
    if(LookupPrivilegeValueW(nullptr,SE_SHUTDOWN_NAME,&request.Privileges[0].Luid) &&
        AdjustTokenPrivileges(token,FALSE,&request,sizeof(previous),&previous,&bytes) && GetLastError()==ERROR_SUCCESS){
        // Recheck immediately before S3/S4, including after the warning.
        ok=remotePlaying() || SetSuspendState(hibernate,FALSE,FALSE)!=FALSE;
        AdjustTokenPrivileges(token,FALSE,&previous,0,nullptr,nullptr);
    }
    CloseHandle(token);
    return ok;
}
void powerTick(HWND w){
    auto now=GetTickCount64();
    int n=now-refreshed.load()<6000?active.load():-1;
    auto phase=timer.update(now/1000,mode,n,minutes.load(),mode && tvspPlan(),mode && legacyRunning(),mode && remotePlaying());
    if(phase==TrayPower::Warn){
        if(!warn(w))resetClock();
        return;
    }
    dismiss();
    if(phase==TrayPower::Suspend){
        resetClock();
        if(!suspendMachine(mode==4))
            MessageBoxW(w,L"Windows could not enter the requested power state.",title,MB_ICONWARNING);
    }
}


DWORD read(const wchar_t* key,DWORD fallback) {
    DWORD value=0,size=sizeof(value);
    return RegGetValueW(HKEY_CURRENT_USER,prefs,key,RRF_RT_REG_DWORD,nullptr,&value,&size)==ERROR_SUCCESS?value:fallback;
}
void save(const wchar_t* key,DWORD value) {
    RegSetKeyValueW(HKEY_CURRENT_USER,prefs,key,REG_DWORD,&value,sizeof(value));
}
void open(const wchar_t* page) {
    auto url=L"http://localhost:"+std::to_wstring(port.load())+page;
    ShellExecuteW(nullptr,L"open",url.c_str(),nullptr,nullptr,SW_SHOWNORMAL);
}
void show(HWND window,bool balloon=false) {
    int n=active.load(),due=minutes.load(),failed=failures.load();
    std::wstring status=n<0?L"Service unavailable":n>0?L"Recording ("+std::to_wstring(n)+L")":
        due<0?L"Running":L"Next recording in "+TrayTime::recording(due);
    bool imminent=n==0 && TrayPower::protectedCapture(n,due);
    if(imminent)status=L"Capture imminent - "+status;
    if(timer.phase==TrayPower::Playback)status+=L" - Remote playback";
    if(timer.phase==TrayPower::Counting || timer.phase==TrayPower::Warn)status+=L" - "+sleepText();
    if(balloon) {
        auto next=due<0?std::wstring(L"No future schedules"):TrayTime::recording(due);
        auto info=std::wstring(title)+L" ("+std::to_wstring(port.load())+L")\n"+
            (n<0?L"Service unavailable":n>0?L"Capturing":imminent?L"Capture imminent":L"Idle")+
            L"\nCurrent captures: "+(n<0?std::wstring(L"Unknown"):std::to_wstring(n))+
            L"\nTime to next: "+(n<0?L"Unknown":next)+L"\nForce Sleep: "+sleepText();
        MessageBoxW(window,info.c_str(),title,MB_OK|MB_ICONINFORMATION);
        return;
    }
    bool prevent=keepAwake && TrayPower::protectedCapture(n,due);
    if(prevent!=block){
        if(!SetThreadExecutionState(ES_CONTINUOUS|(prevent?ES_SYSTEM_REQUIRED|ES_AWAYMODE_REQUIRED:0)) && prevent)
            SetThreadExecutionState(ES_CONTINUOUS|ES_SYSTEM_REQUIRED);
        if(prevent) ShutdownBlockReasonCreate(window,L"TV Scheduler Pro is recording or about to record.");
        else ShutdownBlockReasonDestroy(window);
        block=prevent;
    }
    auto image=statusIcon(n<0?0:n>0?2+(n<=6?n:0):imminent?9+due:
        timer.phase==TrayPower::Counting?20+timer.remaining/60:timer.phase==TrayPower::Warn?20:1);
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
    if(!installed||image!=icon.hIcon||note||wcscmp(icon.szTip,tip)!=0) {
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
    if(id>20 && TrayMenu::valid(id-20)){
        click=id-20;
        save(L"Default",click);
        return;
    }
    switch(id) {
        case 1:show(w,true);break;
        case 2:open(L"/");break;
        case 3:open(L"/servlet/EpgDataRes?action=12&scrollto=-1");break;
        case 4:open(L"/servlet/ScheduleDataRes");break;
        case 5:open(L"/servlet/ApplyTransformRes?xml=null&xsl=kb-root");break;
        case 6:open(L"/settings.html");break;
        case 7:ShellExecuteW(w,L"open",L"services.msc",nullptr,nullptr,SW_SHOWNORMAL);break;
        case 8:
            disableStartup=MessageBoxW(w,L"Stop the Windows tray from loading when you sign in? The recorder will keep running.",
                title,MB_YESNO|MB_DEFBUTTON2|MB_ICONQUESTION)==IDYES;
            DestroyWindow(w);break;
        case 9:{
            wchar_t exe[32768];
            GetModuleFileNameW(nullptr,exe,32768);
            ShellExecuteW(w,L"runas",exe,L"--copy-key",nullptr,SW_HIDE);
            break;
        }
        case 10:{
            if(HWND existing=FindWindowW(L"TVSPUpdateWindow",L"TV Scheduler Pro - Check for Updates")){
                ShowWindowAsync(existing,SW_RESTORE);
                SetForegroundWindow(existing);
                break;
            }
            wchar_t exe[32768];
            GetModuleFileNameW(nullptr,exe,32768);
            if(reinterpret_cast<INT_PTR>(ShellExecuteW(w,L"open",exe,L"--check-updates",nullptr,SW_HIDE))<=32)
                MessageBoxW(w,L"Could not start the update check.",title,MB_ICONERROR);
            break;
        }
        case 14:twice=!twice;save(L"DoubleClick",twice);break;
        case 15:keepAwake=!keepAwake;save(L"Override",keepAwake);show(w);break;
        case 16:case 17:
            mode=mode==id-13?0:id-13;
            save(L"ForceSleep",mode);
            resetClock();powerTick(w);show(w);
            break;
    }
}
void menu(HWND w){
    HMENU root=CreatePopupMenu(),defaults=CreatePopupMenu(),power=CreatePopupMenu();
    AppendMenuW(root,MF_STRING|MF_GRAYED,0,title);
    AppendMenuW(root,MF_SEPARATOR,0,nullptr);
    TrayMenu::actions(root,defaults,click);
    AppendMenuW(defaults,MF_SEPARATOR,0,nullptr);
    AppendMenuW(defaults,MF_STRING|(twice?MF_CHECKED:0),14,L"Double Click");
    AppendMenuW(root,MF_POPUP,reinterpret_cast<UINT_PTR>(defaults),L"Default Action");
    AppendMenuW(root,MF_STRING|(keepAwake?MF_CHECKED:0),15,L"Power Override");
    AppendMenuW(power,MF_STRING|(mode==3?MF_CHECKED:0),16,L"Sleep S3");
    AppendMenuW(power,MF_STRING|(mode==4?MF_CHECKED:0),17,L"Hibernate S4");
    AppendMenuW(root,MF_POPUP,reinterpret_cast<UINT_PTR>(power),L"Force Sleep");
    AppendMenuW(root,MF_SEPARATOR,0,nullptr);
    AppendMenuW(root,MF_STRING,8,L"Close Tray Icon");
    if(click==1||click==2)SetMenuDefaultItem(root,click,FALSE);
    POINT p; GetCursorPos(&p);
    // Keep the popup owner on the taskbar monitor.
    SetWindowPos(w,nullptr,p.x,p.y,0,0,SWP_NOSIZE|SWP_NOZORDER|SWP_NOACTIVATE);
    SetForegroundWindow(w);
    UINT id=TrackPopupMenu(root,TPM_RETURNCMD|TPM_RIGHTBUTTON,p.x,p.y,0,w,nullptr);
    DestroyMenu(root);
    PostMessageW(w,WM_NULL,0,0);
    command(w,id);
}
LRESULT CALLBACK procedure(HWND w,UINT msg,WPARAM a,LPARAM b){
    if(msg==restart && restart!=0){installed=false;nextDpiCheck=0;show(w);return 0;}
    switch(msg){
        case WM_DISPLAYCHANGE:case WM_SETTINGCHANGE:nextDpiCheck=0;return 0;
        case WM_TIMER:powerTick(w);show(w);return 0;
        case WM_POWERBROADCAST:
            if(a==PBT_APMSUSPEND || a==PBT_APMRESUMEAUTOMATIC || a==PBT_APMRESUMESUSPEND){
                resetClock();refreshed=0;
            }
            if(a==PBT_APMQUERYSUSPEND && block){PostMessageW(w,WM_APP+11,0,0);return BROADCAST_QUERY_DENY;}
            return TRUE;
        case callback:
            if(b==WM_RBUTTONUP)menu(w);
            if(b==(twice?WM_LBUTTONDBLCLK:WM_LBUTTONUP))command(w,click);
            if(b==NIN_BALLOONUSERCLICK)command(w,4);
            return 0;
        case WM_QUERYENDSESSION:
            show(w);
            if(!b && block){PostMessageW(w,WM_APP+11,0,0);return FALSE;}
            return TRUE;
        case WM_APP+11:
            MessageBoxW(w,L"Capture in progress or due within 10 minutes.",L"TV Scheduler Pro Windows - Power Action Denied",MB_ICONINFORMATION);return 0;
        case WM_DESTROY:
            Shell_NotifyIconW(NIM_DELETE,&icon);
            if(block)ShutdownBlockReasonDestroy(w);
            SetThreadExecutionState(ES_CONTINUOUS);
            PostQuitMessage(0);return 0;
    }
    return DefWindowProcW(w,msg,a,b);
}
struct PickerRequest { int kind; PWSTR result; };
DWORD WINAPI selectPath(void* data) {
    auto& request=*static_cast<PickerRequest*>(data);
    if(FAILED(CoInitializeEx(nullptr,COINIT_APARTMENTTHREADED))) return 1;
    {
        Microsoft::WRL::ComPtr<IFileOpenDialog> dialog;
        if(SUCCEEDED(CoCreateInstance(__uuidof(FileOpenDialog),nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(dialog.GetAddressOf())))){
            const bool xmlFile=request.kind==1, ffmpeg=request.kind==3;
            dialog->SetTitle(ffmpeg?L"Choose FFmpeg executable":xmlFile?L"Choose XMLTV file":request.kind==2?L"Choose XMLTV folder":L"TV Scheduler Pro Windows - Choose recording folder");
            const COMDLG_FILTERSPEC filters[]={{L"XMLTV files",L"*.xml;*.xmltv"},{L"All files",L"*.*"}};
            const COMDLG_FILTERSPEC executables[]={{L"FFmpeg executable",L"ffmpeg.exe"}};
            if(ffmpeg)dialog->SetFileTypes(1,executables);
            else if(xmlFile)dialog->SetFileTypes(2,filters);
            Microsoft::WRL::ComPtr<IShellItem> item;
            if(SUCCEEDED(dialog->SetOptions(((xmlFile||ffmpeg)?FOS_FILEMUSTEXIST:FOS_PICKFOLDERS)|FOS_FORCEFILESYSTEM|FOS_PATHMUSTEXIST|FOS_DONTADDTORECENT)) &&
               SUCCEEDED(dialog->Show(nullptr)) && SUCCEEDED(dialog->GetResult(&item)))
                item->GetDisplayName(SIGDN_FILESYSPATH,&request.result);
        }
    }
    CoUninitialize();
    return 0;
}
}
extern "C" PWSTR ChoosePath(int kind){
    PickerRequest request{kind,nullptr};
    HANDLE thread=CreateThread(nullptr,0,selectPath,&request,0,nullptr);
    if(thread){WaitForSingleObject(thread,INFINITE);CloseHandle(thread);}
    return request.result;
}
extern "C" void SetTrayStatus(int p,int n,int due,int failed){
    port=p;minutes=due;failures=failed;active=n;refreshed=GetTickCount64();
}
extern "C" int RunTray(){
    TrayDisplay::enable();
    FreeConsole();
    wchar_t file[32768];
    GetModuleFileNameW(nullptr,file,32768);
    std::wstring icons(file);
    icons=icons.substr(0,icons.rfind(L'\\')+1)+L"win\\";
    iconFolder=icons;
    mode=read(L"ForceSleep",0);
    if(mode!=3 && mode!=4)mode=0;
    click=read(L"Default",1);
    if(!TrayMenu::valid(click))click=1;
    twice=read(L"DoubleClick",0);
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
    while(GetMessageW(&msg,nullptr,0,0)>0){if(warningWindow && IsDialogMessageW(warningWindow,&msg))continue;TranslateMessage(&msg);DispatchMessageW(&msg);}
    for(auto h:images)if(h)DestroyIcon(h);
    return disableStartup?2:0;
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

extern "C" int TrayShortcut(int p,int config){
    if(!p){
        MessageBoxW(nullptr,L"Service not running.",title,MB_ICONWARNING);
        return 1;
    }
    port=p;
    open(config?L"/config.html":L"/");
    return 0;
}

// The update helper has its own message loop. Never block tray status, power
// handling or the recorder while contacting GitHub or waiting for consent.
namespace {
TrayDisplay::Dialog updateLayout;
HWND updateWindow=nullptr;
int updateChoice=0;
LRESULT CALLBACK updateProcedure(HWND w,UINT msg,WPARAM wp,LPARAM lp){
    if(msg==WM_DPICHANGED){
        updateLayout.update(w,HIWORD(wp),reinterpret_cast<const RECT*>(lp));
        return 0;
    }
    if(msg==WM_CLOSE || (msg==WM_COMMAND && LOWORD(wp)==IDCANCEL)){
        updateChoice=-1;
        return 0;
    }
    if(msg==WM_COMMAND && LOWORD(wp)==IDOK && IsWindowEnabled(GetDlgItem(w,IDOK))){
        updateChoice=1;
        return 0;
    }
    return DefWindowProcW(w,msg,wp,lp);
}
bool createUpdateWindow(){
    TrayDisplay::enable();
    FreeConsole();
    WNDCLASSW wc={};
    wc.lpfnWndProc=updateProcedure;
    wc.hInstance=GetModuleHandleW(nullptr);
    wc.lpszClassName=L"TVSPUpdateWindow";
    wc.hbrBackground=(HBRUSH)(COLOR_BTNFACE+1);
    wc.hCursor=LoadCursorW(nullptr,IDC_ARROW);
    if(!RegisterClassW(&wc))return false;
    RECT area{};
    SystemParametersInfoW(SPI_GETWORKAREA,0,&area,0);
    updateWindow=CreateWindowExW(WS_EX_CONTROLPARENT,wc.lpszClassName,L"TV Scheduler Pro - Check for Updates",
        WS_CAPTION|WS_SYSMENU|WS_MINIMIZEBOX,(area.left+area.right-540)/2,(area.top+area.bottom-370)/2,
        540,370,nullptr,nullptr,wc.hInstance,nullptr);
    if(!updateWindow)return false;
    auto control=[&](LPCWSTR cls,LPCWSTR text,int id,DWORD flags){
        auto child=CreateWindowW(cls,text,WS_CHILD|WS_VISIBLE|flags,0,0,0,0,updateWindow,
            reinterpret_cast<HMENU>(static_cast<INT_PTR>(id)),wc.hInstance,nullptr);
        return child!=nullptr;
    };
    if(!control(L"STATIC",L"",10,SS_NOPREFIX) ||
       !control(L"EDIT",L"",11,WS_BORDER|ES_MULTILINE|ES_READONLY|WS_VSCROLL|WS_TABSTOP) ||
       !control(L"BUTTON",L"Download and Install",IDOK,WS_TABSTOP|WS_DISABLED) ||
       !control(L"BUTTON",L"Close",IDCANCEL,WS_TABSTOP))return false;
    updateLayout.update(updateWindow,GetDpiForWindow(updateWindow));
    // ShellExecute hides the console. Windows can apply that startup hint
    // to the first ShowWindow call as well, even after FreeConsole.
    ShowWindow(updateWindow,SW_SHOWNORMAL);
    if(!IsWindowVisible(updateWindow))ShowWindow(updateWindow,SW_SHOW);
    SetForegroundWindow(updateWindow);
    SetFocus(GetDlgItem(updateWindow,IDCANCEL));
    return true;
}
}
extern "C" int UpdatePanel(LPCWSTR summary,LPCWSTR notes,int offer){
    if(!updateWindow && !createUpdateWindow())return -1;
    if(summary){
        updateChoice=0;
        SetDlgItemTextW(updateWindow,10,summary);
        SetDlgItemTextW(updateWindow,11,notes);
        EnableWindow(GetDlgItem(updateWindow,IDOK),offer!=0);
    }
    MsgWaitForMultipleObjects(0,nullptr,FALSE,100,QS_ALLINPUT);
    MSG msg;
    while(PeekMessageW(&msg,nullptr,0,0,PM_REMOVE)){
        if(msg.message==WM_QUIT)return -1;
        if(IsDialogMessageW(updateWindow,&msg))continue;
        TranslateMessage(&msg);
        DispatchMessageW(&msg);
    }
    return updateChoice;
}
