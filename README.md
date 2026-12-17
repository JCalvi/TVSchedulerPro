# TV Scheduler Pro

TV Scheduler Pro is a Windows TV recording and scheduling application for digital television tuners. It runs as a background Windows service, with a browser-based interface and an optional Windows system tray application.

The current Windows x64 edition uses .NET 10 Native AOT and native C++ DirectShow/BDA capture components. The recorder is compiled to native machine code and does not require a separately installed .NET runtime.

## Download

[**Download the latest successful Windows build**](https://github.com/JCalvi/TVSchedulerPro/actions/workflows/windows.yml?query=is%3Asuccess)

Open the latest successful run and choose the appropriate artifact:

| Artifact | Description |
| --- | --- |
| **TVSchedulerPro-Setup-x64** | Recommended Windows installer |
| **TVSchedulerPro-win-x64** | ZIP package for manual installation or upgrades |
| **Classic-interface** | Screenshots from automated browser tests |

Sign in to GitHub to download workflow artifacts. These are development builds; verify recordings on your own hardware before relying on unattended operation.

## Features

- Schedule television recordings manually or directly from the electronic programme guide (EPG).
- Now & Next listings, programme search, the Calvi guide and **Settings → Watch List**.
- Automatic recording using prioritised match lists, programme criteria and conflict management.
- Multiple BDA-compatible tuners, channel scanning and concurrent recordings where tuner capacity permits.
- XMLTV guide import from local files, folders or HTTP(S) sources, with scheduled or automatic file-change updates.
- Recording browser, playback through the default Windows player, configurable recording paths, file naming and automatic retention.
- Optional email notifications, recording logs, task automation and settings backup/restore.
- Windows service, tray controls, wake timers and optional sleep or hibernation management.
- Redesigned desktop interface with Daylight, Blue, Midnight and Modern colour schemes, compact mode and a separate keyboard-friendly interface.

## System requirements

- Windows 10 or Windows 11, x64.
- Compatible digital TV tuner with Windows BDA drivers.
- Microsoft Visual C++ x64 runtime for native capture components.
- Sufficient local disk space and a compatible browser.

## Installation

1. Download and extract the Windows installer artifact.
2. Run `TVSchedulerPro-Setup-x64.exe` as an administrator.
3. Open TV Scheduler Pro from the Windows tray or visit [http://localhost:8420/](http://localhost:8420/).
4. If prompted, use **Copy Access Key** from the tray menu.
5. Under **Settings**, select your capture devices, scan or import channels, configure recording paths and set up your XMLTV guide source.
6. Make a short test recording and verify playback.

The installer creates the automatic **TVSPWindows** service. The tray is optional; scheduled recordings continue with the tray closed.

| Location | Default |
| --- | --- |
| Application | `C:\Program Files\TVSP Windows` |
| Settings and service data | `%ProgramData%\TV Scheduler Pro Windows` |
| Local web interface | `http://localhost:8420/` |

## Upgrading and restoring settings

Stop the old TV Scheduler Pro service before installation to free port 8420. For guide and scheduling access from other devices see [optional LAN access](Windows/V299.md#optional-lan-access).

Back up your application folder, ProgramData and recordings before upgrading. Install outside recording hours. The installer supports upgrades of an existing Windows edition; settings and recordings are retained.

Use **Settings → Settings Backup** to export or restore selected settings groups. Existing TV Scheduler Pro settings and recordings can also be migrated; review imported tasks, capture paths and schedules before enabling automatic recording.

For manual ZIP upgrades, migration, advanced configuration and rollback, see the [Windows installation and configuration guide](Windows/README.md).

## Building from source

Install Visual Studio 2022 with Desktop development with C++, the Windows SDK and the .NET 10 SDK. From a Developer PowerShell at the repository root:

```powershell
.\Windows\build.ps1
```

The build output is in `Windows\dist`. The [Windows recorder workflow](.github/workflows/windows.yml) builds the application, runs automated tests and produces the installer and interface screenshots.

## Documentation and support

- [Windows installation, configuration and migration](Windows/README.md)
- [Advanced configuration, compatibility and tray controls](Windows/V299.md)
- [Report a bug or suggest an improvement](https://github.com/JCalvi/TVSchedulerPro/issues)
- [Build and test results](https://github.com/JCalvi/TVSchedulerPro/actions)

Copyright John Calvi 2010–2027.

## Kodi PVR integration

The independent [TV Scheduler Pro PVR client](https://github.com/JCalvi/pvr.tvschedulerpro) is developed and built separately. The Windows installer includes the authenticated PVR server API and experimental shared-tuner live streaming. Install the Kodi add-on separately. See [PVR setup and testing](Windows/PVR.md).
