#pragma once
#ifdef TVSP_WINDOWS_HOST
#include <string>
#include <cstdio>

// Only TVSP's own two filters are private. BDA, DirectShow and third-party
// filters still use normal COM activation. Keep the module loaded until the
// helper exits, including teardown of all graph and worker references.
inline HRESULT packagedFilter(const wchar_t* file,REFCLSID cls,IBaseFilter** result)
{
    if(!result || *result)return E_INVALIDARG;
    wchar_t image[32768];
    DWORD length=GetModuleFileNameW(NULL,image,_countof(image));
    if(!length || length>=_countof(image))return HRESULT_FROM_WIN32(ERROR_BAD_PATHNAME);
    std::wstring path(image,length);
    auto slash=path.rfind(L'\\');
    if(slash==std::wstring::npos)return HRESULT_FROM_WIN32(ERROR_BAD_PATHNAME);
    path.resize(slash+1);
    path+=file;
    HMODULE module=LoadLibraryExW(path.c_str(),NULL,LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
    HRESULT hr=S_OK;
    if(!module)hr=HRESULT_FROM_WIN32(GetLastError());
    else{
        using Entry=HRESULT (STDAPICALLTYPE*)(REFCLSID,REFIID,LPVOID*);
        auto getClass=reinterpret_cast<Entry>(GetProcAddress(module,"DllGetClassObject"));
        CComPtr<IClassFactory> factory;
        hr=getClass?getClass(cls,IID_PPV_ARGS(&factory)):HRESULT_FROM_WIN32(ERROR_PROC_NOT_FOUND);
        if(SUCCEEDED(hr))hr=factory->CreateInstance(NULL,IID_PPV_ARGS(result));
    }
    if(FAILED(hr)){
        printf("ERROR:Cannot load bundled %ls (0x%08lx). Repair TVSP Windows installation.\r\n",file,static_cast<unsigned long>(hr));
        fflush(stdout);
    }
    return hr;
}
#endif
