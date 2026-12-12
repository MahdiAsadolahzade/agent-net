# common.ps1 - shared paths and restore helpers for guard.ps1 and uninstall.ps1 (dot-sourced, no side effects on load except folders).

# proxy.json: tunAdapter (TUN adapter name) and tunDnsPrefix (address prefix of the TUN resolver). Both have defaults.
$proxyJsonPath = @((Join-Path $PSScriptRoot 'proxy.json'), (Join-Path $PSScriptRoot '..\proxy.json')) | Where-Object { Test-Path $_ } | Select-Object -First 1
$proxyJson = $null
if ($proxyJsonPath) { try { $proxyJson = Get-Content $proxyJsonPath -Raw | ConvertFrom-Json } catch { } }
$tun = if ($proxyJson -and $proxyJson.tunAdapter) { [string]$proxyJson.tunAdapter } else { 'singbox_tun' }
$tunDnsPrefix = if ($proxyJson -and $proxyJson.tunDnsPrefix) { [string]$proxyJson.tunDnsPrefix } else { '172.18.*' }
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

# Process names may be patterns (language_server* matches language_server_windows_x64). The old exact name
# 'language_server' is upgraded, because the real helper binary has a suffix and an exact match never fires.
function Expand-ProcName([string]$n) {
    $t = $n.Trim()
    if ($t -eq 'language_server') { return 'language_server*' }
    return $t
}

# IP address -> interface alias, for telling which adapter owns a socket's local address.
function Get-IpAliasMap {
    $map = @{}
    foreach ($a in @(Get-NetIPAddress -ErrorAction SilentlyContinue)) { $map[[string]$a.IPAddress] = $a.InterfaceAlias }
    return $map
}

function Write-Log([string]$m) {
    if (-not (Test-Path $dataDir)) { New-Item -ItemType Directory -Force $dataDir | Out-Null }
    if ((Test-Path $logFile) -and ((Get-Item $logFile).Length -gt 1MB)) { Move-Item $logFile "$logFile.old" -Force }
    "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $m" | Add-Content -Path $logFile -Encoding utf8
}

function Test-Elevated {
    return ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

# Physical adapters that are up (the tunnel and Hyper-V/WSL virtual switches are not physical).
function Get-UpAdapters { return @(Get-NetAdapter -ErrorAction SilentlyContinue | Where-Object { $_.Status -eq 'Up' -and $_.Name -ne $tun -and $_.Name -notmatch 'vEthernet' } | ForEach-Object { $_.Name }) }

function Get-Killed { if (Test-Path $killedFile) { return @(Get-Content $killedFile | Where-Object { $_ }) } return @() }
function Set-Killed([string[]]$names) { Set-Content -Path $killedFile -Value @($names | Where-Object { $_ }) -Encoding utf8 }

# Change record: ipv6 = adapters where the guard turned IPv6 off; dns = original DNS per adapter (first change only);
# shecanStopped = the guard stopped the Shecan service. Restore undoes exactly these.
# shecanStartType / shecanWasRunning = the Shecan service state before the guard stopped it (restored exactly, not assumed).
function Get-Changes {
    $c = [pscustomobject]@{ ipv6 = @(); dns = @(); shecanStopped = $false; shecanStartType = $null; shecanWasRunning = $false }
    if (Test-Path $changesFile) {
        try {
            $j = Get-Content $changesFile -Raw | ConvertFrom-Json
            $c.ipv6 = @($j.ipv6 | Where-Object { $_ }); $c.dns = @($j.dns | Where-Object { $_ }); $c.shecanStopped = [bool]$j.shecanStopped
            $c.shecanStartType = $j.shecanStartType; $c.shecanWasRunning = [bool]$j.shecanWasRunning
            # Records written by older guards have no saved state. They always restored to Automatic and running, so keep that.
            if ($c.shecanStopped -and -not $c.shecanStartType) { $c.shecanStartType = 'Automatic'; $c.shecanWasRunning = $true }
        } catch { Write-Log "changes.json unreadable: $($_.Exception.Message)" }
    }
    return $c
}

function Save-Changes($c) {
    if (-not $c.ipv6.Count -and -not $c.dns.Count -and -not $c.shecanStopped) { Remove-Item $changesFile -Force -ErrorAction SilentlyContinue; return }
    $c | ConvertTo-Json -Depth 5 | Set-Content -Path $changesFile -Encoding utf8
}

# Stops Shecan and records its state the first time only. Used by the enforce loop and the shecan-stop command.
function Stop-ShecanRecorded {
    $svc = Get-Service -Name 'shecandns' -ErrorAction SilentlyContinue
    if (-not $svc) { return $false }
    $c = Get-Changes
    if (-not $c.shecanStopped) {
        $c.shecanStartType = [string]$svc.StartType
        $c.shecanWasRunning = ($svc.Status -eq 'Running')
    }
    $c.shecanStopped = $true
    Save-Changes $c
    Stop-Service -Name 'shecandns' -Force -ErrorAction SilentlyContinue
    Set-Service -Name 'shecandns' -StartupType Manual -ErrorAction SilentlyContinue
    return $true
}

# Puts Shecan back exactly as the user had it before the guard changed it. Does nothing when the guard never stopped it.
function Restore-Shecan {
    $c = Get-Changes
    if (-not $c.shecanStopped) { return }
    $svc = Get-Service -Name 'shecandns' -ErrorAction SilentlyContinue
    if ($svc) {
        $start = if ($c.shecanStartType) { [string]$c.shecanStartType } else { 'Automatic' }
        try { Set-Service -Name 'shecandns' -StartupType $start -ErrorAction Stop } catch { Write-Log "RESTORE shecandns startup failed: $($_.Exception.Message)" }
        $runAgain = if ($null -ne $c.shecanWasRunning) { [bool]$c.shecanWasRunning } else { $true }
        if ($runAgain -and $start -ne 'Disabled') {
            try { Start-Service -Name 'shecandns' -ErrorAction Stop; Write-Log "RESTORE shecandns started ($start)" }
            catch { Write-Log "RESTORE shecandns failed: $($_.Exception.Message)" }
        } else { Write-Log "RESTORE shecandns left stopped ($start, was running: $runAgain)" }
    }
    $c.shecanStopped = $false; $c.shecanStartType = $null; $c.shecanWasRunning = $false
    Save-Changes $c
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
    # Shecan goes back to the state it had before the guard stopped it (see Restore-Shecan).
    Restore-Shecan
    Get-NetFirewallRule -DisplayName 'AgentNet-KS-*' -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
    Get-NetFirewallRule -DisplayName 'AgentNet-UDP-*' -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
    if (-not $KeepFirewall) { Remove-FcRules }
    Set-Killed @()
    Save-Changes ([pscustomobject]@{ ipv6 = @(); dns = @(); shecanStopped = $false })
}
