/*
* Copyright (c) 2009 Blue Bit Solutions
* Copyright (c) 2010-2023 John Calvi
*
* This file is part of TV Scheduler Pro
* 
* TV Scheduler Pro is free software: you can redistribute it and/or 
* modify it under the terms of the GNU General Public License as published 
* by the Free Software Foundation, either version 3 of the License, or
* (at your option) any later version.
* 
* TV Scheduler Pro is distributed in the hope that it will be useful,
* but WITHOUT ANY WARRANTY; without even the implied warranty of
* MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
* GNU General Public License for more details.
* 
* You should have received a copy of the GNU General Public License
* along with TV Scheduler Pro.
* If not, see <http://www.gnu.org/licenses/>.
*/

#include <windows.h>
#include <commdlg.h>
#include <streams.h>
#include <initguid.h>
#include <strsafe.h>


#include "FileWriterUIDs.h"
#ifdef TVSP_WINDOWS_HOST
#define TVSP_WRITER_NAME L"TVSP Windows File Writer"
#else
#define TVSP_WRITER_NAME L"(DWSP) FileWriter"
#endif
#include "FileWriter.h"
#include "../../CaptureIO.h"
#include <string>
#include "RegStore.h"

// Setup data

const AMOVIESETUP_MEDIATYPE sudPinTypes =
{
    &MEDIATYPE_NULL,            // Major type
    &MEDIASUBTYPE_NULL          // Minor type
};

const AMOVIESETUP_PIN sudPins =
{
    L"Input",                   // Pin string name
    FALSE,                      // Is it rendered
    FALSE,                      // Is it an output
    FALSE,                      // Allowed none
    FALSE,                      // Likewise many
    &CLSID_NULL,                // Connects to filter
    L"Output",                  // Connects to pin
    1,                          // Number of types
    &sudPinTypes                // Pin information
};

const AMOVIESETUP_FILTER sudDump =
{
    &CLSID_Dump,                // Filter CLSID
    TVSP_WRITER_NAME,       // String name
    MERIT_DO_NOT_USE,           // Filter merit
    1,                          // Number pins
    &sudPins                    // Pin details
};


//
//  Object creation stuff
//
CFactoryTemplate g_Templates[]= {
    TVSP_WRITER_NAME, &CLSID_Dump, CDump::CreateInstance, NULL, &sudDump
};
int g_cTemplates = 1;


// Constructor

CDumpFilter::CDumpFilter(CDump *pDump,
                         LPUNKNOWN pUnk,
                         CCritSec *pLock,
                         HRESULT *phr) :
    CBaseFilter(NAME("(DWSP) FileWriter"), pUnk, pLock, CLSID_Dump),
    m_pDump(pDump)
{
}


//
// GetPin
//
CBasePin * CDumpFilter::GetPin(int n)
{
    if (n == 0)
	{
        return m_pDump->m_pPin;
    }
	else
	{
        return NULL;
    }
}


//
// GetPinCount
//
int CDumpFilter::GetPinCount()
{
    return 1;
}


//
// Stop
//
// Overridden to close the dump file
//
STDMETHODIMP CDumpFilter::Stop()
{
    CAutoLock cObjectLock(m_pLock);

    HRESULT closed=m_pDump?m_pDump->CloseFile():S_OK;
    HRESULT stopped=CBaseFilter::Stop();
    return FAILED(closed)?closed:stopped;
}


//
// Pause
//
// Overridden to open the dump file
//
STDMETHODIMP CDumpFilter::Pause()
{
    CAutoLock cObjectLock(m_pLock);

    HRESULT hr=m_pDump?m_pDump->OpenFile():E_UNEXPECTED;
    if(FAILED(hr))return hr;
    return CBaseFilter::Pause();
}


