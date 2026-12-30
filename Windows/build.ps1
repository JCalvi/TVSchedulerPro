param([switch]$HelpersOnly)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
function Check-Build { if ($LASTEXITCODE) { throw "Build failed ($LASTEXITCODE)" } }
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -version '[18.0,19.0)' -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Visual Studio 2026 with the x64 C++ build tools (v145) is required.' }
$msbuild = Join-Path $vs 'MSBuild\Current\Bin\MSBuild.exe'
$vcVersion = (Get-Content -Raw (Join-Path $vs 'VC\Auxiliary\Build\Microsoft.VCToolsVersion.default.txt')).Trim()
Write-Host "Visual Studio 2026 at $vs (MSVC $vcVersion, v145)"
$buildNumber = if ($env:GITHUB_RUN_NUMBER) { $env:GITHUB_RUN_NUMBER } else { '0' }
if ($buildNumber -notmatch '^[0-9]+$' -or [int]$buildNumber -gt 65535) { throw 'Invalid build number' }
$version = "1.0.$buildNumber"
if (!$HelpersOnly) {
    & "$PSScriptRoot/checks/firewall.ps1"
    Write-Host "Building TV Scheduler Pro $version"
    dotnet run --project TVSchedulerPro.csproj -c Release -p:Version=$version -- --self-test
    Check-Build
    $compile = 'call "' + $vs + '\VC\Auxiliary\Build\vcvars64.bat" && cl /nologo /EHsc /Foobj\ /Feobj\TrayPower.exe checks\TrayPower.cpp && obj\TrayPower.exe && cl /nologo /EHsc /Foobj\ /Feobj\TrayIcons.exe checks\TrayIcons.cpp && obj\TrayIcons.exe && cl /nologo /c /O1 /MT /EHsc /Foobj\ NativeServices.cpp Tray.cpp && lib /nologo /out:obj\NativeServices.lib obj\NativeServices.obj obj\Tray.obj'
    cmd.exe /d /c $compile
    Check-Build
    dotnet publish TVSchedulerPro.csproj -c Release -r win-x64 --self-contained true -p:PublishAot=true -p:DebugType=none -p:Version=$version -o dist
    Check-Build
    # Kestrel serves Classic files explicitly. No IIS config or static-assets manifest is used.
    foreach ($name in 'web.config','TVSchedulerPro.staticwebassets.endpoints.json','TVSchedulerPro.pdb') {
        $generated = Join-Path $PSScriptRoot "dist/$name"
        if (Test-Path -LiteralPath $generated) { Remove-Item -LiteralPath $generated }
    }
    Copy-Item install.ps1 dist/
    $notices = 'LICENSE','NOTICE.md','CODE_SIGNING.md','PRIVACY.md'
    foreach ($name in $notices) { Copy-Item "../$name" dist/ }
    $source = 'https://github.com/JCalvi/TVSchedulerPro'
    if ($env:GITHUB_SHA -match '^[0-9a-f]{40}$' -and $env:GITHUB_REPOSITORY) {
        $source = "$env:GITHUB_SERVER_URL/$env:GITHUB_REPOSITORY/archive/$env:GITHUB_SHA.zip"
    }
    Set-Content dist/SOURCE.txt -Encoding ASCII -Value "TV Scheduler Pro $version - GPL-3.0-or-later","Source: $source","See LICENSE and NOTICE.md for terms and build information."
    $size = (Get-Item dist/TVSchedulerPro.exe).Length
    Write-Host "Service host $size bytes (Native AOT)"
    $extra = Get-ChildItem dist -Force | Where-Object { $_.Name -notin 'TVSchedulerPro.exe','Classic','install.ps1','win','SOURCE.txt' -and $_.Name -notin $notices }
    if ($extra) { throw "Unexpected package files. Use a clean dist directory. $extra" }
    if (!(Test-Path dist/Classic/xsl/epg-Calvi.xsl)) { throw 'Missing Calvi guide' }
    if ((Test-Path dist/Classic/xsl/epg-Horizontal.xsl) -or (Test-Path dist/Classic/xsl/epg-Vertical.xsl)) { throw 'Retired EPG layout packaged' }
    if (!(Test-Path dist/Classic/themes/calvi/xsl/kb-buttons.xsl)) { throw 'Missing keyboard theme' }
}
& "$PSScriptRoot/checks/native-sources.ps1"
& $msbuild ../tools/baseclasses/baseclasses.sln /p:Configuration=Release /p:Platform=x64 /v:minimal
Check-Build
$previousCL = $env:CL
try {
    $env:CL = "$previousCL /DTVSP_WINDOWS_HOST"
    & $msbuild ../tools/_buildall/Tools.sln "/p:TVSPBuild=$buildNumber" '/t:device;scan;FileWriter;TSMemoryShare;StreamProducer;StreamConsumer' /p:Configuration=Release /p:Platform=x64 /v:minimal
    Check-Build
} finally {
    $env:CL = $previousCL
}
New-Item -Type Directory -Force dist/win | Out-Null
Copy-Item "Artwork/tray/*.ico" dist/win/
foreach ($file in 'device.exe','scan.exe','StreamProducer.exe','StreamConsumer.exe','FileWriter.ax','TSMemoryShare.ax') {
    Copy-Item "../tools/_buildall/Release/x64/$file" dist/win/
    $metadata = (Get-Item -LiteralPath "dist/win/$file").VersionInfo
    if ($metadata.ProductName -ne 'TV Scheduler Pro Windows' -or $metadata.CompanyName -ne 'John Calvi' -or
        !$metadata.FileDescription -or !$metadata.LegalCopyright -or $metadata.OriginalFilename -cne $file -or
        $metadata.InternalName -cne $file -or $metadata.FileVersion -ne "${version}.0" -or
        $metadata.ProductVersion -ne "${version}.0" -or "$($metadata.FileMajorPart).$($metadata.FileMinorPart).$($metadata.FileBuildPart).$($metadata.FilePrivatePart)" -ne "${version}.0" -or
        "$($metadata.ProductMajorPart).$($metadata.ProductMinorPart).$($metadata.ProductBuildPart).$($metadata.ProductPrivatePart)" -ne "${version}.0") {
        throw "Incorrect native version resource in $file (expected $version.0)"
    }
    Write-Host "$file $($metadata.FileVersion) - $($metadata.FileDescription)"
    $bytes = [IO.File]::ReadAllBytes((Resolve-Path "dist/win/$file").Path)
    $strings = [Text.Encoding]::ASCII.GetString($bytes).Replace([string][char]0, '')
    if ($strings.Contains('\TV Scheduler Pro\') -or $strings.Contains('\TVSchPro\SBETemp')) {
        throw "Legacy data path in $file"
    }
    if ($file -in 'scan.exe','StreamProducer.exe','StreamConsumer.exe' -and !$strings.Contains('\TV Scheduler Pro Windows\Logs')) {
        throw "Missing Windows log path in $file"
    }
}
if (!$HelpersOnly) {
    if ((Test-Path dist/win/ffmpeg) -or (Get-ChildItem dist -Filter ffmpeg.exe -Recurse)) {
        throw 'External FFmpeg must not be packaged. Start with a clean dist directory.'
    }
    $checks = 'call "' + $vs + '\VC\Auxiliary\Build\vcvars64.bat" && cl /nologo /EHsc /Foobj\ /Feobj\CaptureChecks.exe checks\CaptureChecks.cpp ..\tools\TSMemoryShare\src\SharedMem.cpp && obj\CaptureChecks.exe'
    cmd.exe /d /c $checks
    Check-Build
    # Import a repository-cached ACMA workbook only; never call ACMA at build time.
    $acmaArchive = Join-Path $PSScriptRoot '../scheduler/data/acma/BroadcastTransmitterExcel.zip'
    if (Test-Path -LiteralPath $acmaArchive) {
        & .\dist\TVSchedulerPro.exe --update-stations-from $acmaArchive
        Check-Build
    } else {
        Write-Host 'No cached ACMA workbook; using the checked-in station list.'
    }
    Write-Host "Packaged ACMA version: $((Select-String -Path dist/Classic/stationdata.list -Pattern '^acma\.published=').Line)"
    & .\dist\TVSchedulerPro.exe --self-test
    Check-Build
    # Match the tray's SW_HIDE startup hint. MainWindowHandle excludes hidden windows.
    $panel = Start-Process -FilePath (Resolve-Path .\dist\TVSchedulerPro.exe).Path -ArgumentList '--test-update-window' -WindowStyle Hidden -PassThru
    try {
        for ($i=0; $i -lt 100 -and !$panel.HasExited; $i++) {
            $panel.Refresh()
            if ($panel.MainWindowHandle -ne 0 -and $panel.MainWindowTitle -eq 'TV Scheduler Pro - Check for Updates') { break }
            Start-Sleep -Milliseconds 100
        }
        if ($panel.HasExited -or $panel.MainWindowHandle -eq 0 -or $panel.MainWindowTitle -ne 'TV Scheduler Pro - Check for Updates') {
            throw 'Update window was not visible after hidden startup'
        }
        if (!$panel.CloseMainWindow() -or !$panel.WaitForExit(5000) -or $panel.ExitCode -ne 0) {
            throw 'Update window did not close cleanly'
        }
    } finally {
        if (!$panel.HasExited) { $panel.Kill() }
        $panel.Dispose()
    }
    & .\dist\TVSchedulerPro.exe --helper-test
    Check-Build
}
