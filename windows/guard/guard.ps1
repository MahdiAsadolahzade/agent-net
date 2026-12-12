# guard.ps1 - AgentNet guard (elevated scheduled task). Shared helpers are in common.ps1 (same folder).
#  - Fail-closed (AgentNet-FC-<app>-n): protected apps get a permanent Block rule for physical adapters (Wired, Wireless).
#    Their traffic can only leave through the TUN. If the tunnel drops, they have no route out, immediately.
#  - Watchdog (every second): if singbox_tun or sing-box is gone, protected processes are stopped once per outage.
#  - Kill-switch (every 5 s): if a protected app gets a connection outside the TUN, its outbound traffic is blocked
#    (AgentNet-KS-<app>) until the user unblocks it.
#  - Enforce (every 15 s): IPv6 off, DNS on the tunnel resolver, Shecan stopped, fail-closed rules synced to app paths.
#  - Optional UDP block per app (AgentNet-UDP-<app>): stops QUIC/WebRTC-style UDP.
#  - Commands from %ProgramData%\AgentNetGuard\cmd (elevated only). Status to status.json every 2 s.
#  - Pause: file %ProgramData%\AgentNetGuard\paused = "until=<UTC ISO>" (auto-resume) or "forever".
#    While paused: kill-switch, UDP blocks, IPv6/DNS/Shecan changes are released and the watchdog does not stop processes.
#    Fail-closed rules stay in place.
param([switch]$Once)

$ErrorActionPreference = 'Continue'
. (Join-Path $PSScriptRoot 'common.ps1')
New-Item -ItemType Directory -Force $dataDir, $cmdDir | Out-Null

$lastStatus = [DateTime]::MinValue
$lastLeak = [DateTime]::MinValue
$lastEnforce = [DateTime]::MinValue
$script:directCache = @{ key = ''; ips = @(); at = [DateTime]::MinValue }
$script:exeCache = @{}
$script:fcState = @{}
$script:fcCount = @{}
$script:tunDownTicks = 0
$script:outageHandled = $false
$script:tunnelUp = $true
$script:cacheDirty = $false

# Executables that are known to exist at a fixed location (used before the app has ever been seen running).
# Entries with * or ? are expanded at run time (Claude Desktop keeps the real binary in app-<version>\).
$knownExe = @{
    'Antigravity' = @("$env:LOCALAPPDATA\Programs\Antigravity\Antigravity.exe")
    'claude'      = @("$env:LOCALAPPDATA\AnthropicClaude\claude.exe", "$env:LOCALAPPDATA\AnthropicClaude\app-*\claude.exe")
    'chrome'      = @("$env:ProgramFiles\Google\Chrome\Application\chrome.exe", "${env:ProgramFiles(x86)}\Google\Chrome\Application\chrome.exe", "$env:LOCALAPPDATA\Google\Chrome\Application\chrome.exe")
}

function Read-Settings {
    $o = [pscustomobject]@{ guardIpv6 = $true; guardShecan = $true; killSwitch = $true; autoFixDns = $true; apps = @(); appsSeen = $false; direct = @() }
    if (Test-Path $settingsFile) {
        foreach ($raw in Get-Content $settingsFile) {
            $eq = $raw.IndexOf('=')
            if ($eq -le 0) { continue }
            $k = $raw.Substring(0, $eq).Trim(); $v = $raw.Substring($eq + 1).Trim()
            switch ($k) {
                'guardIpv6' { $o.guardIpv6 = ($v -eq '1' -or $v -eq 'true') }
                'guardShecan' { $o.guardShecan = ($v -eq '1' -or $v -eq 'true') }
                'killSwitch' { $o.killSwitch = ($v -eq '1' -or $v -eq 'true') }
                'autoFixDns' { $o.autoFixDns = ($v -eq '1' -or $v -eq 'true') }
                'direct' { $o.direct += $v.ToLowerInvariant() }
                'app' {
                    if (-not $o.appsSeen) { $o.apps = @(); $o.appsSeen = $true }
                    $p = $v.Split('|')
                    if ($p.Count -ge 3 -and $p[2] -eq '1') {
                        $o.apps += [pscustomobject]@{ name = $p[0]; procs = @($p[1].Split(',') | Where-Object { $_ } | ForEach-Object { Expand-ProcName $_ }); udp = ($p.Count -ge 4 -and $p[3] -eq '1') }
                    }
                }
            }
        }
    }
    if (-not $o.appsSeen) { $o.apps = @([pscustomobject]@{ name = 'Antigravity'; procs = @('Antigravity', 'language_server*'); udp = $true }) }
    return $o
}

