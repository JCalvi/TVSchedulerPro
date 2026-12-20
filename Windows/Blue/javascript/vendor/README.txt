mpegts.js 1.8.2, npm distribution (dist/mpegts.js) with a TVSP packet resynchronisation patch.
Source: https://github.com/xqq/mpegts.js
Exact package: https://registry.npmjs.org/mpegts.js/-/mpegts.js-1.8.2.tgz
Package integrity: sha512-cZYMa5muASH55wrS6JK5IGkUqnCA96c0f+WdnW91jIK9s/N6NzjmTQDJNYg9A5u/G2Q5nj2b3w1Zwzze/9guxA==
SHA-256 of upstream dist/mpegts.js: bda31748736a69cb610c2edf4623e633f1f4f47b5bda83668c8d287e51b0c3a8
SHA-256 of the patched distributed JavaScript: 3c22d512c4c9c6fa35a1fb8ff30e051a0b3e4d65032ddc8de40db1f6ac6a9e33

TVSP modification: when the TS sync byte is invalid, scan for three consecutive
packet headers (188/192/204-byte stride), discard incomplete PES/section data,
and resume parsing. Retain a bounded tail across network chunks. Original
recording bytes are never changed. Reproduce from the exact upstream package:
  node Windows/checks/patch-mpegts.cjs package/dist/mpegts.js Windows/Blue/javascript/vendor/mpegts.js
Test with node Windows/checks/test-mpegts-resync.cjs.

Copyright (C) 2021 magicxqq; based on flv.js (Bilibili).
Apache-2.0. See mpegts-LICENSE.txt and mpegts.js.LICENSE.txt.
Bundled third-party libraries: es6-promise 4.2.8 and events 3.3.0 (MIT).
Their full licences are included. The upstream source map and corresponding source are available in the exact npm
package. The patched bundle omits the stale source map reference.
No third-party CDN or runtime npm installation is used.
