# undo-leaks.ps1  (RUN AS ADMINISTRATOR)
Set-Service -Name 'shecandns' -StartupType Automatic -ErrorAction SilentlyContinue
Start-Service -Name 'shecandns' -ErrorAction SilentlyContinue
Get-NetAdapter | Where-Object { $_.Name -ne 'singbox_tun' } | ForEach-Object { Enable-NetAdapterBinding -Name $_.Name -ComponentID ms_tcpip6 -ErrorAction SilentlyContinue }
"Restored shecandns (Automatic) and IPv6 bindings."