function Load-ExeCache {
    if (-not (Test-Path $pathsFile)) { return }
    try {
        $j = Get-Content $pathsFile -Raw | ConvertFrom-Json
        foreach ($p in $j.PSObject.Properties) { $script:exeCache[$p.Name] = @($p.Value | Where-Object { $_ }) }
    } catch { Write-Log "paths.json unreadable: $($_.Exception.Message)" }
}

function Save-ExeCache {
    if (-not $script:cacheDirty) { return }
    ($script:exeCache | ConvertTo-Json -Depth 4) | Set-Content -Path $pathsFile -Encoding utf8
    $script:cacheDirty = $false
}

# Executable paths for a list of process names: running processes (remembered), then known locations, then PATH.
function Get-ExePaths([string[]]$procs) {
    $paths = @()
    foreach ($n in $procs) {
        $found = @()
        foreach ($p in Get-Process -Name $n -ErrorAction SilentlyContinue) { try { if ($p.Path) { $found += $p.Path } } catch { } }
        if ($found.Count -gt 0) {
            $unique = @($found | Select-Object -Unique)
            if (($script:exeCache[$n] -join '|') -ne ($unique -join '|')) { $script:exeCache[$n] = $unique; $script:cacheDirty = $true }
        }
        $cands = @()
        if ($script:exeCache.ContainsKey($n)) { $cands += @($script:exeCache[$n]) }
        if ($knownExe.ContainsKey($n)) { $cands += $knownExe[$n] }
        if ($n -notmatch '[*?]') {
            $cmd = Get-Command "$n.exe" -ErrorAction SilentlyContinue
            if ($cmd -and $cmd.Source) { $cands += $cmd.Source }
        }
        foreach ($c in $cands) {
            if (-not $c) { continue }
            $expanded = if ($c -match '[*?]') { @(Get-ChildItem -Path $c -File -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName }) } else { @($c) }
            foreach ($e in $expanded) { if (Test-Path -LiteralPath $e -PathType Leaf) { $paths += $e } }
        }
    }
    Save-ExeCache
    return @($paths | Select-Object -Unique)
}

function Get-GroupPids($procs) {
    $ids = @()
    foreach ($n in $procs) { $ids += @(Get-Process -Name $n -ErrorAction SilentlyContinue | ForEach-Object { $_.Id }) }
    return @($ids)
}

# Exceptions ("direct" lines) become a set of IPs:
#  - a name is resolved (A and AAAA, plus its www. form), refreshed every 10 minutes
#  - an IP literal is used as-is
#  - a bare TLD such as 'ir' cannot be resolved to IPs, so it is ignored here (use the sites themselves)
function Get-DirectIps($domains) {
    $key = ($domains | Sort-Object) -join ','
    if ($script:directCache.key -eq $key -and ((Get-Date) - $script:directCache.at).TotalMinutes -lt 10) { return $script:directCache.ips }
    $ips = @()
    foreach ($d in $domains) {
        if ($d -match '^\d{1,3}(\.\d{1,3}){3}$') { $ips += $d; continue }
        if ($d -notmatch '\.') { continue }
        foreach ($name in @($d, "www.$d")) {
            foreach ($type in 'A', 'AAAA') {
                try { $ips += @(Resolve-DnsName -Name $name -Type $type -ErrorAction Stop | Where-Object { $_.IPAddress } | ForEach-Object { $_.IPAddress }) } catch { }
            }
        }
    }
    $script:directCache = @{ key = $key; ips = @($ips | Select-Object -Unique); at = Get-Date }
    return $script:directCache.ips
}

