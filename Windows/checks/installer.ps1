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
        Get-Content $log -Tail 32
        throw "$step failed ($($proc.ExitCode))"
    }
}
function Confirm-Recorder {
    if ((Get-Service TVSPWindows).Status -ne 'Running') { throw 'Service did not start' }
    $response=Invoke-WebRequest 'http://127.0.0.1:8421/' -NoProxy -TimeoutSec 10
    if ($response.StatusCode -ne 200) { throw 'Recorder unavailable' }
    if (!(Test-Path "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\Startup\TV Scheduler Pro Windows.lnk")) { throw 'Startup shortcut missing' }
}
Invoke-SetupTest $setup 'install'
Confirm-Recorder
$key=(Get-FileHash "$root\access.txt").Hash
Set-Content "$root\keep.txt" 'fixture'
Invoke-SetupTest $setup 'upgrade'
Confirm-Recorder
if ((Get-FileHash "$root\access.txt").Hash -ne $key) { throw 'Upgrade changed key' }
Invoke-SetupTest "$app\unins000.exe" 'uninstall'
if ((Get-Service TVSPWindows -ErrorAction SilentlyContinue) -or (Test-Path "$app\TVSchedulerPro.exe")) { throw 'Incomplete uninstall' }
if (!(Test-Path "$root\keep.txt") -or (Get-FileHash "$root\access.txt").Hash -ne $key) { throw 'Uninstall altered data' }
Move-Item -LiteralPath $root -Destination "$root-installer-$env:GITHUB_RUN_ID"
Move-Item -LiteralPath $old -Destination $root
Write-Host 'Installer, service, startup shortcut, upgrade, uninstall and retained data passed'
