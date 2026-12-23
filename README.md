# TV Scheduler Pro

TV Scheduler Pro is a Windows TV recording and scheduling application for digital television tuners. It runs as a background Windows service, with a browser-based interface and an optional Windows system tray application.

The current Windows x64 edition uses .NET 10 Native AOT and native C++ DirectShow/BDA capture components. The [Windows capture filters](Windows/README.md#windows-capture-filters) use their own CLSIDs, independent of v299. Setup registers them on every install and upgrade. The recorder is compiled to native machine code. Neither Java nor a separately installed .NET runtime is required.

<p>
  <a href="https://sourceforge.net/projects/tvschedulerpro/"><img src="docs/badges/sourceforge-community-choice.svg" width="125" alt="SourceForge Community Choice award"></a>
  <a href="https://sourceforge.net/projects/tvschedulerpro/"><img src="docs/badges/sourceforge-users-love-us.svg" width="125" alt="SourceForge Users Love Us"></a>
</p>

## Download

[**Windows x64 installer**](https://github.com/JCalvi/TVSchedulerPro/releases/latest/download/TVSchedulerPro-Setup-x64.exe) · [Manual upgrade ZIP](https://github.com/JCalvi/TVSchedulerPro/releases/latest/download/TVSchedulerPro-win-x64.zip) · [Release notes and SHA-256 checksums](https://github.com/JCalvi/TVSchedulerPro/releases/latest)

[Code signing policy](CODE_SIGNING.md) · [Privacy policy](PRIVACY.md) · [Licence and third-party notices](NOTICE.md)

New Windows releases include GitHub build attestations for the installer and ZIP. The release workflow verifies both files against the tested commit on `main` and the hashes scanned by Defender. Defender scans the installer and ZIP, then each file extracted from the ZIP individually. Each release includes `DefenderScan.jsonl` with the file path, SHA-256, UTC scan time, result, engine and security intelligence version per line. Missing results, skipped scans, changed definitions or changed hashes block publication. These file scans cannot predict every detection during execution. Branches under `checks/windows-*` run the same scans after Windows tests without publishing a release. The release tag identifies the matching source code. These packages still lack a Windows Authenticode publisher signature.

Test a recording on your hardware before relying on unattended operation.

[Development builds](https://github.com/JCalvi/TVSchedulerPro/actions/workflows/windows.yml?query=is%3Asuccess) require GitHub sign-in. The Classic-interface artifact contains browser test screenshots.

## Verify a download

With a current [GitHub CLI](https://cli.github.com/) signed in, run the command for your downloaded file in PowerShell.

```powershell
gh attestation verify .\TVSchedulerPro-Setup-x64.exe --repo JCalvi/TVSchedulerPro --signer-workflow JCalvi/TVSchedulerPro/.github/workflows/windows.yml --source-ref refs/heads/main
gh attestation verify .\TVSchedulerPro-win-x64.zip --repo JCalvi/TVSchedulerPro --signer-workflow JCalvi/TVSchedulerPro/.github/workflows/windows.yml --source-ref refs/heads/main
```

Check that the reported source commit matches the tag for the version you intended to install. Verify the manual ZIP before extracting it. Releases through v1.0.202 predate these attestations. [SHA-256 verification](CODE_SIGNING.md#verify-a-download) is also available.

## Kodi and TVSP synchronisation

The [Kodi PVR client](https://github.com/JCalvi/pvr.tvschedulerpro) and TVSP use the same recording engine. Create, edit, extend, cancel or stop one-off timers from either interface. Individual recurring occurrences can be cancelled or stopped in Kodi while TVSP manages the series rules. Completed recordings can be deleted from Kodi or TVSP, with active and open files protected. Changes are pushed over persistent connections to Kodi and the TVSP schedule and recording lists; no periodic list polling. An interrupted connection reconnects and catches up. See [PVR setup](Windows/PVR.md).

## Features

- Schedule television recordings manually or directly from the electronic programme guide (EPG).
- Now & Next listings, programme search, the Calvi guide and **Settings → Watch List**.
- Browse saved repeat keys under **EPG Sources → Repeat history → View repeat list**. Search by title or episode subtitle without exporting a file.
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

1. Download the Windows x64 installer.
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

Stop the old TV Scheduler Pro service before installation to free port 8420. For [optional LAN access](Windows/V299.md#optional-lan-access), open **Settings → Network Access**. Use the single [Web access](Windows/V299.md#web-access-groups) list to grant access by IP or subnet, for example `192.168.0.0/16 = RRR` and `192.168.1.0/24 = WWW`. Use three letters for **Schedules / Recordings / Settings**. `RRR` allows viewing and playback, `WWR` adds schedule and recording management, and `WWW` grants full administration. The most specific rule wins. Unmatched clients are blocked. Add notes using `#`, for example `100.102.111.104 = WWW # Work Laptop`.

Back up your application folder, ProgramData and recordings before upgrading. Install outside recording hours. The installer supports upgrades of an existing Windows edition; settings and recordings are retained.

Set the per-tuner RAM buffer under **Settings → General Options → Capture Settings** (50 MiB by default). Check **Schedules → Schedule Log** for [recording quality and disk timings](Windows/README.md#recording-diagnostics). The **?** beside Web access explains permissions and subnet examples.

Use **Settings → Settings Backup** to export or restore selected settings groups. Existing TV Scheduler Pro settings and recordings can also be migrated; review imported tasks, capture paths and schedules before enabling automatic recording.

For manual ZIP upgrades, migration, advanced configuration and rollback, see the [Windows installation and configuration guide](Windows/README.md).

## Building from source

Install Visual Studio 2022 with Desktop development with C++, the Windows SDK and the .NET 10 SDK. From a Developer PowerShell at the repository root:

```powershell
.\Windows\build.ps1
```

The build output is in `Windows\dist`. The [Windows recorder workflow](.github/workflows/windows.yml) builds the application, runs automated tests and produces the installer and interface screenshots.

### Repository layout

- `Windows/` — Windows recorder, integrated tray, installer, tests and current documentation.
- `tools/` — native DirectShow/BDA capture projects and their build solution.
- `scheduler/http/` — shared web interface and keyboard assets; `scheduler/data/` — station list and optional ACMA cache.

The retired Java application and standalone tray/JNI projects are not part of the current Windows build. Historical releases and sources remain available in Git history. Migration support for existing installations is retained.

### Refreshing the Australian transmitter list

The Windows build uses the checked-in station list plus the latest repository-cached ACMA workbook, if present. No ACMA network request is made during the build. The existing importer validates the workbook, which is not shipped in the installer.

Maintainers can run [Windows/Update-ACMA.ps1](Windows/Update-ACMA.ps1) on a Windows PC with Git for Windows installed and write access to this repository. It downloads the current official workbook, checks its structure and date, and pushes only a newer original ZIP into `scheduler/data/acma/`. Use `-CheckOnly` to test without uploading. Cache-only commits use `[skip ci]` so the next normal build (or a manual Windows recorder workflow dispatch) picks up the update. Git Credential Manager handles authentication; no token is embedded in the script. See [NOTICE.md](NOTICE.md) for the ACMA data licence.

## Documentation and support

- [Windows installation, configuration and migration](Windows/README.md)
- [Advanced configuration, compatibility and tray controls](Windows/V299.md)
- [Report a bug or suggest an improvement](https://github.com/JCalvi/TVSchedulerPro/issues)
- [Build and test results](https://github.com/JCalvi/TVSchedulerPro/actions)

## Project History and Recognition

TV Scheduler Pro grew out of DVB Web Scheduler. The [SourceForge project](https://sourceforge.net/projects/tvschedulerpro/) was registered on 15 February 2009. John Calvi has maintained the project since 2010. The [original releases and changelogs](https://sourceforge.net/projects/tvschedulerpro/files/TV%20Scheduler%20Pro/) document the Java edition through JC.299. Development continues here with the [native Windows x64 releases](https://github.com/JCalvi/TVSchedulerPro/releases).

- **SourceForge** recognised the project with its Community Choice award for reaching 10,000 downloads and its Users Love Us badge. [Read the user reviews](https://sourceforge.net/projects/tvschedulerpro/reviews/).
- **Independent listings** include [VideoHelp](https://www.videohelp.com/software/DVB-Web-Scheduler), which recorded over 6.2 million page views by December 2026, its [user reviews](https://www.videohelp.com/software/DVB-Web-Scheduler/reviews) and [version history](https://www.videohelp.com/software/DVB-Web-Scheduler/version-history), and [Digital Digest](https://www.digital-digest.com/software/DVB_Web_Scheduler.html).
- **Setup and support** include [IceTV’s XMLTV setup guide](https://support.icetv.com.au/hc/en-us/articles/227079247-Setting-up-IceTV-XMLTV-in-TV-Scheduler-Pro), a [2009 IceTV forum discussion](https://forum.icetv.com.au/xmltv-general/time-offset-in-epg-in-tv-scheduler-pro/), Whirlpool recommendations from [2009](https://forums.whirlpool.net.au/archive/1232015?p=52) and [2025](https://forums.whirlpool.net.au/thread/3m01j8j0#r75706488), and the [SourceForge discussions](https://sourceforge.net/p/tvschedulerpro/discussion/).

### DVB Owners forum archive

The archived forum listings from 23 April 2020 show at least 11 TV Scheduler Pro threads. Together they had 134 posts and 124,842 views. Three JC build threads started by Calvi accounted for 62,534 of those views.

| Archived discussion board | Threads | Posts | Views |
| --- | ---: | ---: | ---: |
| [WebScheduler](https://web.archive.org/web/20200423140228/http://forums.dvbowners.com/index.php?showforum=28) | 6 | 70 | 66,544 |
| [WebScheduler Development](https://web.archive.org/web/20200423140207/http://forums.dvbowners.com/index.php?showforum=24) | 3 | 41 | 38,587 |
| [Third Party DVB-t Software](https://web.archive.org/web/20200423140110/http://forums.dvbowners.com/index.php?showforum=15) | 1 | 2 | 5,384 |
| [DNTV](https://web.archive.org/web/20200423140243/http://forums.dvbowners.com/index.php?showforum=33) | 1 | 21 | 14,327 |

These figures cover threads whose titles or descriptions mention TV Scheduler Pro or TVSP. Posts include each opening message and its replies. Views can include repeat visits. The [March 2020 forum index](https://web.archive.org/web/20200310181656/http://forums.dvbowners.com/) lists 1,895 topics and 16,074 posts across both WebScheduler boards, including discussions of the predecessor software.

## Licence

Copyright (c) 2026 John Calvi, Windows edition. See [NOTICE.md](NOTICE.md) for attribution of earlier and third-party components.

TV Scheduler Pro is free software under the [GNU General Public License, version 3 or later](LICENSE) (`GPL-3.0-or-later`). This covers the project's own code, including the Windows recorder, web interface, tray and build scripts. Existing copyright and component-specific terms are preserved. See [notices and source availability](NOTICE.md).

TV Scheduler Pro comes without warranty, including any implied warranty of merchantability or fitness for a particular purpose.

## Code signing policy

[John Calvi](https://github.com/JCalvi) maintains the project and reviews external contributions. The [code signing policy](CODE_SIGNING.md) identifies who may approve signing and how to verify downloads. The [privacy policy](PRIVACY.md) describes local storage and network connections.

## Kodi PVR integration

The independent [TV Scheduler Pro PVR client](https://github.com/JCalvi/pvr.tvschedulerpro) is developed and built separately. The Windows installer includes the authenticated PVR server API and shared-tuner live streaming. Install the Kodi add-on separately. Kodi TV → Recordings discovers existing and new completed captures in the configured capture folders, including legacy files, and uses their episode NFO metadata and local artwork. TVSP pushes recording catalogue changes to Kodi over an authenticated local event stream. Local and HTTPS remote Recordings share the same Recorded Files table, sorting, catalogue metadata, theme and Show/Hide Logos control. Local browsing retains capture-folder navigation; HTTPS lists completed recordings across configured folders (including older unmanaged files) with permission-controlled browser playback, download and deletion. Remote **Play** can use an optional external FFmpeg installation for TS, TP and M2TS files. The installer and ZIP do not include FFmpeg. See [external playback setup](Windows/README.md#external-ffmpeg). It copies the first video track and converts the first audio track, when present, to stereo AAC in fragmented MP4. If the browser reports a startup decode or format error in the first five seconds, the player retries once with progressive H.264 at up to 1280 pixels wide. **Compatibility playback** selects that higher-CPU mode directly. For affected 188-byte recordings the playback pipe removes stray programme maps at 8 KiB boundaries only when their CRCs and the restored packet spacing agree. The original file and downloads are unchanged. **Try original stream** uses mpegts.js, which also handles transport streams when the helper is absent. Other file types use native browser playback. The browser still needs to decode the video. For MPEG-2 video, damaged recordings or unsupported codecs, use **Download recording** with a compatible player. Playback and original downloads require recordings read access over authenticated HTTPS. Deletion requires write access. Kodi Record creates a regular TVSP recording using those same paths. See [PVR setup and testing](Windows/PVR.md).
