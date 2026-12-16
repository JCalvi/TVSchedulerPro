# TV Scheduler Pro PVR — experimental 0.1.0

A native Windows x64 Kodi 21/22 client and a versioned loopback-only TVSP API. Build both from this branch; the production TVSP service does not yet implement this API. This is an experimental live-TV candidate, not a release.

## Scope
Channel list, UTC XMLTV EPG, pending timers, one-off timer creation and cancellation, completed tracked recordings and authenticated HTTP byte-range playback. The client uses the local service port (8421 by default) and the TVSP access key. Optional additional web login is not yet supported by the client. Existing Auto-Add and repeating timers are read-only; editing, recording deletion, timeshift, remote access, periodic update notifications and channel groups are not implemented. Live TV is an experimental single-viewer HTTP MPEG-TS stream with recording priority, a 4 GiB/2 hour temporary capture limit and a 5 GiB disk free reserve. The FileWriter current-position sidecar must be enabled. A recording on another multiplex can terminate live viewing when tuners are exhausted. No hardware verification yet.

Keep the working recorder and its data backed up. Do not install over an active production recorder. No new runtime is installed by the C++ client. The API uses the existing server's authentication and does not allow remote access or arbitrary filesystem paths.

## Architecture
The native client uses WinHTTP for bounded JSON requests, Kodi VFS for recorded streams, and pinned Kodi SDK and nlohmann/json headers. TVSP remains the single authority for recording schedules and capture. Live sessions share Recorder's existing multiplex feed allocator, use a separate temporary TS-Mux consumer, and are reclaimed before recording conflicts. Live reads use the actual writer offset, not the preallocated file length. A circular timeshift buffer is future work.

Build with Windows VS2022 C++ and Python: `python Kodi/build.py 21` or `22` in a fresh checkout. CI builds both clients and runs the existing TVSP backend validation. No production repository publication until hardware and Kodi tests pass.
