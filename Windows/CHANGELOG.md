# TV Scheduler Pro for Windows

## 1.0.274 · Stage 3 · Scheduling and power management

- Start recordings on independent tuners concurrently, reserve shared frequencies and isolate recording failures.
- Include scheduled recording retries in wake timers. Defer power tasks during remote playback and recordings.
- Stamp all six Windows helpers and filters with the release version and individual file descriptions. Verify Windows file properties during the build.

## [1.0.273](https://github.com/JCalvi/TVSchedulerPro/actions/runs/52675217502) · Visual Studio 2026

- Build the recorder, native helpers and DirectShow filters with Visual Studio 2026 and MSVC v145. Check the toolset across all seven native projects.
- Compare the shared buffer offset and capacity using a common integer type. The shared memory layout is unchanged.

## [1.0.272](https://github.com/JCalvi/TVSchedulerPro/actions/runs/52648597390) · Stage 2 · Recording integrity

- Preserve Auto-Add timers in guide gaps, on missing channels and beyond shortened guide coverage. Report incomplete updates.
- Keep interrupted recording segments separate. Report partial captures and estimated gaps in diagnostics and warning emails. Exclude partial captures from completed episode history.
- Retain expiry records while storage is unavailable and retry cleanup when it returns.

## From Java v299 to Windows build 271

The native x64 recorder replaced the Java runtime with a Windows service, separate capture helpers and a tray application. It retained the Classic web and keyboard interfaces, added modern themes, and introduced Kodi integration, remote playback and automatic upgrades. See the [migration notes](V299.md) and [original changelog](../scheduler/changelog.TXT).

This history covers **271 Windows workflow runs**. Of those, 208 passed, 62 failed and one was cancelled. Publication logs confirm 53 releases beginning with 1.0.193. A build number links to its test run. A **Published** link goes to the release workflow even when the package has since been retired. **Passed** means the build succeeded without a confirmed publication. Failed and cancelled rows describe attempted changes. Branch builds are identified separately.

Dates are Melbourne local time. Entries summarise build commits and intervening changes that did not trigger their own Windows run. Later successful builds can include work from earlier failed runs.

### 271 · Schedule and service recovery

| Build | Date | Outcome | Changes |
| ---: | --- | --- | --- |
| [271](https://github.com/JCalvi/TVSchedulerPro/actions/runs/52645621924) | 2026-12-30 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/52646746408) | Recover damaged profiles, configure service restarts, preserve recurrence and buffers across booking clashes, and block upgrades near recordings. Document TV Scheduler Pro history, recognition and archived community discussions. Remove DVB Owners forum statistics from the README. Restore archived forum counts and keep project history focused on the software. Restore maintainer credit and remove the build thread view breakdown. |

### 250–270 · Settings, artwork, recording indexes and shared code

| Build | Date | Outcome | Changes |
| ---: | --- | --- | --- |
| [270](https://github.com/JCalvi/TVSchedulerPro/actions/runs/51008279221) | 2026-12-22 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/51009915612) | Inset the Classic keyboard guide header and footer by 4px, keeping Estuary flush. |
| [269](https://github.com/JCalvi/TVSchedulerPro/actions/runs/51006191017) | 2026-12-22 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/51007801829) | Add SourceForge recognition badges to the README. |
| [268](https://github.com/JCalvi/TVSchedulerPro/actions/runs/51003304665) | 2026-12-22 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/51004840206) | Scan each extracted Windows file with Defender and use the background index for keyboard Recordings. |
| [267](https://github.com/JCalvi/TVSchedulerPro/actions/runs/51001532402) | 2026-12-22 | Passed | `checks/windows-defender-recordings` · Scan each extracted Windows file with Defender and use the background index for keyboard Recordings. |
| [266](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50990236423) | 2026-12-22 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50992570642) | Keep the browser mapping fixture from overriding keyboard theme tests. |
| [265](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50989072086) | 2026-12-22 | Failed | Share Classic and Estuary keyboard controls and remove obsolete menu handlers and assets. |
| [264](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50971426245) | 2026-12-22 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50972840970) | Leave the live Recordings view before the Kodi deletion test triggers refreshes. |
| [263](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50970402849) | 2026-12-22 | Failed | Consolidate native sources and resources in tools/common, verify project inputs and remove obsolete files and RecordingFiles(). |
| [262](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50963314473) | 2026-12-22 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50965466204) | Leave pre-release artwork alone during setup and retain SVG package checks. |
| [261](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50962957029) | 2026-12-22 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50964034484) | Replace 45 Classic icons and the Classic logo with SVGs, retire the PNG export and test legacy URLs and upgrades. |
| [260](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50910687003) | 2026-12-22 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50911966411) | Standardise Modern icon colours and remove redundant Settings darkening. |
| [259](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50821906802) | 2026-12-22 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50823503940) | Build Windows release with shared Classic and Modern icon assets. Use open scan brackets and a green plus for Classic Auto-Add Scan. Match Classic Auto-Add Scan badge to the perspective and shading of add.png. Group desktop icons by Classic and Modern theme and preserve legacy image URLs. Extract Modern desktop SVGs and pair Classic and Modern icon filenames for skinning. Share identical Classic and Modern desktop icons and check packaged skins for duplicates. |
| [258](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50811134411) | 2026-12-22 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50812638218) | Document Classic theme icons and build the Windows installer. Restore shaded Settings icons and improve contrast across Classic themes. Use shaded artwork for the shared Classic Show and Hide Logos toggle. Match Classic settings and channel logo artwork to the original icon perspective. Compact Classic SVGs without changing rendered artwork. Redraw the Classic Select Devices plug with solid pins and a rounded body. |
| [257](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50806134627) | 2026-12-22 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50807566828) | Give each Settings link and heading a distinct icon and test for duplicates across navigation. |
| [256](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50805648900) | 2026-12-21 | Cancelled | Document the new settings icons and build the Windows installer. Distinguish System & Preferences, Theme & Appearance and Remote Playback icons. |
| [255](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50802776598) | 2026-12-21 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50804156588) | Index web recordings in the background and reuse metadata across restarts. |
| [254](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50801444601) | 2026-12-21 | Passed | `native-windows` · Index web recordings in the background and reuse metadata across restarts. |
| [253](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50797816763) | 2026-12-21 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50799294044) | Reorganise System & Preferences and align settings labels. Standardise help icons and align schedule, task and email actions. |
| [252](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50791795205) | 2026-12-21 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50793055365) | Build the archive and Auto-Add help icon fixes. Align archive help with its heading and keep Auto-Add help transparent. |
| [251](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50788774258) | 2026-12-21 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50790168499) | Compare popup return navigation with the requested programme URL after loading. |
| [250](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50787618933) | 2026-12-21 | Failed | Place Theme Interface Options before Settings Backup and verify the settings order. Reorganise settings, separate local playback configuration and restore programme popup navigation. |

