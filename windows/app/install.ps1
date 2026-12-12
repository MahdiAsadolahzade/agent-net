# install.ps1 - run by Setup.exe (already elevated). Installs AgentNet to -InstallDir.
# Emits progress lines "STEP|n|text" for the wizard. Exit code 0 = success.
param(
    [string]$InstallDir = (Join-Path $env:ProgramFiles 'AgentNet'),
    [int]$StartMenu = 1,
    [int]$StartWithWindows = 0,
    [string]$Apps = 'Antigravity;Chrome;Claude;Codex'
)
$ErrorActionPreference = 'Stop'
$appDir = $PSScriptRoot
$agentProxy = Split-Path -Parent $appDir
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) { throw 'Administrator rights are required.' }

$dataDir = Join-Path $env:ProgramData 'AgentNetGuard'
$user = "$env:USERDOMAIN\$env:USERNAME"

Write-Output 'STEP|1|Copying files'
New-Item -ItemType Directory -Force $InstallDir, $dataDir | Out-Null
Copy-Item (Join-Path $appDir 'build\AgentNet.exe') (Join-Path $InstallDir 'AgentNet.exe') -Force
Copy-Item (Join-Path $appDir 'Setup.exe') (Join-Path $InstallDir 'Setup.exe') -Force -ErrorAction SilentlyContinue
Copy-Item (Join-Path $agentProxy 'guard\guard.ps1') (Join-Path $InstallDir 'guard.ps1') -Force
Copy-Item (Join-Path $agentProxy 'guard\common.ps1') (Join-Path $InstallDir 'common.ps1') -Force
Copy-Item (Join-Path $agentProxy 'doctor.ps1') (Join-Path $InstallDir 'doctor.ps1') -Force
Copy-Item (Join-Path $agentProxy 'proxy.json') (Join-Path $InstallDir 'proxy.json') -Force
Copy-Item (Join-Path $appDir 'uninstall.ps1') (Join-Path $InstallDir 'uninstall.ps1') -Force
icacls $dataDir /grant "${env:USERNAME}:(OI)(CI)M" | Out-Null

Write-Output 'STEP|2|Creating shortcuts'
$wsh = New-Object -ComObject WScript.Shell
if ($StartMenu -eq 1) {
    $lnk = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\AgentNet.lnk'
    $version = 'unknown'; $vf = Join-Path $agentProxy 'VERSION'; if (Test-Path $vf) { $version = (Get-Content $vf -Raw).Trim() }
    $sc = $wsh.CreateShortcut($lnk); $sc.TargetPath = (Join-Path $InstallDir 'AgentNet.exe'); $sc.WorkingDirectory = $InstallDir; $sc.Description = "AgentNet $version"; $sc.Save()
}
$startupLnk = Join-Path ([Environment]::GetFolderPath('Startup')) 'AgentNet.lnk'
if ($StartWithWindows -eq 1) {
    $sc = $wsh.CreateShortcut($startupLnk); $sc.TargetPath = (Join-Path $InstallDir 'AgentNet.exe'); $sc.WorkingDirectory = $InstallDir; $sc.Save()
} elseif (Test-Path $startupLnk) { Remove-Item $startupLnk -Force }

Write-Output 'STEP|3|Registering guard task'
Unregister-ScheduledTask -TaskName 'AgentNetTray' -Confirm:$false -ErrorAction SilentlyContinue
Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.CommandLine -match 'tray\.ps1' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -ExecutionTimeLimit ([TimeSpan]::Zero)
$gAction = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$(Join-Path $InstallDir 'guard.ps1')`""
$gTrig = New-ScheduledTaskTrigger -AtLogOn -User $user
$gPrin = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
Register-ScheduledTask -TaskName 'AgentNetGuard' -Action $gAction -Trigger $gTrig -Principal $gPrin -Settings $settings -Force | Out-Null

$settingsFile = Join-Path $dataDir 'settings.ini'
if (-not (Test-Path $settingsFile)) {
    $lines = @(
        'proxy=127.0.0.1:10808',
        "antigravityExe=$(Join-Path $env:LOCALAPPDATA 'Programs\Antigravity\Antigravity.exe')",
        "toolsDir=$InstallDir",
        'guardIpv6=1', 'guardShecan=1', 'killSwitch=1', 'autoFixDns=1', 'logLevel=Info', 'theme=dark',
        'country=DE', 'country=NL', 'country=FI', 'country=SE'
    )
    $defs = @{ 'Antigravity' = 'Antigravity,language_server*'; 'Chrome' = 'chrome'; 'Claude' = 'claude'; 'Codex' = 'codex' }
    foreach ($name in @($Apps -split ';' | Where-Object { $_ })) {
        $procs = if ($defs.ContainsKey($name)) { $defs[$name] } else { $name }
        $lines += "app=$name|$procs|1|1"
    }
    Set-Content -Path $settingsFile -Encoding utf8 -Value $lines
}

Write-Output 'STEP|4|Applying network rules'
Stop-ScheduledTask -TaskName 'AgentNetGuard' -ErrorAction SilentlyContinue
Start-ScheduledTask -TaskName 'AgentNetGuard'
Start-Sleep -Seconds 3
Write-Output 'DONE'
exit 0
