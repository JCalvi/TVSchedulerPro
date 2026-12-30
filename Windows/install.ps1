#Requires -RunAsAdministrator
param([string]$RecordingFolder)
$ErrorActionPreference='Stop'
if (![Environment]::Is64BitProcess) { throw 'Use 64-bit PowerShell.' }
$root = Join-Path $env:ProgramData 'TV Scheduler Pro Windows'
$exe = Join-Path $PSScriptRoot 'TVSchedulerPro.exe'
if (!(Test-Path $exe)) { throw 'Run the published copy of install.ps1.' }
if (Get-Service TVSPWindows -ErrorAction SilentlyContinue) { throw 'TVSPWindows already installed.' }
if ($PSScriptRoot -notlike "$env:ProgramFiles\*") { throw 'Place the published folder under Program Files before installing.' }
if (Test-Path $root) { throw "Existing data at $root. Back it up and move it before first install." }
if ($RecordingFolder) {
    if ($RecordingFolder -notmatch '^[a-zA-Z]:\\' -or !(Test-Path -LiteralPath $RecordingFolder -PathType Container)) {
        throw 'Choose an existing local recording folder.'
    }
}
New-Item -Type Directory -Path $root | Out-Null
icacls.exe $root /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F'
if ($LASTEXITCODE) { throw 'Cannot secure data directory.' }
$filters=@{
    'FileWriter.ax'=@('{04CBCC68-DD26-4005-92CD-E73817624836}')
    'TSMemoryShare.ax'=@('{5C1EE80D-0C99-45D2-9C26-ECDD6F9CD5A7}','{E517C41B-DD4A-4546-A835-69E49FB0828D}')
}
foreach ($filter in $filters.Keys) {
    $path = Join-Path $PSScriptRoot "win\$filter"
    $result = Start-Process "$env:SystemRoot\System32\regsvr32.exe" -ArgumentList ('/s "'+$path+'"') -Wait -PassThru
    if ($result.ExitCode) { throw "Could not register $path" }
    foreach ($id in $filters[$filter]) {
        $registered = (Get-Item -LiteralPath "HKLM:\SOFTWARE\Classes\CLSID\$id\InprocServer32").GetValue('')
        if ($registered -ne $path) { throw "Incorrect registration for $id. Expected $path" }
    }
}
if ($RecordingFolder) {
    @{ Folder = (Get-Item -LiteralPath $RecordingFolder).FullName } | ConvertTo-Json | ForEach-Object { [IO.File]::WriteAllText("$root\schedule.json", $_) }
}
New-Service -Name TVSPWindows -BinaryPathName ('"'+$exe+'"') -DisplayName 'TV Scheduler Pro Windows' -Description 'Manages digital TV tuners, programme guides and scheduled recordings, and streams live TV to Kodi.' -StartupType Automatic
sc.exe failure TVSPWindows reset= 86400 actions= restart/10000/restart/30000/restart/300000
if ($LASTEXITCODE) { throw 'Cannot configure TVSPWindows service recovery.' }
Start-Service TVSPWindows
Write-Host "Open http://localhost:8420 and use the key saved to $root\access.txt"