# ---------- Fail-closed rules ----------
# One Block rule per executable and enabled app, outbound, on physical adapters only. The TUN is not a physical
# adapter, so the app keeps working while the tunnel is up. The rules are rebuilt only when the executable list changes.
function Sync-FcRules($apps) {
    $names = @($apps | ForEach-Object { $_.name })
    foreach ($r in @(Get-NetFirewallRule -DisplayName 'AgentNet-FC-*' -ErrorAction SilentlyContinue)) {
        $owner = ($r.DisplayName -replace '^AgentNet-FC-', '') -replace '-\d+$', ''
        if ($names -notcontains $owner) { Remove-NetFirewallRule -Name $r.Name -ErrorAction SilentlyContinue }
    }
    foreach ($app in $apps) {
        $want = @(Get-ExePaths $app.procs)
        $key = ($want | Sort-Object) -join '|'
        $script:fcCount[$app.name] = $want.Count
        if ($script:fcState[$app.name] -eq $key) { continue }
        Get-NetFirewallRule -DisplayName "AgentNet-FC-$($app.name)-*" -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
        if ($want.Count -eq 0) { Write-Log "FC: no executable known yet for $($app.name) (start it once so AgentNet can see it)"; $script:fcState[$app.name] = $key; continue }
        $i = 0
        foreach ($p in $want) {
            $i++
            try {
                New-NetFirewallRule -DisplayName "AgentNet-FC-$($app.name)-$i" -Description 'AgentNet fail-closed: outbound only through the tunnel' -Direction Outbound -Action Block -Program $p -Protocol Any -RemoteAddress $loopbackExcluded -InterfaceType Wired,Wireless -Profile Any | Out-Null
            } catch { Write-Log "FC rule failed for $($app.name) ($p): $($_.Exception.Message)" }
        }
        $script:fcState[$app.name] = $key
        Write-Log "FC rules for $($app.name): $($want.Count) executable(s)"
    }
}

# ---------- Kill-switch (leak detection) ----------
function Test-GroupLeak($procs, $exempt) {
    $ids = Get-GroupPids $procs
    if (-not $ids) { return @() }
    $conns = @(Get-NetTCPConnection -State Established -ErrorAction SilentlyContinue |
        Where-Object { $ids -contains $_.OwningProcess -and $_.RemoteAddress -notmatch '^(127\.|::1|0\.0\.0\.0)' })
    $bad = @()
    # A socket whose source address belongs to a physical adapter was bound to that NIC, whatever the route says.
    $aliasByIp = Get-IpAliasMap
    foreach ($c in $conns) {
        if ($exempt -contains $c.RemoteAddress) { continue }
        $la = [string]$c.LocalAddress
        if ($la -notmatch '^(127\.|::1)' -and $aliasByIp.ContainsKey($la) -and $aliasByIp[$la] -ne $tun) { $bad += "local $la on $($aliasByIp[$la])" }
    }
    $remotes = @($conns | ForEach-Object { $_.RemoteAddress } | Select-Object -Unique)
    foreach ($ra in $remotes) {
        if ($exempt -contains $ra) { continue }
        $r = Find-NetRoute -RemoteIPAddress $ra -ErrorAction SilentlyContinue | Where-Object InterfaceAlias | Select-Object -First 1
        if ($r -and $r.InterfaceAlias -ne $tun) { $bad += "$ra via $($r.InterfaceAlias)" }
    }
    return $bad
}

