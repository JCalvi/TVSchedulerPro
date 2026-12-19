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

//------------------------------------------------------------------------------
// File: Guids.h
//------------------------------------------------------------------------------

#pragma once

#ifndef __GUIDS_DEFINED
#define __GUIDS_DEFINED

#ifdef TVSP_WINDOWS_HOST
// {5C1EE80D-0C99-45D2-9C26-ECDD6F9CD5A7}
DEFINE_GUID(CLSID_TSMemSourceFilter,
0x5c1ee80d, 0x0c99, 0x45d2, 0x9c, 0x26, 0xec, 0xdd, 0x6f, 0x9c, 0xd5, 0xa7);
// {E517C41B-DD4A-4546-A835-69E49FB0828D}
DEFINE_GUID(CLSID_TSMemSinkFilter,
0xe517c41b, 0xdd4a, 0x4546, 0xa8, 0x35, 0x69, 0xe4, 0x9f, 0xb0, 0x82, 0x8d);
#else
// source filter GUID
// {92FE2AAA-262B-4c9b-A204-7BE9C1067A3C}
DEFINE_GUID(CLSID_TSMemSourceFilter, 
0x92fe2aaa, 0x262b, 0x4c9b, 0xa2, 0x4, 0x7b, 0xe9, 0xc1, 0x6, 0x7a, 0x3c);

// sink filter GUID
// {A1E74C38-7A02-459a-9EE4-1597AE1849A8}
DEFINE_GUID(CLSID_TSMemSinkFilter, 
0xa1e74c38, 0x7a02, 0x459a, 0x9e, 0xe4, 0x15, 0x97, 0xae, 0x18, 0x49, 0xa8);

#endif
#endif
