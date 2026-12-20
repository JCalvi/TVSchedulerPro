#Requires -Version 5.1
<#
.SYNOPSIS
  Update TVSchedulerPro's ACMA workbook cache from the official source.
.DESCRIPTION
  Requires Git for Windows and repository write access. Uses a temporary
  sparse clone, normal push and Git Credential Manager. No token is embedded.
  [skip ci] leaves the update for the next normal or manually dispatched build.
.PARAMETER CheckOnly
  Validate the latest publication without committing or pushing.
#>
[CmdletBinding()]
param([switch]$CheckOnly)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = 'https://github.com/JCalvi/TVSchedulerPro.git'
$page = 'https://www.acma.gov.au/list-transmitters-licence-broadcast'
$seedPath = 'scheduler/data/list/stationdata.list'
$cachePath = 'scheduler/data/acma/BroadcastTransmitterExcel.zip'
$temp = Join-Path ([IO.Path]::GetTempPath()) ('tvsp-acma-' + [Guid]::NewGuid().ToString('N'))
$checkout = Join-Path $temp 'repo'
$download = Join-Path $temp 'BroadcastTransmitterExcel.zip'
$culture = [Globalization.CultureInfo]::InvariantCulture
function Invoke-Git {
    & git.exe @args
    if ($LASTEXITCODE -ne 0) { throw "Git failed (exit $LASTEXITCODE). No force-push was attempted." }
}
function Read-ZipXml($Zip, [string]$Name) {
    $entry = $Zip.GetEntry($Name)
    if (!$entry -or $entry.Length -gt 16000000) { throw "Invalid workbook component: $Name" }
    $settings = New-Object System.Xml.XmlReaderSettings
    $settings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
    $settings.MaxCharactersInDocument = 16000000
    $stream = $entry.Open()
    try {
        $reader = [System.Xml.XmlReader]::Create($stream, $settings)
        try {
            $doc = New-Object System.Xml.XmlDocument
            $doc.Load($reader)
            return ,$doc
        } finally { $reader.Dispose() }
    } finally { $stream.Dispose() }
}
function Get-WorkbookDate([string]$Path) {
    $length = (Get-Item -LiteralPath $Path).Length
    if ($length -le 0 -or $length -gt 10000000) { throw 'ACMA ZIP must be between 1 byte and 10 MB.' }
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $files = @($zip.Entries | Where-Object { $_.Name -like '*.xlsx' })
        if ($files.Count -ne 1 -or $files[0].Length -le 0 -or $files[0].Length -gt 8000000) {
            throw 'Expected exactly one ACMA XLSX workbook (up to 8 MB).'
        }
        $date = $files[0].LastWriteTime.Date
        $today = [TimeZoneInfo]::ConvertTimeBySystemTimeZoneId([DateTimeOffset]::UtcNow, 'AUS Eastern Standard Time').Date
        if ($date.Year -lt 2000 -or $date -gt $today) { throw 'Invalid ACMA workbook modification date.' }
        # Structural preflight; TVSP's existing importer validates every row
        # and the minimum region/frequency count before producing the list.
        $memory = New-Object IO.MemoryStream
        try {
            $inputStream = $files[0].Open()
            try { $inputStream.CopyTo($memory) } finally { $inputStream.Dispose() }
            $memory.Position = 0
            $book = [IO.Compression.ZipArchive]::new($memory, [IO.Compression.ZipArchiveMode]::Read, $true)
            try {
                $workbook = Read-ZipXml $book 'xl/workbook.xml'
                $sheet = $workbook.SelectSingleNode("//*[local-name()='sheet' and @name='DTV']")
                if (!$sheet) { throw 'ACMA workbook has no DTV worksheet.' }
                $id = $sheet.GetAttribute('id','http://schemas.openxmlformats.org/officeDocument/2006/relationships')
                $relations = Read-ZipXml $book 'xl/_rels/workbook.xml.rels'
                $matches = @($relations.DocumentElement.ChildNodes | Where-Object { $_.NodeType -eq 'Element' -and $_.GetAttribute('Id') -eq $id })
                if (!$id -or $matches.Count -ne 1) { throw 'Missing DTV worksheet relationship.' }
                $target = $matches[0].GetAttribute('Target')
                if (!$target) { throw 'Missing DTV worksheet target.' }
                $sheetPath = if ($target.StartsWith('/')) { $target.Substring(1) } else { 'xl/' + $target }
                $data = Read-ZipXml $book $sheetPath
                if ($data.SelectNodes("//*[local-name()='sheetData']/*[local-name()='row']").Count -lt 2300) {
                    throw 'DTV worksheet has too few rows.'
                }
            } finally { $book.Dispose() }
        } finally { $memory.Dispose() }
        return $date
    } finally { $zip.Dispose() }
}
try {
    if (!(Get-Command git.exe -ErrorAction SilentlyContinue)) {
        throw 'Git for Windows is required. Install with: winget install --id Git.Git -e'
    }
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    New-Item -ItemType Directory -Path $temp | Out-Null
    Write-Host 'Reading GitHub main (temporary sparse checkout)...'
    Invoke-Git clone --depth 1 --single-branch --branch main --filter=blob:none --sparse $repo $checkout
    Invoke-Git -C $checkout sparse-checkout set --no-cone "/$seedPath" '/scheduler/data/acma/'
    $seed = Join-Path $checkout $seedPath
    $cache = Join-Path $checkout $cachePath
    $version = @(Get-Content -LiteralPath $seed | Where-Object { $_ -match '^acma\.published=\d{4}-\d{2}-\d{2}$' })
    if ($version.Count -ne 1) { throw 'GitHub station list publication date missing or ambiguous.' }
    $installed = [DateTime]::ParseExact($version[0].Substring('acma.published='.Length),'yyyy-MM-dd',$culture)
    if (Test-Path -LiteralPath $cache) {
        $cached = Get-WorkbookDate $cache
        if ($cached -gt $installed) { $installed = $cached }
    }
    Write-Host "GitHub already has ACMA $($installed.ToString('yyyy-MM-dd',$culture))."
    $edge = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft\Edge\Application\msedge.exe'
    $major = if (Test-Path -LiteralPath $edge) { (Get-Item -LiteralPath $edge).VersionInfo.ProductMajorPart } else { 150 }
    $ua = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/$major.0.0.0 Safari/537.36 Edg/$major.0.0.0"
    Write-Host 'Checking official ACMA publication page...'
    $html = (Invoke-WebRequest -Uri $page -UseBasicParsing -UserAgent $ua -TimeoutSec 45 -MaximumRedirection 0).Content
    $links = [regex]::Matches($html, 'href\s*=\s*["''](?:https://www\.acma\.gov\.au)?(?<path>/sites/default/files/\d{4}-\d{2}/BroadcastTransmitterExcel\.zip)["'']', 'IgnoreCase')
    $paths = @($links | ForEach-Object { $_.Groups['path'].Value } | Sort-Object -Descending -Unique)
    if (!$paths.Count) { throw 'No official ACMA Excel ZIP link found; nothing uploaded.' }
    $url = 'https://www.acma.gov.au' + $paths[0]
    Write-Host "Downloading $url"
    Invoke-WebRequest -Uri $url -UseBasicParsing -UserAgent $ua -TimeoutSec 60 -MaximumRedirection 0 -OutFile $download
    $date = Get-WorkbookDate $download
    $dateText = $date.ToString('yyyy-MM-dd',$culture)
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $download).Hash
    Write-Host "ACMA workbook: $dateText; SHA-256: $hash"
    if ($date -le $installed) {
        Write-Host 'Already up to date; no Git changes or build.'
        return
    }
    if ($CheckOnly) { Write-Host 'Newer publication available; check only, nothing uploaded.'; return }
    New-Item -ItemType Directory -Path (Split-Path -Parent $cache) -Force | Out-Null
    Copy-Item -LiteralPath $download -Destination $cache
    Invoke-Git -C $checkout add -- $cachePath
    Invoke-Git -C $checkout commit -m "Update ACMA transmitter workbook to $dateText [skip ci]" -m "Source: $url" -m "SHA-256: $hash" -m 'Australian Communications and Media Authority (CC BY 2.5 Australia): https://creativecommons.org/licenses/by/2.5/au/'
    Invoke-Git -C $checkout push origin HEAD:main
    Write-Host "Uploaded ACMA $dateText to main. The next normal build will import it."
} finally {
    if (Test-Path -LiteralPath $temp) {
        Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
    }
}
