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
Invoke-SetupTest $setup 'upgrade'
Confirm-Recorder
if ((Get-FileHash $config).Hash -ne $original) { throw 'Startup overwrote saved LAN settings' }
if ([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners().Port -contains 18443) { throw 'Unexpected LAN listener' }
Write-Host 'Missing LAN certificate upgrade retained localhost and settings with HTTPS disabled'
Remove-Item -LiteralPath $config
if ((Get-FileHash "$root\access.txt").Hash -ne $key) { throw 'Upgrade changed key' }
Invoke-SetupTest "$app\unins000.exe" 'uninstall'
if ((Get-Service TVSPWindows -ErrorAction SilentlyContinue) -or (Test-Path "$app\TVSchedulerPro.exe")) { throw 'Incomplete uninstall' }
if (!(Test-Path "$root\keep.txt") -or (Get-FileHash "$root\access.txt").Hash -ne $key) { throw 'Uninstall altered data' }
# Stand in for a prior recorder with both x64 filters registered outside {app}.
$filters=@{
    'FileWriter.ax'=@('{F29F52D4-7C92-4B7C-B8AC-479767AFDF7C}')
    'TSMemoryShare.ax'=@('{92FE2AAA-262B-4C9B-A204-7BE9C1067A3C}','{A1E74C38-7A02-459A-9EE4-1597AE1849A8}')
}
function Check-Filters([bool]$external) {
    foreach ($file in $filters.Keys) {
        foreach ($id in $filters[$file]) {
            $keyPath="HKLM:\SOFTWARE\Classes\CLSID\$id\InprocServer32"
            if (!$external) {
                if (Test-Path $keyPath) { throw "Filter left registered $file" }
            } elseif ((Get-Item $keyPath).GetValue('') -ne (Resolve-Path "dist\win\$file").Path) {
                throw "Changed external registration $file"
            }
        }
    }
}
Check-Filters $false
foreach ($file in $filters.Keys) {
    $path=(Resolve-Path "dist\win\$file").Path
    if ((Start-Process regsvr32.exe -ArgumentList "/s `"$path`"" -Wait -PassThru).ExitCode) { throw "Cannot register $file" }
}
Invoke-SetupTest $setup 'side-by-side'
Confirm-Recorder
Check-Filters $true
foreach ($arg in '-unregister','-register') {
    & "$app\TVSchedulerPro.exe" $arg
    if ($LASTEXITCODE -or (Get-ItemPropertyValue HKCU:\Software\TVSPWindows\Tray SkipStartup) -ne [int]($arg -eq '-unregister')) { throw "Startup toggle failed $arg" }
}
Invoke-SetupTest "$app\unins000.exe" 'remove-side-by-side'
Check-Filters $true
foreach ($file in $filters.Keys) {
    $path=(Resolve-Path "dist\win\$file").Path
    if ((Start-Process regsvr32.exe -ArgumentList "/u /s `"$path`"" -Wait -PassThru).ExitCode) { throw "Cannot unregister $file" }
}
Write-Host 'Startup commands and external x64 registration preservation passed'
Move-Item -LiteralPath $root -Destination "$root-installer-$env:GITHUB_RUN_ID"
Move-Item -LiteralPath $old -Destination $root
Write-Host 'Installer, service, startup shortcut, upgrade, uninstall and retained data passed'
