param([switch]$HelpersOnly)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
function Check-Build { if ($LASTEXITCODE) { throw "Build failed ($LASTEXITCODE)" } }
if (!$HelpersOnly) {
    dotnet run --project TVSchedulerPro.csproj -c Release -- --self-test
    Check-Build
    dotnet publish TVSchedulerPro.csproj -c Release -r win-x64 --self-contained true -p:TVSPFolderLayout=true -p:DebugType=embedded -o dist/Runtime
    Check-Build
    # Kestrel serves Classic files explicitly. No IIS config or static-assets manifest is used.
    foreach ($name in 'TVSchedulerPro.exe','web.config','TVSchedulerPro.staticwebassets.endpoints.json') {
        $generated = Join-Path $PSScriptRoot "dist/Runtime/$name"
        if (Test-Path -LiteralPath $generated) { Remove-Item -LiteralPath $generated }
    }
    Copy-Item dist/Runtime/Classic dist/ -Recurse -Force
    Remove-Item -LiteralPath dist/Runtime/Classic -Recurse -Force
    Copy-Item install.ps1 dist/
    foreach ($name in 'TVSchedulerPro.dll','hostfxr.dll','coreclr.dll','TVSchedulerPro.runtimeconfig.json','TVSchedulerPro.deps.json') {
        if (!(Test-Path -LiteralPath "dist/Runtime/$name")) { throw "Missing runtime component $name" }
    }
    $size = (Get-Item dist/TVSchedulerPro.exe).Length
    if ($size -gt 1MB) { throw 'Unexpected bundled host' }
    Write-Host "Service host $size bytes"
    $extra = Get-ChildItem dist -Force | Where-Object { $_.Name -notin 'TVSchedulerPro.exe','Runtime','Classic','install.ps1','win' }
    if ($extra) { throw "Unexpected package files. Use a clean dist directory. $extra" }
    if (!(Test-Path dist/Classic/themes/calvi/xsl/kb-buttons.xsl)) { throw 'Missing keyboard theme' }
}
msbuild ../tools/baseclasses/baseclasses.sln /p:Configuration=Release /p:Platform=x64 /v:minimal
Check-Build
msbuild ../tools/_buildall/Tools.sln '/t:device;scan;FileWriter;TSMemoryShare;StreamProducer;StreamConsumer' /p:Configuration=Release /p:Platform=x64 /v:minimal
Check-Build
New-Item -Type Directory -Force dist/win | Out-Null
foreach ($file in 'device.exe','scan.exe','StreamProducer.exe','StreamConsumer.exe','FileWriter.ax','TSMemoryShare.ax') {
    Copy-Item "../tools/_buildall/Release/x64/$file" dist/win/
}
if (!$HelpersOnly) {
    & .\dist\TVSchedulerPro.exe --self-test
    Check-Build
    & .\dist\TVSchedulerPro.exe --helper-test
    Check-Build
}