//
// Run
//
// Overridden to open the dump file
//
STDMETHODIMP CDumpFilter::Run(REFERENCE_TIME tStart)
{
    CAutoLock cObjectLock(m_pLock);

    HRESULT hr=m_pDump?m_pDump->OpenFile():E_UNEXPECTED;
    if(FAILED(hr))return hr;
    return CBaseFilter::Run(tStart);
}

//
//  Definition of CDumpInputPin
//
CDumpInputPin::CDumpInputPin(CDump *pDump,
                             LPUNKNOWN pUnk,
                             CBaseFilter *pFilter,
                             CCritSec *pLock,
                             CCritSec *pReceiveLock,
                             HRESULT *phr) :

    CRenderedInputPin(NAME("CDumpInputPin"),
                  pFilter,                   // Filter
                  pLock,                     // Locking
                  phr,                       // Return code
                  L"Input"),                 // Pin name
    m_pReceiveLock(pReceiveLock),
    m_pDump(pDump)
{
}


//
// CheckMediaType
//
// Check if the pin can support this specific proposed type and format
//
HRESULT CDumpInputPin::CheckMediaType(const CMediaType *)
{
    return S_OK;
}


//
// BreakConnect
//
// Break a connection
//
HRESULT CDumpInputPin::BreakConnect()
{
    if (m_pDump->m_pPosition != NULL)
	{
        m_pDump->m_pPosition->ForceRefresh();
    }

    return CRenderedInputPin::BreakConnect();
}


//
// ReceiveCanBlock
//
// We don't hold up source threads on Receive
//
STDMETHODIMP CDumpInputPin::ReceiveCanBlock()
{
    return S_FALSE;
}


//
// Receive
//
// Do something with this media sample
//
STDMETHODIMP CDumpInputPin::Receive(IMediaSample *pSample)
{
    CheckPointer(pSample,E_POINTER);

    CAutoLock lock(m_pReceiveLock);
    PBYTE pbData;

    // Has the filter been stopped yet?
    if (m_pDump->m_hFile == INVALID_HANDLE_VALUE)
	{
        return NOERROR;
    }

    // Copy the data to the file

    HRESULT hr = pSample->GetPointer(&pbData);
    if (FAILED(hr))
	{
        return hr;
    }

    LONG length=pSample->GetActualDataLength();
    if(length<0 || length>pSample->GetSize())return E_INVALIDARG;
    return m_pDump->Write(pbData,length);
}

//
// EndOfStream
//
STDMETHODIMP CDumpInputPin::EndOfStream(void)
{
    CAutoLock lock(m_pReceiveLock);
    return CRenderedInputPin::EndOfStream();

} // EndOfStream


//
// NewSegment
//
// Called when we are seeked
//
STDMETHODIMP CDumpInputPin::NewSegment(REFERENCE_TIME tStart,
                                       REFERENCE_TIME tStop,
                                       double dRate)
{
    return S_OK;

} // NewSegment


//
//  CDump class
//
CDump::CDump(LPUNKNOWN pUnk, HRESULT *phr) :
    CUnknown(NAME("CDump"), pUnk),
    m_pFilter(NULL),
    m_pPin(NULL),
    m_pPosition(NULL),
    m_hFile(INVALID_HANDLE_VALUE),
    m_hInfoFile(INVALID_HANDLE_VALUE),
    writeResult(S_OK),
    m_pFileName(0),
	currentPosition(0),
	currentFileLength(0),
	chunkReserve(1),
	currentEndPointer(1),
	fileBuffering(1),
	flushBeforeReserve(0),
	growBy(100000000),
	m_hLogFile(INVALID_HANDLE_VALUE),
	writeLogFile(FALSE)
{
    ASSERT(phr);
    
    m_pFilter = new CDumpFilter(this, GetOwner(), &m_Lock, phr);
    if (m_pFilter == NULL)
	{
        if (phr)
		{
            *phr = E_OUTOFMEMORY;
		}
        return;
    }

    m_pPin = new CDumpInputPin(this,GetOwner(),
                               m_pFilter,
                               &m_Lock,
                               &m_ReceiveLock,
                               phr);
    if (m_pPin == NULL)
	{
        if (phr)
		{
            *phr = E_OUTOFMEMORY;
		}
        return;
    }

	// get the overrides from the registry
	CRegStore *store = new CRegStore("SOFTWARE\\TVSchedulerPro\\FileWriter");

	chunkReserve = store->getInt("chunkReserve", 1);
	flushBeforeReserve = store->getInt("flushBeforeReserve", 0);
	currentEndPointer = store->getInt("currentEndPointer", 1);
	fileBuffering = store->getInt("fileBuffering", 1);
	growBy = store->getInt("growBy", 100000000);
	writeLogFile = store->getInt("writeLog", 0);

	delete store;
}


