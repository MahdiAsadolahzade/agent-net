# uninstall-guard.ps1 - RUN AS ADMINISTRATOR. Removes both scheduled tasks. Does not revert IPv6/Shecan (use undo-leaks.ps1).
Unregister-ScheduledTask -TaskName 'AgentNetGuard' -Confirm:$false -ErrorAction SilentlyContinue
Unregister-ScheduledTask -TaskName 'AgentNetTray' -Confirm:$false -ErrorAction SilentlyContinue
Get-Process -Name powershell -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -eq '' } | Out-Null
Write-Host 'Removed AgentNetGuard and AgentNetTray tasks.' -ForegroundColor Green