### 230–249 · Remote viewing, transport streams and tray updates

| Build | Date | Outcome | Changes |
| ---: | --- | --- | --- |
| [249](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50779941517) | 2026-12-21 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50781238186) | Render tray menus, update controls and sleep prompts at native monitor DPI. |
| [248](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50779618872) | 2026-12-21 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50781163003) | Close hidden update checkers during upgrades and test helper identity guards. |
| [247](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50756980448) | 2026-12-21 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50758169720) | Build Windows updater visibility and remote playback sleep fixes. Show tray updater after hidden startup and restore it on repeated clicks. Keep the recorder awake during authenticated remote video playback. |
| [246](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50750558570) | 2026-12-21 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50751690913) | Fix raw JSON interpolation in tray update tests. |
| [245](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50750225004) | 2026-12-21 | Failed | Build Windows recorder with tray update checks. Retry Defender signature updates through Microsoft direct and configured sources before release. Add manual tray updates with verified GitHub provenance and simplify the tray menu. |
| [244](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50740109810) | 2026-12-21 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50745675186) | Fix Firefox sign-in and upgrade shutdown. Retry tray shutdown during upgrades and close only verified leftover trays after service stop. Avoid Firefox sign-in loops by navigating after TVSP authentication. |
| [243](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50729299537) | 2026-12-21 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50730044220) | Improve form help and remote streaming. Manage an opt-in Private HTTPS firewall rule and stream recordings on iPad. Label the title and filename in Capture Finished emails. Move FFmpeg guidance into Help and use secondary text for the detected version. Style View Archive as a primary blue button. Open task notes from a question-mark button in Task Options. Use question-mark help for reference text and reserve dropdowns for settings. |
| [242](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50625359959) | 2026-12-20 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50626192591) | Run profile and OneDrive FFmpeg through the owning user’s non-elevated TVSP tray for checks and playback. |
| [241](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50620559650) | 2026-12-20 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50621357970) | Assert the intentional FFmpeg validation error separately in the Edge smoke test. |
| [240](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50619969111) | 2026-12-20 | Failed | Initialize keyboard navigation helpers before the Estuary Home regression test. |
| [239](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50619376664) | 2026-12-20 | Failed | Release the capture reader lock while waiting for tuner data so DirectShow can pause during shutdown. |
| [238](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50618970341) | 2026-12-20 | Failed | Build Windows recorder with FFmpeg settings and Estuary Home navigation. Return Estuary channel details to Home and keep EPG navigation for guide entries. Configure external FFmpeg locally with tray browsing and version validation. |
| [237](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50616464665) | 2026-12-20 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50617126848) | Build Windows recorder for verified TS-Mux capture testing. Use external FFmpeg and repair verified stray PMT sections during playback. Isolate verified TS-Mux capture from PSI sections and share recording actions. |
| [236](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50602303766) | 2026-12-20 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50603189921) | Stream remote recordings through bundled FFmpeg with AAC and progressive H.264 fallback. |
| [235](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50597879500) | 2026-12-20 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50598457110) | Reassemble split DVB MPEG Layer II audio frames for remote playback. Select recorded DVB services, preserve continuous PES data and recognise AC-3. |
| [234](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50588650488) | 2026-12-20 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50589390285) | Build Windows recorder with TS resynchronisation and catalogue improvements. Reuse sharing checks for unchanged completed recordings during catalogue refresh. Recover TS packet alignment in remote browser playback. |
| [233](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50570496603) | 2026-12-20 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50570979923) | Preserve bundled mpegts.js bytes on Windows checkout. |
| [232](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50568216059) | 2026-12-20 | Failed | Keep CAPTCHA self-tests out of ProgramData and verify enabled forms in Edge. |
| [231](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50567852693) | 2026-12-20 | Failed | Build Windows x64 with shared recordings, remote playback and web cleanup. Remove unused v299 data and IDE files; retain current tuning examples. Retire unused v299 web assets and rename the Kodi backend workflow. Unify local and HTTPS Recorded Files rendering. Add embedded remote recording playback with mpegts.js. Remove v299 image CAPTCHA and unused classic web assets. |
| [230](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50565357047) | 2026-12-20 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50565956399) | Refresh Windows documentation and copyright metadata; update remote catalogue tests. |

### 193–229 · Release automation, package checks and recording management

