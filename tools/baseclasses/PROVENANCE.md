# DirectShow base classes

TV Scheduler Pro builds its DirectShow support from source in this directory. The matching upstream tree is [Roman Ryltsov’s Windows classic samples fork](https://github.com/roman380/Windows-classic-samples/tree/3df37088fa2765bb5e1f8071220b492752c56727/Samples/Win7Samples/multimedia/directshow/baseclasses/) at commit `3df37088fa2765bb5e1f8071220b492752c56727` (21 January 2025). The fork carries the [Microsoft MIT licence](https://github.com/roman380/Windows-classic-samples/blob/3df37088fa2765bb5e1f8071220b492752c56727/LICENSE). The permission notice is included in [NOTICE.md](../../NOTICE.md).

The sources appear together in TVSP’s [initial import](https://github.com/JCalvi/TVSchedulerPro/commit/b09a588). The matching fork establishes a reproducible source baseline. The import history does not record the original download location.

## What differs

Compared with [Microsoft’s samples](https://github.com/microsoft/Windows-classic-samples/tree/434f6002bdf9cf9829406c3ff2b33387982d6168/Samples/Win7Samples/multimedia/directshow/baseclasses/), the Ryltsov fork accounts for the implementation differences, including Win32 API choices, Unicode handling and compiler fixes. Against the pinned fork, all 31 C++ files and 34 headers match after normalising CRLF and trimming outer whitespace. Only the following headers differ.

| Header | Changed include directives |
| --- | ---: |
| dxmperf.h | 1 |
| refclock.h | 1 |
| streams.h | 28 |

The 30 directives use angle brackets in TVSP and quotes upstream. The included filenames are unchanged. TVSP supplies the local include directory through `BaseClasses.vcxproj`. The comparison covers 67 files listed by the project plus `checkbmi.h`. Visual Studio project and solution files are separate build configuration.

## Reproduce

From the TVSP repository root with Git and Python 3.10 or newer, run the following commands. The verifier reads Git objects without checking out or executing upstream code.

```sh
git clone --no-checkout --single-branch --branch directshow https://github.com/roman380/Windows-classic-samples.git ../tvsp-directshow-reference
python tools/baseclasses/verify-source.py ../tvsp-directshow-reference
```

Keep the upstream notices with distributed packages. The base classes are statically linked support code. TVSP does not distribute a separately signed upstream library. Disclose this dependency and the include differences when requesting signing approval.
