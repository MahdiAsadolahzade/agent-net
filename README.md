<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="shared/design/logo/agentnet-wordmark-color-on-dark.svg">
    <img alt="AgentNet" src="shared/design/logo/agentnet-wordmark-color-on-light.svg" width="360">
  </picture>
</p>

<h1 align="center">AgentNet: keep AI coding agents from leaking your real IP</h1>

<p align="center">
  <a href="https://github.com/MahdiAsadolahzade/agent-net/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/MahdiAsadolahzade/agent-net/actions/workflows/ci.yml/badge.svg"></a>
  <a href="https://github.com/MahdiAsadolahzade/agent-net/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/MahdiAsadolahzade/agent-net"></a>
  <a href="LICENSE"><img alt="License: MIT" src="https://img.shields.io/github/license/MahdiAsadolahzade/agent-net"></a>
  <img alt="Platforms: Windows, Linux, macOS" src="https://img.shields.io/badge/platforms-Windows%20%7C%20Linux%20%7C%20macOS-blue">
</p>

AgentNet runs AI coding agents such as **Claude**, **Antigravity**, **Codex** and **Chrome** through your proxy tunnel. It blocks them from reaching the internet directly, turns off IPv6, checks DNS and the exit country, and closes the protected apps when the tunnel drops. It is a guard and launcher, not a VPN: you bring a proxy client with a TUN adapter (for example sing-box).

Windows, Linux and macOS share one design and one version number.

## Download

