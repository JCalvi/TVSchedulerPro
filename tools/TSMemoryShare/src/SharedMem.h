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

//#define shareDataSize 15000000
#define shareDataSize 52428800

typedef struct sharedDataMap
{
	// Low 32 bits = offset, high 32 bits = laps. Kodi reads these at 0 and 4.
    volatile LONG64 published;
	int quality;
	long signalQuality;
	long signalStrength;
	BYTE data[shareDataSize];
    // Announce a write before copying, so lagging readers can reject a
    // concurrent overwrite even before the new head has been published.
    volatile LONG64 reservedEnd;
} SHARED_DATA;
static_assert(offsetof(SHARED_DATA,data)==20,"Kodi live ring header changed");
static_assert(offsetof(SHARED_DATA,reservedEnd)%8==0,"Interlocked alignment");
HANDLE sharedDataReady();

int createSharedMemory(char *pShareName);
int openSharedMemory(char *pShareName);
void closeSharedMemory();
SHARED_DATA* getSharedMemory();
BOOL isOpen();
