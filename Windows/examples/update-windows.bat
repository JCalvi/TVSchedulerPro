@echo off
setlocal EnableExtensions DisableDelayedExpansion
rem In EPG Data Source Settings select the local xmltv.xml beside this script.
rem Run after the downloader finishes. Use /noemail to omit the report email.
set "TVSP_DIR=%~dp0"
set "TVSP_EMAIL=1"
if /i "%~1"=="/noemail" set "TVSP_EMAIL=0"
if not exist "%~dp0logs\" mkdir "%~dp0logs" || exit /b 1
set "LOG=%~dp0logs\update-windows.log"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -Command ^
 "$ErrorActionPreference='Stop'; try {" ^
 "$file=Get-Item -LiteralPath (Join-Path $env:TVSP_DIR 'xmltv.xml'); if (!$file.Length) {throw 'Empty xmltv.xml'};" ^
 "$key=(Get-Content -Raw -LiteralPath (Join-Path $env:ProgramData 'TV Scheduler Pro Windows\access.txt')).Trim();" ^
 "$h=@{'X-TVSP'=$key}; if ($env:TVSP_USER) { $h['X-TVSP-User']=[uri]::EscapeDataString($env:TVSP_USER); $h['X-TVSP-Password']=[uri]::EscapeDataString($env:TVSP_PASSWORD) };" ^
 "$url='http://localhost:8420/servlet/EpgDataRes?action=14&reload=1&rescan=1&email='+$env:TVSP_EMAIL;" ^
 "$r=Invoke-WebRequest -UseBasicParsing -Method Post -Uri $url -Headers $h -MaximumRedirection 0 -TimeoutSec 900;" ^
 "if (!$r.Content.StartsWith('EPG Reload/Rescan Results')) {throw 'Unexpected response. Check the XMLTV source and the email settings.'}; $r.Content" ^
 "} catch { Write-Output $_.Exception.Message; exit 1 }" > "%LOG%" 2>&1
set "rc=%errorlevel%"
type "%LOG%"
exit /b %rc%
