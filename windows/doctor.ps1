# doctor.ps1  -  leak / region check for agent apps behind v2rayN (TUN) + local proxy
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File doctor.ps1 [-Json]
# Read-only. -Json prints a JSON array of {name,level,msg} for the AgentNet dashboard.
# Exit code = number of FAIL checks.
param([switch]$Json)

$ErrorActionPreference = 'Continue'
$dir = $PSScriptRoot
$cfg = Get-Content (Join-Path $dir 'proxy.json') -Raw | ConvertFrom-Json
$proxy = [string]$cfg.proxy
$tunName = 'singbox_tun'
$script:fails = 0; $script:warns = 0
$script:results = @()

function Show([string]$level, [string]$name, [string]$msg) {
    $script:results += [pscustomobject]@{ name = $name; level = $level; msg = $msg }
    if ($Json) { return }
    switch ($level) {
        'OK'   { $c = 'Green' }
        'WARN' { $c = 'Yellow'; $script:warns++ }
        'FAIL' { $c = 'Red'; $script:fails++ }
        default { $c = 'Gray' }
    }
    if ($level -eq 'WARN') { $script:warns++ }
    if ($level -eq 'FAIL') { $script:fails++ }
    Write-Host ('[{0,-4}] {1,-26} {2}' -f $level, $name, $msg) -ForegroundColor $c
}

# 1. Core tunnel process and proxy port
$core = Get-Process -Name 'sing-box' -ErrorAction SilentlyContinue
if ($core) { Show 'OK' 'sing-box running' "PID $($core[0].Id)" } else { Show 'FAIL' 'sing-box running' 'not running - start v2rayN' }

$hostPart, $portPart = $proxy.Split(':')
$tcp = New-Object System.Net.Sockets.TcpClient
try { $up = ($tcp.ConnectAsync($hostPart, [int]$portPart).Wait(2000) -and $tcp.Connected) } catch { $up = $false } finally { $tcp.Close() }
if ($up) { Show 'OK' "proxy $proxy" 'listening' } else { Show 'FAIL' "proxy $proxy" 'not listening' }

# 2. TUN adapter and IPv4 routing
$tun = Get-NetAdapter -Name $tunName -ErrorAction SilentlyContinue
if ($tun -and $tun.Status -eq 'Up') { Show 'OK' 'TUN adapter' "$tunName is Up" } else { Show 'FAIL' 'TUN adapter' "$tunName missing or down" }

foreach ($t in '8.8.8.8', '142.250.72.14') {
    $r = Find-NetRoute -RemoteIPAddress $t -ErrorAction SilentlyContinue | Where-Object InterfaceAlias | Select-Object -First 1
    if ($r -and $r.InterfaceAlias -eq $tunName) { Show 'OK' "IPv4 route $t" "via $tunName" }
    else { Show 'FAIL' "IPv4 route $t" "via $($r.InterfaceAlias) (should be $tunName)" }
}

# 3. IPv6 must not route outside the TUN
$r6 = Find-NetRoute -RemoteIPAddress '2001:4860:4860::8888' -ErrorAction SilentlyContinue | Where-Object InterfaceAlias | Select-Object -First 1
if (-not $r6) { Show 'OK' 'IPv6 route' 'no route (no IPv6 leak)' }
elseif ($r6.InterfaceAlias -eq $tunName) { Show 'OK' 'IPv6 route' "via $tunName" }
else { Show 'FAIL' 'IPv6 route' "via $($r6.InterfaceAlias) - IPv6 LEAK" }

$v6bind = Get-NetAdapterBinding -ComponentID ms_tcpip6 -ErrorAction SilentlyContinue | Where-Object { $_.Enabled -and $_.Name -ne $tunName -and (Get-NetAdapter -Name $_.Name -ErrorAction SilentlyContinue).Status -eq 'Up' }
if ($v6bind) { Show 'WARN' 'IPv6 on adapters' (($v6bind.Name) -join ', ') } else { Show 'OK' 'IPv6 on adapters' 'disabled on all connected physical adapters' }