| Build | Date | Outcome | Changes |
| ---: | --- | --- | --- |
| [229](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50565029215) | 2026-12-20 | Failed | Remove retired Java application and standalone native tray/JNI build. Use shared recording catalogue for remote web access. |
| [228](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50563927239) | 2026-12-20 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50564552535) | Optimize recording catalogue filesystem checks and report detailed slow scan timings. Add on-demand ACMA network diagnostics. Probe official data catalogue for independently hosted ACMA resources. Use locally refreshed ACMA workbook cache for offline build imports. |
| [227](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50561537536) | 2026-12-20 | Failed | Diagnose ACMA transport failures and retry official download with native HTTPS client. |
| [226](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50561052991) | 2026-12-20 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50561744964) | Log slow recordings page timing breakdowns above one second. |
| [225](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50559339560) | 2026-12-20 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50559937886) | Reuse recording metadata across catalogue refreshes and expose page timings. |
| [224](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50558595325) | 2026-12-20 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50559231842) | Support persistent notes in web access rules. |
| [223](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50495163847) | 2026-12-20 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50495752554) | Delete .github/workflows/verify-packages.yml. |
| [222](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50495117280) | 2026-12-20 | Passed | Implement asset verification for releases. |
| [221](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50491205960) | 2026-12-20 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50491873946) | Update backup page regression assertion for consolidated SOF import. |
| [220](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50490567515) | 2026-12-20 | Failed | Consolidate release integrity checks. |
| [219](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50490433972) | 2026-12-20 | Failed | Consolidate Classic interface and Native AOT size optimisations. |
| [218](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50483838351) | 2026-12-19 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50484473164) | Wait for installed recorder and tray processes to exit before upgrade. |
| [217](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50482462394) | 2026-12-19 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50483094204) | Wait for keyboard theme after event-driven navigation in Edge test. |
| [216](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50481773809) | 2026-12-19 | Failed | Normalize missing cancellation history on existing TVSP installations. |
| [215](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50479029066) | 2026-12-19 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50479748697) | Scope cancelled occurrences to the original programme. |
| [214](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50478451379) | 2026-12-19 | Failed | Synchronize schedule and recording controls across all clients without polling. Fix recording deletion and finalize manual stops with pushed timer updates. |
| [213](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50459509041) | 2026-12-19 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50460033766) | Push recording catalogue events and enrich web recordings metadata. |
| [212](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50435182265) | 2026-12-19 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50435921645) | Fix PVR catalogue test variable name. |
| [211](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50434964493) | 2026-12-19 | Failed | Expose capture folder recordings and preserve Kodi recording metadata. |
| [210](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50432566417) | 2026-12-19 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50433284928) | Retain five automated Windows releases and protect milestones. |
| [209](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50431678469) | 2026-12-19 | Passed | Isolate Windows DirectShow CLSIDs, activate bundled filters and verify x64 registrations on every install. |
| [208](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50430115806) | 2026-12-19 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50430949666) | Measure capture quality and stalls, preserve live offsets and configure tuner buffers from General Options. |
| [207](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50427745801) | 2026-12-19 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50428369317) | Use Web access as the single HTTPS allowlist and deny unmatched clients. |
| [206](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50425580122) | 2026-12-19 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50426261842) | Control HTTPS schedules, recordings and settings with per-subnet W/R/- permissions. |
| [205](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50423398410) | 2026-12-19 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50424188828) | Close repeat history on Escape even when the search field has text. |
| [204](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50423233484) | 2026-12-19 | Failed | Grant authenticated HTTPS clients recording access by most specific IPv4 group. |
| [203](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50422778020) | 2026-12-19 | Failed | Attest and verify Windows release assets and add a searchable repeat history viewer. |
| [202](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50317401050) | 2026-12-19 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50318671479) | Complete the verified Defender scan loop for both Windows packages. |
| [201](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50316949045) | 2026-12-19 | Passed | Extract the installer with Python on the Windows Defender runner. |
| [200](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50315487677) | 2026-12-19 | Passed | Trace DirectShow to matching MIT sources and require verified Defender scans before release. Include Microsoft sample MIT notice, document DirectShow provenance and explain detection reporting. |
| [199](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50311852352) | 2026-12-19 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50313200233) | Document GPL-3.0-or-later and proposed signing policy, ship notices and source links with TVSP. |
| [198](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50308989446) | 2026-12-19 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50310109491) | Show days, hours and minutes to recording and minutes and seconds to hibernate or sleep. |
| [197](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50308183843) | 2026-12-19 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50309359716) | Keep Show Logos and Hide Logos buttons neutral across all views. |
| [196](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50307496902) | 2026-12-19 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50308704421) | Show the incoming version in the setup title, welcome and completion pages and verify it during installation. |
| [195](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50306416814) | 2026-12-19 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50307356164) | Publish successful main builds automatically and give General Settings labels more room. Link README.md to published Windows packages. Link Windows/README.md to published Windows packages. |
| [194](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50305624119) | 2026-12-19 | Passed | Publish tested Windows packages as GitHub releases. |
| [193](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50302405165) | 2026-12-19 | [Published](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50305624093) | Use tick boxes for General Settings and verify JC.299 imports. |

### 151–192 · Guide delivery, channel data, capture diagnostics and artwork

