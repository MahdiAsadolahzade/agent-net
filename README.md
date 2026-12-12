# AgentNet

Run AI coding agents (Antigravity, Claude, Codex, Chrome and others) through a proxy tunnel, and keep them from leaking your real IP address.

AgentNet is a guard and launcher. It watches the tunnel, blocks the protected apps from reaching the internet directly, and closes them if the tunnel drops. The same design runs on Windows, Linux and macOS, with one version number for all three.

## Download

Each release is on the [Releases page](../../releases) with one `SHA256SUMS.txt` for every file.

| OS | File | How to install |
|----|------|----------------|
| Windows 10/11 | `AgentNet-Setup-<version>.exe` | Run it. It asks for administrator rights. |
| Linux (Debian, Ubuntu) | `agentnet_<version>_all.deb` | `sudo apt install ./agentnet_<version>_all.deb` |
| Linux (any distro) | `agentnet-linux-<version>.tar.gz` | Unpack, then follow the Linux section |
| macOS 11+ | `AgentNet-<version>.dmg` | Open it, double-click `Install AgentNet.command`, enter your password |

The release version is in the `VERSION` file at the repository root. A release tag is `v<version>`, for example `v1.2.0`.

## Repository layout

```
VERSION    Single version number for all platforms
windows/   Windows app: WinForms tray + dashboard, PowerShell guard, installer
linux/     Linux CLI, guard (nftables + cgroup fence), systemd unit, desktop launchers, packaging
macos/     macOS CLI and guard (pf strict mode, LaunchDaemon), menu bar app, packaging
shared/    Platform-independent assets: design system, logos, icons, docs
docs/      Release process, leak audit and release notes
.github/   CI (tests and builds on every change) and release (draft release on a v* tag)
```

Each platform has the same commands and the same safety rules. See [docs/leak-audit.md](docs/leak-audit.md) for what was checked and what remains a limit, and [SECURITY.md](SECURITY.md) for the risks you accept by using the pause switch.

## Requirements (all platforms)

- A proxy client with a **TUN mode** adapter (for example sing-box, or v2rayN with sing-box on Windows). A plain system proxy does not stop leaks from apps that ignore it.
- The proxy listens on `127.0.0.1:10808` by default (change it in the config).

## Windows

Requirements: Windows 10 or 11, and administrator rights for the first install.

Command-line tool (`windows/agent-proxy.ps1`):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File ".\windows\agent-proxy.ps1" check
powershell -NoProfile -ExecutionPolicy Bypass -File ".\windows\agent-proxy.ps1" list
powershell -NoProfile -ExecutionPolicy Bypass -File ".\windows\agent-proxy.ps1" run antigravity
powershell -NoProfile -ExecutionPolicy Bypass -File ".\windows\agent-proxy.ps1" system-on
powershell -NoProfile -ExecutionPolicy Bypass -File ".\windows\agent-proxy.ps1" system-off
```

Read-only health check (no changes made):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File ".\windows\doctor.ps1"
```

### Configuration

`windows/proxy.json` holds the proxy address, the TUN adapter name (`tunAdapter`, default `singbox_tun`), the TUN DNS prefix (`tunDnsPrefix`), DNS test names and the app list. It contains no secrets. Executable paths may use environment variables such as `%LOCALAPPDATA%`, and may use `*` for a version folder (for example `AnthropicClaude\app-*\claude.exe`).

To add an app, add an entry under `apps`:
- `"exe": "full path"` if the app has a known executable (environment variables are expanded).
- `"command": "name"` if the app runs from `PATH`.
- `processName` is used to avoid starting the app twice and to find its processes. It may end with `*`.
- `args` may contain `{proxy}`.

## Linux

Requirements: a systemd distribution with `nftables`, `iproute2`, `systemd` and Python 3.8 or newer. The `.deb` installs these.

```bash
sudo apt install ./agentnet_<version>_all.deb
sudo systemctl enable --now agentnet-guard     # the guard runs as root and starts at boot
sudo agentnet doctor                            # read-only health check
agentnet run antigravity                        # start an app through the tunnel
```

The guard does three things:
- **Fence (nftables).** Protected apps are placed in the `agentnet.slice` cgroup. An nftables rule drops their traffic unless it goes out through the TUN interface or loopback. If the tunnel is down, they cannot reach the internet directly.
- **Watchdog.** When the tunnel is gone for two checks in a row, the protected apps are asked to exit (SIGTERM), then killed after a grace period.
- **IPv6.** IPv6 is turned off on the physical adapters while the guard runs, and restored on stop (`agentnet restore`).

