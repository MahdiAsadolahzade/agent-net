# uninstall.ps1 - run by Setup.exe /uninstall (elevated). Removes AgentNet.
# Order matters: first restore every network change (IPv6, DNS, Shecan, firewall rules), then stop the guard, then delete files.
# -RemoveData also deletes settings and logs in %ProgramData%\AgentNetGuard. Without it they are kept.
param([switch]$RemoveData, [string]$InstallDir = (Join-Path $env:ProgramFiles 'AgentNet'))
$ErrorActionPreference = 'SilentlyContinue'

# common.ps1 sits next to this script in the install folder (install.ps1 copies it there).
. (Join-Path $PSScriptRoot 'common.ps1')

Write-Output 'STEP|1|Restoring network changes'
# 1. A running guard restores from its own change record. Ask it first and wait (up to 20 s).
if ((Test-Path $statusFile) -and ((Get-Date) - (Get-Item $statusFile).LastWriteTime).TotalSeconds -lt 90) {
    New-Item -ItemType Directory -Force $cmdDir | Out-Null
    Set-Content -Path (Join-Path $cmdDir ((Get-Date).ToString('yyyyMMddHHmmssfff') + '.cmd')) -Value 'restore' -Encoding ascii
    $until = (Get-Date).AddSeconds(20)
    while ((Get-Date) -lt $until -and @(Get-ChildItem $cmdDir -Filter '*.cmd' -ErrorAction SilentlyContinue).Count -gt 0) { Start-Sleep -Milliseconds 300 }
}
# 2. Restore directly as well (also removes any firewall rule left behind). Safe to run after step 1.
if (Test-Elevated) { Restore-Network }
Write-Log 'UNINSTALL network restored'

Write-Output 'STEP|2|Stopping guard and tray'
Stop-ScheduledTask -TaskName 'AgentNetGuard' -ErrorAction SilentlyContinue
Unregister-ScheduledTask -TaskName 'AgentNetGuard' -Confirm:$false -ErrorAction SilentlyContinue
Unregister-ScheduledTask -TaskName 'AgentNetTray' -Confirm:$false -ErrorAction SilentlyContinue
Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.CommandLine -match 'guard\.ps1|tray\.ps1' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Get-Process -Name 'AgentNet' | Stop-Process -Force
Start-Sleep -Milliseconds 500
Remove-Item (Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\AgentNet.lnk') -Force
Remove-Item (Join-Path ([Environment]::GetFolderPath('Startup')) 'AgentNet.lnk') -Force

Write-Output 'STEP|3|Removing files'
if (Test-Path $InstallDir) {
    Get-ChildItem $InstallDir -Recurse -Force | Sort-Object FullName -Descending | Remove-Item -Force -ErrorAction SilentlyContinue
    Remove-Item $InstallDir -Recurse -Force -ErrorAction SilentlyContinue
    # Setup.exe itself lives in the install folder and is still running, so anything left is removed a few seconds later.
    if (Test-Path $InstallDir) {
        Start-Process -FilePath 'cmd.exe' -ArgumentList ('/c ping 127.0.0.1 -n 6 >nul & rd /s /q "{0}"' -f $InstallDir) -WindowStyle Hidden
    }
}

if ($RemoveData) {
    Write-Output 'STEP|4|Deleting settings and logs'
    Remove-Item $dataDir -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Output 'DONE'
exit 0
