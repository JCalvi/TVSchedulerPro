mpegts.js 1.8.2, npm distribution (dist/mpegts.js) with TVSP transport stream fixes.
Source: https://github.com/xqq/mpegts.js
Exact package: https://registry.npmjs.org/mpegts.js/-/mpegts.js-1.8.2.tgz
Package integrity: sha512-cZYMa5muASH55wrS6JK5IGkUqnCA96c0f+WdnW91jIK9s/N6NzjmTQDJNYg9A5u/G2Q5nj2b3w1Zwzze/9guxA==
SHA-256 of upstream dist/mpegts.js: bda31748736a69cb610c2edf4623e633f1f4f47b5bda83668c8d287e51b0c3a8
SHA-256 of the patched distributed JavaScript: 4a02ce6b7fc1f83bf2e10e0950ee34e36fd7a718717427c5f800269a90ce6895

TVSP modifications
- Recover alignment on three consecutive headers at 188/192/204-byte strides.
  Retain a bounded tail across network chunks. Check continuity per PID so
  unrelated byte slips preserve partial media, while loss or a discontinuity
  drops the affected assembly.
- Cache up to 64 CRC-checked programme maps, including those before the PAT.
  Select the first mapped service with a recognised media PES start, checking
  the PAT when available. Later PAT repeats do not reset the selection.
- Reassemble MPEG-1 Layer II audio frames across PES boundaries after checking
  consecutive frame headers. Discard partial frames on continuity loss.
- Route DVB private streams with descriptor 0x6a to the AC-3 parser. Only the
  assembled in-memory PMT copy changes. Decoding requires browser support.

Reproduce from the exact upstream package:
  node Windows/checks/patch-mpegts.cjs package/dist/mpegts.js Windows/Blue/javascript/vendor/mpegts.js
Test with node Windows/checks/test-mpegts-resync.cjs.
To also check a local H.264 excerpt with DVB AC-3 or MP2 audio at two network chunk sizes, run
  node Windows/checks/test-mpegts-resync.cjs Windows/Blue/javascript/vendor/mpegts.js Windows/checks/fixtures/remote-playback.ts sample.ts
Keep private recordings outside the repository.

Copyright (C) 2021 magicxqq; based on flv.js (Bilibili).
Apache-2.0. See mpegts-LICENSE.txt and mpegts.js.LICENSE.txt.
Bundled third-party libraries: es6-promise 4.2.8 and events 3.3.0 (MIT).
Their full licences are included. The upstream source map and corresponding source are available in the exact npm
package. The patched bundle omits the stale source map reference.
No third-party CDN or runtime npm installation is used.
