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

#ifdef TVSP_WINDOWS_HOST
// {04CBCC68-DD26-4005-92CD-E73817624836}
DEFINE_GUID(CLSID_Dump,
0x04cbcc68, 0xdd26, 0x4005, 0x92, 0xcd, 0xe7, 0x38, 0x17, 0x62, 0x48, 0x36);
#else
// {F29F52D4-7C92-4b7c-B8AC-479767AFDF7C}
DEFINE_GUID(CLSID_Dump, 
0xf29f52d4, 0x7c92, 0x4b7c, 0xb8, 0xac, 0x47, 0x97, 0x67, 0xaf, 0xdf, 0x7c);
#endif
