param([switch]$HelpersOnly)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
function Check-Build { if ($LASTEXITCODE) { throw "Build failed ($LASTEXITCODE)" } }
if (!$HelpersOnly) {
    dotnet run --project TVSchedulerPro.csproj -c Release -- --self-test
    Check-Build
    dotnet publish TVSchedulerPro.csproj -c Release -r win-x64 --self-contained true -o dist
    Check-Build
    Copy-Item install.ps1 dist/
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
    & .\dist\TVSchedulerPro.exe --helper-test
    Check-Build
}
