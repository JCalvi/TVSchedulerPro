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

#include "../../ProgramDataPaths.h"
#include <streams.h>
#include <strsafe.h>
#include "TSMemSource.h"
#include "Guids.h"
#include "CaptureRing.h"
#include "TSMemSourceInterface.h"

#include "shlobj.h"

//
// CTSMemSourcePin Class
//

CTSMemSourcePin::CTSMemSourcePin(HRESULT *phr, CSource *pF)
        : CSourceStream(NAME("Push Source Desktop"), phr, pF, L"Out")
{
	DbgLog((LOG_TRACE, 3, TEXT("Filter Loaded")));
}

CTSMemSourcePin::~CTSMemSourcePin()
{
    DbgLog((LOG_TRACE, 3, TEXT("Data written %d")));
}

//
// GetMediaType
//
HRESULT CTSMemSourcePin::GetMediaType(int iPosition, CMediaType *pmt)
{
    CheckPointer(pmt,E_POINTER);
    CAutoLock cAutoLock(m_pFilter->pStateLock());

	pmt->InitMediaType();
	pmt->SetType      (& MEDIATYPE_Stream);
	pmt->SetSubtype   (& MEDIASUBTYPE_MPEG2_TRANSPORT);

    return NOERROR;
}

//
// CheckMediaType
//
HRESULT CTSMemSourcePin::CheckMediaType(const CMediaType *pMediaType)
{
    CheckPointer(pMediaType,E_POINTER);

	if(MEDIATYPE_Stream == pMediaType->majortype)
	{
		if (MEDIASUBTYPE_MPEG2_TRANSPORT == pMediaType->subtype)
			return S_OK;
	}

	return S_FALSE;
}

//
// DecideBufferSize
//
// This will always be called after the format has been successfully
// negotiated. So we have a look at m_mt to see what size image we agreed.
// Then we can ask for buffers of the correct size to contain them.
//
HRESULT CTSMemSourcePin::DecideBufferSize(IMemAllocator *pAlloc,
                                      ALLOCATOR_PROPERTIES *pProperties)
{
    CheckPointer(pAlloc,E_POINTER);
    CheckPointer(pProperties,E_POINTER);

    CAutoLock cAutoLock(m_pFilter->pStateLock());
    HRESULT hr = NOERROR;

    pProperties->cBuffers = 1;
    pProperties->cbBuffer = 188 * 16;

    ASSERT(pProperties->cbBuffer);

    // Ask the allocator to reserve us some sample memory. NOTE: the function
    // can succeed (return NOERROR) but still not have allocated the
    // memory that we requested, so we must check we got whatever we wanted.
    ALLOCATOR_PROPERTIES Actual;
    hr = pAlloc->SetProperties(pProperties, &Actual);
    if(FAILED(hr))
    {
        return hr;
    }

    // Is this allocator unsuitable?
    if(Actual.cbBuffer < pProperties->cbBuffer)
    {
        return E_FAIL;
    }

    return NOERROR;

} // DecideBufferSize

// FillBuffer is called once for every sample in the stream.
HRESULT CTSMemSourcePin::FillBuffer(IMediaSample *pSample)
{
	return ((CTSMemSourceFilter*)m_pFilter)->FillBuffer(pSample);
}

HRESULT CTSMemSourcePin::Set(REFGUID guidPropSet, DWORD dwID, void *pInstanceData, DWORD cbInstanceData, void *pPropData, DWORD cbPropData)
{
    return E_NOTIMPL;
}

// QuerySupported: Query whether the pin supports the specified property.
HRESULT CTSMemSourcePin::QuerySupported(REFGUID guidPropSet, DWORD dwPropID, DWORD *pTypeSupport)
{
    if (guidPropSet != AMPROPSETID_Pin)
        return E_PROP_SET_UNSUPPORTED;
    if (dwPropID != AMPROPERTY_PIN_CATEGORY)
        return E_PROP_ID_UNSUPPORTED;
    if (pTypeSupport)
        // We support getting this property, but not setting it.
        *pTypeSupport = KSPROPERTY_SUPPORT_GET;
    return S_OK;
}