//
// SetFileName
//
// Implemented for IFileSinkFilter support
//
STDMETHODIMP CDump::SetFileName(LPCOLESTR pszFileName,const AM_MEDIA_TYPE *pmt)
{
    // Is this a valid filename supplied

    CheckPointer(pszFileName,E_POINTER);
    if(wcslen(pszFileName) >= MAX_PATH)
	{
        return HRESULT_FROM_WIN32(ERROR_FILENAME_EXCED_RANGE);
	}

    // Take a copy of the filename

    m_pFileName = new WCHAR[MAX_PATH];
    if (m_pFileName == 0)
	{
        return E_OUTOFMEMORY;
	}

	StringCchCopyW(m_pFileName, MAX_PATH, pszFileName);

    // Create the file then close it
    HRESULT hr = OpenFile();
    HRESULT closed=CloseFile();
    return FAILED(hr)?hr:closed;

} // SetFileName


//
// GetCurFile
//
// Implemented for IFileSinkFilter support
//
STDMETHODIMP CDump::GetCurFile(LPOLESTR * ppszFileName,AM_MEDIA_TYPE *pmt)
{
    CheckPointer(ppszFileName, E_POINTER);
    *ppszFileName = NULL;

    if (m_pFileName != NULL) 
    {
        *ppszFileName = (LPOLESTR)
			QzTaskMemAlloc(sizeof(WCHAR) * MAX_PATH);

        if (*ppszFileName != NULL) 
        {
			StringCchCopyW(*ppszFileName, MAX_PATH, m_pFileName);
        }
    }

    if(pmt) 
    {
        ZeroMemory(pmt, sizeof(*pmt));
        pmt->majortype = MEDIATYPE_NULL;
        pmt->subtype = MEDIASUBTYPE_NULL;
    }

    return S_OK;

} // GetCurFile


// Destructor

CDump::~CDump()
{
    CloseFile();

    delete m_pPin;
    delete m_pFilter;
    delete m_pPosition;
    delete[] m_pFileName;
}


//
// CreateInstance
//
// Provide the way for COM to create a dump filter
//
CUnknown * WINAPI CDump::CreateInstance(LPUNKNOWN punk, HRESULT *phr)
{
    ASSERT(phr);
    
    CDump *pNewObject = new CDump(punk, phr);
    if (pNewObject == NULL)
	{
        if (phr)
		{
            *phr = E_OUTOFMEMORY;
		}
    }

    return pNewObject;

} // CreateInstance