| Build | Date | Outcome | Changes |
| ---: | --- | --- | --- |
| [192](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50302107914) | 2026-12-19 | Passed | `windows/general-tickboxes-v299` · Use labelled tick boxes for all General True/False settings and test JC.299 ZIP import. |
| [191](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50300429368) | 2026-12-19 | Passed | Move capture artwork and cleanup guidance to help popups and use the left label for the checkbox. |
| [190](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50299545337) | 2026-12-18 | Passed | Remove unused sample time reads and HeadingRow, share locked tuner mapping setup and avoid duplicate log directory creation. |
| [189](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50298326788) | 2026-12-18 | Passed | Let channel logos show the underlying theme on all six desktop views. |
| [188](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50297743236) | 2026-12-18 | Passed | Allow repeated missing-thumbnail cases in the XML2NFO test fixture. |
| [187](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50297498548) | 2026-12-18 | Failed | Match historical xml2nfo image names using v299 ws_name filtering before script rules. |
| [186](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50297348080) | 2026-12-18 | Passed | Match v299 programme artwork after the original schedule name punctuation filter. |
| [185](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50297237603) | 2026-12-18 | Passed | Prefer programme artwork for TV Recordings and support v299 filenames without spaces or hyphens. |
| [184](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50296948108) | 2026-12-18 | Passed | Recognise existing NFO thumbnails and resolve TV Recordings using dated programme filenames. |
| [183](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50295849648) | 2026-12-18 | Passed | Use the reference grey gradient for all Modern Light page banners. |
| [182](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50294986181) | 2026-12-18 | Passed | Add a browser-specific Show Logos button to System Status for current and upcoming recordings. |
| [181](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50294876742) | 2026-12-18 | Passed | Separate JavaScript object delimiters in the artwork settings template. |
| [180](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50294619293) | 2026-12-18 | Failed | Link artwork refresh totals to a detailed report with filenames, artwork matches and reasons. |
| [179](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50294436708) | 2026-12-18 | Failed | Keep the NFO artwork refresh button beside the path and verify alignment in Edge. |
| [178](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50292088059) | 2026-12-18 | Passed | Add opt-in recording XML and episode NFO cleanup with persistent 24-hour grace for external deletions. |
| [177](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50290246631) | 2026-12-18 | Passed | Launch fullscreen KB or main from Windows with per-user approval and single-use loopback sign-in. |
| [176](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50289296314) | 2026-12-18 | Passed | Use direct monthly ACMA ZIPs for Channel Scan and Windows builds, checking workbook date and stopping at the installed month. |
| [175](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50285862511) | 2026-12-18 | Passed | Handle alternate ACMA Excel links and report unexpected publication page details. |
| [174](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50285705625) | 2026-12-18 | Passed | Check recording writes and finalisation, wake buffer readers on data and report pressure and lost packets. |
| [173](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50281429356) | 2026-12-18 | Passed | Verify the shared TVSP SVG decodes in Edge and is used on Modern and Estuary. |
| [172](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50280504393) | 2026-12-18 | Failed | Scale all 36 tray states to taskbar DPI and share Modern TV artwork across Windows, setup and web. |
| [171](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50274564921) | 2026-12-18 | Passed | Restore v299 system-size tray icons and verify all 36 Windows status images. |
| [170](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50252297026) | 2026-12-18 | Passed | Use the same leading logo button on all five desktop views and align Guide with the navigation banner. |
| [169](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50245178623) | 2026-12-18 | Passed | Put Show Logos first in the Channel List toolbar and highlight Hide Logos when active. |
| [168](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50243519848) | 2026-12-18 | Passed | Keep DTV frequencies without a callsign and bundle ACMA 15 October 2026 data. |
| [167](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50242964483) | 2026-12-18 | Passed | Add a separate Show logos switch for pending and past schedules. |
| [166](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50242839881) | 2026-12-18 | Passed | Add independent browser logo switches to Guide, Now & Next, Channel Mapping and Channel Settings. |
| [165](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50242076756) | 2026-12-18 | Passed | Rename the Theme Options field to Channel logo folder. |
| [164](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50240860554) | 2026-12-18 | Passed | Use the installed Windows Edge user agent for ACMA list and workbook requests. |
| [163](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50240318474) | 2026-12-18 | Passed | Give channel logos a neutral slate background and more space on Estuary tiles. |
| [162](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50240137564) | 2026-12-18 | Passed | Show local channel logos on Estuary tiles with a tray folder picker and text fallback. |
| [161](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50239224732) | 2026-12-18 | Passed | Show ACMA publication date, identify update failures and support direct ZIP fallback and import. |
| [160](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50237732478) | 2026-12-18 | Passed | Disambiguate capture XML from the XMLTV fixture in Windows self-tests. |
| [159](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50237499326) | 2026-12-18 | Failed | Save full capture XML and Kodi episode details, refresh artwork and track recorded episodes in TVSP. |
| [158](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50234364056) | 2026-12-18 | Passed | Negotiate HTTP/2 for ACMA and diagnose connection fallback. |
| [157](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50234108700) | 2026-12-18 | Passed | Group desktop themes under Classic and Modern, default to Modern Light and add Estuary keyboard interface. |
| [156](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50233424900) | 2026-12-18 | Passed | Preserve detailed startup notification and test ZIP, XLSX and DTV conversion offline. |
| [155](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50233290563) | 2026-12-18 | Passed | Refresh Australian DTV frequencies from ACMA during packaging and on demand in Channel Scan. |
| [154](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50231530924) | 2026-12-18 | Passed | Identify the Windows server, running version and guide schedule in startup emails. |
| [153](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50229730171) | 2026-12-18 | Passed | Scan broadcast EPG frequencies concurrently, reserve upcoming tuners and share recording streams. |
| [152](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50227340696) | 2026-12-18 | Passed | Check the six remaining email events and single EPG Update Report in Edge. |
| [151](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50226745150) | 2026-12-18 | Failed | Unify EPG Update Report emails with Auto-Add results and log SMTP outcomes. |