// Get: Return the pin category (our only property).
HRESULT CTSMemSourcePin::Get(
    REFGUID guidPropSet,   // Which property set.
    DWORD dwPropID,        // Which property in that set.
    void *pInstanceData,   // Instance data (ignore).
    DWORD cbInstanceData,  // Size of the instance data (ignore).
    void *pPropData,       // Buffer to receive the property data.
    DWORD cbPropData,      // Size of the buffer.
    DWORD *pcbReturned     // Return the size of the property.
)
{
    if (guidPropSet != AMPROPSETID_Pin)
        return E_PROP_SET_UNSUPPORTED;
    if (dwPropID != AMPROPERTY_PIN_CATEGORY)
        return E_PROP_ID_UNSUPPORTED;
    if (pPropData == NULL && pcbReturned == NULL)
        return E_POINTER;
    if (pcbReturned)
        *pcbReturned = sizeof(GUID);
    if (pPropData == NULL)  // Caller just wants to know the size.
        return S_OK;
    if (cbPropData < sizeof(GUID)) // The buffer is too small.
        return E_UNEXPECTED;

    *(GUID *)pPropData = PIN_CATEGORY_CAPTURE;
    return S_OK;
}

//IAMPushSource
STDMETHODIMP CTSMemSourcePin::GetPushSourceFlags(ULONG *pFlags)
{
	if(pFlags == NULL)
		return E_POINTER;

	//*pFlags = AM_PUSHSOURCECAPS_INTERNAL_RM;
	*pFlags = AM_PUSHSOURCECAPS_NOT_LIVE;
	return S_OK;
}

STDMETHODIMP CTSMemSourcePin::SetPushSourceFlags(ULONG Flags)
{
	return E_NOTIMPL;
}

STDMETHODIMP CTSMemSourcePin::SetStreamOffset(REFERENCE_TIME rtOffset)
{
	return E_NOTIMPL;
}

STDMETHODIMP CTSMemSourcePin::GetStreamOffset(REFERENCE_TIME *prtOffset)
{
	return E_NOTIMPL;
}

STDMETHODIMP CTSMemSourcePin::GetMaxStreamOffset(REFERENCE_TIME *prtMaxOffset)
{
	return E_NOTIMPL;
}

STDMETHODIMP CTSMemSourcePin::SetMaxStreamOffset(REFERENCE_TIME rtMaxOffset)
{
	return E_NOTIMPL;
}

STDMETHODIMP CTSMemSourcePin::GetLatency(REFERENCE_TIME *prtLatency)
{
	return E_NOTIMPL;
}//IAMPushSource

//
// NonDelegatingQueryInterface
//
// Override this to say what interfaces we support where
//
STDMETHODIMP CTSMemSourcePin::NonDelegatingQueryInterface(REFIID riid, void ** ppv)
{
	CAutoLock cAutoLock(m_pFilter->pStateLock());
    CheckPointer(ppv,E_POINTER);

    // Do we have this interface
    if (riid == IID_IKsPropertySet)
	{
        return GetInterface((IKsPropertySet *) this, ppv);
	}
	else if (riid == IID_IAMPushSource)
	{
		return GetInterface((IAMPushSource*) this, ppv);
	}

    return CSourceStream::NonDelegatingQueryInterface(riid, ppv);

} // NonDelegatingQueryInterface


/**********************************************
 *
 *  CTSMemSourceFilter Class
 *
 **********************************************/

CTSMemSourceFilter::CTSMemSourceFilter(IUnknown *pUnk, HRESULT *phr)
			: CSource(NAME("TSMemoryShareFilter"), pUnk, CLSID_TSMemSourceFilter),
			m_pShareName(0),
			m_fileCurrentPos(-1),
			
			m_hFile(INVALID_HANDLE_VALUE),
			dataFlowing(FALSE),
			fallBehindCount(0),
			writeLogFile(0)
{

	// get the overrides from the register
	CRegStore *store = new CRegStore("SOFTWARE\\TVSchedulerPro\\TSMemoryShare");
	writeLogFile = store->getInt("writeLog", 0);
	delete store;

	if(writeLogFile == 1)
	{
		OpenLogFile("TSMemSource-");
	}

	// copy base memory share name so if no share name is set we have something to work with
	m_pShareName = new WCHAR[256];
	StringCchCopyW(m_pShareName, 255, L"Global\\$Capture01SHARED$");

    // The pin magically adds itself to our pin array.
    m_pPin = new CTSMemSourcePin(phr, this);

	if (phr)
	{
		if (m_pPin == NULL)
			*phr = E_OUTOFMEMORY;
		else
			*phr = S_OK;
	}
}


