# Only exercise installation on a disposable Windows runner.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'Requires a GitHub-hosted runner' }
Set-Location (Join-Path $PSScriptRoot '..')
$compiler = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
if (!(Test-Path $compiler)) {
    choco install innosetup --yes --no-progress
    if ($LASTEXITCODE) { throw 'Cannot install Inno Setup' }
}
& $compiler "/DBuildNumber=$env:GITHUB_RUN_NUMBER" Setup.iss
if ($LASTEXITCODE) { throw 'Installer compilation failed' }
$root = Join-Path $env:ProgramData 'TV Scheduler Pro Windows'
$app = Join-Path $env:ProgramFiles 'TVSP Windows'
$setup = (Resolve-Path 'installer\TVSchedulerPro-Setup-x64.exe').Path
if ((Get-Service TVSPWindows -ErrorAction SilentlyContinue) -or (Test-Path $app)) { throw 'Existing installation detected' }
# The preceding browser test creates a synthetic profile. Retain it for benchmarks.
if (!(Test-Path "$root\backup.zip")) { throw 'Missing Edge test profile' }
$old = "$root-edge-$env:GITHUB_RUN_ID"
Move-Item -LiteralPath $root -Destination $old
function Invoke-SetupTest([string]$binary,[string]$step) {
    $log = "$env:RUNNER_TEMP\$step.log"
    $proc=Start-Process $binary -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=`"$log`"" -Wait -PassThru
    if ($proc.ExitCode) {
        Select-String -Path $log -Pattern "error|failed|exception|cannot"
        Get-Content $log -Tail 32
        throw "$step failed ($($proc.ExitCode))"
    }
}
function Confirm-Recorder {
    if (Test-Path "$app\win\ffmpeg") { throw 'Bundled FFmpeg folder still present' }
    foreach ($name in 'LICENSE','NOTICE.md','CODE_SIGNING.md','PRIVACY.md','SOURCE.txt') {
        if ((Get-FileHash "$app\$name").Hash -ne (Get-FileHash "dist\$name").Hash) {
            throw "Missing or changed installed notice: $name"
        }
    }
    if (!(Select-String -LiteralPath "$app\SOURCE.txt" -SimpleMatch "$env:GITHUB_SHA.zip" -Quiet)) {
        throw 'Missing source revision'
    }
    $svc = Get-CimInstance Win32_Service -Filter "Name='TVSPWindows'"
    if ($svc.Description -ne 'Manages digital TV tuners, programme guides and scheduled recordings, and streams live TV to Kodi.') { throw 'Incorrect TVSPWindows description' }
    if ((Get-Service TVSPWindows).Status -ne 'Running') { throw 'Service did not start' }
    $response=Invoke-WebRequest 'http://localhost:8420/' -NoProxy -TimeoutSec 10
    if ($response.StatusCode -ne 200) { throw 'Recorder unavailable' }
    $expected = "1.0.$env:GITHUB_RUN_NUMBER.0"
    $actual = (Get-Item "$app\TVSchedulerPro.exe").VersionInfo.FileVersion
    if ($actual -ne $expected) { throw "Installed executable version $actual does not match $expected" }
    if (!(Test-Path "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\Startup\TV Scheduler Pro Windows.lnk")) { throw 'Startup shortcut missing' }
}
Invoke-SetupTest $setup 'install'
$welcome = "Installer welcome: Setup will install TV Scheduler Pro Windows v1.0.$env:GITHUB_RUN_NUMBER and"
if (!(Select-String -LiteralPath "$env:RUNNER_TEMP\install.log" -SimpleMatch $welcome -Quiet)) {
    throw "Installer welcome text does not show the expected version"
}
Confirm-Recorder
$policy = 'HKLM:\SYSTEM\CurrentControlSet\Services\TVSPWindows'
$defaults = (sc.exe qfailure TVSPWindows) -join ' '
if ($LASTEXITCODE -or $defaults -notmatch '86400.*10000.*30000.*300000') { throw "Unexpected recovery settings $defaults" }
sc.exe failure TVSPWindows reset= 43200 actions= restart/45000
if ($LASTEXITCODE) { throw 'Could not stage custom service recovery' }
$custom = [Convert]::ToBase64String((Get-ItemPropertyValue $policy FailureActions))
# Exercise the actual silent installer with a recording due while Setup is open.
function Stop-TestRecorder {
    $hostProcess = Get-Process -Id (Get-CimInstance Win32_Service -Filter "Name='TVSPWindows'").ProcessId
    Stop-Service TVSPWindows
    if (!$hostProcess.WaitForExit(15000)) { throw 'Recorder did not exit' }
    $hostProcess.Dispose()
}
Stop-TestRecorder
$schedule = "$root\schedule.json"
$clean = [IO.File]::ReadAllBytes($schedule)
$start = [DateTimeOffset]::UtcNow.AddMinutes(5)
$fixtureProfile=Get-Content $schedule -Raw | ConvertFrom-Json
$fixtureProfile.Channels=@{Test=@{Name='Test'; Frequency=226500; Bandwidth=7; ProgramId=1}}
$fixtureProfile.Jobs=@(@{Id=[guid]::NewGuid().ToString(); Status='Waiting'; File=''; Show=@{
        Channel='Test'; Title='Setup guard'; Start=$start.ToString('o'); End=$start.AddHours(1).ToString('o'); Description=''
    }})
