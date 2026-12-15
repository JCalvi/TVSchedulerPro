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
# Keep the dialog on this user's STA thread. The recorder only reads the
# selected path. Waiting for a connection must never block the tray menu.
function New-TvspFolderPipe {
    $security = [System.IO.Pipes.PipeSecurity]::new()
    $security.SetAccessRuleProtection($true,$false)
    $user = [System.Security.Principal.WindowsIdentity]::GetCurrent().User
    $system = [System.Security.Principal.SecurityIdentifier]::new('S-1-5-18')
    $security.AddAccessRule([System.IO.Pipes.PipeAccessRule]::new($user,'FullControl','Allow'))
    $security.AddAccessRule([System.IO.Pipes.PipeAccessRule]::new($system,'Read','Allow'))
    return [System.IO.Pipes.NamedPipeServerStream]::new("TVSP-Folder-$Port",'Out',1,'Byte','Asynchronous',0,32768,$security)
}
function Show-TvspFolder {
    $dialog = [System.Windows.Forms.FolderBrowserDialog]::new()
    $owner = [System.Windows.Forms.Form]::new()
    try {
        $dialog.Description = 'Choose a local recording folder for TV Scheduler Pro'
        $owner.ShowInTaskbar = $false
        $owner.TopMost = $true
        $owner.Opacity = 0
        $owner.Show()
        $owner.Activate()
        if ($dialog.ShowDialog($owner) -eq [System.Windows.Forms.DialogResult]::OK) {
            return $dialog.SelectedPath
        }
        return '-'
    } finally {
        $dialog.Dispose()
        $owner.Dispose()
    }
}
$picker = [System.Windows.Forms.Timer]::new()
$picker.Interval = 250
$picker.add_Tick({
    if (!$script:waiting.IsCompleted) { return }
    $picker.Stop()
    try {
        $script:pipe.EndWaitForConnection($script:waiting)
        $bytes = [System.Text.Encoding]::UTF8.GetBytes((Show-TvspFolder))
        $script:pipe.Write($bytes,0,$bytes.Length)
        $script:pipe.WaitForPipeDrain()
    } catch [System.IO.IOException] {
        # The browser may have navigated away while the dialog was open.
    } finally {
        $script:pipe.Dispose()
        Start-TvspFolderListener
    }
})
function Start-TvspFolderListener {
    try {
        $script:pipe = New-TvspFolderPipe
        $script:waiting = $script:pipe.BeginWaitForConnection($null,$null)
        $picker.Start()
    } catch {
        if ($script:pipe) { $script:pipe.Dispose() }
        Write-Warning "Folder picker unavailable. Use the in-page drive list. $_"
    }
}
try {
    Start-TvspFolderListener
    $tray.Visible = $true
    $timer.Start()
    [System.Windows.Forms.Application]::Run()
} finally {
    $picker.Dispose()
    if ($script:pipe) { $script:pipe.Dispose() }
    $timer.Dispose()
    $tray.Visible = $false
    $tray.Dispose()
    $menu.Dispose()
}
