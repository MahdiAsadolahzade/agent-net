# uninstall.ps1 - run by Setup.exe /uninstall (elevated). Removes AgentNet completely.
# Order matters: first restore every network change (IPv6, DNS, Shecan, firewall rules), then stop the guard,
# then delete files and data, then check what is left and report it.
# -RemoveData also deletes settings, logs and state in %ProgramData%\AgentNetGuard (Setup.exe always passes it).
# Output lines: "STEP|n|text" for progress, "LEFT|text" for anything that could not be removed, "DONE" at the end.
param([switch]$RemoveData, [string]$InstallDir = (Join-Path $env:ProgramFiles 'AgentNet'))
$ErrorActionPreference = 'SilentlyContinue'

# common.ps1 sits next to this script in the install folder (install.ps1 copies it there).
. (Join-Path $PSScriptRoot 'common.ps1')

$startMenuLnk = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\AgentNet.lnk'
$startupLnk = Join-Path ([Environment]::GetFolderPath('Startup')) 'AgentNet.lnk'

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
# Any AgentNet firewall rule that survived step 1 (kill-switch, UDP, fail-closed) goes now.
Get-NetFirewallRule -DisplayName 'AgentNet-*' -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
Remove-Item $startMenuLnk -Force
Remove-Item $startupLnk -Force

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
    Write-Output 'STEP|4|Deleting settings, logs and state'
    Remove-Item $dataDir -Recurse -Force -ErrorAction SilentlyContinue
}

# Refresh name resolution so the restored DNS servers are used at once.
Write-Output 'STEP|5|Refreshing DNS cache and checking for leftovers'
Clear-DnsClientCache -ErrorAction SilentlyContinue

if (Get-ScheduledTask -TaskName 'AgentNetGuard' -ErrorAction SilentlyContinue) { Write-Output 'LEFT|scheduled task AgentNetGuard' }
if (Get-ScheduledTask -TaskName 'AgentNetTray' -ErrorAction SilentlyContinue) { Write-Output 'LEFT|scheduled task AgentNetTray' }
if (Test-Path $startMenuLnk) { Write-Output "LEFT|$startMenuLnk" }
if (Test-Path $startupLnk) { Write-Output "LEFT|$startupLnk" }
$fwLeft = @(Get-NetFirewallRule -DisplayName 'AgentNet-*' -ErrorAction SilentlyContinue)
if ($fwLeft.Count) { Write-Output ('LEFT|firewall rules: ' + (($fwLeft | ForEach-Object { $_.DisplayName }) -join ', ')) }
if ($RemoveData -and (Test-Path $dataDir)) { Write-Output "LEFT|$dataDir" }
# DNS still pointing at the tunnel resolver on a physical adapter means the restore did not reach it.
foreach ($n in Get-UpAdapters) {
    $servers = @((Get-DnsClientServerAddress -InterfaceAlias $n -AddressFamily IPv4 -ErrorAction SilentlyContinue).ServerAddresses)
    if (@($servers | Where-Object { $_ -like $tunDnsPrefix }).Count -gt 0 -and $n -ne $tun) {
        Write-Output "LEFT|DNS on $n still uses the tunnel resolver ($($servers -join ', ')). Set it back in Network settings."
    }
}

Write-Output 'DONE'
exit 0
