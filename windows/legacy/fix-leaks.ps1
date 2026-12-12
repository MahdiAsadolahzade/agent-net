# LEGACY: superseded by the guard (windows/guard). Kept only for manual recovery. It does not handle the TUN guard,
# fail-closed rules or state records; use the AgentNet tray menu (Stop guard task) instead, which restores the recorded state.
# fix-leaks.ps1  (RUN AS ADMINISTRATOR)
# 1) Stop Shecan DNS service and set it to Manual (so it does not start at boot)
# 2) Disable IPv6 on physical adapters (not on the sing-box TUN adapter)
# Undo: undo-leaks.ps1

$ErrorActionPreference = 'Continue'

$svc = Get-Service -Name 'shecandns' -ErrorAction SilentlyContinue
if ($svc) {
    Stop-Service -Name 'shecandns' -Force -ErrorAction SilentlyContinue
    Set-Service -Name 'shecandns' -StartupType Manual
    "shecandns: stopped, startup=Manual"
} else { "shecandns service not found" }

$adapters = Get-NetAdapter | Where-Object { $_.Name -ne 'singbox_tun' -and $_.Status -eq 'Up' }
foreach ($a in $adapters) {
    Disable-NetAdapterBinding -Name $a.Name -ComponentID ms_tcpip6 -ErrorAction SilentlyContinue
    "IPv6 disabled on: $($a.Name)"
}

Start-Sleep -Seconds 2
"--- verify ---"
"IPv6 default route:"; Get-NetRoute -DestinationPrefix '::/0' -ErrorAction SilentlyContinue | Select-Object InterfaceAlias | Format-Table -AutoSize | Out-String
"IPv4 route to 8.8.8.8: " + ((Find-NetRoute -RemoteIPAddress 8.8.8.8 | Where-Object InterfaceAlias | Select-Object -First 1).InterfaceAlias)
"shecandns status: " + (Get-Service shecandns -ErrorAction SilentlyContinue).Status