# 4. DNS on physical adapters should not go straight to router/ISP
$dnsBad = @()
Get-DnsClientServerAddress -AddressFamily IPv4 | Where-Object { $_.ServerAddresses -and $_.InterfaceAlias -ne $tunName } | ForEach-Object {
    $a = (Get-NetAdapter -Name $_.InterfaceAlias -ErrorAction SilentlyContinue)
    $srv = @($_.ServerAddresses | Where-Object { $_ -notlike '172.18.*' -and $_ -notmatch '^127\.' }); if ($srv.Count -gt 0 -and $a -and $a.Status -eq 'Up' -and $_.InterfaceAlias -notmatch 'vEthernet') { $dnsBad += "$($_.InterfaceAlias)=$($srv -join '/')" }
}
if ($dnsBad.Count -eq 0) { Show 'OK' 'DNS on adapters' 'no direct DNS servers on connected adapters' }
else { Show 'WARN' 'DNS on adapters' (($dnsBad -join '; ') + ' - DNS may bypass the tunnel') }

# 5. Shecan DNS must be off while using v2ray
$sh = Get-Service -Name 'shecandns' -ErrorAction SilentlyContinue
if (-not $sh) { Show 'OK' 'Shecan service' 'not installed' }
elseif ($sh.Status -eq 'Running') { Show 'FAIL' 'Shecan service' 'running - DNS bypasses v2ray; stop it' }
else { Show 'OK' 'Shecan service' "$($sh.Status) / $($sh.StartType)" }

# 6. Old firewall rule status
$fw = Get-NetFirewallRule -DisplayName 'Antigravity-ProxyOnly*' -ErrorAction SilentlyContinue
if ($fw) { Show 'INFO' 'firewall rule' "present, Enabled=$($fw[0].Enabled)" } else { Show 'OK' 'firewall rule' 'not present' }

# 7. Exit IP and country
try {
    $ip = Invoke-RestMethod -Uri 'https://ipinfo.io/json' -TimeoutSec 15
    Show 'INFO' 'exit IP / country' "$($ip.ip) / $($ip.country) ($($ip.org))"
} catch { Show 'WARN' 'exit IP / country' 'lookup failed' }

# 8. Live connections of agent processes: every remote IP must route via TUN
$agentProcs = Get-Process | Where-Object { $_.ProcessName -match 'antigravity|language_server|claude|codex' }
if (-not $agentProcs) { Show 'INFO' 'agent connections' 'no agent app running' }
else {
    $ids = $agentProcs | Select-Object -ExpandProperty Id
    $remotes = Get-NetTCPConnection -State Established -ErrorAction SilentlyContinue | Where-Object { $ids -contains $_.OwningProcess -and $_.RemoteAddress -notmatch '^(127\.|::1|0\.0\.0\.0)' } | Select-Object -ExpandProperty RemoteAddress -Unique
    $bad = @()
    foreach ($ra in $remotes) {
        $rr = Find-NetRoute -RemoteIPAddress $ra -ErrorAction SilentlyContinue | Where-Object InterfaceAlias | Select-Object -First 1
        if ($rr -and $rr.InterfaceAlias -ne $tunName) { $bad += "$ra via $($rr.InterfaceAlias)" }
    }
    if ($bad.Count -eq 0) { Show 'OK' 'agent connections' "$(@($remotes).Count) remote IPs, all via $tunName" }
    else { Show 'FAIL' 'agent connections' ('bypass tunnel: ' + ($bad -join ', ')) }
}

# 9. Fail-closed rules: protected apps may only leave through the tunnel (AgentNet-FC-* block rules on physical adapters)
$fc = @(Get-NetFirewallRule -DisplayName 'AgentNet-FC-*' -ErrorAction SilentlyContinue | Where-Object { $_.Enabled -eq 'True' })
if ($fc.Count -gt 0) { Show 'OK' 'fail-closed rules' "$($fc.Count) rule(s): protected apps leave only through the tunnel" }
else { Show 'WARN' 'fail-closed rules' 'none - if the tunnel drops, protected apps can reach the internet directly (guard stopped or no executable known yet)' }

if ($Json) {
    @($script:results) | ConvertTo-Json -Compress
    exit $script:fails
}
Write-Host ''
Write-Host "Summary: $script:fails FAIL, $script:warns WARN" -ForegroundColor Cyan
exit $script:fails

