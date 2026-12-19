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

#include "SharedMem.h"

#include <string>
#include <stdlib.h>

int shareDataSize=defaultRingBytes;
static DWORD mappingBytes(int capacity){return DWORD(capacity)+32;}
static int configuredBytes(){
    char value[8]={};
    DWORD count=GetEnvironmentVariableA("TVSP_RING_MIB",value,sizeof value);
    if(!count || count>=sizeof value)return defaultRingBytes;
    char* end=nullptr;
    long mib=strtol(value,&end,10);
    return !*end && mib>=16 && mib<=256 ? int(mib)*1024*1024 : defaultRingBytes;
}

static HANDLE shared_handle=NULL,ready=NULL;
static SHARED_DATA *shared_mem=NULL;

HANDLE sharedDataReady(){return ready;}

static int attach(const char* name,bool producer)
{
    // The service starts both helpers under the same identity. Use its default
    // object ACL, and never reinitialise a mapping an older reader still owns.
    std::string eventName=std::string(name)+".data";
    int capacity=producer?configuredBytes():defaultRingBytes;
    if(producer){
        ready=CreateEventA(NULL,TRUE,FALSE,eventName.c_str());
        if(!ready)return -1;
        shared_handle=CreateFileMappingA(INVALID_HANDLE_VALUE,NULL,PAGE_READWRITE,0,mappingBytes(capacity),name);
        if(!shared_handle || GetLastError()==ERROR_ALREADY_EXISTS){closeSharedMemory();return -2;}
    }else{
        shared_handle=OpenFileMappingA(FILE_MAP_ALL_ACCESS,FALSE,name);
        if(!shared_handle)return -3;
        ready=OpenEventA(SYNCHRONIZE|EVENT_MODIFY_STATE,FALSE,eventName.c_str());
        if(!ready){closeSharedMemory();return -4;}
        auto header=static_cast<const SHARED_DATA*>(MapViewOfFile(shared_handle,FILE_MAP_READ,0,0,sizeof(SHARED_DATA)));
        if(!header){closeSharedMemory();return -5;}
        capacity=header->capacity;
        UnmapViewOfFile(header);
        if(capacity<16*1024*1024 || capacity>256*1024*1024 || capacity%(1024*1024)){closeSharedMemory();return -6;}
    }
    // New page-file mappings are zero initialized by Windows.
    shared_mem=(SHARED_DATA*)MapViewOfFile(shared_handle,FILE_MAP_ALL_ACCESS,0,0,mappingBytes(capacity));
    if(!shared_mem){closeSharedMemory();return -5;}
    shareDataSize=capacity;
    if(producer)InterlockedExchange(reinterpret_cast<volatile LONG*>(&shared_mem->capacity),capacity);
    return 0;
}

int createSharedMemory(char* name){return attach(name,true);}
int openSharedMemory(char* name){return attach(name,false);}
void closeSharedMemory(){
    if(shared_mem)UnmapViewOfFile(shared_mem);
    if(shared_handle)CloseHandle(shared_handle);
    if(ready)CloseHandle(ready);
    shared_mem=NULL;
    shared_handle=ready=NULL;
}
SHARED_DATA* getSharedMemory(){return shared_mem;}
BOOL isOpen(){return shared_mem!=NULL;}
