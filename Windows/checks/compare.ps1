# Optional packaging comparison on a disposable Windows runner after the Edge test.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or !$env:RUNNER_TEMP) { throw 'Use an isolated GitHub runner' }
$bundle = Join-Path $env:RUNNER_TEMP 'TVSP bundled'
$env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = Join-Path $env:RUNNER_TEMP 'TVSP cache'
dotnet publish Windows/TVSchedulerPro.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=embedded -o $bundle
if ($LASTEXITCODE) { throw 'Could not publish comparison bundle' }
Copy-Item Windows/dist/win $bundle -Recurse
function Measure-Startup([string]$folder) {
    $proc = [Diagnostics.Process]::new()
    $proc.StartInfo.FileName = (Resolve-Path (Join-Path $folder 'TVSchedulerPro.exe')).Path
    $proc.StartInfo.UseShellExecute = $false
    $proc.StartInfo.RedirectStandardOutput = $true
    $clock = [Diagnostics.Stopwatch]::StartNew()
    [void]$proc.Start()
    try {
        while (!$proc.HasExited -and $clock.Elapsed.TotalSeconds -lt 20) {
            $line = $proc.StandardOutput.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(20)).GetAwaiter().GetResult()
            if ($line -match 'Now listening on') {
                $r = Invoke-WebRequest http://127.0.0.1:8421/ -TimeoutSec 5 -NoProxy
                if ($r.StatusCode -eq 200) { return $clock.ElapsedMilliseconds }
            }
        }
        throw "Service did not start from $folder"
    } finally {
        if (!$proc.HasExited) { $proc.Kill() }
        $proc.WaitForExit()
    }
}
function Get-Bytes([string]$folder) {
    (Get-ChildItem $folder -Recurse -File | Measure-Object -Property Length -Sum).Sum
}
# Warm up PowerShell's HTTP client. Alternate the order to reduce timing bias.
try { Invoke-WebRequest http://127.0.0.1:8421/ -TimeoutSec 1 -NoProxy | Out-Null } catch {}
$folders = @('Windows/dist',$bundle)
foreach ($i in 0..5) {
    foreach ($idx in @(($i % 2), (1 - ($i % 2)))) {
        $ms = Measure-Startup $folders[$idx]
        Write-Host "Startup sample $i layout $idx $ms ms"
    }
}
Write-Host "Package bytes folder $(Get-Bytes $folders[0]) bundle $(Get-Bytes $bundle) extraction $(Get-Bytes $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR)"