function Block-Group($name, $procs) {
    Get-NetFirewallRule -DisplayName "AgentNet-KS-$name*" -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    $paths = Get-ExePaths $procs
    $i = 0
    foreach ($p in $paths) {
        $i++
        New-NetFirewallRule -DisplayName "AgentNet-KS-$name-$i" -Direction Outbound -Action Block -Program $p -Protocol Any -RemoteAddress $loopbackExcluded -Profile Any | Out-Null
    }
    return ($paths.Count -gt 0)
}

function Set-UdpRules($apps) {
    $want = @($apps | Where-Object { $_.udp } | ForEach-Object { $_.name })
    foreach ($r in @(Get-NetFirewallRule -DisplayName 'AgentNet-UDP-*' -ErrorAction SilentlyContinue)) {
        $owner = ($r.DisplayName -replace '^AgentNet-UDP-', '') -replace '-\d+$', ''
        if ($want -notcontains $owner) { Remove-NetFirewallRule -Name $r.Name -ErrorAction SilentlyContinue }
    }
    foreach ($app in @($apps | Where-Object { $_.udp })) {
        if (@(Get-NetFirewallRule -DisplayName "AgentNet-UDP-$($app.name)-*" -ErrorAction SilentlyContinue).Count -gt 0) { continue }
        $i = 0
        foreach ($p in Get-ExePaths $app.procs) {
            $i++
            New-NetFirewallRule -DisplayName "AgentNet-UDP-$($app.name)-$i" -Direction Outbound -Action Block -Program $p -Protocol UDP -RemoteAddress $loopbackExcluded -Profile Any | Out-Null
            Write-Log "UDP block added for $($app.name) ($p)"
        }
    }
}

# ---------- Enforcement (IPv6, DNS, Shecan) ----------
function Set-TunnelDns {
    $tunDns = Get-DnsClientServerAddress -InterfaceAlias $tun -AddressFamily IPv4 -ErrorAction Stop | ForEach-Object { $_.ServerAddresses } | Select-Object -First 1
    if (-not $tunDns) { throw 'no resolver on the TUN adapter' }
    $c = Get-Changes
    foreach ($n in Get-UpAdapters) {
        if (-not (@($c.dns | Where-Object { $_.name -eq $n }).Count)) {
            $orig = @((Get-DnsClientServerAddress -InterfaceAlias $n -AddressFamily IPv4 -ErrorAction SilentlyContinue).ServerAddresses | Where-Object { $_ })
            $c.dns = @($c.dns) + [pscustomobject]@{ name = $n; servers = $orig }
        }
        Set-DnsClientServerAddress -InterfaceAlias $n -ServerAddresses $tunDns -ErrorAction Stop
    }
    Save-Changes $c
    return $tunDns
}

function Invoke-Commands {
    if (-not (Test-Elevated)) { return }
    foreach ($f in @(Get-ChildItem $cmdDir -Filter '*.cmd' -ErrorAction SilentlyContinue | Sort-Object Name)) {
        $c = (Get-Content $f.FullName -Raw -ErrorAction SilentlyContinue).Trim()
        try {
            switch -Regex ($c) {
                '^ipv6-off$' {
                    foreach ($n in Get-UpAdapters) { Disable-NetAdapterBinding -Name $n -ComponentID ms_tcpip6 -ErrorAction Stop }
                    Write-Log 'CMD ipv6-off done'
                }
                '^shecan-stop$' {
                    if (-not (Stop-ShecanRecorded)) { throw 'shecandns service not found' }
                    Write-Log 'CMD shecan-stop done'
                }
                '^dns-tunnel$' {
                    $tunDns = Set-TunnelDns
                    Write-Log "CMD dns-tunnel done -> $tunDns"
                }
                '^dns-reset$' {
                    foreach ($n in Get-UpAdapters) { Set-DnsClientServerAddress -InterfaceAlias $n -ResetServerAddresses -ErrorAction Stop }
                    Write-Log 'CMD dns-reset done'
                }
                '^restore$' {
                    Restore-Network
                    $script:fcState = @{}
                    Write-Log 'CMD restore done'
                }
                '^unblock:(.+)$' {
                    $name = $matches[1]
                    Get-NetFirewallRule -DisplayName "AgentNet-KS-$name*" -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction Stop
                    Set-Killed (@(Get-Killed) | Where-Object { $_ -ne $name })
                    Write-Log "CMD unblock $name done"
                }
                default { throw "unknown command: $c" }
            }
        } catch {
            Write-Log "CMD FAILED '$c': $($_.Exception.Message)"
        }
        Remove-Item $f.FullName -Force -ErrorAction SilentlyContinue
    }
}

