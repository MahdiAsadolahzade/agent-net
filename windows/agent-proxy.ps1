# agent-proxy.ps1
# Usage:
#   agent-proxy.ps1 check                 # proxy port, DNS names, HTTP test through proxy
#   agent-proxy.ps1 list                  # configured apps
#   agent-proxy.ps1 run <app>             # start app only if proxy is up, with proxy env + switch
#   agent-proxy.ps1 system-on [-Force]    # set Windows system proxy to the tunnel
#   agent-proxy.ps1 system-off            # disable Windows system proxy

param(
    [Parameter(Position = 0)][ValidateSet('check', 'list', 'run', 'system-on', 'system-off')][string]$Command = 'check',
    [Parameter(Position = 1)][string]$App,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$dir = $PSScriptRoot
$cfg = Get-Content (Join-Path $dir 'proxy.json') -Raw | ConvertFrom-Json
$proxy = [string]$cfg.proxy
$url = "http://$proxy"
$hostPart, $portPart = $proxy.Split(':')

function Test-Tcp([string]$h, [int]$p) {
    $t = New-Object System.Net.Sockets.TcpClient
    try { return ($t.ConnectAsync($h, $p).Wait(2000) -and $t.Connected) } catch { return $false } finally { $t.Close() }
}

function Test-ProxyUp { return (Test-Tcp $hostPart ([int]$portPart)) }

switch ($Command) {
    'list' {
        $cfg.apps.PSObject.Properties | ForEach-Object { '{0,-12} {1}' -f $_.Name, ($_.Value.exe + $_.Value.command) }
    }

    'check' {
        if (Test-ProxyUp) { "Proxy $proxy : UP" } else { "Proxy $proxy : DOWN" }
        foreach ($d in $cfg.dnsTests) {
            $ok = $false
            try { $r = Resolve-DnsName -Name $d -Type A -ErrorAction Stop; $ok = [bool]$r } catch { $ok = $false }
            '{0,-34} DNS: {1}' -f $d, $(if ($ok) { 'OK' } else { 'FAIL' })
        }
        try {
            $resp = Invoke-WebRequest -Uri $cfg.httpTest -Proxy $url -UseBasicParsing -TimeoutSec 8
            "HTTP via proxy: $($resp.StatusCode)"
        } catch { "HTTP via proxy: FAIL ($($_.Exception.Message))" }
    }

    'run' {
        if (-not $App) { throw 'Usage: agent-proxy.ps1 run <app>. See: list' }
        $entry = $cfg.apps.$App
        if (-not $entry) { throw "Unknown app '$App'. See: list" }
        $tunName = if ($cfg.tunAdapter) { [string]$cfg.tunAdapter } else { 'singbox_tun' }
        $tunUp = Get-NetAdapter -Name $tunName -ErrorAction SilentlyContinue | Where-Object Status -eq 'Up'
        if (-not $tunUp -or -not (Get-Process -Name 'sing-box' -ErrorAction SilentlyContinue)) { Write-Host "TUN ($tunName) or sing-box is DOWN. $App was NOT started." -ForegroundColor Red; exit 1 }
        if (-not (Test-ProxyUp)) { Write-Host "Proxy $proxy is DOWN. $App was NOT started." -ForegroundColor Red; exit 1 }
        if (Get-Process -Name $entry.processName -ErrorAction SilentlyContinue) {
            Write-Host "$App is already running. Close it fully, then run again (a second instance would ignore the proxy)." -ForegroundColor Yellow
            exit 1
        }
        $env:HTTP_PROXY = $url; $env:HTTPS_PROXY = $url; $env:ALL_PROXY = $url
        $env:http_proxy = $url; $env:https_proxy = $url; $env:all_proxy = $url
        $env:NO_PROXY = 'localhost,127.0.0.1,::1'; $env:no_proxy = $env:NO_PROXY
        $args2 = @($entry.args | ForEach-Object { $_.Replace('{proxy}', $url) })
        if ($entry.exe) {
            $exe = [Environment]::ExpandEnvironmentVariables($entry.exe)
            # A pattern such as app-*\claude.exe picks the newest matching install.
            if ($exe -match '[*?]') { $exe = (Get-ChildItem -Path $exe -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName }
            if (-not $exe -or -not (Test-Path $exe)) { throw "Executable not found: $($entry.exe)" }
            Start-Process -FilePath $exe -ArgumentList $args2
        } else {
            $cmd = Get-Command $entry.command -ErrorAction SilentlyContinue
            if (-not $cmd) { throw "'$($entry.command)' is not in PATH" }
            Start-Process -FilePath $cmd.Source -ArgumentList $args2
        }
        Write-Host "$App started through $url" -ForegroundColor Green
    }

    'system-on' {
        if (-not (Test-ProxyUp) -and -not $Force) { Write-Host "Proxy DOWN; refusing to enable system proxy (would cut all internet). Use -Force to override." -ForegroundColor Red; exit 1 }
        $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
        Set-ItemProperty $key -Name ProxyServer -Value $proxy
        Set-ItemProperty $key -Name ProxyOverride -Value '<local>'
        Set-ItemProperty $key -Name ProxyEnable -Value 1
        Write-Host "Windows system proxy enabled: $proxy" -ForegroundColor Green
        Write-Host 'Note: some apps need a restart to pick up the change.'
    }

    'system-off' {
        $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
        Set-ItemProperty $key -Name ProxyEnable -Value 0
        Write-Host 'Windows system proxy disabled.' -ForegroundColor Green
    }
}