CTSMemSourceFilter::~CTSMemSourceFilter()
{
    delete m_pPin;
	delete[] m_pShareName;

	if(m_hFile != INVALID_HANDLE_VALUE)
	{
		CloseHandle(m_hFile);
		m_hFile = INVALID_HANDLE_VALUE;
	}
}

STDMETHODIMP CTSMemSourceFilter::set_ShareName(LPCOLESTR pszShareName)
{
    CheckPointer(pszShareName, E_POINTER);
    if(wcslen(pszShareName) > MAX_PATH)
        return ERROR_FILENAME_EXCED_RANGE;

    // Take a copy of the filename
    size_t len = lstrlenW(pszShareName) + 25;
    m_pShareName = new WCHAR[len];
    if (m_pShareName == 0)
        return E_OUTOFMEMORY;

	StringCchPrintfW(m_pShareName, len, L"%s", pszShareName);

	return NOERROR;
}

STDMETHODIMP CTSMemSourceFilter::get_IsDataFlowing(BOOL *isDataFlowing)
{
	*isDataFlowing=InterlockedCompareExchange(&dataFlowing,0,0);

	return NOERROR;
}

STDMETHODIMP CTSMemSourceFilter::get_SignalData(long *quality, long *strength)
{
	CAutoLock lock(&m_Lock);
    if(isOpen())
	{
		SHARED_DATA *data = getSharedMemory();

		*quality = data->signalQuality;
		*strength = data->signalStrength;

		return S_OK;
	}

	return E_FAIL;
}

STDMETHODIMP CTSMemSourceFilter::get_FallBehindCount(int *count)
{
	*count=InterlockedCompareExchange(&fallBehindCount,0,0);
	return S_OK;
}

// get pin count
int CTSMemSourceFilter::GetPinCount()
{
    return 1;
}

//
// GetPin
//
CBasePin* CTSMemSourceFilter::GetPin(int n)
{
    if(n == 0)
	{
        return m_pPin;
    }
	else
	{
        return NULL;
    }
}

//
// Stop
//
// Overridden to close the dump file
//
STDMETHODIMP CTSMemSourceFilter::Stop()
{
    InterlockedExchange(&stopping,1);
    // Never join the streaming thread while holding its copy lock.
    HRESULT hr=CSource::Stop();
    CAutoLock lock(&m_Lock);
    if(isOpen()){
        char report[96];
        sprintf_s(report,"BUFFER:Final peak %d%%\r\n",peak);
        captureMessage(report);
    }
    selector.reset();
    closeSharedMemory();
    m_fileCurrentPos=-1;
    return hr;
}

// Both transitions hold m_Lock until the base filter changes state.
HRESULT CTSMemSourceFilter::EnsureMappingLocked()
{
	if(isOpen() == FALSE)
	{
		char convertedShareName[MAX_PATH];
		if(!WideCharToMultiByte(CP_ACP, 0, m_pShareName, -1, convertedShareName, MAX_PATH, 0, 0))
		{
			LogString("Shared memory name not valid.\r\n");
			return HRESULT_FROM_WIN32(ERROR_INVALID_NAME);
		}

		LogString("Opening shared memory (%s)\r\n", convertedShareName);

		int openResult = openSharedMemory(convertedShareName);

		if(openResult != 0)
		{
			LogString("Could not open shared memory.\r\n");
			captureMessage("ERROR:Buffer unable to open tuner mapping\r\n");
            return E_FAIL;
        }
        InterlockedExchange(&stopping,0);
        InterlockedExchange(&dataFlowing,TRUE);
	}
	else
	{
		LogString("Shared memory already open\r\n");
	}

    return S_OK;
}

STDMETHODIMP CTSMemSourceFilter::Pause()
{
    CAutoLock lock(&m_Lock);
    HRESULT hr = EnsureMappingLocked();
    if (FAILED(hr)) return hr;
    LogString("Filter Paused\r\n");
    return CSource::Pause();
}

