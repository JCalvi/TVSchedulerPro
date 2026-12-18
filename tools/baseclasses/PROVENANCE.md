# DirectShow base classes

The recorder build compiles `BaseClasses.vcxproj`. The [Microsoft Windows classic samples](https://github.com/microsoft/Windows-classic-samples/tree/434f6002bdf9cf9829406c3ff2b33387982d6168/Samples/Win7Samples/multimedia/directshow/baseclasses/) contain corresponding DirectShow source files. The [upstream MIT notice](https://github.com/microsoft/Windows-classic-samples/blob/434f6002bdf9cf9829406c3ff2b33387982d6168/LICENSE) for the common sample code is reproduced in [TVSP's notices](../../NOTICE.md).

## Comparison scope

At [TVSP revision 99a37fe5](https://github.com/JCalvi/TVSchedulerPro/tree/99a37fe57435ba96acb8f03e372f262282776bd1/tools/baseclasses), 44 of the 67 C++ and header files listed by the project matched the Microsoft sample after removing carriage returns and trimming leading and trailing whitespace from each file. The following 23 files differed.

- `amfilter.cpp`
- `combase.cpp`
- `cprop.cpp`
- `ctlutil.cpp`
- `dllentry.cpp`
- `dllsetup.cpp`
- `outputq.cpp`
- `perflog.cpp`
- `pstream.cpp`
- `pullpin.cpp`
- `renbase.cpp`
- `schedule.cpp`
- `transfrm.cpp`
- `transip.cpp`
- `videoctl.cpp`
- `winutil.cpp`
- `wxdebug.cpp`
- `wxutil.cpp`
- `combase.h`
- `dxmperf.h`
- `refclock.h`
- `streams.h`
- `wxutil.h`

Differences include header filename casing, Unicode handling, Windows API calls and debug code. This comparison identifies shared source. It does not establish the history or licensing of every difference. Retain the original notices and verify the origin of the changes before including any affected binaries in a signing request.
