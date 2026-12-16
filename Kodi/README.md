# TV Scheduler Pro PVR — experimental 0.1.0

A native Windows x64 Kodi 21/22 client and a versioned loopback-only TVSP API. Build both from this branch; the production TVSP service does not yet implement this API. This is an unverified first candidate, not a release.

## Scope
Channel list, UTC XMLTV EPG, pending timers, one-off timer creation and cancellation, completed tracked recordings and authenticated HTTP byte-range playback. The client uses the local service port (8421 by default) and the TVSP access key. Optional additional web login is not yet supported by the client. Existing Auto-Add and repeating timers are read-only; editing, recording deletion, live TV, timeshift, remote access, periodic update notifications and channel groups are not implemented. Kodi TV channels are listed for EPG and scheduling, not yet live playback.

Keep the working recorder and its data backed up. Do not install over an active production recorder. No new runtime is installed by the C++ client. The API uses the existing server's authentication and does not allow remote access or arbitrary filesystem paths.

## Architecture
The native client uses WinHTTP for bounded JSON requests, Kodi VFS for recorded streams, and pinned Kodi SDK and nlohmann/json headers. TVSP remains the single authority for recording schedules and capture. Future live sessions must integrate with Recorder's existing multiplex feed allocator; live sessions will never preempt scheduled recordings. Timeshift must use the actual writer offset, not the preallocated file length.

Build with Windows VS2022 C++ and Python: `python Kodi/build.py 21` or `22` in a fresh checkout. CI builds both clients and runs the existing TVSP backend validation. No production repository publication until hardware and Kodi tests pass.
