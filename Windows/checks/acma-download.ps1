param(
    [Parameter(Mandatory)][string]$StationList,
    [Parameter(Mandatory)][string]$Importer
)
# Build-only independent HTTPS client. Never accept an unverified certificate,
# follow an external redirect, or replace the bundled frequencies on failure.
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$baseUrl = 'https://www.acma.gov.au'
$temp = Join-Path ([IO.Path]::GetTempPath()) ("tvsp-acma-" + [guid]::NewGuid())
function Get-AcmaFile([string]$Url, [string]$Destination) {
    Write-Host "ACMA curl GET $Url"
    $timing = & curl.exe --silent --show-error --connect-timeout 8 --max-time 20 --max-filesize 10000000 --proto '=https' --output $Destination --write-out '%{http_code}|%{remote_ip}|%{time_namelookup}|%{time_connect}|%{time_appconnect}|%{time_starttransfer}|%{time_total}|%{http_version}' $Url
    $code = $LASTEXITCODE
    Write-Host "ACMA curl exit=$code; http|ip|dns|tcp|tls|first-byte|total|http-version = $timing"
    $http = ([string]$timing -split '\|')[0]
    return @{ Success = ($code -eq 0 -and $http -eq '200' -and (Test-Path -LiteralPath $Destination)); Http = $http }
}
try {
    New-Item -ItemType Directory -Path $temp | Out-Null
    & curl.exe --version | Write-Host
    $page = Join-Path $temp 'publication.html'
    $zip = Join-Path $temp 'transmitters.zip'
    $result = Get-AcmaFile "$baseUrl/list-transmitters-licence-broadcast" $page
    if ($result.Success) {
        $html = Get-Content -LiteralPath $page -Raw
        $links = [regex]::Matches($html, 'href\s*=\s*["''](?:https://www\.acma\.gov\.au)?(?<path>/sites/default/files/\d{4}-\d{2}/BroadcastTransmitterExcel\.zip)["'']', 'IgnoreCase')
        $paths = @($links | ForEach-Object { $_.Groups['path'].Value } | Sort-Object -Descending -Unique)
        if (!$paths.Count) { Write-Host 'ACMA curl: publication page contained no recognised workbook link.'; return }
        $result = Get-AcmaFile ($baseUrl + $paths[0]) $zip
    } elseif ($result.Http -eq '000') {
        # Check a known published URL to distinguish a general transport
        # failure from a problem with the publication page or guessed months.
        $version = (Select-String -LiteralPath $StationList -Pattern '^acma\.published=(\d{4}-\d{2})-\d{2}$').Matches
        if (!$version) { return }
        $month = $version[0].Groups[1].Value
        Write-Host 'ACMA curl: publication check inconclusive; probing the currently bundled publication.'
        $result = Get-AcmaFile "$baseUrl/sites/default/files/$month/BroadcastTransmitterExcel.zip" $zip
    }
    if ($result.Success) {
        & $Importer --update-stations-from $zip | Write-Host
        if ($LASTEXITCODE) { Write-Host "ACMA archive importer exit=$LASTEXITCODE" }
    } else {
        Write-Host 'ACMA curl could not retrieve the workbook; retaining bundled list.'
    }
} catch {
    Write-Host "ACMA curl fallback failed: $($_.Exception.Message); retaining bundled list."
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue }
}
