# TVSP PVR backend preview

The native Kodi client is maintained separately at https://github.com/JCalvi/pvr.tvschedulerpro. TVSP retains the recording engine, channels, XMLTV guide, timers, recording metadata and capture allocation.

## Install for testing

Use a spare machine or test outside recording hours. Back up the application and %ProgramData%\TV Scheduler Pro Windows. Stop the TVSPWindows service and extract the matching [backend preview artifact](https://github.com/JCalvi/TVSchedulerPro/actions/workflows/kodi-preview.yml) into the existing TVSP Windows application directory. Restart the service. Keep the old binaries for rollback and verify an ordinary TVSP recording before installing Kodi. The backend is not published to the production branch.

Install the client matching your Kodi major version (21 or 22) from its independent build. Configure the access key and local port (8421 by default). Do not use other clients competing for the same hardware. See the client's README and TESTING.md.

## API and capture

The authenticated, loopback-only /api/pvr/v1 routes are implemented in PvrApi.cs and PvrLive.cs. See the [client API reference](https://github.com/JCalvi/pvr.tvschedulerpro/blob/main/API.md). The service continues to enforce the installation key and any configured web credentials; the client does not yet support optional extra credentials. No remote access is enabled.

A live view uses a temporary TS-Mux consumer on the existing multiplex producer. Only one viewer is supported initially. The live capture is limited to 4 GiB or two hours with a 5 GiB free-disk reserve; it requires the actual FileWriter position sidecar. Live sessions are reclaimed when a competing scheduled recording needs the tuner. Live playback and hardware preemption still require physical testing. Timeshifting is not implemented.

## Source and licence

The backend remains part of TVSP, retaining its existing source notices and rights. The independently written GPL-3.0-or-later Kodi client and its third-party SDK/JSON attribution are documented in the new client repository. No historical TVSP source or third-party code has been relicensed by this split.