### 105–150 · Network access, SafeXMLTV and broadcast guide processing

| Build | Date | Outcome | Changes |
| ---: | --- | --- | --- |
| [150](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50220154145) | 2026-12-18 | Passed | Log daily EPG attempts and wake settings, retry failures and honour changed schedule times. |
| [149](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50217845093) | 2026-12-18 | Passed | Recognise native Logs created by helper tests while still rejecting existing application data. |
| [148](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50217357276) | 2026-12-18 | Failed | Isolate Windows native logging, crash dumps and stream buffers under TV Scheduler Pro Windows and verify packaged paths. |
| [147](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50216695844) | 2026-12-18 | Passed | Wait for the network SVG to decode before verifying its intrinsic width in Edge. |
| [146](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50215909812) | 2026-12-18 | Failed | Match General Options help icons and keep EPG help controls inside their headings. |
| [145](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50213404264) | 2026-12-18 | Passed | Apply configured reference time corrections per source and fill only empty paired channel slots. |
| [144](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50213156652) | 2026-12-18 | Passed | Add contextual EPG help with SafeXMLTV examples and simplify the import label. |
| [143](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50212752963) | 2026-12-18 | Passed | Separate advanced guide controls and group recursive folder scanning with capture XML files. |
| [142](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50212608427) | 2026-12-18 | Passed | Allow disabled local guide mapping, add post-load tasks and consolidate guide retention into Days to keep. |
| [141](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50202449062) | 2026-12-18 | Passed | Verify scan progress in the current Edge document while the preview navigation is pending. |
| [140](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50201243041) | 2026-12-18 | Failed | Show live frequency progress and elapsed time during broadcast guide scans. |
| [139](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50198683061) | 2026-12-18 | Passed | Use the verified service PMT for TS-Mux recordings, retain startup errors and show retry times. |
| [138](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50195566906) | 2026-12-18 | Passed | Supply the internal timeout when saving local guides without web controls. |
| [137](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50194741384) | 2026-12-18 | Failed | Keep manual map links off broadcast inputs, reuse preview data and warn before discarding edits. |
| [136](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50194598395) | 2026-12-18 | Failed | Unify Add source, share DVB scans across merge rows and add enable and run controls with full-width paths. |
| [135](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50166547161) | 2026-12-18 | Passed | Restore mapped channel count label and verify file selection against an explicit missing path. |
| [134](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50072502521) | 2026-12-18 | Failed | Identify the EPG Sources link explicitly and test migration of existing file paths. |
| [133](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50071132095) | 2026-12-18 | Failed | Unify local, web and broadcast inputs in EPG Sources with one schedule and processing form. |
| [132](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50061713752) | 2026-12-18 | Passed | Use the mapped EPG data channel for DVB, provider merging and exported guide IDs. |
| [131](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50060629425) | 2026-12-18 | Passed | `safexmltv-stage1` · Use the mapped EPG data channel for DVB, provider merging and exported guide IDs. |
| [130](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50059985502) | 2026-12-18 | Passed | `safexmltv-stage1` · Scan DVB EIT once per multiplex, preserve tuned channel names and prioritise scheduled recording. |
| [129](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50058930391) | 2026-12-18 | Passed | `safexmltv-stage1` · Support ordered local XMLTV inputs and staged destinations after all guide processing. |
| [128](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50057970208) | 2026-12-17 | Passed | `safexmltv-stage1` · Integrate SafeXMLTV with scheduled, manual and watched guide sources and simplify source settings. |
| [127](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50057453624) | 2026-12-17 | Passed | `safexmltv-stage1` · Stage 3: merge cached XMLTV listings, consolidate broadcast input and scan repeat folders. |
| [126](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50054351674) | 2026-12-17 | Passed | Merge main networking and SafeXMLTV, keep local recorder online when LAN certificate fails. |
| [125](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50053415960) | 2026-12-17 | Passed | `safexmltv-stage1` · Merge main networking and SafeXMLTV, keep local recorder online when LAN certificate fails. |
| [124](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50052657691) | 2026-12-17 | Passed | Verify the recorder TLS name separately from the rejected HTTP Host header in the HTTPS test. |
| [123](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50051717610) | 2026-12-17 | Failed | Wait for stored theme transitions before checking panel colours in Edge. |
| [122](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50050970939) | 2026-12-17 | Failed | Accept the recorder computer name over HTTPS, include it in certificates and explain denied connections. |
| [121](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50050121813) | 2026-12-17 | Passed | `safexmltv-stage1` · Resolve broadcast services automatically and put methods and external maps on priority rows. |
| [120](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50049549227) | 2026-12-17 | Failed | `safexmltv-stage1` · Fix scope of source priority row renderer. |
| [119](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50049234002) | 2026-12-17 | Failed | `safexmltv-stage1` · Group EPGScan feeds under one broadcast priority and default to two sources. |
| [118](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50048617393) | 2026-12-17 | Passed | `safexmltv-stage1` · Preview per-source XMLTV downloads, cache fallback, channel maps and EPGScan service matches. |
| [117](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50047773129) | 2026-12-17 | Passed | Support simultaneous LAN and VPN addresses with automatic HTTPS certificate setup and public certificate download. |
| [116](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50046473556) | 2026-12-17 | Passed | `safexmltv-stage1` · Simplify SafeXMLTV guide settings, discard obsolete options and import selected capture history. |
| [115](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50045784361) | 2026-12-17 | Passed | Align recording actions, distinguish task and network icons, keep option rows uniform and move Watch List to Settings. |
| [114](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50043074582) | 2026-12-17 | Passed | `safexmltv-stage1` · Compare settled non-hover headings after source and navigation clicks. |
| [113](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50042446913) | 2026-12-17 | Failed | `safexmltv-stage1` · Keep source headings on one line and give mapping controls more room. |
| [112](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50041493235) | 2026-12-17 | Passed | `safexmltv-stage1` · Wait for the rendered Modern settings menu and report browser errors during import tests. |
| [111](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50040549248) | 2026-12-17 | Failed | `safexmltv-stage1` · Expose SafeXMLTV in the EPG toolbar and wait for theme transitions before checking colours. |
| [110](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50039691012) | 2026-12-17 | Failed | `safexmltv-stage1` · Stage optional SafeXMLTV 11.5 configuration, source management and import preview with Edge checks. |
| [109](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50036533039) | 2026-12-17 | Passed | Keep Calvi as the single desktop guide and remove the Horizontal and Vertical layouts. |
| [108](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50036075539) | 2026-12-17 | Passed | Add Modern theme with outline icons and disk space meters, keep Daylight, Blue and Midnight. |
| [107](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50035048070) | 2026-12-17 | Passed | Limit Daylight palette changes to navigation and page title, and prevent the details panel fading in blue. |
| [106](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50034909266) | 2026-12-17 | Failed | Use white navigation, a pale blue title and deeper navy headings in Daylight. |
| [105](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50034224456) | 2026-12-17 | Failed | Add local Network Access settings with HTTPS certificate selection, client subnets and recoverable saves. |

