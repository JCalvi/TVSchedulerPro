# TV Scheduler Pro licence and notices

TV Scheduler Pro is free software. You may redistribute and modify the project's own code under the GNU General Public License as published by the Free Software Foundation, either version 3 or, at your option, any later version (SPDX `GPL-3.0-or-later`). This includes the Windows recorder, its web interface and tray, TVSP capture code and project build scripts, except where separate terms apply. See [LICENSE](LICENSE) for the full text.

TV Scheduler Pro is provided without warranty, including any implied warranty of merchantability or fitness for a particular purpose.

Copyright (c) 2026 John Calvi — TV Scheduler Pro Windows edition. Earlier TV Scheduler Pro contributions retained in this edition include copyright (c) 2010–2026 John Calvi and copyright (c) 2009 Blue Bit Solutions. Individual files preserve original authors, dates and licence terms. Preserve these notices when redistributing the software. This notice does not change the terms of third-party code, artwork, datasets or other separately licensed material.

## Corresponding source

For an official Windows package, open the [TV Scheduler Pro releases](https://github.com/JCalvi/TVSchedulerPro/releases) and choose the tag matching the installed version, for example `v1.0.198` for version `1.0.198`. Download **Source code (zip)** from that release. Source is available without charge and includes the project build and installer scripts. The package's `SOURCE.txt` identifies the exact revision for GitHub builds.

See the repository README for prerequisites. Run `Windows\build.ps1` to build the recorder. The Windows workflow in `.github/workflows/windows.yml` shows the build, test and Inno Setup compilation steps. The installer tests install and remove services on a disposable runner.

## Components and data

- The Windows application uses .NET Native AOT, Windows Services hosting and ProtectedData. See the [.NET runtime notices](https://github.com/dotnet/runtime/blob/release/10.0/THIRD-PARTY-NOTICES.TXT) and the MIT licence below.
- The DirectShow base classes in `tools/baseclasses` match [Roman Ryltsov’s fork of Microsoft’s Windows classic samples](https://github.com/roman380/Windows-classic-samples/tree/3df37088fa2765bb5e1f8071220b492752c56727/Samples/Win7Samples/multimedia/directshow/baseclasses/) except for include delimiters and formatting. The [MIT licence](https://github.com/roman380/Windows-classic-samples/blob/3df37088fa2765bb5e1f8071220b492752c56727/LICENSE) is reproduced below for the sample code. Preserve the original copyright headers. See [source comparison and verification](https://github.com/JCalvi/TVSchedulerPro/blob/main/tools/baseclasses/PROVENANCE.md).
- Windows builds use the [Inno Setup](https://jrsoftware.org/isinfo.php) installer by Jordan Russell and Martijn Laan. Its own terms apply to the installer engine.
- The Australian station list uses [ACMA broadcast transmitter data](https://www.acma.gov.au/list-transmitters-licence-broadcast), adapted for TVSP tuning. Original ACMA workbook snapshots and derived Australian frequency data are attributed to the Australian Communications and Media Authority under [Creative Commons Attribution 2.5 Australia](https://creativecommons.org/licenses/by/2.5/au/). The workbook is cached without modification; the distributed station list is adapted to TVSP's tuning format. ACMA does not endorse TVSP and source data may contain errors. Station updates may change independently of the program version. Programme guide feeds, station logos and recordings remain subject to their respective rights.
- Remote playback can call an external, independently installed FFmpeg executable. TV Scheduler Pro does not redistribute FFmpeg or x264.
- Remote browser playback includes the [mpegts.js 1.8.2](https://github.com/xqq/mpegts.js) distribution (Apache-2.0, copyright magicxqq; based on flv.js), including es6-promise and events (MIT). TVSP modifies its TS demultiplexer to select recorded services, recover packet alignment using per-stream continuity, recognise DVB AC-3 audio and reassemble split MP2 frames. The reproducible patch is in `Windows/checks/patch-mpegts.cjs`. The exact package, integrity hash, source link and full licence texts are bundled under `Classic/javascript/vendor/` (repository `Windows/Blue/javascript/vendor/`).
- The [Kodi PVR client](https://github.com/JCalvi/pvr.tvschedulerpro) is distributed separately. See its repository for its own notices and dependencies.

## Tray update verification

[Sigstore and Tuf for .NET](https://github.com/mitchdenny/sigstore-dotnet) 1.2.0

The MIT License (MIT)

Copyright (c) 2026 Mitch Denny

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

[BouncyCastle.Cryptography](https://github.com/bcgit/bc-csharp) 2.7.0

MIT License (https://opensource.org/licenses/MIT)

Copyright (c) 2000-2026 The Legion of the Bouncy Castle Inc. (https://www.bouncycastle.org).
Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
associated documentation files (the "Software"), to deal in the Software without restriction,
including without limitation the rights to use, copy, modify, merge, publish, distribute,
sub license, and/or sell copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions: The above copyright notice and this
permission notice shall be included in all copies or substantial portions of the Software.

**THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT
OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.**

## .NET runtime licence

The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## Microsoft Windows classic samples licence for common DirectShow code

The MIT License (MIT)

Copyright (c) Microsoft Corporation

Permission is hereby granted, free of charge, to any person obtaining a copy
 of this software and associated documentation files (the "Software"), to deal
 in the Software without restriction, including without limitation the rights
 to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
 copies of the Software, and to permit persons to whom the Software is
 furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
 all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
 IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
 FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
 AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
 LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
 OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
 THE SOFTWARE.
