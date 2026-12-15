# Run in the interactive user's desktop, independently of the recorder service.
param([ValidateRange(1,65535)][int]$Port=8421)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$baseUrl = "http://127.0.0.1:$Port"
$tray = New-Object System.Windows.Forms.NotifyIcon
$tray.Icon = [System.Drawing.SystemIcons]::Application
$tray.Text = 'TV Scheduler Pro'
$menu = New-Object System.Windows.Forms.ContextMenuStrip
function Add-TvspMenuItem([string]$label,[scriptblock]$action) {
    $entry = $menu.Items.Add($label)
    $entry.add_Click($action)
}
Add-TvspMenuItem 'TV Scheduler Pro' { Start-Process "$baseUrl/" }
Add-TvspMenuItem 'Schedules' { Start-Process "$baseUrl/servlet/ScheduleDataRes" }
Add-TvspMenuItem 'Guide' { Start-Process "$baseUrl/servlet/EpgDataRes?action=12" }
Add-TvspMenuItem 'Keyboard interface' { Start-Process "$baseUrl/servlet/ApplyTransformRes?xml=null&xsl=kb-root" }
Add-TvspMenuItem 'System settings' { Start-Process "$baseUrl/settings.html" }
Add-TvspMenuItem 'Services' { Start-Process services.msc }
Add-TvspMenuItem 'Exit tray' { [System.Windows.Forms.Application]::ExitThread() }
$tray.ContextMenuStrip = $menu
$tray.add_DoubleClick({ Start-Process "$baseUrl/" })
$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = 5000
$timer.add_Tick({
    $service = Get-Service TVSPWindows -ErrorAction SilentlyContinue
    if ($service.Status -eq 'Running') {
        $tray.Icon = [System.Drawing.SystemIcons]::Application
        $tray.Text = 'TV Scheduler Pro - Running'
    } else {
        $tray.Icon = [System.Drawing.SystemIcons]::Warning
        $tray.Text = 'TV Scheduler Pro - Service unavailable'
    }
})
try {
    $tray.Visible = $true
    $timer.Start()
    [System.Windows.Forms.Application]::Run()
} finally {
    $timer.Dispose()
    $tray.Visible = $false
    $tray.Dispose()
    $menu.Dispose()
}
