# TVSP PVR backend

The native Kodi client is maintained separately at https://github.com/JCalvi/pvr.tvschedulerpro. TVSP retains the recording engine, channels, XMLTV guide, timers, recording metadata and capture allocation.

## Install for testing

Use a spare machine or test outside recording hours. Back up the application and %ProgramData%\TV Scheduler Pro Windows. Install the standard [Windows installer](https://github.com/JCalvi/TVSchedulerPro/actions/workflows/windows.yml) containing the PVR backend, or follow the manual ZIP upgrade instructions in [README.md](README.md). Keep the old binaries for rollback and verify an ordinary TVSP recording before installing Kodi.

Install the client matching your Kodi major version (21 or 22) from its independent build. Configure the access key and local port (8420 by default). Do not use other clients competing for the same hardware. See the client's README and TESTING.md.

## API and capture

The authenticated, loopback-only /api/pvr/v1 routes are implemented in PvrApi.cs and PvrLive.cs. See the [client API reference](https://github.com/JCalvi/pvr.tvschedulerpro/blob/main/API.md). The service continues to enforce the installation key and any configured web credentials; the client does not yet support optional extra credentials. No remote access is enabled.

A live view uses a temporary TS-Mux consumer on the existing multiplex producer. Only one viewer is supported initially. The live capture is limited to 4 GiB or two hours with a 5 GiB free-disk reserve; it requires the actual FileWriter position sidecar. Live sessions are reclaimed when a competing scheduled recording needs the tuner. Live playback and hardware preemption still require physical testing. Timeshifting is not implemented.

## Recordings and Kodi TV Shows

Kodi's TV → Recordings list is a catalogue of completed media in TVSP's configured capture folders (including subfolders and recordings from v299). It uses schedule history, capture XML and episode NFO metadata when available, and falls back to the filename and file timestamps. Recognised dated filenames such as `(2025-03-28 22-12) Hard Quiz.ts` use the programme name and capture date even without metadata. Local NFO thumbnails are supported inside the capture or artwork folders. No separate Kodi capture path is required. Linked folders/files, active captures, files still being written and files modified in the last ten seconds are excluded. TVSP invalidates the cached catalogue when a capture completes, configured paths change, metadata changes, or files are added, moved or removed. Kodi subscribes to an authenticated local event stream and refreshes recordings and timers when notified or on reconnect. External filesystem changes are coalesced after a short settling period. No periodic catalogue scan or recording-list polling is necessary; unknown durations may be zero. After an invalidation, unchanged XML/NFO fields are reused; file eligibility, artwork, and changed metadata are still checked. The web recordings response includes Server-Timing metrics for catalogue refresh or cache hits, metadata accesses and total page generation (visible in browser Network tools). If generating a Recordings page takes more than one second, TVSP writes a warning to the Windows Application event log (event ID 1101, category `TVSchedulerPro.Recordings`) with the total, catalogue, metadata, cache lock wait, time outside the catalogue and parsed/reused counts. Normal fast requests generate no additional warnings. The TVSP web recordings page uses the same metadata and the existing channel logo preference.

Kodi Record schedules a normal TVSP capture using its configured path selection, filename patterns and XML/NFO options. Matching guide metadata is retained while the requested recording time is preserved. The temporary live RAM buffer is separate and does not appear in the catalogue.

An existing Kodi TV Shows video source pointing to the same folder continues to work, with the same physical recordings and NFO files. PVR and library watched/resume state are separate. Discovery never grants TVSP automatic retention ownership of older files. Kodi and the TVSP keyboard Recordings menu support explicit, permanent deletion of completed recordings, including legacy files, after confirmation. Active, playing or changed files cannot be deleted. Stopping a recording from either interface finalizes the partial capture and pushes the updated timer state to Kodi and TVSP list pages. One-off timers can be edited; ongoing recordings can have their end extended. Kodi cancels or stops individual recurring occurrences without changing the recurrence. Cancelled Auto-Add occurrences stay suppressed. A partial recording stopped before the programme ends is not added to repeat history. Persistent event streams reconnect on connection loss; no periodic list polling.

## Source and licence

The backend remains part of TVSP, retaining its existing source notices and rights. The independently written GPL-3.0-or-later Kodi client and its third-party SDK/JSON attribution are documented in the new client repository. No historical TVSP source or third-party code has been relicensed by this split.