$fixtureProfile | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $schedule -Encoding utf8NoBOM
Start-Service TVSPWindows
Confirm-Recorder
$beforeGuard=(Get-CimInstance Win32_Service -Filter "Name='TVSPWindows'").ProcessId
$guardLog="$env:RUNNER_TEMP\guard.log"
$blocked=Start-Process $setup -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=`"$guardLog`"" -Wait -PassThru
if (!$blocked.ExitCode -or !(Select-String -Path $guardLog -SimpleMatch 'Setup cannot confirm a safe recording window' -Quiet) -or
    (Get-CimInstance Win32_Service -Filter "Name='TVSPWindows'").ProcessId -ne $beforeGuard) {
    throw 'Setup failed to protect an imminent recording'
}
Stop-TestRecorder
[IO.File]::WriteAllBytes($schedule,$clean)
Start-Service TVSPWindows
Confirm-Recorder
$key=(Get-FileHash "$root\access.txt").Hash
Set-Content "$root\keep.txt" 'fixture'
sc.exe description TVSPWindows "Old description"
if ($LASTEXITCODE) { throw 'Cannot prepare upgrade description test' }
# Upgrade a recorder with a missing machine certificate on a real local interface.
$ip = [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() |
    Where-Object OperationalStatus -eq 'Up' | ForEach-Object { $_.GetIPProperties().UnicastAddresses } |
    ForEach-Object Address | Where-Object { $_.AddressFamily -eq 'InterNetwork' -and ![Net.IPAddress]::IsLoopback($_) } |
    Select-Object -First 1
if (!$ip) { throw 'Missing test interface' }
$config = "$root\listener.json"
@{ LocalPort=8420; Address=$ip.ToString(); Port=18443; Thumbprint=('0'*40); WebRules=@('192.0.2.1 = RRR') } |
    ConvertTo-Json | Set-Content -LiteralPath $config -Encoding utf8
$original=(Get-FileHash $config).Hash
# Simulate the obsolete private helper on an upgrade from 236.
New-Item -ItemType Directory "$app\win\ffmpeg" | Out-Null
Set-Content "$app\win\ffmpeg\ffmpeg.exe" 'old helper'
Set-Content "$app\win\ffmpeg\x264.tar.gz" 'old source'
# A silent install skips the post-install tray launch. Start the actual tray
# so this upgrade exercises the normal WM_CLOSE path, including its exit code.
$exe = "$app\TVSchedulerPro.exe"
# Reproduce build 246 by hiding the real updater after its window is ready.
Add-Type -Namespace TVSPTest -Name Window -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool ShowWindow(System.IntPtr hwnd, int command);
'@
$updater = Start-Process -FilePath $exe -ArgumentList '--check-updates' -WindowStyle Hidden -PassThru
$tray = Start-Process -FilePath $exe -ArgumentList '--tray' -PassThru
try {
    Start-Sleep -Seconds 2
    if ($tray.HasExited) { throw 'Installed tray exited before upgrade' }
    for ($i=0; $i -lt 100 -and !$updater.HasExited; $i++) {
        $updater.Refresh()
        if ($updater.MainWindowHandle -ne 0) { break }
        Start-Sleep -Milliseconds 100
    }
    if ($updater.HasExited -or $updater.MainWindowTitle -ne 'TV Scheduler Pro - Check for Updates' -or
        ![TVSPTest.Window]::ShowWindow($updater.MainWindowHandle, 0)) { throw 'Cannot hide installed update window' }
    Invoke-SetupTest $setup 'upgrade'
if ([Convert]::ToBase64String((Get-ItemPropertyValue $policy FailureActions)) -ne $custom) {
    throw 'Upgrade changed custom service recovery'
}
    if (!$updater.WaitForExit(5000) -or $updater.ExitCode -ne 0 -or
        !(Select-String -LiteralPath "$env:RUNNER_TEMP\upgrade.log" -SimpleMatch "Requested TVSP updater shutdown for PID $($updater.Id)." -Quiet)) {
        throw 'Setup did not close the hidden updater gracefully'
    }
    if (!$tray.WaitForExit(5000) -or $tray.ExitCode -ne 0) { throw 'Tray did not exit gracefully' }
    if (!(Select-String -LiteralPath "$env:RUNNER_TEMP\upgrade.log" -SimpleMatch "Requested TVSP tray shutdown for PID $($tray.Id)." -Quiet)) {
        throw 'Upgrade did not request shutdown of the installed tray'
    }
} finally {
    if (!$tray.HasExited) { $tray.Kill() }
    $tray.Dispose()
    if (!$updater.HasExited) { $updater.Kill() }
    $updater.Dispose()
}
Confirm-Recorder
if ((Get-FileHash $config).Hash -ne $original) { throw 'Startup overwrote saved LAN settings' }
if ([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners().Port -contains 18443) { throw 'Unexpected LAN listener' }
Write-Host 'Missing LAN certificate upgrade retained localhost and settings with HTTPS disabled'
Remove-Item -LiteralPath $config
if ((Get-FileHash "$root\access.txt").Hash -ne $key) { throw 'Upgrade changed key' }
Invoke-SetupTest "$app\unins000.exe" 'uninstall'
if ((Get-Service TVSPWindows -ErrorAction SilentlyContinue) -or (Test-Path "$app\TVSchedulerPro.exe")) { throw 'Incomplete uninstall' }
if (!(Test-Path "$root\keep.txt") -or (Get-FileHash "$root\access.txt").Hash -ne $key) { throw 'Uninstall altered data' }
# Disposable runner: sentinel registrations for v299, never invoked by TVSP.
$legacy=@{
    'FileWriter.ax'=@('{F29F52D4-7C92-4B7C-B8AC-479767AFDF7C}')
    'TSMemoryShare.ax'=@('{92FE2AAA-262B-4C9B-A204-7BE9C1067A3C}','{A1E74C38-7A02-459A-9EE4-1597AE1849A8}')
}
$filters=@{
    'FileWriter.ax'=@('{04CBCC68-DD26-4005-92CD-E73817624836}')
    'TSMemoryShare.ax'=@('{5C1EE80D-0C99-45D2-9C26-ECDD6F9CD5A7}','{E517C41B-DD4A-4546-A835-69E49FB0828D}')
}
function Check-Filters([string]$directory) {
    foreach ($file in $filters.Keys) {
        foreach ($id in $filters[$file]) {
            $keyPath="HKLM:\SOFTWARE\Classes\CLSID\$id\InprocServer32"
            if (!$directory) {
                if (Test-Path $keyPath) { throw "Filter left registered $file" }
            } elseif ((Get-Item $keyPath).GetValue('') -ne (Resolve-Path "$directory\$file").Path) {
                throw "Incorrect registration for $file"
            }
        }
    }
}
Check-Filters ''
function Check-Legacy {
    foreach ($file in $legacy.Keys) {
        foreach ($id in $legacy[$file]) {
            $key=Get-Item "HKLM:\SOFTWARE\Classes\CLSID\$id\InprocServer32"
            if ($key.GetValue('') -ne "$env:RUNNER_TEMP\v299\$file") { throw "Legacy registration changed for $id" }
        }
    }
}
foreach ($file in $legacy.Keys) {
    foreach ($id in $legacy[$file]) {
        $key="HKLM:\SOFTWARE\Classes\CLSID\$id\InprocServer32"
        if (Test-Path $key) { throw 'Unexpected existing legacy filter on CI' }
        New-Item $key -Force | Out-Null
        Set-Item -LiteralPath $key -Value "$env:RUNNER_TEMP\v299\$file"
    }
}
Check-Legacy
Invoke-SetupTest $setup 'side-by-side'
Confirm-Recorder
Check-Filters "$app\win"
function Confirm-PrivateFilters {
    foreach ($helper in 'StreamProducer','StreamConsumer') {
        & "$app\win\$helper.exe" -check-filters
        if ($LASTEXITCODE) { throw "Private DirectShow activation failed for $helper" }
    }
}
Confirm-PrivateFilters
Check-Legacy
# Confirm the packaged filters work without their own registrations.
foreach ($file in $filters.Keys) {
    $path=(Resolve-Path "$app\win\$file").Path
    if ((Start-Process regsvr32.exe -ArgumentList ('/u /s "'+$path+'"') -Wait -PassThru).ExitCode) { throw "Cannot unregister $file" }
}
Check-Filters ''
Confirm-PrivateFilters
Write-Host 'Both helpers activated bundled filters without registration'
# Upgrade must repair an incomplete pair as well as a missing writer.
$path=(Resolve-Path 'dist\win\TSMemoryShare.ax').Path
if ((Start-Process regsvr32.exe -ArgumentList ('/s "'+$path+'"') -Wait -PassThru).ExitCode) { throw 'Cannot stage partial registration' }
Remove-Item -LiteralPath ('HKLM:\SOFTWARE\Classes\CLSID\'+$filters['TSMemoryShare.ax'][0]+'\InprocServer32') -Recurse
# Simulate an unreachable tray without hanging a real desktop. On this
# disposable runner only, substitute a windowless sleeper until setup copies
# the real binary back. Leave a lookalike outside the install directory.
$recorder = Get-Process -Id (Get-CimInstance Win32_Service -Filter "Name='TVSPWindows'").ProcessId
Stop-Service TVSPWindows
if (!$recorder.WaitForExit(15000)) { throw 'Service process still running before fixture setup' }
$recorder.Dispose()
$fixture = Join-Path $env:RUNNER_TEMP 'tray-fixture'
New-Item -ItemType Directory -Path $fixture -Force | Out-Null
$other = Join-Path $fixture 'TVSchedulerPro.exe'
@'
class Fixture {
    static void Main(string[] args) {
        System.Threading.Thread.Sleep(args[0] == "--tray-extra" || args.Length > 1 && args[0] == "--check-updates" ? 22000 : 180000);
    }
}
'@ | Set-Content -LiteralPath "$fixture\Fixture.cs" -Encoding ascii
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe "/out:$other" "$fixture\Fixture.cs"
if ($LASTEXITCODE) { throw 'Cannot create tray shutdown fixture' }
Copy-Item -LiteralPath $other -Destination $exe -Force
$unreachable = Start-Process $exe -ArgumentList '--tray --startup' -PassThru
$helper = Start-Process $exe -ArgumentList '--tray-extra' -PassThru
$stuckUpdate = Start-Process $exe -ArgumentList '--check-updates' -PassThru
$extraArgs = Start-Process $exe -ArgumentList '--check-updates extra' -PassThru
$otherUpdate = Start-Process $other -ArgumentList '--check-updates' -PassThru
$unrelated = Start-Process $other -ArgumentList '--tray' -PassThru
try {
    Invoke-SetupTest $setup 'repair-partial'
    if (!$unreachable.HasExited -or $unreachable.ExitCode -ne 1 -or
        !(Select-String -LiteralPath "$env:RUNNER_TEMP\repair-partial.log" -SimpleMatch "Ended remaining TVSP tray PID $($unreachable.Id) after grace period." -Quiet)) {
        throw 'Upgrade did not recover from an unreachable startup tray'
    }
    if (!$stuckUpdate.HasExited -or $stuckUpdate.ExitCode -ne 1 -or
        !(Select-String -LiteralPath "$env:RUNNER_TEMP\repair-partial.log" -SimpleMatch "Ended remaining TVSP updater PID $($stuckUpdate.Id) after grace period." -Quiet)) {
        throw 'Setup did not recover from an unreachable updater'
    }
    if (!$extraArgs.HasExited -or $extraArgs.ExitCode -ne 0 -or $otherUpdate.HasExited) {
        throw 'Setup affected an unrelated updater command or installation'
    }
    if (!$helper.HasExited -or $helper.ExitCode -ne 0 -or $unrelated.HasExited) {
        throw 'Setup affected a non-tray process or another installation'
    }
} finally {
    foreach ($child in $unreachable,$helper,$unrelated,$stuckUpdate,$extraArgs,$otherUpdate) {
        if (!$child.HasExited) { $child.Kill(); $child.WaitForExit() }
        $child.Dispose()
    }
}
Confirm-Recorder
Check-Filters "$app\win"
Confirm-PrivateFilters
foreach ($arg in '-unregister','-register') {
    & "$app\TVSchedulerPro.exe" $arg
    if ($LASTEXITCODE -or (Get-ItemPropertyValue HKCU:\Software\TVSPWindows\Tray SkipStartup) -ne [int]($arg -eq '-unregister')) { throw "Startup toggle failed $arg" }
}
Invoke-SetupTest "$app\unins000.exe" 'remove-side-by-side'
Check-Filters ''
Check-Legacy
Write-Host 'Verified Windows filter registration, repair, uninstall and unchanged v299 CLSIDs'
Move-Item -LiteralPath $root -Destination "$root-installer-$env:GITHUB_RUN_ID"
Move-Item -LiteralPath $old -Destination $root
Write-Host 'Installer, service, startup shortcut, upgrade, uninstall and retained data passed'