### 80–104 · Kodi integration, live TV and desktop layouts

| Build | Date | Outcome | Changes |
| ---: | --- | --- | --- |
| [104](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50006516440) | 2026-12-17 | Passed | Use a distinct subnet variable in recorder self-tests. |
| [103](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50006180921) | 2026-12-17 | Failed | Default to localhost:8420 on IPv4 and IPv6 and accept configurable HTTPS client subnets. |
| [102](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50005267257) | 2026-12-17 | Passed | Keep Daylight information panels and programme descriptions white on hover. |
| [101](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50005050460) | 2026-12-17 | Passed | Stripe notification settings and right-align Send Test Email and path updates. |
| [100](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50004470517) | 2026-12-17 | Passed | Size programme details to the Edge window and tighten Auto-Add columns. |
| [99](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50003580777) | 2026-12-17 | Passed | Replace channel scan bullet lists with white selection rows, region search and direct station scans. |
| [98](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50003254466) | 2026-12-17 | Passed | Use distinct sky blue for Daylight row hover and remove completed branch cleanup workflow. |
| [97](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50003137373) | 2026-12-17 | Passed | Retain legacy UI branch history and retire four integrated branches at their reviewed tips. |
| [96](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50002873150) | 2026-12-17 | Passed | Verify recording PIDs by broadcast service at startup and distinguish Daylight row hover. |
| [95](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50000805218) | 2026-12-17 | Passed | Follow broadcast PMT for live TV and set TVSPWindows service description on install and upgrade. |
| [94](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50000732529) | 2026-12-17 | Passed | Start Daylight data tables with white, stripe second rows blue and exclude inline headings. |
| [93](https://github.com/JCalvi/TVSchedulerPro/actions/runs/50000561736) | 2026-12-17 | Passed | Finish Daylight match editor form backgrounds and restore visible submit labels. |
| [92](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49999592759) | 2026-12-17 | Passed | Use white Daylight backgrounds for settings forms, instructions and empty list messages. |
| [91](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49999458540) | 2026-12-17 | Passed | `daylight-panel-preview` · Run the existing Windows checks on the isolated Daylight preview branch only. Use white Daylight backgrounds for settings forms, instructions and empty list messages. |
| [90](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49999124830) | 2026-12-17 | Passed | Merge fast live and PID rescan into main, retaining Daylight styling. |
| [89](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49998224967) | 2026-12-17 | Passed | `fast-live-preview` · Preview 0.1.4: one-click PID rescan with progress and in-place service matching. |
| [88](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49996354087) | 2026-12-17 | Passed | Use white Daylight content panels while retaining glass headings and striped lists. |
| [87](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49995731456) | 2026-12-17 | Passed | `fast-live-preview` · Fast live 0.1.3 preview: retune idle BDA graph, validate fresh transport and trace first packets. |
| [86](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49994987310) | 2026-12-17 | Passed | Apply shared glass heading and hover styles over legacy panel defaults. |
| [85](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49988476604) | 2026-12-17 | Failed | Apply frosted blue glass panels and subtle hover treatment. |
| [84](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49967264507) | 2026-12-17 | Passed | `fast-live-preview` · Fast live preview: select programme directly from shared RAM ring and reuse warm multiplex. |
| [83](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49964814022) | 2026-12-17 | Passed | Reconstruct build script from passing baseline with CI version stamping. |
| [82](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49963712465) | 2026-12-17 | Failed | Correct build version validation in PowerShell. |
| [81](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49963674170) | 2026-12-17 | Failed | Unify desktop title banners and synchronize executable and displayed build versions. |
| [80](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49807833178) | 2026-12-17 | Passed | Integrate Kodi PVR backend into standard Windows build and test published API. Add first authenticated TVSP PVR API and native Kodi 21/22 preview client. Include standalone PVR and JSON dependency licence notices in preview packages. Fix Kodi SDK settings and version-specific recording streams; isolate upstream CRT warnings. Add experimental recording-priority live MPEG-TS streaming using shared TVSP tuner feeds. Separate PVR backend from Kodi client and merge current TVSP main into preview. |

### 40–79 · Installer, tray, guide updates and desktop controls

| Build | Date | Outcome | Changes |
| ---: | --- | --- | --- |
| [79](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49804567822) | 2026-12-17 | Passed | Bring Windows installation guide into line with current native recorder. |
| [78](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49804522023) | 2026-12-17 | Passed | Rewrite README for current Windows TV Scheduler Pro. |
| [77](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49794875707) | 2026-12-16 | Passed | Align backup actions and theme settings, standardize EPG headings and task columns. |
| [76](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49793351065) | 2026-12-16 | Passed | Upgrade Windows workflow actions to native Node.js 24 releases. |
| [75](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49792143974) | 2026-12-16 | Passed | Rebuild task and watch pages, align recording sort and XMLTV picker, constrain toolbar icons. |
| [74](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49789285421) | 2026-12-16 | Passed | Verify right alignment using rendered geometry and preserve visible security challenges. |
| [73](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49787966018) | 2026-12-16 | Failed | Reuse existing transfer footer instead of creating an empty duplicate. |
| [72](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49787935373) | 2026-12-16 | Failed | Standardize list transfer footers, settings form actions and submenu icons. |
| [71](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49749695366) | 2026-12-16 | Passed | Install approved 3D PNG icon family and remove superseded desktop SVGs. |
| [70](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49740898012) | 2026-12-16 | Passed | Unify desktop page frames and full-width tables, rebuild match and tuner pages. |
| [69](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49736903077) | 2026-12-16 | Passed | Exercise selectable additional match lists and verify saved rule in Edge. |
| [68](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49735804542) | 2026-12-16 | Failed | Complete desktop icon set and strengthen match-list and action layout. |
| [67](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49735576871) | 2026-12-16 | Failed | Use dedicated disk icon on home page. |
| [66](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49735570543) | 2026-12-16 | Failed | Add colourful dedicated disk space icon. |
| [65](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49735550601) | 2026-12-16 | Failed | Preserve list headers and standardize add toolbar icons. |
| [64](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49735519940) | 2026-12-16 | Failed | Distinguish running capture and next schedule icons. |
| [63](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49735497437) | 2026-12-16 | Failed | Share modern desktop list layout, form spacing and action slots. |
| [62](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49735461593) | 2026-12-16 | Failed | Align legacy actions and modernize desktop list toolbars. |
| [61](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49735427049) | 2026-12-16 | Failed | Make additional Auto-Add match lists selectable. |
| [60](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49730132317) | 2026-12-16 | Passed | `native-windows` · Unify list pages with Home, align action groups and select additional Auto-Add match lists. |
| [59](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49724663135) | 2026-12-16 | Passed | Refine Blue navigation and paths, edit channel mappings and show live tuner producers. |
| [58](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49723945665) | 2026-12-16 | Passed | `native-windows` · Refine Blue navigation and paths, edit channel mappings and show live tuner producers. |
| [57](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49718956178) | 2026-12-16 | Passed | Show wake timer status on Home, verify Windows timer calls and handle SMTP close after delivery. |
| [56](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49718195127) | 2026-12-16 | Passed | `native-windows` · Show wake timer status on Home, verify Windows timer calls and handle SMTP close after delivery. |
| [55](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49717369549) | 2026-12-16 | Failed | `native-windows` · Check XMLTV once a minute with a five-second stability check only on change. |
| [54](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49716920681) | 2026-12-16 | Failed | `native-windows` · Watch external XMLTV changes, report Auto-Add by email and polish Blue guide contrast. |
| [53](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49716270324) | 2026-12-16 | Failed | `native-windows` · Apply the Blue desktop design and add a live Now & Next menu with programme details. |
| [52](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49713208895) | 2026-12-16 | Passed | Report the first Auto-Add pass during XMLTV reload and exercise a Windows batch client. |
| [51](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49712603834) | 2026-12-16 | Passed | `native-windows` · Report the first Auto-Add pass during XMLTV reload and exercise a Windows batch client. |
| [50](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49711905586) | 2026-12-16 | Passed | `native-windows` · Protect current SMTP details from partial V299 imports and verify email settings in Windows ZIP backups. |
| [49](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49710766509) | 2026-12-16 | Passed | Open recordings through the desktop tray, fit schedule popups and simplify installer text. |
| [48](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49710158746) | 2026-12-16 | Passed | `native-windows` · Open recordings through the desktop tray, fit schedule popups and simplify installer text. |
| [47](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49706884972) | 2026-12-16 | Passed | Add native Windows file and folder browsing for XMLTV sources and test saved selections. |
| [46](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49706181845) | 2026-12-16 | Passed | `native-windows` · Add native Windows file and folder browsing for XMLTV sources and test saved selections. |
| [45](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49705705592) | 2026-12-16 | Passed | `native-windows` · Support playback as a capture grows and verify task execution on existing recordings. |
| [44](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49705477595) | 2026-12-16 | Passed | `native-windows` · Restore V299 buffered recording names, legacy file actions and selectable newest-first order. |
| [43](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49692857104) | 2026-12-16 | Passed | Match V299 guide and capture wake scheduling, handle sleep rights and document tray controls. |
| [42](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49692241060) | 2026-12-16 | Passed | `native-windows` · Match V299 guide and capture wake scheduling, handle sleep rights and document tray controls. |
| [41](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49691949237) | 2026-12-16 | Passed | `native-windows` · Complete tray startup, shutdown and browser commands and exercise side-by-side x64 filter registrations. |
| [40](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49691665832) | 2026-12-16 | Passed | `native-windows` · Restore V299 timed S3/S4, capture protection, power plan checks and numbered tray icons. |

### 1–39 · Native Windows recorder and migration from v299

| Build | Date | Outcome | Changes |
| ---: | --- | --- | --- |
| [39](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49691048885) | 2026-12-16 | Passed | `native-windows` · Build a side-by-side Windows installer and test service setup, upgrades and uninstall. |
| [38](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49690670654) | 2026-12-16 | Passed | `native-windows` · Integrate the Windows notification area, status pipe and native recording folder dialog into the AOT host. |
| [37](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49688811210) | 2026-12-16 | Passed | Adopt Native AOT on main and remove the extra legacy import form below Load Settings. |
| [36](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49527641907) | 2026-12-15 | Passed | `native-windows` · Validate native JSON APIs and compare Native AOT with managed Windows builds [compare-packages]. |
| [35](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49526749330) | 2026-12-15 | Passed | `native-windows` · Prototype native Windows service with generated JSON contracts, MSXML6 themes and Task Scheduler bindings. |
| [34](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49525385277) | 2026-12-15 | Passed | Compress the Windows single-file recorder and benchmark startup against the baseline and partial trimming [compare-packages]. |
| [33](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49523898329) | 2026-12-15 | Passed | Return the selected folder to the browser and assert picker response bodies in Edge. |
| [32](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49489498172) | 2026-12-15 | Failed | Restore match-list search and classic path icons, add Windows tray folder picker and drive browsing. |
| [31](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49485221870) | 2026-12-15 | Passed | Restore V299 Auto-Add, match list editor, priorities and capture path browsing. |
| [30](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49472526906) | 2026-12-15 | Passed | Restore guide continuity and signal charts, schedule action 12 and monitor FileWriter progress. |
| [29](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49472245096) | 2026-12-15 | Passed | Complete standalone timer migration, V299 XML exports, numeric Auto-Add actions and managed folder controls. |
| [28](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49471777594) | 2026-12-15 | Passed | Migrate V299 guide metadata, history and group rules, report EPG coverage and test approved task output. |
| [27](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49471280396) | 2026-12-15 | Passed | Add opt-in HTTPS clients, task execution with approved aliases, persistent task output, tray and Edge coverage. |
| [26](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49470965730) | 2026-12-15 | Passed | Restart interrupted captures, record signal and TS diagnostics, add archive and keyboard controls. |
| [25](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49470632299) | 2026-12-15 | Passed | Reconcile future Auto-Add timers, import compound rules, add priorities and match criteria editor. |
| [24](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49464952841) | 2026-12-15 | Passed | Cover status and guide actions before inline click handlers, test schedule deletion too. |
| [23](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49464823940) | 2026-12-15 | Failed | Use one browser prompt for classic actions including named Auto-Add deletion, reject stale rule links. |
| [22](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49463316319) | 2026-12-15 | Passed | Render Calvi directly, guard repeated navigation and exercise 20 keyboard round trips. |
| [21](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49463006074) | 2026-12-15 | Passed | Submit classic confirmations once and report Auto-Add matches below schedules. |
| [20](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49461754188) | 2026-12-15 | Passed | Measure the published bundle in the package size report [compare-packages]. |
| [19](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49461206451) | 2026-12-15 | Passed | Bundle .NET into TVSchedulerPro.exe again and verify the published service [compare-packages]. |
| [18](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49460199216) | 2026-12-15 | Passed | Fix settings import scope, isolate login backups and test protected forms. |
| [17](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49459791764) | 2026-12-15 | Failed | Restore six classic General Options sections and apply recorder, guide, browser and security settings. |
| [16](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49459025948) | 2026-12-15 | Passed | Load private .NET DLLs from Runtime with the existing Windows service path [compare-packages]. |
| [15](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49456224764) | 2026-12-15 | Passed | Exclude unused hosting metadata, harden keyboard text rendering and test programme search. |
| [14](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49455935695) | 2026-12-15 | Failed | Bundle Windows runtime in the service executable and serve Calvi keyboard pages throughout the menu. |
| [13](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49451825342) | 2026-12-15 | Passed | Enable confirmed recording management and retention controls, align task rows with classic headings. |
| [12](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49451517179) | 2026-12-15 | Passed | Complete list imports, verify backups and test all seven settings pages on Windows. |
| [11](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49450953728) | 2026-12-15 | Passed | Enable classic settings, selective ZIP restore, themes, guide sources, tasks, SMTP and recording storage. |
| [10](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49440594693) | 2026-12-15 | Passed | Match original status times, channel rows, regional scans, search fields and EPG ordering. |
| [9](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49440178271) | 2026-12-15 | Passed | Fix the status page clock and test published classic screens in Edge. |
| [8](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49439909710) | 2026-12-15 | Failed | Render original TV Scheduler Pro templates and Calvi XSL in the Windows service. |
| [7](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49437177108) | 2026-12-15 | Passed | Update copyright year to 2027. |
| [6](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49437097158) | 2026-12-15 | Passed | Run Windows recorder build on main as well as native-windows. |
| [5](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49435478541) | 2026-12-15 | Passed | `native-windows` · Document isolated testing and rollback, support existing filters and run mocked interface checks. |
| [4](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49435293705) | 2026-12-15 | Passed | `native-windows` · Import pending timers and matching tuners without a JVM, arm wake timers and test native IPC. |
| [3](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49434835822) | 2026-12-15 | Passed | `native-windows` · Run the scheduler as a self-contained Windows service with local guide, timer and BDA recording UI. |
| [2](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49434299238) | 2026-12-15 | Passed | `native-windows` · Add durable Windows schedule store, channel import and XMLTV parsing. |
| [1](https://github.com/JCalvi/TVSchedulerPro/actions/runs/49434094188) | 2026-12-15 | Passed | `native-windows` · Build x64 capture helpers independently of Java and JNI. |
