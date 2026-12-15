// Windows inbox COM APIs for the native build. COM objects live on the
// calling thread only and no interface pointers cross the managed boundary.
#include <windows.h>
#include <msxml6.h>
#include <taskschd.h>
#include <wrl/client.h>
using Microsoft::WRL::ComPtr;
#pragma comment(lib,"ole32.lib")
#pragma comment(lib,"oleaut32.lib")

namespace {
struct Apartment {
    HRESULT status = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    ~Apartment() { if (SUCCEEDED(status)) CoUninitialize(); }
};
struct Text {
    BSTR value;
    explicit Text(const wchar_t* s) : value(SysAllocString(s)) {}
    ~Text() { SysFreeString(value); }
};
#define CHECK(call) do { HRESULT hr_ = (call); if (FAILED(hr_)) return hr_; } while (false)

HRESULT load(IXMLDOMDocument2* doc, const wchar_t* xml) {
    CHECK(doc->put_async(VARIANT_FALSE));
    CHECK(doc->put_resolveExternals(VARIANT_FALSE));
    CHECK(doc->put_validateOnParse(VARIANT_FALSE));
    CHECK(doc->put_preserveWhiteSpace(VARIANT_TRUE));
    VARIANT disabled = {};
    disabled.vt = VT_BOOL;
    disabled.boolVal = VARIANT_FALSE;
    Text script(L"AllowXsltScript"), external(L"AllowDocumentFunction");
    CHECK(doc->setProperty(script.value,disabled));
    CHECK(doc->setProperty(external.value,disabled));
    Text input(xml);
    VARIANT_BOOL ok = VARIANT_FALSE;
    CHECK(doc->loadXML(input.value,&ok));
    return ok == VARIANT_TRUE ? S_OK : E_INVALIDARG;
}
}

extern "C" HRESULT RenderSheet(const wchar_t* sheet,const wchar_t* xml,BSTR* output) {
    Apartment apartment;
    if (apartment.status!=RPC_E_CHANGED_MODE) CHECK(apartment.status);
    ComPtr<IXMLDOMDocument2> style,source;
    CHECK(CoCreateInstance(__uuidof(DOMDocument60),nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(style.GetAddressOf())));
    CHECK(CoCreateInstance(__uuidof(DOMDocument60),nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(source.GetAddressOf())));
    CHECK(load(style.Get(),sheet));
    CHECK(load(source.Get(),xml));
    return source->transformNode(style.Get(),output);
}

extern "C" HRESULT ExecuteTask(const wchar_t* name,HANDLE cancel,LONG* result) {
    Apartment apartment;
    if (apartment.status!=RPC_E_CHANGED_MODE) CHECK(apartment.status);
    ComPtr<ITaskService> scheduler;
    CHECK(CoCreateInstance(__uuidof(TaskScheduler),nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(scheduler.GetAddressOf())));
    VARIANT empty = {};
    CHECK(scheduler->Connect(empty,empty,empty,empty));
    ComPtr<ITaskFolder> folder;
    Text root(L"\\TVSP"),taskName(name);
    CHECK(scheduler->GetFolder(root.value,&folder));
    ComPtr<IRegisteredTask> task;
    CHECK(folder->GetTask(taskName.value,&task));
    ComPtr<IRunningTask> running;
    CHECK(task->Run(empty,&running));
    for (;;) {
        TASK_STATE state;
        CHECK(running->get_State(&state));
        if (state!=TASK_STATE_QUEUED && state!=TASK_STATE_RUNNING) break;
        if (WaitForSingleObject(cancel,1000)==WAIT_OBJECT_0) {
            CHECK(running->Stop());
            return E_ABORT;
        }
        CHECK(running->Refresh());
    }
    return task->get_LastTaskResult(result);
}
