#define _STR(x) #x
#define STR(x) _STR(x)

#define VERSION_MAJOR 1
#define VERSION_MINOR 0
#ifndef VERSION_BUILD
#define VERSION_BUILD 0
#endif
#define VERSION_QFE 0

#define VERSION_NUMBER VERSION_MAJOR,VERSION_MINOR,VERSION_BUILD,VERSION_QFE
#define VERSION_STRING STR(VERSION_MAJOR) "." STR(VERSION_MINOR) "." STR(VERSION_BUILD) "." STR(VERSION_QFE)
#define VERSION_COMPANY "John Calvi"
#define VERSION_COPYRIGHT "Copyright (c) 2009 Blue Bit Solutions; 2010-2026 John Calvi"
#define VERSION_TRADEMARK ""
#define VERSION_DESC "TV Scheduler Pro Windows"