Get the installer for your system from the [latest release](https://github.com/MahdiAsadolahzade/agent-net/releases/latest). Every release lists a `SHA256SUMS.txt` so you can check your download.

| System | File | Install |
|---|---|---|
| Windows 10/11 | `AgentNet-Setup-<version>.exe` | Run it. It asks for administrator rights. |
| Linux (Debian, Ubuntu) | `agentnet_<version>_all.deb` | `sudo apt install ./agentnet_<version>_all.deb` |
| Linux (any distro) | `agentnet-linux-<version>.tar.gz` | Unpack and follow [Linux](#linux) |
| macOS 11+ | `AgentNet-<version>.dmg` | Open it and double-click `Install AgentNet.command` |

## Features

- **Fail-closed rules.** Protected apps can only leave through the tunnel. On Windows this is done with firewall rules, on Linux with an nftables fence, and on macOS with pf strict mode.
- **Kill-switch (Windows).** If a protected app opens a connection outside the tunnel, its traffic is blocked. It takes three checks in a row (about 10 seconds) before a block, so a single wrong route check cannot block an app for good.
- **Watchdog.** When the tunnel drops, protected apps get a close request, then a force-stop after a short grace period.
- **IPv6 off, DNS checks.** IPv6 is turned off on physical network adapters while the guard runs, and restored when it stops. `doctor` reports DNS servers that could bypass the tunnel.
- **Exit country check.** An app starts only when the exit country is on your allowed list.
- **`doctor` health check.** A read-only report of the tunnel, routes, IPv6, DNS, firewall rules and open connections.
- **Clean uninstall (Windows).** The uninstaller restores every network change, removes its firewall rules and data, and lists anything it could not remove.

## How it works

```
 your app (Claude, Antigravity, Codex, Chrome)
        │  only allowed through the TUN adapter
        ▼
 proxy client in TUN mode (sing-box, v2rayN, ...)  ──►  internet
        ▲
        │  checks every few seconds
 AgentNet guard: routes, IPv6, DNS, connections, kill-switch, watchdog
```

The guard starts the protected apps through the proxy, watches the tunnel and the connections of those apps, and enforces the rules above. It never changes the language or a browser setting.

## Requirements

- A proxy client with a **TUN mode** adapter. A plain system proxy does not stop apps that ignore it.
- The proxy listens on `127.0.0.1:10808` by default. You can change it in the config.
- Administrator (Windows) or root (Linux, macOS) rights for the guard.

## Windows

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File ".\windows\agent-proxy.ps1" check
powershell -NoProfile -ExecutionPolicy Bypass -File ".\windows\agent-proxy.ps1" run antigravity
powershell -NoProfile -ExecutionPolicy Bypass -File ".\windows\doctor.ps1"
```

Settings are in `windows/proxy.json`: proxy address, the TUN adapter name (`tunAdapter`), the DNS prefix of the tunnel resolver (`tunDnsPrefix`) and the app list. The file holds no secrets. Paths may use environment variables such as `%LOCALAPPDATA%` and `*` for a version folder.

## Linux

Requires a systemd distribution with `nftables`, `iproute2` and Python 3.8 or newer. The `.deb` installs them.

```bash
sudo apt install ./agentnet_<version>_all.deb
sudo systemctl enable --now agentnet-guard   # the guard runs as root and starts at boot
sudo agentnet doctor                          # read-only health check
agentnet run antigravity                      # start an app through the tunnel
```

- **Fence (nftables).** Apps started with `agentnet run` are placed in the `agentnet.slice` cgroup. An nftables rule drops their traffic unless it leaves through the TUN adapter or loopback.
- **IPv6.** Turned off on physical adapters while the guard runs.
- Commands: `doctor`, `check`, `list`, `run <app>`, `status`, `pause [minutes]`, `resume`, and the root-only `guard` and `restore`.
- Config: `/usr/lib/agentnet/agentnet.json` is the default. Put changes in `/etc/agentnet/config.json`, for example `"tunAdapter": "tun0"`.
- The desktop launchers call `agentnet run <app>`, so an app started from the menu is fenced. An app started any other way is not covered.

## macOS

Requires macOS 11 or newer and the Command Line Tools (they provide `/usr/bin/python3`).

1. Open `AgentNet-<version>.dmg`, double-click **Install AgentNet.command** and enter your password.
2. Check the tunnel: `sudo /usr/local/bin/agentnet doctor`.
3. If your TUN adapter is not `utun4`, set `"tunAdapter"` in `/Library/Application Support/AgentNet/config.json`, then run `sudo launchctl kickstart -k system/com.agentnet.guard`.

A menu bar app (shield icon) shows the guard state and offers pause for 30 minutes, resume, restore network and open the log. Each action asks for your administrator password. The guard runs as a LaunchDaemon (`com.agentnet.guard`) that starts at boot. To uninstall, double-click **Uninstall AgentNet.command** in the disk image.

## FAQ

**Does AgentNet guarantee that nothing leaks?**
No. It reduces the most common leaks, but it cannot see everything. Read [Limits](#limits) and [SECURITY.md](SECURITY.md) first.

**Is it a VPN?**
No. AgentNet does not carry your traffic. It checks and controls the apps that use your proxy client's TUN adapter. You still need a proxy client such as sing-box or v2rayN in TUN mode.

**Does AgentNet send data anywhere?**
It sends no telemetry. The only outside requests are the exit-IP check to `ipinfo.io` (to show your exit IP and country) and a connectivity test to `google.com/generate_204`. Both go through the tunnel when it is up.

**Which apps are supported?**
The defaults are Antigravity, Claude, Codex and Chrome. Any app can be added to the config with its process name. Apps are matched by process name, so a tool that runs under Node (for example Claude Code) may not be matched. Check with `doctor`.

**What does the kill-switch do exactly? (Windows)**
It watches the connections of protected apps. If one of them connects to an address that is routed outside the tunnel, the app's outbound traffic is blocked. The block needs three checks in a row, and it stays until you unblock the app. It does not lift on its own. Linux and macOS have no per-app kill-switch; they use the fence and strict mode described above.

**Does it change my DNS?**
On Windows, the guard can point physical adapters at the tunnel resolver (`autoFixDns`) and restores the original servers when it stops. On Linux and macOS, DNS is reported by `doctor` but not changed.

## Limits

- AgentNet only controls the apps it starts or knows by name. Other apps are not protected.
- The proxy client must run in TUN mode for a full lock. If it crashes without restoring its own adapter, AgentNet closes the protected apps but cannot repair the client.
- Changing system DNS alone (for example Shecan) does not route traffic through the proxy.
- Devices on your local network are unreachable from protected apps by design.
- **macOS:** the packet filter cannot tell apps apart. Strict mode blocks all non-root traffic on physical interfaces (`en*`) once the tunnel has been seen up, so other apps and the local network are affected too.
- **Linux and macOS:** DNS is not changed automatically, and there is no per-app kill-switch.
- **Tools that run through Node or npm** are matched by process name only.
- Administrators and root can always stop the guard. The pause switch is covered in [SECURITY.md](SECURITY.md).

Full audit results, accepted risks and unverified items: [docs/leak-audit.md](docs/leak-audit.md).

## Build from source

**Windows** (uses the .NET Framework C# compiler that ships with Windows):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\windows\build.ps1
```

Output: `windows\build\dist\AgentNet-Setup-<version>.exe`.

**Linux:**

```bash
bash linux/packaging/build.sh     # needs bash, tar, gzip, sha256sum; dpkg-deb for the .deb
cd linux && python3 -m unittest tests.test_netstate tests.test_guard
```

**macOS** (on a Mac with Xcode Command Line Tools):

```bash
bash macos/packaging/build.sh     # uses swiftc, hdiutil, codesign, ditto
cd macos && python3 -m unittest discover -s tests -p "test_*.py"
```

The version comes only from the [`VERSION`](VERSION) file. Build outputs are not committed; official binaries are attached to releases.

## Contributing

Issues and pull requests are welcome. Before you open an issue, run `doctor` and include its output (remove your IP address and server names first). Do not include personal paths, IP addresses, server names or keys in issues or commits.

- Bug reports and feature requests: use the issue templates.
- Security problems: do not open a public issue. See [SECURITY.md](SECURITY.md).
- Release process: [docs/RELEASING.md](docs/RELEASING.md).

## License

MIT. See [LICENSE](LICENSE).
