# Run without elevation. Exercise the exact embedded script with an in-memory
# rule store, never import NetSecurity or change the test host's firewall.
$ErrorActionPreference = 'Stop'
$source = Get-Content (Join-Path $PSScriptRoot '../RecorderFirewall.cs') -Raw -Encoding UTF8
$body = [regex]::Match($source, '(?s)const string Script="""(.*?)""";').Groups[1].Value
if (!$body.Contains('Import-Module NetSecurity')) { throw 'Missing firewall script' }
$apply = [scriptblock]::Create($body.Replace('Import-Module NetSecurity','').Replace('exit 1','throw'))
function Get-NetFirewallRule([string]$PolicyStore,[switch]$All) {
    if ($PolicyStore -ne 'PersistentStore' -or !$All) { throw 'Wrong store' }
    $script:manual
    $script:managed
}
function Remove-NetFirewallRule {
    [CmdletBinding(SupportsShouldProcess)]
    param([Parameter(ValueFromPipeline)]$Rule)
    process {
        if ($Rule.Name -eq 'manual') { throw 'Touched manual rule' }
        $script:managed = $null
    }
}
function New-NetFirewallRule {
    param($Name,$DisplayName,$Description,$PolicyStore,$Direction,$Enabled,$Action,$Profile,
        $Protocol,$LocalPort,$LocalAddress,$RemoteAddress,$Program,$EdgeTraversalPolicy)
    if ($script:managed) { throw 'Duplicate rule' }
    $script:managed = [pscustomobject]@{
        Name=$Name;Description=$Description;Port=$LocalPort;Scope=$RemoteAddress
        IPs=$LocalAddress;Profile=$Profile;Program=$Program;Protocol=$Protocol;Direction=$Direction
    }
}
$manual = [pscustomobject]@{Name='manual';DisplayName='TV Scheduler Pro - Remote Access'}
$managed = $null
$oldValues = @{}
foreach ($key in 'TVSP_RULE_PORT','TVSP_RULE_IPS','TVSP_RULE_PROGRAM','TVSP_RULE_SCOPE') {
    $oldValues[$key] = [Environment]::GetEnvironmentVariable($key)
}
try {
$env:TVSP_RULE_PORT = '8443'
$env:TVSP_RULE_IPS = '192.168.1.10,192.168.2.10'
$env:TVSP_RULE_PROGRAM = 'C:\Program Files\TVSP\TVSchedulerPro.exe'
$env:TVSP_RULE_SCOPE = 'LocalSubnet'
& $apply
if ($managed.Profile -ne 'Private' -or $managed.Protocol -ne 'TCP' -or $managed.Direction -ne 'Inbound' -or
    $managed.Program -ne $env:TVSP_RULE_PROGRAM -or $managed.IPs.Count -ne 2 -or
    $managed.Port -ne '8443' -or $managed.Scope -ne 'LocalSubnet') { throw 'Unexpected rule' }
$env:TVSP_RULE_PORT = '9443'
$env:TVSP_RULE_SCOPE = '192.168.1.0/24'
& $apply
if ($managed.Port -ne '9443' -or $managed.Scope -ne '192.168.1.0/24') { throw 'Update failed' }
$env:TVSP_RULE_PORT = $null
& $apply
& $apply
if ($managed) { throw 'Removal failed' }
$managed = [pscustomobject]@{Name='TVSPWindows-RemoteHTTPS-73d2a618';Description='Manual'}
try { & $apply | Out-Null } catch { if ($_.Exception.Message -notmatch 'already in use') { throw } }
if (!$managed) { throw 'Removed unrelated rule' }
} finally {
    foreach ($key in $oldValues.Keys) { [Environment]::SetEnvironmentVariable($key,$oldValues[$key]) }
}
Write-Output 'Private rule creation, replacement, removal and ownership checks passed'
