# tray.ps1 - user-level tray icon: shows guard status, pause/resume, run doctor, open log.
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$dataDir = Join-Path $env:ProgramData 'AgentNetGuard'
$statusFile = Join-Path $dataDir 'status.json'
$pauseFile = Join-Path $dataDir 'paused'
$doctor = Join-Path (Split-Path -Parent $PSScriptRoot) 'doctor.ps1'

$ni = New-Object System.Windows.Forms.NotifyIcon
$ni.Icon = [System.Drawing.SystemIcons]::Shield
$ni.Visible = $true
$menu = New-Object System.Windows.Forms.ContextMenuStrip
$miStatus = $menu.Items.Add('Status: ...'); $miStatus.Enabled = $false
$menu.Items.Add('-') | Out-Null
$miPause = $menu.Items.Add('Pause guard')
$miResume = $menu.Items.Add('Resume guard')
$miDoctor = $menu.Items.Add('Run doctor')
$miLog = $menu.Items.Add('Open log folder')
$menu.Items.Add('-') | Out-Null
$miExit = $menu.Items.Add('Exit tray')
$ni.ContextMenuStrip = $menu

$miPause.add_Click({ New-Item -ItemType File -Force -Path $pauseFile | Out-Null })
$miResume.add_Click({ Remove-Item -Path $pauseFile -Force -ErrorAction SilentlyContinue })
$miDoctor.add_Click({ Start-Process powershell.exe -ArgumentList @('-NoExit', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $doctor) })
$miLog.add_Click({ Start-Process explorer.exe $dataDir })
$miExit.add_Click({ $ni.Visible = $false; [System.Windows.Forms.Application]::Exit() })

function Update-Tray {
    if (-not (Test-Path $statusFile)) { $ni.Text = 'AgentNet: guard not running'; $miStatus.Text = 'Guard not running'; return }
    try { $s = Get-Content $statusFile -Raw | ConvertFrom-Json } catch { return }
    $issues = @()
    if ($s.paused) { $mode = 'PAUSED' } else { $mode = 'ON' }
    if (-not $s.tunUp) { $issues += 'TUN down' }
    if ($s.ipv6Enabled.Count -gt 0) { $issues += 'IPv6 on' }
    if ($s.shecanRunning) { $issues += 'Shecan running' }
    $state = if ($issues.Count) { $issues -join ', ' } else { 'clean' }
    $miStatus.Text = "Guard $mode - $state"
    $tip = "AgentNet $mode | $state"
    if ($tip.Length -gt 63) { $tip = $tip.Substring(0, 63) }
    $ni.Text = $tip
    $ni.Icon = if ($issues.Count -or $mode -eq 'PAUSED') { [System.Drawing.SystemIcons]::Warning } else { [System.Drawing.SystemIcons]::Shield }
}

$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = 5000
$timer.add_Tick({ Update-Tray })
$timer.Start()
Update-Tray
[System.Windows.Forms.Application]::Run()