STDMETHODIMP CTSMemSourceFilter::Run(REFERENCE_TIME tStart)
{
    CAutoLock lock(&m_Lock);
    HRESULT hr = EnsureMappingLocked();
    if (FAILED(hr)) return hr;
    LogString("Filter Running\r\n");
    return CSource::Run(tStart);
}

// Configure only before the reader opens the tuner ring.
STDMETHODIMP CTSMemSourceFilter::SelectPids(const ULONG* pids, int count)
{
    CAutoLock lock(&m_Lock);
    if (isOpen()) return VFW_E_NOT_STOPPED;
    return selector.configure(pids, count) ? S_OK : E_INVALIDARG;
}

HRESULT CTSMemSourceFilter::FillBuffer(IMediaSample *sample)
{
    CheckPointer(sample,E_POINTER);
    BYTE* dest=NULL;
    HRESULT hr=sample->GetPointer(&dest);
    if(FAILED(hr))return hr;
    if(!dest || sample->GetSize()<CaptureRing::block)return E_FAIL;
    bool lost=false;
    const ULONGLONG deadline=GetTickCount64()+30000;
    HANDLE waitForData=NULL;
    while(!InterlockedCompareExchange(&stopping,0,0)){
        // Graph shutdown can call Pause before Stop. Let Pause acquire m_Lock
        // even if the producer has stopped publishing. Stop joins this worker
        // before closing the mapping and its event.
        if(waitForData){
            if(WaitForSingleObject(waitForData,100)==WAIT_FAILED)break;
            waitForData=NULL;
            if(InterlockedCompareExchange(&stopping,0,0))return S_FALSE;
        }
        CAutoLock lock(&m_Lock);
        if(!isOpen())return S_FALSE;
        SHARED_DATA* ring=getSharedMemory();
        if(m_fileCurrentPos<0)m_fileCurrentPos=CaptureRing::head(ring);
        int used=0;
        const LONG64 before=m_fileCurrentPos;
        auto result=CaptureRing::read(ring,m_fileCurrentPos,dest,used);
        const auto now=GetTickCount64();
        if(used>peak)peak=used;
        if(!nextReport)nextReport=now+30000;
        bool warning=!high && used>=75;
        if(warning || now>=nextReport){
            char line[128];
            sprintf_s(line,"%sBuffer %d%% full, peak %d%%\r\n",warning?"WARNING:":"BUFFER:",used,peak);
            captureMessage(line);
            high=used>=75;
            peak=0;
            nextReport=now+30000;
        }
        if(used<50)high=false;
        if(result==CaptureRing::copied){
            static_assert(CaptureRing::block == TransportSelector::block, "ring block size");
            const int length=selector.filter(dest,lost);
            if (!length) {
                if (now < deadline) continue;
                captureMessage("ERROR:No selected TS packets for 30 seconds\r\n");
                InterlockedExchange(&dataFlowing,FALSE);
                return S_FALSE;
            }
            hr=sample->SetActualDataLength(length);
            if(FAILED(hr))return hr;
            return sample->SetDiscontinuity(lost?TRUE:FALSE);
        }
        if(result==CaptureRing::invalid || now>=deadline){
            captureMessage(result==CaptureRing::invalid?"ERROR:Buffer invalid cursor\r\n":"ERROR:Buffer no new tuner data for 30 seconds\r\n");
            InterlockedExchange(&dataFlowing,FALSE);
            return S_FALSE;
        }
        if(result==CaptureRing::overrun){
            selector.reset(); // never join packets across missing input
            InterlockedIncrement(&fallBehindCount);
            char line[128];
            sprintf_s(line,"WARNING:Buffer overrun, skipped %lld TS packets, resuming\r\n",(m_fileCurrentPos-before)/188);
            captureMessage(line);
            lost=true;
            continue;
        }
        // Reset before rechecking so a producer wakeup cannot be lost between
        // the initial observation and registration. Bound stop latency and
        // handle another reader resetting the shared manual event.
        HANDLE ready=sharedDataReady();
        if(!ResetEvent(ready))break;
        if(CaptureRing::head(ring)-m_fileCurrentPos>=CaptureRing::block)continue;
        waitForData=ready;
    }
    if(!InterlockedCompareExchange(&stopping,0,0)){
        captureMessage("ERROR:Buffer notification wait failed\r\n");
        InterlockedExchange(&dataFlowing,FALSE);
    }
    return S_FALSE;
}