function Invoke-Enforce($cfg) {
    $sh = Get-Service -Name 'shecandns' -ErrorAction SilentlyContinue
    $c = Get-Changes
    # Toggled off in settings: give back what the guard took (IPv6 / Shecan), keep DNS as the user set it.
    if (-not $cfg.guardIpv6 -and $c.ipv6.Count) {
        foreach ($n in $c.ipv6) { try { Enable-NetAdapterBinding -Name $n -ComponentID ms_tcpip6 -ErrorAction Stop; Write-Log "IPv6 re-enabled on $n (guard off)" } catch { } }
        $c.ipv6 = @(); Save-Changes $c
    }
    if (-not $cfg.guardShecan -and $c.shecanStopped) {
        Restore-Shecan
        Write-Log 'shecandns restored to its previous state (guard off)'
    }
    if ($cfg.guardIpv6) {
        $up = Get-UpAdapters
        foreach ($b in @(Get-NetAdapterBinding -ComponentID ms_tcpip6 -ErrorAction SilentlyContinue | Where-Object { $_.Enabled -and $up -contains $_.Name })) {
            Disable-NetAdapterBinding -Name $b.Name -ComponentID ms_tcpip6 -ErrorAction SilentlyContinue
            Write-Log "IPv6 disabled on $($b.Name)"
            $c = Get-Changes
            if (-not ($c.ipv6 -contains $b.Name)) { $c.ipv6 = @($c.ipv6) + $b.Name; Save-Changes $c }
        }
    }
    if ($cfg.autoFixDns) {
        $direct = @(Get-UpAdapters | ForEach-Object { Get-DnsClientServerAddress -InterfaceAlias $_ -AddressFamily IPv4 -ErrorAction SilentlyContinue } | ForEach-Object { $_.ServerAddresses } | Where-Object { $_ -and $_ -notmatch '^127\.' -and $_ -notlike $tunDnsPrefix })
        if ($direct.Count -gt 0) { try { $d = Set-TunnelDns; Write-Log "AUTO-FIX dns -> $d" } catch { Write-Log "AUTO-FIX dns failed: $($_.Exception.Message)" } }
    }
    if ($cfg.guardShecan -and $sh -and $sh.Status -eq 'Running') {
        Stop-ShecanRecorded | Out-Null
        Write-Log 'shecandns stopped (Manual)'
    }
}

# Consecutive suspicious checks per app. One route check can be wrong while the tunnel reconnects or routes change,
# so an app is blocked only when the leak is seen on $ksConfirmChecks checks in a row (the check runs every 5 s).
$script:leakStreak = @{}
$ksConfirmChecks = 3

function Invoke-KillSwitch($cfg) {
    $killed = @(Get-Killed)
    $exempt = Get-DirectIps $cfg.direct
    foreach ($app in $cfg.apps) {
        if ($killed -contains $app.name) { continue }
        $bad = Test-GroupLeak $app.procs $exempt
        if ($bad.Count -eq 0) { $script:leakStreak[$app.name] = 0; continue }
        $streak = 1 + [int]$script:leakStreak[$app.name]
        $script:leakStreak[$app.name] = $streak
        if ($streak -eq 1) { Write-Log "KILL-SWITCH $($app.name) suspicious, confirming: $($bad -join '; ')" }
        if ($streak -lt $ksConfirmChecks) { continue }
        if (Block-Group $app.name $app.procs) {
            $killed += $app.name
            Set-Killed $killed
            $script:leakStreak[$app.name] = 0
            Write-Log "KILL-SWITCH $($app.name) blocked: $($bad -join '; ')"
        }
    }
}

