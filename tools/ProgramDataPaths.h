#pragma once

// The legacy Java installer also builds these helpers.
#ifdef TVSP_WINDOWS_HOST
#define TVSP_DATA_ROOT "\\TV Scheduler Pro Windows\\"
#define TVSP_LOG_DIR "Logs"
#define TVSP_SBE_PATH L"\\TV Scheduler Pro Windows\\SBETemp"
#else
#define TVSP_DATA_ROOT "\\TV Scheduler Pro\\"
#define TVSP_LOG_DIR "log"
#define TVSP_SBE_PATH L"\\TVSchPro\\SBETemp"
#endif
#define TVSP_LOG_PATH TVSP_DATA_ROOT TVSP_LOG_DIR
