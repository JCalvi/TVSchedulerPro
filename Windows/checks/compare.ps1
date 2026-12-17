# Optional packaging comparison on a disposable Windows runner after the Edge test.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or !$env:RUNNER_TEMP) { throw 'Use an isolated GitHub runner' }
$env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = Join-Path $env:RUNNER_TEMP 'TVSP cache'
function Publish-Comparison([string]$name,[string[]]$properties) {
    $folder = Join-Path $env:RUNNER_TEMP "TVSP $name"
    dotnet publish Windows/TVSchedulerPro.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true @properties -o $folder | Out-Host
    if ($LASTEXITCODE) { throw "Cannot publish $name" }
    Copy-Item Windows/dist/win $folder -Recurse
    Copy-Item Windows/install.ps1 $folder
    return $folder
}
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
                $r = Invoke-WebRequest http://localhost:8420/ -TimeoutSec 5 -NoProxy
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
function Compare-Bundle([string]$name,[string]$folder) {
    $exe = Join-Path $folder 'TVSchedulerPro.exe'
    Write-Host "Bundle $name exe $((Get-Item $exe).Length) bytes total $(Get-Bytes $folder)"
    & $exe --self-test
    if ($LASTEXITCODE) { throw "Self-test failed for $name" }
    & $exe --helper-test
    if ($LASTEXITCODE) { throw "Native tools failed for $name" }
    # Exclude first-run extraction and HTTP client initialisation.
    $null = Measure-Startup $folder
    $times = 1..5 | ForEach-Object { Measure-Startup $folder }
    $median = ($times | Sort-Object)[2]
    Write-Host "Bundle $name startup ms $times median $median"
}
$baseline = Publish-Comparison 'baseline' @('-p:DebugType=embedded')
Compare-Bundle 'baseline' $baseline
$compressed = Publish-Comparison 'compressed' @('-p:EnableCompressionInSingleFile=true','-p:DebugType=none')
Compare-Bundle 'compressed' $compressed
Compare-Bundle 'native-aot' 'Windows/dist'
# Never ship the linker experiment from this job. Test it with reflection
# enabled because the settings and HTTP endpoints use runtime JSON contracts.
try {
    $trimmed = Publish-Comparison 'trimmed' @('-p:EnableCompressionInSingleFile=true','-p:DebugType=none',
        '-p:PublishTrimmed=true','-p:TrimMode=partial','-p:JsonSerializerIsReflectionEnabledByDefault=true')
    Compare-Bundle 'trimmed' $trimmed
} catch {
    Write-Host "Bundle trimmed rejected: $_"
}
