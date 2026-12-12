# install-guard.ps1 - RUN AS ADMINISTRATOR ONCE. Registers guard (elevated, at logon) and tray (user, at logon).
$ErrorActionPreference = 'Stop'
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) { Write-Host 'Run this from an elevated PowerShell (Run as administrator).' -ForegroundColor Red; exit 1 }

$user = "$env:USERDOMAIN\$env:USERNAME"
$guard = Join-Path $PSScriptRoot 'guard.ps1'
$tray  = Join-Path $PSScriptRoot 'tray.ps1'
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -ExecutionTimeLimit ([TimeSpan]::Zero)

$gAction = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$guard`""
$gTrig = New-ScheduledTaskTrigger -AtLogOn -User $user
$gPrin = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
Register-ScheduledTask -TaskName 'AgentNetGuard' -Action $gAction -Trigger $gTrig -Principal $gPrin -Settings $settings -Force | Out-Null

$tAction = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$tray`""
$tTrig = New-ScheduledTaskTrigger -AtLogOn -User $user
$tPrin = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
Register-ScheduledTask -TaskName 'AgentNetTray' -Action $tAction -Trigger $tTrig -Principal $tPrin -Settings $settings -Force | Out-Null

Start-ScheduledTask -TaskName 'AgentNetGuard'
Start-ScheduledTask -TaskName 'AgentNetTray'
Write-Host 'Installed: AgentNetGuard (elevated, logon) and AgentNetTray (logon). Started.' -ForegroundColor Green
