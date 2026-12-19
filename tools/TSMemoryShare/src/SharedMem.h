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

#pragma once

#include <windows.h>
#include <stddef.h>

// Capacity is immutable for one attachment. Keep the existing offsets for readers.
extern int shareDataSize;
constexpr int defaultRingBytes=50*1024*1024;

typedef struct sharedDataMap
{
	// Low 32 bits = offset, high 32 bits = laps. Kodi reads these at 0 and 4.
    volatile LONG64 published;
	int capacity;
	long signalQuality;
	long signalStrength;
	BYTE* data(){return reinterpret_cast<BYTE*>(this)+20;}
    // Preserve the original aligned trailer behind the payload.
    volatile LONG64* reservation(){return reinterpret_cast<volatile LONG64*>(data()+shareDataSize+4);}
} SHARED_DATA;
static_assert(offsetof(SHARED_DATA,signalStrength)==16 && sizeof(SHARED_DATA)==24,"Live ring layout changed");
HANDLE sharedDataReady();

int createSharedMemory(char *pShareName);
int openSharedMemory(char *pShareName);
void closeSharedMemory();
SHARED_DATA* getSharedMemory();
BOOL isOpen();