//
// NonDelegatingQueryInterface
//
// Override this to say what interfaces we support where
//
STDMETHODIMP CDump::NonDelegatingQueryInterface(REFIID riid, void ** ppv)
{
    CheckPointer(ppv, E_POINTER);
    CAutoLock lock(&m_Lock);

    // Do we have this interface

    if(riid == IID_IFileSinkFilter)
	{
        return GetInterface((IFileSinkFilter *) this, ppv);
    }
    else if(riid == IID_IBaseFilter || riid == IID_IMediaFilter || riid == IID_IPersist)
	{
        return m_pFilter->NonDelegatingQueryInterface(riid, ppv);
    } 
    else if(riid == IID_IMediaPosition || riid == IID_IMediaSeeking)
	{
        if (m_pPosition == NULL) 
        {

            HRESULT hr = S_OK;
            m_pPosition = new CPosPassThru(NAME("Dump Pass Through"),
                                           (IUnknown *) GetOwner(),
                                           (HRESULT *) &hr, m_pPin);
            if (m_pPosition == NULL) 
                return E_OUTOFMEMORY;

            if (FAILED(hr)) 
            {
                delete m_pPosition;
                m_pPosition = NULL;
                return hr;
            }
        }

        return m_pPosition->NonDelegatingQueryInterface(riid, ppv);
    } 

    return CUnknown::NonDelegatingQueryInterface(riid, ppv);

} // NonDelegatingQueryInterface


//
// OpenFile
//
// Opens the file ready for dumping
//
HRESULT CDump::OpenFile()
{
    CAutoLock lock(&m_Lock);
    if(m_hFile!=INVALID_HANDLE_VALUE)return writeResult;
    if(!m_pFileName)return HRESULT_FROM_WIN32(ERROR_INVALID_NAME);
    const DWORD flags=fileBuffering?FILE_ATTRIBUTE_NORMAL:FILE_FLAG_WRITE_THROUGH;
    auto create=[flags](LPCWSTR path){
        return CreateFileW(path,GENERIC_WRITE,FILE_SHARE_READ,NULL,CREATE_ALWAYS,flags,NULL);
    };
    currentPosition=currentFileLength=0;
    nextProgress=nextWarning=worstWrite=slowWrites=0;
    writeResult=S_OK;
    m_hFile=create(m_pFileName);
    if(m_hFile==INVALID_HANDLE_VALUE)return CaptureIO::error("open recording",GetLastError());
    if(chunkReserve==1 && currentEndPointer==1){
        m_hInfoFile=create((std::wstring(m_pFileName)+L".info").c_str());
        if(m_hInfoFile==INVALID_HANDLE_VALUE){
            writeResult=CaptureIO::error("open progress file",GetLastError());
            return CloseFile();
        }
    }
    if(writeLogFile){
        m_hLogFile=create((std::wstring(m_pFileName)+L".writer.log").c_str());
        if(m_hLogFile!=INVALID_HANDLE_VALUE)WriteLogLine("Log file started\r\n");
    }
    return S_OK;
}

HRESULT CDump::CloseFile()
{
    CAutoLock lock(&m_Lock);
    if(m_hFile==INVALID_HANDLE_VALUE)return writeResult;
    const auto closing=GetTickCount64();
    auto keepFirst=[&](HRESULT hr){if(SUCCEEDED(writeResult))writeResult=hr;};
    if(chunkReserve==1 && (currentFileLength || FAILED(writeResult)))
        keepFirst(CaptureIO::resize(m_hFile,currentPosition,"final truncation"));
    if(currentPosition && !FlushFileBuffers(m_hFile))
        keepFirst(CaptureIO::error("final flush",GetLastError()));
    if(!CloseHandle(m_hFile))keepFirst(CaptureIO::error("close recording",GetLastError()));
    m_hFile=INVALID_HANDLE_VALUE;
    if(m_hLogFile!=INVALID_HANDLE_VALUE){
        CloseHandle(m_hLogFile);
        m_hLogFile=INVALID_HANDLE_VALUE;
    }
    if(m_hInfoFile!=INVALID_HANDLE_VALUE){
        if(!CloseHandle(m_hInfoFile))keepFirst(CaptureIO::error("close progress file",GetLastError()));
        m_hInfoFile=INVALID_HANDLE_VALUE;
        // Preserve the last confirmed offset for diagnosis on failed captures.
        if(SUCCEEDED(writeResult))DeleteFileW((std::wstring(m_pFileName)+L".info").c_str());
    }
    char stats[180];
    sprintf_s(stats,"DISK:peak=%llu slow=%llu close=%llu bytes=%lld\r\n",worstWrite,slowWrites,GetTickCount64()-closing,currentPosition);
    captureMessage(stats);
    return writeResult;
}