# ---------- Watchdog (tunnel drop) ----------
function Test-TunnelUp {
    $t = Get-NetAdapter -Name $tun -ErrorAction SilentlyContinue
    $up = [bool]($t -and $t.Status -eq 'Up')
    $core = [bool](Get-Process -Name 'sing-box' -ErrorAction SilentlyContinue)
    return ($up -and $core)
}

# Asks windows to close (lets the app save), waits up to $graceSeconds, then force-stops whatever is left.
function Stop-GroupGracefully([int[]]$ids, [int]$graceSeconds = 8) {
    foreach ($p in @(Get-Process -Id $ids -ErrorAction SilentlyContinue)) {
        try { if ($p.MainWindowHandle -ne 0) { [void]$p.CloseMainWindow() } } catch { }
    }
    $until = (Get-Date).AddSeconds($graceSeconds)
    while ((Get-Date) -lt $until -and @(Get-Process -Id $ids -ErrorAction SilentlyContinue).Count -gt 0) { Start-Sleep -Milliseconds 500 }
    $left = @(Get-Process -Id $ids -ErrorAction SilentlyContinue)
    if ($left.Count -gt 0) { $left | Stop-Process -Force -ErrorAction SilentlyContinue; Write-Log "WATCHDOG force-stopped $($left.Count) process(es) after ${graceSeconds}s" }
    else { Write-Log 'WATCHDOG closed protected processes gracefully' }
}

# Two failed checks in a row (about 2 s) make an outage. The fail-closed rules already block traffic at once;
# this stops the running protected processes once per outage. Nothing is restarted automatically.
function Invoke-Watchdog($cfg) {
    $script:tunnelUp = Test-TunnelUp
    if ($script:tunnelUp) {
        if ($script:outageHandled) { Write-Log 'tunnel back up: watchdog re-armed' }
        $script:tunDownTicks = 0; $script:outageHandled = $false
        return
    }
    $script:tunDownTicks++
    if ($script:tunDownTicks -lt 2 -or $script:outageHandled) { return }
    $script:outageHandled = $true
    if ($null -ne (Get-PauseState)) { Write-Log 'tunnel down while paused: no process stopped'; return }
    $stopped = @()
    foreach ($app in $cfg.apps) {
        $ids = Get-GroupPids $app.procs
        if ($ids.Count -gt 0) {
            Stop-GroupGracefully $ids
            $stopped += $app.name
        }
    }
    Write-Log ("WATCHDOG tunnel down: stopped " + $(if ($stopped.Count) { $stopped -join ', ' } else { 'nothing (no protected app running)' }))
}

