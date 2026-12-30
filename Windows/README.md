# TV Scheduler Pro for Windows

Copyright (c) 2026 John Calvi. See [component notices](../NOTICE.md) for retained attribution and licences.

The Windows 10/11 x64 recorder uses .NET 10 Native AOT for scheduling, storage and the local website, with native C++ DirectShow/BDA capture components. Neither Java nor a separate .NET runtime installation is required on the recording PC. The capture components require the x64 Visual C++ runtime and a compatible BDA tuner driver.

**Keep the working installation and a backup.** Live tuner operation still requires verification. Test on a spare machine or outside recording hours. If migrating an earlier installation, stop its recorder before using the Windows service with the same tuners. Native capture logs are stored under `%ProgramData%\TV Scheduler Pro Windows\Logs`.

[Windows changelog and complete build history from Java v299](CHANGELOG.md)

## Install or upgrade

[Code signing policy](../CODE_SIGNING.md) · [Privacy policy](../PRIVACY.md) · [GPL licence](../LICENSE) · [Component notices](../NOTICE.md)

The installer is published by John Calvi and is currently not Authenticode-signed. It installs or updates an automatic Windows service, registers and verifies the dedicated TVSP Windows DirectShow filters and offers a tray shortcut for all users. The installation folder includes `LICENSE`, `NOTICE.md`, `PRIVACY.md`, `CODE_SIGNING.md` and `SOURCE.txt`.

