# LEGACY: superseded by the guard (windows/guard). Kept only for manual recovery. It sets Shecan to Automatic
# unconditionally, which is not what the guard restores. Use the AgentNet tray menu (Stop guard task) instead, which restores the recorded state.
# undo-leaks.ps1  (RUN AS ADMINISTRATOR)
Set-Service -Name 'shecandns' -StartupType Automatic -ErrorAction SilentlyContinue
Start-Service -Name 'shecandns' -ErrorAction SilentlyContinue
Get-NetAdapter | Where-Object { $_.Name -ne 'singbox_tun' } | ForEach-Object { Enable-NetAdapterBinding -Name $_.Name -ComponentID ms_tcpip6 -ErrorAction SilentlyContinue }
"Restored shecandns (Automatic) and IPv6 bindings."
