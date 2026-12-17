param([switch]$HelpersOnly)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
function Check-Build { if ($LASTEXITCODE) { throw "Build failed ($LASTEXITCODE)" } }
if (!$HelpersOnly) {
    $buildNumber = if ($env:GITHUB_RUN_NUMBER) { $env:GITHUB_RUN_NUMBER } else { '0' }
    if ($buildNumber -notmatch '^\d+$') { throw 'Invalid build number' }
    $version = "1.0.$buildNumber"
    Write-Host "Building TV Scheduler Pro $version"
    dotnet run --project TVSchedulerPro.csproj -c Release -p:Version=$version -- --self-test
    Check-Build
    $vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (!$vs) { throw 'Missing MSVC x64 build tools' }
    $compile = 'call "' + $vs + '\VC\Auxiliary\Build\vcvars64.bat" && cl /nologo /EHsc /Foobj\ /Feobj\TrayPower.exe checks\TrayPower.cpp && obj\TrayPower.exe && cl /nologo /c /O1 /MT /EHsc /Foobj\ NativeServices.cpp Tray.cpp && lib /nologo /out:obj\NativeServices.lib obj\NativeServices.obj obj\Tray.obj'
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
    $size = (Get-Item dist/TVSchedulerPro.exe).Length
    Write-Host "Service host $size bytes (Native AOT)"
    $extra = Get-ChildItem dist -Force | Where-Object { $_.Name -notin 'TVSchedulerPro.exe','Classic','install.ps1','win' }
    if ($extra) { throw "Unexpected package files. Use a clean dist directory. $extra" }
    if (!(Test-Path dist/Classic/themes/calvi/xsl/kb-buttons.xsl)) { throw 'Missing keyboard theme' }
}
msbuild ../tools/baseclasses/baseclasses.sln /p:Configuration=Release /p:Platform=x64 /v:minimal
Check-Build
msbuild ../tools/_buildall/Tools.sln '/t:device;scan;FileWriter;TSMemoryShare;StreamProducer;StreamConsumer' /p:Configuration=Release /p:Platform=x64 /v:minimal
Check-Build
New-Item -Type Directory -Force dist/win | Out-Null
Copy-Item "../tools/Tray/src/*.ico" dist/win/
foreach ($file in 'device.exe','scan.exe','StreamProducer.exe','StreamConsumer.exe','FileWriter.ax','TSMemoryShare.ax') {
    Copy-Item "../tools/_buildall/Release/x64/$file" dist/win/
}
if (!$HelpersOnly) {
    & .\dist\TVSchedulerPro.exe --self-test
    Check-Build
    & .\dist\TVSchedulerPro.exe --helper-test
    Check-Build
}
) { throw 'Invalid build number' }
    $version = "1.0.$buildNumber"
    Write-Host "Building TV Scheduler Pro $version"
    dotnet run --project TVSchedulerPro.csproj -c Release -p:Version=$version -- --self-test
    Check-Build
    $vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (!$vs) { throw 'Missing MSVC x64 build tools' }
    $compile = 'call "' + $vs + '\VC\Auxiliary\Build\vcvars64.bat" && cl /nologo /EHsc /Foobj\ /Feobj\TrayPower.exe checks\TrayPower.cpp && obj\TrayPower.exe && cl /nologo /c /O1 /MT /EHsc /Foobj\ NativeServices.cpp Tray.cpp && lib /nologo /out:obj\NativeServices.lib obj\NativeServices.obj obj\Tray.obj'
    cmd.exe /d /c $compile
    Check-Build
    dotnet publish TVSchedulerPro.csproj -c Release -r win-x64 --self-contained true -p:PublishAot=true -p:DebugType=none -o dist
    Check-Build
    # Kestrel serves Classic files explicitly. No IIS config or static-assets manifest is used.
    foreach ($name in 'web.config','TVSchedulerPro.staticwebassets.endpoints.json','TVSchedulerPro.pdb') {
        $generated = Join-Path $PSScriptRoot "dist/$name"
        if (Test-Path -LiteralPath $generated) { Remove-Item -LiteralPath $generated }
    }
    Copy-Item install.ps1 dist/
    $size = (Get-Item dist/TVSchedulerPro.exe).Length
    Write-Host "Service host $size bytes (Native AOT)"
    $extra = Get-ChildItem dist -Force | Where-Object { $_.Name -notin 'TVSchedulerPro.exe','Classic','install.ps1','win' }
    if ($extra) { throw "Unexpected package files. Use a clean dist directory. $extra" }
    if (!(Test-Path dist/Classic/themes/calvi/xsl/kb-buttons.xsl)) { throw 'Missing keyboard theme' }
}
msbuild ../tools/baseclasses/baseclasses.sln /p:Configuration=Release /p:Platform=x64 /v:minimal
Check-Build
msbuild ../tools/_buildall/Tools.sln '/t:device;scan;FileWriter;TSMemoryShare;StreamProducer;StreamConsumer' /p:Configuration=Release /p:Platform=x64 /v:minimal
Check-Build
New-Item -Type Directory -Force dist/win | Out-Null
Copy-Item "../tools/Tray/src/*.ico" dist/win/
foreach ($file in 'device.exe','scan.exe','StreamProducer.exe','StreamConsumer.exe','FileWriter.ax','TSMemoryShare.ax') {
    Copy-Item "../tools/_buildall/Release/x64/$file" dist/win/
}
if (!$HelpersOnly) {
    & .\dist\TVSchedulerPro.exe --self-test
    Check-Build
    & .\dist\TVSchedulerPro.exe --helper-test
    Check-Build
}