[Download the latest installer](https://github.com/JCalvi/TVSchedulerPro/releases/latest/download/TVSchedulerPro-Setup-x64.exe) and run **TVSchedulerPro-Setup-x64.exe** as an administrator outside recording hours. It installs to `C:\Program Files\TVSP Windows`, starts the automatic **TVSPWindows** service and offers to launch the tray at sign-in. No PowerShell script is required. Back up the application and ProgramData before upgrading. Exit the former PowerShell tray and remove any shortcut you made for it. Setup can upgrade an existing service in this same folder.

During **Preparing to Install**, Setup stops the recorder service and asks the installed tray and update checker to close, including a hidden update window from build 246. It retries after about two seconds. If either remains after about ten seconds, Setup can end it, including a tray in a disconnected Windows session. This applies only to the installed executable launched with `--tray`, `--tray --startup` or `--check-updates`. Close open TVSP pickers and finish playback before upgrading. The sign-in preference is preserved.

If the service fails to stop, check **TVSPWindows** in Windows Services. If Setup lists remaining process IDs, check those IDs in Task Manager → Details and close the corresponding TVSP windows before retrying. Setup waits for all processes using the installed executable to exit before replacing files. After cancelling, verify the service is running before the next recording.

Right-click the Windows tray icon, choose **Open Main Page** and use **Copy Access Key** if prompted. The local URL defaults to [port 8420](http://localhost:8420/). Stop the old V299 service before installing because it uses the same port. Both `127.0.0.1` and `[::1]` also work. Explicit LocalPort settings are preserved. Update existing Kodi clients and XMLTV scripts to the active port. Open **Settings → Files & Paths → Network Access** on the recorder to change ports or [configure HTTPS access and client subnets](V299.md#optional-lan-access). Setup reuses existing x64 filter registrations. Avoid concurrent use of the same tuner, recording path or automated tasks. Use Windows Installed Apps for removal. Setup keeps `%ProgramData%\TV Scheduler Pro Windows`, the access key and recordings. It removes only filter registrations pointing at its own files.

**Firefox sign-in.** After you select **Connect**, TVSP opens the requested page again and keeps its query parameters. This fixes a login loop where Firefox could omit the session cookie on a reload. On older builds, if the access key form reappears after a successful sign-in, press **Ctrl+L** then **Enter** to open the address again.

### Recording protection and service recovery

Immediately before stopping a running recorder, Setup checks its live status, including for manual and silent upgrades. Setup stops the upgrade if a recording is starting, active or due within ten minutes, or if it cannot confirm recorder activity. Wait for a safe window and retry. A service already stopped can still be repaired. Manual ZIP replacement requires you to check the schedule yourself.

New installations configure Windows to restart TVSPWindows after an unexpected termination with delays of 10 seconds, 30 seconds and then five minutes. The failure count resets after 24 hours without failures. Setup adds the policy on upgrade only where no failure actions are configured. Check **Services → TV Scheduler Pro Windows → Recovery**. Normal service stops do not trigger recovery. Windows cannot restart a removed service or a quarantined executable.

## Tray menu and updates

Right-click the Windows tray icon and choose **Check for Updates…**. The tray checks the latest stable GitHub release only on request. It shows the installed and available versions, release notes and, when available, the changes since the previous release. There is no background polling. Close the window to leave the installation unchanged.

Choose **Download and Install** to download the x64 installer. TVSP checks the recorder before offering installation and again before opening Setup. It blocks installation if the recorder cannot be reached, a capture is starting or running, or the next recording is due within ten minutes. Finish playback and complete Setup promptly between recordings. Windows may ask for administrator approval or display a SmartScreen warning. Setup runs interactively and retains the recorder profile. ZIP installations can continue to use the [manual upgrade procedure](#manual-zip-upgrade).

The updater checks the file size, GitHub asset digest and SHA256SUMS.txt. It uses Sigstore to verify the signed installer digest and the GitHub Actions identity for this repository's Windows workflow on main at the release commit. It rechecks the staged file and Windows version resource before launching Setup. A failed check stops installation. No GitHub login or separate command-line tools are required. If GitHub rate limits the request or verification fails, try again later or use the [release page](https://github.com/JCalvi/TVSchedulerPro/releases/latest).

Use **Default Action** to choose Show Status, Open Main Page, Open EPG Page, Schedules or System Settings. **Double Click** controls whether the chosen action needs one or two clicks. Existing EPG preferences are retained. Keyboard Interface and Services remain on the main menu.

## Remove an installer-based installation

Wait until recordings finish. Uninstall uses the same tray and updater shutdown checks as an upgrade. In Windows **Settings → Apps → Installed apps** (Apps & features on Windows 10), choose **TV Scheduler Pro Windows → Uninstall**. Setup stops and removes its service and unregisters filters belonging to that installation. It retains the recorder profile in `%ProgramData%\TV Scheduler Pro Windows` and recordings. Keep these for reinstallation or remove them separately after checking backups.

## Windows capture filters

The installer registers and verifies these x64 classes on every install and upgrade. The Windows capture helpers also load the matching filters directly from their own directory, so missing global TVSP registrations cannot interrupt recording or Kodi live TV. Windows BDA drivers and system DirectShow components are still required. Setup leaves the v299 class IDs untouched.

| Filter | Windows CLSID |
| --- | --- |
| FileWriter | `{04CBCC68-DD26-4005-92CD-E73817624836}` |
| TSMemoryShare source | `{5C1EE80D-0C99-45D2-9C26-ECDD6F9CD5A7}` |
| TSMemoryShare sink | `{E517C41B-DD4A-4546-A835-69E49FB0828D}` |

To test the installed filters without starting a recording, run both commands in PowerShell. A successful check prints `0x00000000`. These checks do not tune a channel.

```powershell
& "$env:ProgramFiles\TVSP Windows\win\StreamProducer.exe" -check-filters
& "$env:ProgramFiles\TVSP Windows\win\StreamConsumer.exe" -check-filters
```

## Manual ZIP upgrade

Download [TVSchedulerPro-win-x64.zip](https://github.com/JCalvi/TVSchedulerPro/releases/latest/download/TVSchedulerPro-win-x64.zip) from the latest release.

For an existing TVSPWindows service, wait until recording finishes, then stop **TV Scheduler Pro Windows** in Services. Back up the existing application folder and the data in `%ProgramData%\TV Scheduler Pro Windows`. For the first upgrade from a build with loose DLLs or a separate `Runtime` folder, rename the old installation directory (for example to `TVSP Windows.old`) and create a new directory at the original path. Extract the ZIP contents directly there. Copy any custom keyboard themes from the backup if needed. Use the installer for the first move to the dedicated Windows filter IDs. A ZIP copy alone does not register new COM classes. Keep the old folder for rollback until you have tested a recording. Start the service and open [TV Scheduler Pro](http://localhost:8420/). The original key remains valid. Do not rerun install.ps1 for this upgrade.

**Choosing recording folders**

Open Paths and Names Settings and choose Add Path. Click a drive and folder in the page, type a local path, or click Browse to use the native Windows dialog with the tray running. Select Add Path to save. The Windows service cannot display a dialog on your desktop directly. Launch **TV Scheduler Pro Windows** from Start or run `.\TVSchedulerPro.exe --tray` from the installation folder. The tray discovers the service port automatically. See [tray and sleep controls](V299.md#optional-tray). Choose a local folder accessible to the recording service. The picker skips junctions and symbolic links.

The Windows build compiles the recorder to x64 machine code using .NET 10 Native AOT. Managed EventSource and HTTP Activity propagation tracing are disabled to reduce executable size; recorder diagnostics, stack traces and browser event streams remain available. It uses Windows MSXML 6 for the XSL themes and the Windows Task Scheduler API for registered tasks. The package root contains **TVSchedulerPro.exe**, **install.ps1**, **Classic** (web interface) and **win** (native capture tools and filters). Settings and recordings stay in their existing locations. Test any custom themes and scheduled tasks on the recording PC before unattended use.

Home shows active captures, the next schedules and free space. **Schedules → Add New** opens the calendar. **Guide** opens the selected guide layout and **Settings** opens the system options. [Now & Next](http://localhost:8420/servlet/EpgDataRes?action=now) shows the current and following programmes for each configured channel. Click a title to open its details and recording options. Listings refresh every 30 seconds while visible.

Choose **Classic Light**, **Classic Blue**, **Classic Dark**, **Modern Light**, **Modern Blue** or **Modern Dark** in the top bar. **Modern Light** is the default in a fresh browser. The original Daylight, Blue, Midnight and Modern preferences map to Classic Light, Classic Blue, Classic Dark and Modern Light respectively. All three Modern themes share outline icons. **Compact** controls density independently. Each storage bar shows the proportion of space available. Hover over the free-space figure for the exact MB count. Existing theme selections are retained. The browser remembers these choices separately for each recorder address. The keyboard interface keeps its own themes.

 Use **Schedules → Add New** to schedule a recording or choose **Record now** in the manual timer form. To create a fixed number of daily or weekly recordings, enter Occurrences; leave it blank for unlimited repeats. When another pending recording occupies the same channel and programme start, the recurring timer skips that slot and continues at the next available occurrence with both recording buffers retained. Classic pages use a session cookie that expires when the service restarts.

## Windows Firewall

On the recorder, open **Settings → Files & Paths → Network Access**, enable HTTPS, select the recorder addresses and optionally tick **Automatically manage Windows Firewall rule**. Leave the client subnet blank for Windows local subnets or enter a single IPv4 network such as `192.168.1.0/24`. Save and restart **TVSPWindows** between recordings. Check the startup result on the same page.

The rule covers inbound TCP for TVSchedulerPro.exe on the selected HTTPS addresses and port, on the Private profile only. Existing and new installations default to manual management. Review any separate rules as they can still grant access. The access key and [Web access permissions](V299.md#web-access-groups) remain required.

## External FFmpeg

On iPad and iPhone, assisted **Play** starts in compatibility mode. The recorder converts video to progressive H.264 and audio to AAC using the same external FFmpeg. This uses more recorder CPU. If Safari blocks autoplay, tap Play in the video controls. Seeking is limited to buffered video. No separate mobile player installation is required.

Install Windows x64 FFmpeg with AAC and libx264 support on the recorder for assisted browser playback. FFmpeg is separate from TV Scheduler Pro. For shared builds, keep the supplied DLLs with the executable. Release and nightly version strings are supported.

1. On the recorder, open **Settings → Files & Paths → Remote Playback** using localhost.
2. Select **Browse** to choose `ffmpeg.exe` using the Windows tray app, or paste its full path. The recorder checks the version when the page opens and after browsing. Use **Check version** after typing a path.
3. Submit the form. A changed path must return a valid `ffmpeg -version` banner within five seconds. A failed check keeps the previous setting. The version check does not test individual encoders.
4. To restore automatic detection, clear the field and submit. A saved path takes priority over `TVSP_FFMPEG`, followed by `%ProgramFiles%\FFmpeg\bin\ffmpeg.exe` when neither is set.

Use a fixed local drive. The picker and version check are local only, even for HTTPS administrators. This machine-specific path is excluded from settings ZIP imports and exports.

- **OneDrive or your Windows profile** — Browse to the actual executable, or enter a local junction such as `C:\Command` that points into the profile, followed by the rest of the executable path. In OneDrive, select **Always keep on this device** for the FFmpeg folder including its DLLs. Start the TV Scheduler Pro tray app normally in the account that owns the profile. The tray runs both the version check and playback as that user. Do not run the tray as administrator. Locking the screen is fine. Signing out or closing the tray makes this helper unavailable and new playback requests fall back to the browser player. The local updater can replace the files between playback sessions.
- **Unattended recorder** — Use an administrator-protected installation under Program Files for playback without a logged-in user. Outside profiles the service retains its ownership and write-permission checks for custom locations.

The recorder verifies recording permissions and the file revision before sending media through private Windows pipes. The tray receives the selected FFmpeg path, a fixed operation and media bytes. The service never launches the profile copy as LocalSystem.

For existing administrator-managed installations, the environment override remains supported. With the GUI field blank, run this in elevated PowerShell with the actual executable path.

```powershell
[Environment]::SetEnvironmentVariable('TVSP_FFMPEG', 'D:\Tools\FFmpeg\bin\ffmpeg.exe', 'Machine')
```

The service checks the setting on each new playback request. Use a local folder that ordinary users cannot modify. The service does not search PATH or network shares. To restore the Program Files default, clear the GUI field and remove the machine variable. Without an external executable, the browser uses mpegts.js and may reject broadcast audio. Download remains available.

The installer removes the old private Build 236 files in `win\ffmpeg` during an upgrade. For a manual ZIP upgrade, start with a clean programme directory. CI installs FFmpeg separately for playback tests only.

## Local build (optional)

The Windows, Kodi backend and size benchmark workflows use the Windows Server 2025 runner. The recorder build selects Visual Studio 2026 (18.x) with `vswhere` and uses its MSBuild and x64 C++ tools, including for helper-only builds.

Use a VS 2026 Developer PowerShell with Desktop development with C++, v145, Windows SDK and the .NET 10 SDK. Run the following from the repository root in PowerShell.

```powershell
.\Windows\build.ps1
```

This runs the managed tests, publishes for win-x64, builds BaseClasses and six native targets, then exercises discovery, scan, graph start and named-event shutdown using the C++ test modes. Those modes do not record live TV. The complete output is Windows\dist. The Windows recorder workflow runs the same script on branch pushes.

### Shared native sources

The six projects in `tools/_buildall/Tools.sln` compile shared files directly from `tools/common/`. No additional DLL is required. Edit the common source once and rebuild all its consumers with `.\Windows\build.ps1 -HelpersOnly` from the repository root.

| Shared files | Projects |
| --- | --- |
| `version.h` | All six tools |
| `version.rc` | All six tools |
| `RegStore.cpp` and `RegStore.h` | FileWriter, StreamProducer, StreamConsumer, TSMemoryShare |
| `watcher.cpp`, `watcher.h` and `verInfo.h` | StreamProducer, StreamConsumer |
| `CProgramInfo.h` and `MediaFormats.h` | StreamConsumer, scan |
| `CrashDump.h` | StreamProducer, StreamConsumer, scan |
| `log.h` | StreamProducer, scan |

Each project imports `Native.props` after its configuration settings. Project headers take precedence over shared headers. StreamConsumer needs its own extended `log.h`, and scan and StreamConsumer use different `CStreamInfo.h` files. All six EXE and AX files use the same Windows version resource with individual descriptions and filenames. The build passes the recorder build number to C++ and the resource compiler. It checks the numeric and displayed versions, names, copyright and descriptions before packaging. Local builds default to 1.0.0.0.

Update both the project and its Visual Studio filters when changing shared inputs. The build checks the references, detects local copies and checks version metadata in each compiled helper. Visual Studio resource caches (`*.aps`) and per-user settings (`*.vcxproj.user`) are ignored.

## First test on a PC already using x64 TV Scheduler Pro

1. Stop the original recorder outside recording hours. Its x64 registrations can remain in place.
2. Copy the **contents** of dist to a new folder named C:\Program Files\TVSP Windows. Use elevated 64-bit PowerShell for installation.

```powershell
Set-Location 'C:\Program Files\TVSP Windows'
.\install.ps1
Get-Content "$env:ProgramData\TV Scheduler Pro Windows\access.txt"
```

To record to an existing local folder, append `-RecordingFolder 'D:\TV'` to the installation command. Give SYSTEM write access and grant the playback account read access.

The script registers the bundled x64 filters under the Windows edition's class IDs. The script creates an automatic LocalSystem service called TVSPWindows. It requires a new data directory and restricts it to administrators and SYSTEM. The default recordings folder inherits those permissions.

3. Visit [the local recorder](http://localhost:8420/) on the recorder PC. Enter the access key. The default listener is local. See [V299 compatibility and optional features](V299.md).
4. For individual .sof files, choose **Settings → Settings Backup → Import individual legacy files**. For a settings ZIP, use the **Settings Backup → Load Settings** form. Under Settings, find and select tuners in Device Selection or import a copy of the original sof\CaptureDevices.sof. Only currently detected IDs are selected. Import xml\Channels.xml from the original %ProgramData%\TV Scheduler Pro directory, or choose **Scan a specific frequency** in Channel Scan to enter a frequency in kHz and bandwidth in MHz. A matching channel name replaces its tuning details. Scanning can delay recording starts, so avoid scanning near scheduled recordings.
5. Record a short test on one channel. Check playback and duration in %ProgramData%\TV Scheduler Pro Windows\Recordings. Test concurrent channels on one frequency, then different frequencies. Check stop, disk space, restart, conflicts and wake from sleep. Enable wake timers in Windows power settings if supported.
6. Import uncompressed XMLTV and map differing IDs. The service checks the new guide.xml every minute for replacements. Use atomic file replacement when updating externally. Auto-Add uses prioritised match lists. A scan with usable listings reconciles future waiting Auto-Add timers. Cancelling a timer prevents that occurrence being added again automatically. Existing schedule files without a cancellation history (or with a null history) are upgraded to an empty history automatically; channels, timers and Auto-Add rules are preserved.
7. Import a copy of sof\Times.sof only once ready to record. Pending, running and restart entries with time remaining become individual timers. Missing channels are reported. Check dates and durations before relying on them. The bounded reader handles a subset of the legacy serialization format and has only a synthetic fixture. It never executes serialized classes. Review repeat patterns and restore Match Lists and Auto-Add together.

## Recording starts and power management

The scheduler reserves a tuner per frequency while starting a recording. Other frequencies can start on free tuners in parallel. Recordings on the same frequency wait for the producer and then share it. Startup requests have a 70-second cancellation deadline. Guide scans and live TV respect those reservations. Failures are logged per recording. When wake timers are enabled, retries inside the recording window use the configured wake lead, or the retry time itself when the lead has already passed.

In **Settings → Tasks → Edit Tasks**, tick **Power management task** for custom sleep or shutdown actions. TVSP waits while a recording is due or active and while remote web playback is active, including the 90-second grace period. The queue rechecks every two seconds and respects the configured schedule gap. Tasks already running and actions launched outside TVSP are unaffected.

For older settings, the exact name or command Hibernate, Sleep, Suspend, Standby, Shutdown, Power Off, Reboot or Restart enables this option by default, ignoring case. Save the checkbox to override that default. Imported tasks remain disabled until reviewed.

## Optional reliability audit

Run [Stage 4 reliability audit](https://github.com/JCalvi/TVSchedulerPro/actions/workflows/reliability.yml) manually after changes to recording, storage or power handling. It does not run on normal builds or publish a release. See the [audit guide](../reliability/README.md) for durations, reports, limits and the separate HTPC checklist.

## Schedule recovery

The service keeps its profile in `%ProgramData%\TV Scheduler Pro Windows`. Each saved change rotates the previous profile into `schedule.json.bak` and the older copy into `schedule.json.bak2`. A healthy startup leaves the profile untouched unless interrupted jobs need resetting or other changes are saved. The separate `schedule.json.before-restore` copy remains available after a manual settings restore.

If the main file is missing or fails the startup structure checks, TVSP tries the backups in order. It retains damaged files with a unique `.corrupt-` suffix when recovering. Check **Settings → System & Preferences → System Info** during that service session or Windows Application log event **1102**. Verify recent schedules, channels and settings because a backup can predate your last edits.

If no usable copy remains in an existing profile, startup fails without resetting the profile. Stop the service, preserve the entire data directory and restore a known good `schedule.json` from your independent backup before restarting. For access or disk errors, correct the underlying issue first. Keep the backup files protected like the original profile.

## Settings and upgrades

Use **Settings → Settings Backup** to download a Windows ZIP or select groups from a Windows or legacy settings ZIP. Selected groups replace their current contents. Missing groups stay unchanged. Wait until captures finish first. Keep a separate backup. A successful restore preserves the previous settings in `schedule.json.before-restore` beside `schedule.json`. To undo, stop the service, save a copy of the current data, copy the former over the latter and restart. The access key lives in `access.txt`, so back it up separately as well.

Windows protects passwords and backup authentication with the service account's local Windows keys. Restore the login only on the same installation. Imported legacy authentication rules apply to HTTPS clients. The Windows key stays in effect. After importing legacy or foreign settings, review timers, tasks, paths, guide downloads, automatic deletion and email before enabling them. Imported task commands are disabled. In Windows Task Scheduler create approved tasks under the **\TVSP** folder, then enter just the task name on Edit Task. Approved executable aliases support capture placeholders. See [V299.md](V299.md).

The desktop guide always uses Calvi. Older guide layout preferences are ignored, including those from restored settings. Open **Settings → System & Preferences → Theme & Appearance** and choose **Classic** (the original Calvi keyboard layout, still the default) or **Estuary**. Apply Settings, then choose **Show Theme Interface**. Browser agent mappings take priority over the keyboard default. For Estuary channel logos, enter the local Windows folder on the recorder in **Channel logo folder** or use **Browse Folder** with the tray app running. The same folder can be shared with Kodi. Use the TVSP channel name, e.g. `9 Gem.png` or `Fox Cricket +.png`. TVSP looks in that folder for PNG, JPG, JPEG and WebP in that order (up to 4 MiB each). Use a normal folder without junctions or links. Apply Settings and reopen the KB home to see changes. Missing or unreadable images leave the channel name visible. Clear the folder setting for text only.

With a folder configured, use **Show Logos** or **Hide Logos** on Home (Now Running and Next Schedule), Guide, Now & Next, Schedules, Channel Mapping and Channel Settings. Each view starts with logos off and remembers its choice separately in the current browser. The Guide puts logos above channel names. The other lists keep them beside the TVSP name. These switches do not change Estuary. Authorised LAN browsers can display channel logos without access to the folder path.

In Estuary, use Up and Down in the sidebar, Right to browse current programmes and Enter for details. The left button returns to Home for a programme opened from Now on TV, or to EPG for one opened from the guide. Left from the first column or Escape returns to the sidebar. [Open the keyboard interface](http://localhost:8420/servlet/ApplyTransformRes?xml=null&xsl=kb-root). Use arrows and Enter to navigate, and Escape or Home to go back. The guide starts with a day selector. Page Up and Page Down change the displayed time range. In both themes, press Enter on the name field in Program Search or Manual Schedule to open the on-screen keyboard. Choose OK to keep the text or press Escape or Home to discard the edit. Search advances to Search Type after OK. Manual Schedule keeps the name selected. Use Up and Down to select a field and Left and Right to change its value.

Classic and Estuary share the form controls in `themes/calvi/javascript/kbshared.js`. The page scripts map those controls to the search, schedule and auto-add fields. Menu actions that need confirmation open a separate screen with Cancel selected. Only Confirm submits the change.

The local and remote Recorded Files pages share the same table, themes, channel logo control and sorting by modification date (newest first) or name, in either direction. The browser remembers your choice. Local browsing retains folder navigation and task actions; HTTPS lists completed recordings across configured folders and shows playback, download and delete icons according to recordings permissions. In EPG Sources, use Browse File or Browse Folder with the Windows tray running and select Submit to save. XMLTV accepts uncompressed files, a local folder of .xml and .xmltv files or a direct HTTP(S) URL. Use HTTPS for credentials. SMTP supports STARTTLS and unauthenticated plain SMTP. Blank password fields keep the saved password for an unchanged account and server.

With **Capture Finished** notifications enabled, successful recordings send an email with the subject **TV Scheduler Pro - Capture Finished**. The body shows the programme title and full recording filename on separate labelled lines.

Recording paths must be existing local folders writable by the service. The default recordings directory is created on first use. File patterns support the tokens on the Capture Paths page, subfolders, V299 title punctuation and the buffered local start time. A duplicate gets -1, -2 and so on before the extension. Only files recorded with Auto Deletable enabled are eligible for automatic cleanup. Delete To Free Space can remove eligible files before expiry. Choose Keep in the auto-delete list to protect a file. The classic file view also supports confirmed deletion and enabled tasks on existing media files in configured capture folders. Newly discovered files are excluded from automated cleanup. Active recordings have playback only.

## General Options

Use **?** beside a field to open its help. Keyboard users can press Tab to focus the button, then Enter or Space to open help without submitting the form.

**Desktop icon skins** use the `classic/` and `modern/` folders under `Windows/Blue/images/`. Each serves its light, blue and dark variants. Match the filename stem and case, for example `classic/add.svg` pairs with `modern/add.svg` and both folders contain `scan.svg`. Actions with identical artwork share a file within each theme. For example, Modern uses `export.svg` for both Export and Settings Backup. Classic uses `RunTask.svg` for the Tasks heading. Modern alone uses `clock.svg` for the Wake timer.

Both skins use SVG icons. Classic has 55 vector icons, including the 45 formerly shipped as PNGs. Preserve the square view boxes, transparent backgrounds and dimensional shading in Classic. Use `#223349` for Modern SVG strokes and solid details. The theme paints selected navigation icons, primary actions and dark-background icons white. The logo toggle uses a CSS mask to follow the button text colour. Check the mappings in `css/blue.css` (Classic) and `css/modern.css` before editing shared artwork. To change just one action, give it distinct artwork and point its selector at the new file. The Classic logo is `/images/classic/logo.svg`. Modern uses `/images/tvsp.svg`. The original `/images/logo.png` address serves the Classic SVG. Shared templates and Modern CSS selectors still use flat URLs such as `/images/add.png`. The server returns `/images/classic/add.svg` with the SVG content type for both that URL and the cached `/images/classic/add.png` URL. Back up custom artwork before upgrading and apply customisations to the SVGs.

Settings pairs Devices and Channels with Tasks, EPG Lists with EPG Data Sources, and Files & Paths with System & Preferences. The System & Preferences links are General Options, Email Notifications, Theme & Appearance, Settings Backup and System Info. The processor icon marks System & Preferences, the sliders open General Options and the palette opens Theme & Appearance. Under Files & Paths, Remote Playback uses a TV with a wireless signal in Classic and a cast symbol in Modern. Classic Light, Blue and Dark use shaded icons throughout Settings and on the Show Logos and Hide Logos button. Remote Playback settings are only available on the recorder. The Submit button on that page saves just the FFmpeg path.

In programme details, open Match List Matches and select **Back** to return to the same programme. Your original guide or Now & Next page stays open. On Schedules, expand **Archive and retention** for Schedule Autodelete help at the top right and **View Archive** at the bottom right.

General Options groups the original capture, schedule, guide, file browser, server and security preferences. A job can override the channel capture type. Choose AutoSelect for both to use the global default. Failed starts retry after the selected timeout while the recording window remains open. Metadata paths accept `none`, `same` or a local directory. Existing metadata files are preserved. For an episode NFO beside each recording set **Capture Episode NFO Details Path** to `same`. TV show metadata is one `tvshow.nfo` per output directory, so only enable it for folders that hold a single series. An [optional example](examples/tvshow.nfo) is provided for manual Kodi library setup; the recorder generates metadata itself. Artwork references point to local files. Use **Refresh NFO artwork** to update existing episode references.

End Buffer EPG Addition adds minutes per full hour to the standard end buffer. Existing Windows-only EPG padding stays in effect until the end settings are changed. The overlap setting controls auto-add when several frequencies need tuners at the same time. Inexact guide matching compares title prefixes on the same channel within the configured time and duration tolerances.

Play Now asks the Windows tray to open the original file with the default app for that extension. The signed-in user needs read access to the recording folder. Keyboard LED control is optional and depends on the keyboard driver. Remote administration requires explicit **full** permission in [Web access](V299.md#web-access-groups). Optional username and password checks supplement the access key. Authentication Settings in the backup controls restoration of those credentials. The security check uses a short arithmetic question on the classic protected forms. Access logging writes request paths without query strings to `access.log` in the data folder.

## Limits and rollback

The Windows service provides the redesigned browser interface and separate keyboard themes. Some older settings and workflows differ. The Windows properties page exposes supported scheduler options. See [V299.md](V299.md) for differences and testing status. Archive and history cleanup only affect schedule records. Classic timers support daily, weekly, monthly and weekday repeats. Named matches can also use imported text, time, day and programme flags. Overloaded tuners cause a conflict until capacity returns, so recordings can start late. A failed capture process is retried after five seconds if the recording window permits. Interrupted recordings resume to a separate file. The native tools retain their original ANSI path restrictions.

For a manual ZIP installation, to return to the original service after using existing filters, run the following in elevated PowerShell and restart the original service. The new data and recordings stay in place.

```powershell
Stop-Service TVSPWindows
sc.exe delete TVSPWindows
```

If you registered the packaged filters over existing ones, re-register the original x64 FileWriter.ax and TSMemoryShare.ax with 64-bit regsvr32 before restarting the old service. Keep both binaries in place until their registrations have been restored.

### Automatic external XMLTV updates

In **Settings → EPG Sources**, choose **+ File or folder** and browse to your downloader's local file or a dedicated directory of .xml and .xmltv files. Select **Automatically reload XMLTV and run Auto-Add** and submit. The service checks once a minute. When it detects a change it waits five seconds and checks the source is stable before importing. It compares the merged XML with the guide cache to avoid duplicate scans and reports after identical downloads. A watched source replaces the daily import schedule, does not invoke the pre-load task and does not wake a sleeping computer. Files changed while asleep are checked on resume. Keep the downloader scheduled separately and remove its web call.

In **Email Notifications**, select **Email on XMLTV update** for the Auto-Add summary. This takes precedence over the general EPG Data Loaded notification on a watched update. The previous guide stays available if parsing fails or no current or upcoming programmes match configured channels. Check the EPG Data Report for errors. The Windows service must have read access. For best results download to a .part file and rename it when complete.

## Kodi PVR integration

The standard Windows build includes the PVR backend API. See [PVR.md](PVR.md) for setup and validation of live streaming. The Kodi recording catalogue uses the configured capture folders and existing episode NFO files; it never imports legacy files into automatic deletion management. The local and remote Recordings pages use a background index of the same capture folders as Kodi, including older unmanaged recordings. The web list does not open every recording to test sharing permissions. An externally locked file can appear in the list. Streaming, downloading and deleting still require live file checks. Kodi keeps its stricter discovery checks.

At service start and after recording changes, the service refreshes the web index and notifies open pages. Local filenames are available while programme details load. Classic and Estuary keyboard lists read the same background index and render only the requested page. Opening the list does not probe the video files or read sidecar metadata. File actions still use the stricter catalogue. The keyboard page reports Server-Timing and logs requests over one second as event 1101. Keyboard and remote users may briefly see “Loading recordings…” on a cold start. Parsed NFO and XML fields are cached in `recordings-v1.cache` beside `schedule.json` across restarts and upgrades. The cache holds recording metadata and should be kept private. It is disposable. A missing or unreadable cache is rebuilt from the configured folders. The service checks sidecar paths, sizes, creation and modification times before reuse. If files are edited offline with all of those values preserved, remove the cache with the service stopped to force a rebuild.

Remote **Play** can use an optional external FFmpeg installation for TS, TP and M2TS files. The installer and ZIP do not include FFmpeg. It copies the first video track and converts the first audio track, when present, to stereo AAC in fragmented MP4. If the browser reports a startup decode or format error in the first five seconds, the player retries once with progressive H.264 at up to 1280 pixels wide. **Compatibility playback** selects that higher-CPU mode directly. For affected 188-byte recordings the playback pipe removes stray programme maps at 8 KiB boundaries only when their CRCs and the restored packet spacing agree. The original file and downloads are unchanged. **Try original stream** uses mpegts.js, which also handles transport streams when the helper is absent. Other file types use native browser playback. The service feeds a verified file handle into a separate process over pipes. It permits four simultaneous conversions, stops on disconnect and writes no converted file to disk. Seeking is limited to buffered media. The browser still needs to decode the video. For MPEG-2 video, damaged recordings or unsupported codecs, use **Download recording** with a compatible player. Playback and original downloads require recordings read access over authenticated HTTPS. Deletion requires write access. The desktop and remote recordings pages show available channel and duration information, episode subtitles and descriptions; Show/Hide Logos uses the configured channel logo folder. TVSP pushes recording and timer changes to Kodi and the TVSP schedule and recording lists over persistent event streams without periodic list refresh polling. Stop and edit one-off timers or extend active captures from either interface. Kodi can cancel or stop recurring occurrences without removing the series rule. Deleted Auto-Add occurrences remain suppressed, and a partial capture stopped before the programme end does not mark an episode as recorded. The desktop, keyboard, remote and Kodi recording deletion paths share validation and exclusive access checks; explicit legacy deletions do not grant automatic retention ownership. The native Kodi client is maintained at https://github.com/JCalvi/pvr.tvschedulerpro.

## EPG Sources

Reference programmes such as `^Midday Report$::1200::ABC1` compare local starts on mapped EPG channels within the look-ahead period. A majority of eligible matches must agree on a correction per source. Channel pairs such as `Seven::Seven HD` copy only complete, unoccupied slots after merging. Separate entries with `;;`. Either rule enables processing for single-file inputs. Leave both blank to disable them.

Set **Days to keep including today** to 0 to exclude programmes already underway or 1 to keep listings from midnight today. Older configurations with removal of earlier starts enabled use 0.

The optional **After loading** task starts after a successful guide reload and Auto-Add, including changed watched files. Previews and unchanged watched files skip it. **Edit channel map** can read a disabled local guide without enabling it.

Use **Settings → EPG Sources** for the entire guide. Add local files, folders, broadcast and web feeds in priority order. A single local source can be imported unchanged when there are no additional mappings or output files. Use **Updates** for a daily load and pre-load task, or watch local inputs for changes. Keep destinations outside watched sources. Scheduled or manual reloads update the live guide and run Auto-Add. **Preview merged guide** and **Download XMLTV** leave the current guide untouched. The previous setup link redirects here. On upgrade, review the source list before saving.

**Scan broadcast guide** reads the DVB event information from a spare tuner, once per frequency and bandwidth, for up to 30 seconds of reception per multiplex. During a manual broadcast scan, the progress bar counts completed frequencies and shows the current frequency and elapsed time. Each left-hand TVSP channel selects the physical service. The right-hand EPG data channel is the shared merge key and exported XMLTV ID. For example, ABC HD can supply ABC High Def Melbourne alongside an external provider using that name. TVSP maps the merged result back to ABC HD for recording. A SafeXMLTV reload attempts a scan automatically when broadcast is in the list. Scheduled recordings take priority. An existing usable broadcast cache can supply listings if the tuner is unavailable.

1. Expand **Import configuration** and select a SafeXMLTV 11.5 config.xml and choose **Preview import**, or add sources manually. Preview replaces the unsaved form only.
2. Check source order and merge settings. Use the arrows to reorder sources. Use **Add source** and select the input type. Each broadcast row can use a different method and priority. All broadcast rows share one scan and cache. The tick and stop icons toggle inclusion in updates after **Save configuration**. **Run Now** opens a preview of one saved, enabled source without changing the live guide, Auto-Add or destinations. For upload-only feeds, choose a file in the preview. When CAPTCHA is enabled, confirm downloads or scans in the preview. Expand **Channel mapping** for an external source to attach its channelmap.xml. A renamed or removed source loses its saved map on save.
3. Review **Guide processing** and the two repeat and credits checkboxes. **Advanced settings** contains signed adjustments in minutes, duration limits, gap and overlap repair, and optional time correction. Legacy XML paths, encoding, validation, logging, rollover, computer filters and output tags are ignored when importing and removed when saving older profiles. The setup preview leaves the live guide unchanged.
   Under **Repeat history**, choose a repeatlist.txt to replace history, or select legacy capture XML files to add episodes. Capture imports use epg_title and epg_subtitle, ignore missing subtitles, and deduplicate joined episodes. **Recording XML folder** scans your chosen directory and subfolders in the browser, skipping unrelated, unreadable and oversized files (over 1 MB each). Only unique episode keys are submitted on save. **View repeat list** opens the saved title and episode subtitle keys, 100 entries at a time. Search either column without regard to case, spaces, full stops, hyphens or underscores. The list is read-only and shows the stored matching keys, which can differ from the original programme names. Save imports before viewing them. **Export repeatlist.txt** saves the current history. Individual file selection accepts up to 500 files and 16 MB per batch.
4. Choose **Save configuration**. Discard changes returns to the last saved profile. The recorder saves safexmltv.xml in its data directory. Back up this file separately. No imported paths are opened and no scripts are executed.

The preview accepts up to 64 sources, 1 MB per XML upload and 4 MB for history. Source names link maps to sources. The profile is local to the recorder and should be treated as private.

### Downloads and mapping

New configurations start with **EPG from Broadcast** and **XMLTV.net**. EPGScan directories become one broadcast source using the first enabled entry's settings. Select all broadcast XMLTV files together to replace the collection (up to 64 files, 64 MB combined). Reload old per-network files once after upgrading. Use **+ Web** or **+ File or folder** and the arrows to set priority, highest first. Save to persist this order. With cache days above zero, open **Preview merged guide** to see totals, skipped feeds and the winning source for each programme. **Download XMLTV** rebuilds the guide from the current cache. No live listings are changed.

Listings compete by tuned channel and rounded start. TVSP match list hits win against non-hits. SubTitle compares subtitle length then description length. Description prefers longer descriptions. Match only inserts hits. Empty fills vacant slots or takes an exclusive match. Ties keep the higher priority source. The merge applies date and duration limits, exclusions, per-programme pre/post XML replacements, title case, repeat marking and small gap and overlap repair. Unresolved overlaps prefer match hits and then source priority. Overrunner adjustments and automatic history pruning remain inactive.

Under each source's options enter a public HTTP or HTTPS XMLTV address without credentials. The Melbourne xmltv.net entry defaults to the provider's Melbourne URL. Save configuration and open **Downloads and mapping**. Choose a source and click **Open source**. Click **Download XMLTV**, or choose **Load file** for an existing XMLTV or gzip file, including EPGScan output. Without a URL, use a file. Zero attempts disables refresh. Downloads use up to five attempts and the source timeout (zero disables the timeout, otherwise at most 24 hours per attempt). Use public feeds only. Addresses are stored in the local profile.

Each external source has its own ID-to-EPG-name map. Import channelmap.xml in configuration or enter shared EPG names here. For example, Melbourne ABC service 565 and XMLTV.net 431738auepg.com.au can both map to ABC HD. Broadcast uses the TVSP service ID automatically. Unknown or ambiguous services are skipped and listed. For external sources type a name and click **Save channel map**. A blank entry skips that ID. Existing TVSP channel mappings resolve EPG names to tuned channels, with an exact tuned name as fallback. Unmatched entries are shown for correction. This page never edits the live mappings.

Titles use Title Case. Times use XMLTV timestamps converted to recorder local time with the first non-zero adjustment in channel, source, then global order. The preview shows the next 25 matched listings. Files are limited to 64 MB before and after gzip decompression. The last valid file for each location, source and address is retained in SafeXMLTV-cache. A failed refresh can reuse it within the configured cache days if it still meets the minimum programme count and has current or future listings. Zero cache days disables caching. Use **Clear cache** to delete the current copy. Save changes on each mapping page before navigating away.

### Sources and destinations

Under **Sources**, add a row per file. Name each input, choose **File or folder** and browse to a local .xml or .xmltv file. Reorder inputs using the arrows. Without a map, file inputs use existing TVSP channel IDs or display names. Explicit mappings limit the feed to those channels.

Under **Destinations**, add zero or more full local XMLTV filenames. An EPG reload reads all inputs before writing the finished XMLTV to each destination. Select **Replace existing XMLTV** to update an existing guide, including a source file, or to refresh an output repeatedly. Each file is staged before replacement. Different output files may commit separately. Use a separate destination to avoid feeding merged results back into future runs. Preview, download, standalone file processing and saving settings never write these destinations.

Native tuner logs and crash dumps are stored in `%ProgramData%\TV Scheduler Pro Windows\Logs`. Stream buffer temporary files use `SBETemp` under the same Windows data root.

## Windows artwork

**Remote playback and sleep.** While a recording plays in the authenticated remote web player, TVSP keeps Windows awake and resets the tray's Force Sleep countdown for both Sleep (S3) and Hibernate (S4). This works with buffered playback, including iPhone and iPad, and does not require Power Override. The service requests system availability without keeping the display on. Browsing and downloading do not renew it.

The player reports playback when it starts and about every 15 seconds while the video advances. After 90 seconds without a report from any viewer (pause, end, disconnection or closed page), the request expires and the normal 15-minute Force Sleep countdown can start again. A suspended browser or lost connection can also stop reports. Manual Windows sleep and shutdown remain under user control.

The tray uses blue and orange for idle, a cross for stopped, red for capture, amber for an imminent recording and blue for a sleep countdown. Numbers indicate recording count or minutes. Each tray ICO contains 16, 20, 24, 32, 40, 48 and 64 px frames. Explorer's taskbar DPI determines the requested size. The tray menu, sleep warning and update checker use per-monitor scaling. Moving the update window to another display resizes its text and controls using that display’s DPI. Application and setup icons also include 256 px. Modern and Estuary use the SVG directly.

Run `python Artwork/generate.py` with Inkscape 1.4 on PATH to rebuild the Windows application and tray ICO files. The application icon uses `Artwork/tvsp.svg` directly as its master. The generator only uses temporary PNG frames during ICO creation. The Classic artwork and keyboard assets remain part of the Windows project. The former Java application and standalone tray are not built or required.


## Recording integrity

**Guide coverage.** A guide refresh replaces future Auto-Add timers only where the new listings cover the original programme start on that channel. A missing channel, shortened guide or gap leaves the timer in place. If a title moves and the original slot is uncovered, both times may appear until a complete update confirms the change. Removing or disabling the matching rule explicitly still removes obsolete timers. Check **EPG Data Report**, the reload summary, `Logs\EPG-Schedule.log` or Application event **1103** for incomplete coverage.

**Partial recordings.** TVSP keeps interrupted files separate. If a retry succeeds after an interruption, or a failed capture left data, look for **Partial** in Past Schedules. The schedule log and diagnostic ZIP list segment paths, estimated times and reasons. Missing time is an estimate based on recorder and file timestamps, not a media duration measurement. The error filter includes partial recordings. Event **1104** and enabled warning emails identify the affected programme. Partial recordings bypass completed episode history, completion emails, normal completion tasks and automatic expiry. Review the separate files manually. A failed capture without data remains failed or missed.

**Storage availability.** Automatic expiry keeps entries when their folder cannot be checked. Cleanup retries on its normal minute cycle. If a recording is missing and its parent is readable, cleanup forgets the entry. Changed files retain the existing size and timestamp safeguards. Application event **1105** reports deferred cleanup at most once an hour per drive.

## Recording diagnostics

For TS-Mux (mode 2), the Windows recorder verifies the service using the broadcast PAT and PMT. Each recording selects complete 188-byte packets from its own copy of the tuner buffer, preserving the selected service tracks, clock and tables. FileWriter connects directly to this filtered source. Keep StreamConsumer and TSMemoryShare.ax together when upgrading. An old source without packet selection fails startup instead of recording the entire multiplex.

The [legacy consumer](https://github.com/JCalvi/TVSchedulerPro/blob/57c7f734/tools/StreamConsumer/src/CDataConsumer.cpp) waited two seconds and scanned through DirectShow before mapping PIDs. [The verified-map change](https://github.com/JCalvi/TVSchedulerPro/commit/6c9cec46) skipped that scan but retained the demultiplexer and section output. A damaged capture contained bare programme map sections between 8 KiB blocks of transport data, splitting packets. The direct path excludes section samples entirely. Legacy callers without a verified map retain the scan. Full multiplex capture is unchanged.

To check a new recording, look for `Verified TS-Mux: direct 188-byte packet selection` in the consumer log. Record two services on one tuner, stop both and check the original files in a separate player. Each completed file should have a length divisible by 188 and a sync byte (0x47) every 188 bytes. Existing files are unchanged. See [external FFmpeg](#external-ffmpeg) for playback of older recordings.

**Settings → General Options → Capture Settings → Tuner buffer (MiB)** sets the RAM allocated for each new tuner producer. The default is 50 MiB. Enter 16–256 MiB. An active producer keeps its size until it closes. Recordings, live TV and broadcast guide readers using that producer share the same allocation. Four separate producers at 96 MiB use 384 MiB for these buffers. FileWriter registry options such as `growBy` and `fileBuffering` affect disk writes separately. The optional [FileWriter growth and StreamConsumer priority presets](examples/) are available for manual configuration; they are not required for installation. They use the existing `HKLM\SOFTWARE\TVSchedulerPro` component settings and apply when the relevant capture process starts. The installer handles filter registration.

Running Producers shows the buffer size and usage for each recording. The percentage is the unread part of that buffer for the reader. The capture log includes 30-second peaks, early warnings at 75%, and the number of packets skipped if a reader falls behind. A recovered overrun can leave a gap in the recording. Other recordings sharing the tuner keep their own read positions.

**Schedules → Schedule Log → Recording quality** shows input overruns, skipped input packets, peak buffer use, peak sample write time, slow write count and close time. Writes of 250 ms or more count as slow. The measured time includes any allocation and progress update. Warnings are limited to one every 30 seconds. After a TS recording finishes, reopen the log when analysis completes for the total TS errors and continuity errors. Input skips cover the whole multiplex. They are separate from continuity errors in the recorded programme.

The tuner watchdog uses elapsed time to avoid false failures on clock changes. FileWriter publishes the confirmed eight-byte `.info` offset after each successful sample when progress files are enabled. A separate five-second progress signal lets the recorder detect 60 seconds without successful writes even when no sidecar appears. DVR-MS uses a different writer. The existing capture retry policy applies.

Disk errors identify the failed operation and Windows error number. The writer retries short writes, updates progress only after confirmed writes, and checks final truncation and flushing before success. A failed capture can leave its last progress file for diagnosis. A stopped tuner and a recording reader receiving no new data are reported separately. Use the schedule log to inspect failures and retry history. Update the recorder and both native filters together.

## Local quick launch

Run `"C:\Program Files\TVSP Windows\TVSchedulerPro.exe" --kb` for the keyboard interface in fullscreen Microsoft Edge kiosk mode. Use `--main` for the home page in the default browser. Both use the running service's port. Start the shortcut as the signed-in desktop user.

On first use approve Windows elevation with the same account. Only the authorisation helper needs elevation. It reads the protected access file and saves a derived sign-in secret protected by Windows DPAPI under that user's HKCU\Software\TVSPWindows\Launcher key. Approve this only for a trusted account. Programs running as that user can then obtain full local TVSP browser access. If a different administrator supplies credentials the original user will still need manual login. Separate web username/password authentication continues to require manual login.

Each launch signs a random local challenge. The browser receives only a single-use 30-second proof in a fragment which is immediately cleared. No permanent key is passed on the command line. After an access key change run `TVSchedulerPro.exe --authorise-launch` elevated as the original user to renew approval. To remove the saved credential delete the Launcher registry key for that user. Rotate the recorder access key to invalidate all derived credentials.
