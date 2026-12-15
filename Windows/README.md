# TV Scheduler Pro for Windows

Experimental Windows 10+ x64 recorder. This branch retains the old sources for reference. The Windows build uses self-contained .NET 10 for scheduling, storage and the local website. The existing C++ DirectShow tools handle the transport stream. It skips the JNI library, Java wrapper, JARs and JRE. No .NET runtime installation is required on the recording PC. The C++ tools require the x64 Visual C++ runtime and a BDA tuner driver.

**Keep the working installation and a backup.** The Windows build and live hardware path still require verification. Test on a spare machine or outside recording hours. Both applications can compete for the same tuners, and the native tools still write to the original log directory.

## Build

Use a VS 2022 Developer PowerShell with Desktop development with C++, v143, Windows SDK and the .NET 10 SDK. Run from the repository root.

```powershell
.\Windows\build.ps1
```

This runs the managed tests, publishes for win-x64, builds BaseClasses and six native targets, then exercises discovery, scan, graph start and named-event shutdown using the C++ test modes. Those modes do not record live TV. The complete output is Windows\dist. The Windows recorder workflow runs the same script on branch pushes.

## First test on a PC already using x64 TV Scheduler Pro

1. Stop the original recorder outside recording hours. Keep its x64 filters installed.
2. Copy the **contents** of dist to a new folder named C:\Program Files\TVSP Windows. Use elevated 64-bit PowerShell for installation.

```powershell
Set-Location 'C:\Program Files\TVSP Windows'
.\install.ps1 -UseExistingFilters
Get-Content "$env:ProgramData\TV Scheduler Pro Windows\access.txt"
```

To record to an existing local folder, append `-RecordingFolder 'D:\TV'` to the installation command. Give SYSTEM write access and grant the playback account read access.

On a clean test machine without registered filters, omit the switch to register the two packaged x64 filters globally. Registration changes which binaries other DirectShow clients use. The script creates an automatic LocalSystem service called TVSPWindows. It requires a new data directory and restricts it to administrators and SYSTEM. The default recordings folder inherits those permissions.

3. Visit [the local recorder](http://127.0.0.1:8421/) on the recorder PC. Enter the access key. The interface is loopback only.
4. Under Setup, find and select tuners or import a copy of the original sof\CaptureDevices.sof. Only currently detected IDs are selected. Import xml\Channels.xml from the original %ProgramData%\TV Scheduler Pro directory, or scan a frequency in kHz with bandwidth in MHz. A matching channel name replaces its tuning details. Scanning can delay recording starts, so avoid scanning near scheduled recordings.
5. Record a short test on one channel. Check playback and duration in %ProgramData%\TV Scheduler Pro Windows\Recordings. Test concurrent channels on one frequency, then different frequencies. Check stop, disk space, restart, conflicts and wake from sleep. Enable wake timers in Windows power settings if supported.
6. Import uncompressed XMLTV and map differing IDs. The service checks the new guide.xml every minute for replacements. Use atomic file replacement when updating externally. Guide auto-add matches an exact title on one channel, ignoring case. Removing a rule leaves timers already scheduled. Cancelling a timer prevents that occurrence being added again automatically.
7. Import a copy of sof\Times.sof only once ready to record. Pending, running and restart entries with time remaining become individual timers. Missing channels are reported. Check dates and durations before relying on them. The bounded reader handles a subset of the Java serialization format and has only a synthetic fixture. It never executes serialized classes. Recreate future repeat patterns and auto-add rules manually.

## Limits and rollback

This is a new interface and service. Legacy API clients, tray integration, remote access, advanced matching, email, custom tasks, archive and retention policies, filename templates, multiple recording paths and detailed telemetry have not been ported. Timers support one-off, finite daily and weekly repeats. Overloaded tuners cause a conflict until capacity returns, so recordings can start late. A failed graph requires manual rescheduling. Interrupted recordings resume to a separate file. The native tools retain their original ANSI path restrictions.

To return to the original service after using existing filters, run the following in elevated PowerShell and restart the original service. The new data and recordings stay in place.

```powershell
Stop-Service TVSPWindows
sc.exe delete TVSPWindows
```

If you registered the packaged filters over existing ones, re-register the original x64 FileWriter.ax and TSMemoryShare.ax with 64-bit regsvr32 before restarting the old service. Keep both binaries in place until their registrations have been restored.