# ---------- Pause ----------
# Returns $null when not paused, otherwise the UTC time the pause ends ([DateTime]::MaxValue = until resumed).
function Get-PauseState {
    if (-not (Test-Path $pauseFile)) { return $null }
    $raw = ((Get-Content $pauseFile -Raw -ErrorAction SilentlyContinue) + '').Trim()
    if ($raw -match '^until=(.+)$') {
        $parsed = [DateTime]::MinValue
        if ([DateTime]::TryParse($matches[1], [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind, [ref]$parsed)) {
            $end = $parsed.ToUniversalTime()
            if ([DateTime]::UtcNow -ge $end) {
                Remove-Item $pauseFile -Force -ErrorAction SilentlyContinue
                Write-Log 'pause expired: protection resumed'
                return $null
            }
            return $end
        }
    }
    return [DateTime]::MaxValue
}

function Get-AppStatus($cfg) {
    $killed = @(Get-Killed)
    $out = @()
    foreach ($app in $cfg.apps) {
        $ids = Get-GroupPids $app.procs
        $tcp = 0; $udp = 0
        if ($ids) {
            $tcp = @(Get-NetTCPConnection -State Established -ErrorAction SilentlyContinue | Where-Object { $ids -contains $_.OwningProcess -and $_.RemoteAddress -notmatch '^(127\.|::1)' }).Count
            $udp = @(Get-NetUDPEndpoint -ErrorAction SilentlyContinue | Where-Object { $ids -contains $_.OwningProcess }).Count
        }
        $out += [pscustomobject]@{
            name = $app.name; running = ($ids.Count -gt 0); pids = $ids.Count; tcp = $tcp; udp = $udp
            killed = ($killed -contains $app.name); udpBlocked = (@(Get-NetFirewallRule -DisplayName "AgentNet-UDP-$($app.name)-*" -ErrorAction SilentlyContinue).Count -gt 0)
            fcExecutables = [int]$script:fcCount[$app.name]
        }
    }
    return $out
}

function Get-State($cfg, $apps) {
    $sh = Get-Service -Name 'shecandns' -ErrorAction SilentlyContinue
    $up = Get-UpAdapters
    $pause = Get-PauseState
    [pscustomobject]@{
        time          = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
        paused        = ($null -ne $pause)
        pauseUntil    = if ($null -eq $pause) { $null } elseif ($pause -eq [DateTime]::MaxValue) { 'forever' } else { $pause.ToString('o') }
        tunUp         = [bool](Get-NetAdapter -Name $tun -ErrorAction SilentlyContinue | Where-Object Status -eq 'Up')
        singbox       = [bool](Get-Process -Name 'sing-box' -ErrorAction SilentlyContinue)
        ipv6Enabled   = @(Get-NetAdapterBinding -ComponentID ms_tcpip6 -ErrorAction SilentlyContinue | Where-Object { $_.Enabled -and $up -contains $_.Name } | ForEach-Object { $_.Name })
        shecanRunning = [bool]($sh -and $sh.Status -eq 'Running')
        killed        = @(Get-Killed)
        elevated      = (Test-Elevated)
        apps          = @($apps)
    }
}

# Main loop: 1 s tick for commands, pause and the watchdog; heavier checks run on their own intervals.
$released = $false
Load-ExeCache
do {
    try {
        $cfg = Read-Settings
        Invoke-Commands
        $paused = $null -ne (Get-PauseState)
        $now = Get-Date

        if ($paused) {
            if (-not $released -and (Test-Elevated)) { Restore-Network -KeepFirewall; $script:fcState = @{ }; Write-Log 'paused: enforcement released (fail-closed rules kept)'; $released = $true }
        } else {
            $released = $false
        }

        Invoke-Watchdog $cfg

        if (($now - $lastEnforce).TotalSeconds -ge 15) {
            if (Test-Elevated) {
                Sync-FcRules $cfg.apps
                if (-not $paused) { Invoke-Enforce $cfg }
            }
            $lastEnforce = $now
        }

        if (($now - $lastLeak).TotalSeconds -ge 5) {
            if (-not $paused -and (Test-Elevated)) {
                if ($cfg.killSwitch) { Invoke-KillSwitch $cfg }
                Set-UdpRules $cfg.apps
            }
            $lastLeak = $now
        }

        if (($now - $lastStatus).TotalSeconds -ge 2) {
            $apps = Get-AppStatus $cfg
            (Get-State $cfg $apps) | ConvertTo-Json -Depth 4 | Set-Content -Path $statusFile -Encoding utf8
            $lastStatus = $now
        }
    } catch { Write-Log "ERROR $($_.Exception.Message)" }
    if ($Once) { break }
    Start-Sleep -Seconds 1
} while ($true)