Commands: `doctor`, `check`, `list`, `run <app>`, `status`, `pause [minutes]`, `resume`, and root-only `guard` and `restore`.

Configuration: `/usr/lib/agentnet/agentnet.json` is the default. Put changes in `/etc/agentnet/config.json` (for example `"tunAdapter": "tun0"` if your client uses another name). Desktop launchers for each app are in `/usr/share/applications`.

Only apps started through `agentnet run <app>` (the desktop launchers call it) are placed in the fenced slice. An app started by any other means is not covered by the fence, so start it through AgentNet.

## macOS

Requirements: macOS 11 or newer, with the Command Line Tools installed (they provide `/usr/bin/python3`). Install with the `.dmg`:

1. Open `AgentNet-<version>.dmg`, double-click **Install AgentNet.command** and enter your password.
2. Check the tunnel: `sudo /usr/local/bin/agentnet doctor`.
3. If your TUN adapter is not `utun4`, edit `/Library/Application Support/AgentNet/config.json` and set `"tunAdapter"` to the name shown by `ifconfig` for the TUN (the `utunN` with the proxy client's address). Then restart the guard: `sudo launchctl kickstart -k system/com.agentnet.guard`.

The menu bar app (shield icon) shows the guard state and offers pause for 30 minutes, resume, restore network and open log. Each action asks for your administrator password.

The guard runs as a LaunchDaemon (`com.agentnet.guard`) that starts at boot. To uninstall, open the disk image again and double-click **Uninstall AgentNet.command**. It restores the network first.

## Limits

- AgentNet only controls apps started through it. For a full lock, the proxy client must run in TUN mode and the guard must be running.
- Changing the system DNS (for example Shecan) does not route traffic through the proxy. It is not enough on its own.
- Devices on the local network are unreachable from protected apps by design.
- **macOS:** the packet filter (pf) cannot tell apps apart. Strict mode blocks **all** non-root traffic on physical interfaces (`en*`) as soon as the tunnel has been seen up, so Safari, Mail and the local network are affected too. This is the price of a real kill switch on macOS. Only the tunnel client (root) can use the physical links. The guard is applied only after the tunnel has been up once, so a Mac that starts without the tunnel is not locked out.
- **macOS:** Apple's pf rules are changed while the guard runs. A macOS update may replace `/etc/pf.conf`; the guard keeps the copy it made first, and `sudo agentnet restore` puts that copy back.
- **Linux:** DNS is reported by `doctor` but not changed automatically. Set your DNS through the tunnel client.
- **Tools that run through Node or npm** (for example Claude Code) are matched only by their process name, so the guard may not see them. Add them to the app list with a process name that matches, and check with `doctor`.
- Protection depends on the tunnel client. If it crashes without restoring its own TUN adapter, the guard closes the protected apps but cannot repair the client.

## Building from source

### Windows

Requires Windows and the .NET Framework C# compiler (`csc.exe`) that ships with it. From the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\windows\build.ps1
```

This writes `windows\build\dist\AgentNet-Setup-<version>.exe`. It reads the version from `VERSION` and embeds the payload, so the installer is a single file.

### Linux

```bash
bash linux/packaging/build.sh      # needs bash, tar, gzip, sha256sum; dpkg-deb for the .deb
```

Output: `linux/dist/agentnet-linux-<version>.tar.gz`, `linux/dist/agentnet_<version>_all.deb`, `SHA256SUMS-linux.txt`.

Tests: `cd linux && python3 -m unittest tests.test_netstate tests.test_guard`

### macOS

On a Mac with Xcode Command Line Tools:

```bash
bash macos/packaging/build.sh      # uses swiftc, hdiutil, codesign, ditto
```

Output: `macos/dist/AgentNet-<version>.dmg`, `AgentNet-<version>-macos.zip`, `SHA256SUMS-macos.txt`. The app is ad-hoc signed; there is no Apple Developer ID, so Gatekeeper may ask you to confirm the first start (right-click, Open).

Tests: `cd macos && python3 -m unittest discover -s tests -p "test_*.py"`

Build outputs (`*.exe`, `build/`, `dist/`, `*.deb`, `*.dmg`) are not committed. Official binaries are attached to releases by the release workflow.

## Contributing

Issues and pull requests are welcome. Please do not include personal paths, IP addresses, server names or keys in issues or commits.

## License

MIT. See [LICENSE](LICENSE).