HRESULT CDump::Write(PBYTE pbData,LONG length)
{
    CAutoLock lock(&m_Lock);
    if(FAILED(writeResult))return writeResult;
    if(m_hFile==INVALID_HANDLE_VALUE)return S_FALSE;
    if(!length)return S_OK;
    if(!pbData || length<0)return writeResult=E_INVALIDARG;

    const auto started=GetTickCount64();
    const LONGLONG end=currentPosition+length;
    if(end>currentFileLength){
        const LONGLONG next=currentFileLength+(growBy>0?growBy:100000000);
        const LONGLONG target=next>end?next:end;
        if(flushBeforeReserve==1){
            if(!FlushFileBuffers(m_hFile))return writeResult=CaptureIO::error("flush before reserve",GetLastError());
            if(m_hInfoFile!=INVALID_HANDLE_VALUE && !FlushFileBuffers(m_hInfoFile))
                return writeResult=CaptureIO::error("flush progress",GetLastError());
        }
        if(chunkReserve==1){
            writeResult=CaptureIO::resize(m_hFile,target,"reserve space");
            if(FAILED(writeResult))return writeResult;
            writeResult=CaptureIO::seek(m_hFile,currentPosition,"restore position");
            if(FAILED(writeResult))return writeResult;
        }
        currentFileLength=target;
    }
    writeResult=CaptureIO::write(m_hFile,pbData,length,currentPosition,"write recording");
    if(SUCCEEDED(writeResult) && m_hInfoFile!=INVALID_HANDLE_VALUE)
        writeResult=CaptureIO::progress(m_hInfoFile,currentPosition);
    const auto now=GetTickCount64(),elapsed=now-started;
    if(elapsed>worstWrite)worstWrite=elapsed;
    if(elapsed>=250){
        ++slowWrites;
        if(now>=nextWarning){
            char line[128];
            sprintf_s(line,"WARNING:Disk sample took %llu ms at %lld bytes\r\n",elapsed,currentPosition);
            captureMessage(line);
            nextWarning=now+30000;
        }
    }
    // Independent watchdog for configurations that disable the progress file.
    if(SUCCEEDED(writeResult) && now>=nextProgress){
        captureMessage("WRITER_PROGRESS\r\n");
        nextProgress=now+5000;
    }
    return writeResult;
}

void CDump::WriteLogLine(TCHAR *sz, ...)
{
	if(writeLogFile)
	{
		DWORD written = 0;
		TCHAR buff[2000];
		va_list va;
		va_start(va, sz);
		StringCchVPrintf(buff, 2000, sz, va);
		WriteFile(m_hLogFile, buff, (DWORD)strlen(buff), &written, NULL);
	}
}

////////////////////////////////////////////////////////////////////////
//
// Exported entry points for registration and unregistration 
// (in this case they only call through to default implementations).
//
////////////////////////////////////////////////////////////////////////

//
// DllRegisterSever
//
// Handle the registration of this filter
//
STDAPI DllRegisterServer()
{
    return AMovieDllRegisterServer2( TRUE );

} // DllRegisterServer


//
// DllUnregisterServer
//
STDAPI DllUnregisterServer()
{
    return AMovieDllRegisterServer2( FALSE );

} // DllUnregisterServer


//
// DllEntryPoint
//
extern "C" BOOL WINAPI DllEntryPoint(HINSTANCE, ULONG, LPVOID);

BOOL APIENTRY DllMain(HANDLE hModule, 
                      DWORD  dwReason, 
                      LPVOID lpReserved)
{
	return DllEntryPoint((HINSTANCE)(hModule), dwReason, lpReserved);
}

