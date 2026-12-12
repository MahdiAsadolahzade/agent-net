# common.ps1 - shared paths and restore helpers for guard.ps1 and uninstall.ps1 (dot-sourced, no side effects on load except folders).

$tun = 'singbox_tun'
$dataDir = Join-Path $env:ProgramData 'AgentNetGuard'
$cmdDir = Join-Path $dataDir 'cmd'
$logFile = Join-Path $dataDir 'guard.log'
$statusFile = Join-Path $dataDir 'status.json'
$pauseFile = Join-Path $dataDir 'paused'          # "until=<UTC ISO time>" or "forever"; plain text (legacy) = indefinite
$killedFile = Join-Path $dataDir 'killed.txt'
$changesFile = Join-Path $dataDir 'changes.json'   # what the guard changed (IPv6, DNS, Shecan) so it can be restored
$settingsFile = Join-Path $dataDir 'settings.ini'
$pathsFile = Join-Path $dataDir 'paths.json'       # executable paths seen for protected apps (survives reboots)
$loopbackExcluded = @('0.0.0.0-126.255.255.255', '128.0.0.0-255.255.255.255', '::2-ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff')

function Write-Log([string]$m) {
    if (-not (Test-Path $dataDir)) { New-Item -ItemType Directory -Force $dataDir | Out-Null }
    if ((Test-Path $logFile) -and ((Get-Item $logFile).Length -gt 1MB)) { Move-Item $logFile "$logFile.old" -Force }
    "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $m" | Add-Content -Path $logFile -Encoding utf8
}

function Test-Elevated {
    return ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-Killed { if (Test-Path $killedFile) { return @(Get-Content $killedFile | Where-Object { $_ }) } return @() }
function Set-Killed([string[]]$names) { Set-Content -Path $killedFile -Value @($names | Where-Object { $_ }) -Encoding utf8 }

# Change record: ipv6 = adapters where the guard turned IPv6 off; dns = original DNS per adapter (first change only);
# shecanStopped = the guard stopped the Shecan service. Restore undoes exactly these.
function Get-Changes {
    $c = [pscustomobject]@{ ipv6 = @(); dns = @(); shecanStopped = $false }
    if (Test-Path $changesFile) {
        try { $j = Get-Content $changesFile -Raw | ConvertFrom-Json; $c.ipv6 = @($j.ipv6 | Where-Object { $_ }); $c.dns = @($j.dns | Where-Object { $_ }); $c.shecanStopped = [bool]$j.shecanStopped } catch { Write-Log "changes.json unreadable: $($_.Exception.Message)" }
    }
    return $c
}

function Save-Changes($c) {
    if (-not $c.ipv6.Count -and -not $c.dns.Count -and -not $c.shecanStopped) { Remove-Item $changesFile -Force -ErrorAction SilentlyContinue; return }
    $c | ConvertTo-Json -Depth 5 | Set-Content -Path $changesFile -Encoding utf8
}

function Remove-FcRules {
    Get-NetFirewallRule -DisplayName 'AgentNet-FC-*' -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
}

# Undo what the guard changed. -KeepFirewall keeps the fail-closed (AgentNet-FC-*) rules, used while paused.
# Kill-switch and UDP rules are always removed here.
function Restore-Network([switch]$KeepFirewall) {
    $c = Get-Changes
    foreach ($n in $c.ipv6) {
        try { Enable-NetAdapterBinding -Name $n -ComponentID ms_tcpip6 -ErrorAction Stop; Write-Log "RESTORE IPv6 on $n" }
        catch { Write-Log "RESTORE IPv6 failed on ${n}: $($_.Exception.Message)" }
    }
    foreach ($d in $c.dns) {
        try {
            $s = @($d.servers | Where-Object { $_ })
            if ($s.Count) { Set-DnsClientServerAddress -InterfaceAlias $d.name -ServerAddresses $s -ErrorAction Stop }
            else { Set-DnsClientServerAddress -InterfaceAlias $d.name -ResetServerAddresses -ErrorAction Stop }
            Write-Log "RESTORE DNS on $($d.name)"
        } catch { Write-Log "RESTORE DNS failed on $($d.name): $($_.Exception.Message)" }
    }
    # Shecan goes back to Automatic and running whenever the guard releases control.
    if (Get-Service -Name 'shecandns' -ErrorAction SilentlyContinue) {
        try { Set-Service -Name 'shecandns' -StartupType Automatic -ErrorAction Stop; Start-Service -Name 'shecandns' -ErrorAction Stop; Write-Log 'RESTORE shecandns started' }
        catch { Write-Log "RESTORE shecandns failed: $($_.Exception.Message)" }
    }
    Get-NetFirewallRule -DisplayName 'AgentNet-KS-*' -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
    Get-NetFirewallRule -DisplayName 'AgentNet-UDP-*' -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
    if (-not $KeepFirewall) { Remove-FcRules }
    Set-Killed @()
    Save-Changes ([pscustomobject]@{ ipv6 = @(); dns = @(); shecanStopped = $false })
}