HRESULT CTSMemSourceFilter::LogString(char *sz,...)
{
    // If the file has already been closed, don't continue
    if (m_hFile == INVALID_HANDLE_VALUE)
	{
        return S_FALSE;
    }

	char mainBuff[300];
    char vaBuff[256];

    va_list va;
    va_start(va, sz);
	StringCchVPrintf(vaBuff, 256, sz, va);
    va_end(va);

    SYSTEMTIME st;
    GetLocalTime(&st);
	StringCchPrintf(mainBuff, 300, "%.4d/%.2d/%.2d %.2d:%.2d:%.2d.%.3d - %s", st.wYear, st.wMonth, st.wDay, st.wHour, st.wMinute, st.wSecond, st.wMilliseconds, vaBuff);

	DWORD dwWritten;

	WriteFile(m_hFile, (PVOID)mainBuff, (DWORD)strlen(mainBuff), &dwWritten, NULL);

	return S_OK;
}

HRESULT CTSMemSourceFilter::OpenLogFile(char *logFile)
{
	char logPath[MAX_PATH] = {0};
	char buffer[MAX_PATH] = {0};

	HRESULT hr = S_FALSE;
	hr = SHGetFolderPath(NULL, CSIDL_COMMON_APPDATA, NULL, 0, buffer);
	if (SUCCEEDED(hr))
	{
		StringCchCat(logPath, MAX_PATH, buffer);
		StringCchCat(logPath, MAX_PATH, TVSP_LOG_PATH);
		SHCreateDirectoryEx(NULL, logPath, NULL);
	}

    SYSTEMTIME st;
    GetLocalTime(&st);
	StringCchPrintf(buffer, MAX_PATH, "\\%s%.4d%.2d%.2d-%.2d%.2d%.2d-%.3d.log", logFile, st.wYear, st.wMonth, st.wDay, st.wHour, st.wMinute, st.wSecond, st.wMilliseconds);
	StringCchCat(logPath, MAX_PATH, buffer);

    // Try to open the log file
    m_hFile = CreateFile((LPCTSTR) logPath,   // The filename
                         GENERIC_WRITE,         // File access
                         FILE_SHARE_READ,       // Share access
                         NULL,                  // Security
                         CREATE_ALWAYS,         // Open flags
                         (DWORD) 0,             // More flags
                         NULL);                 // Template

    if (m_hFile == INVALID_HANDLE_VALUE)
    {
		//MessageBox(NULL, "Could not create log file", "Error!", MB_OK);
		return S_FALSE;
    }

	return S_OK;
}

//
// NonDelegatingQueryInterface
//
// Override this to say what interfaces we support where
//
STDMETHODIMP CTSMemSourceFilter::NonDelegatingQueryInterface(REFIID riid, void ** ppv)
{
    CheckPointer(ppv,E_POINTER);

    // Do we have this interface
    if (riid == __uuidof(IVerifiedTransport))
        return GetInterface(static_cast<IVerifiedTransport*>(this), ppv);
    if (riid == IID_IMemSourceSettings)
	{
        return GetInterface((IMemSourceSettings *) this, ppv);
	}
	else if (riid == IID_IAMFilterMiscFlags)
	{
        return GetInterface((IAMFilterMiscFlags *) this, ppv);
	}

    return CSource::NonDelegatingQueryInterface(riid, ppv);

} // NonDelegatingQueryInterface

CUnknown * WINAPI CTSMemSourceFilter::CreateInstance(IUnknown *pUnk, HRESULT *phr)
{
    CTSMemSourceFilter *pNewFilter = new CTSMemSourceFilter(pUnk, phr);

	if (phr)
	{
		if (pNewFilter == NULL)
			*phr = E_OUTOFMEMORY;
		else
			*phr = S_OK;
	}
    return pNewFilter;

}

STDMETHODIMP_(ULONG) CTSMemSourceFilter::GetMiscFlags(void)
{
	return AM_FILTER_MISC_FLAGS_IS_SOURCE;
}





