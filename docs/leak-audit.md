# Leak and UX audit (v1.2.0)

This file records what was checked, what was changed, and what is still a limit. Each item names the file that holds the fix.

Scope: the Windows app and guard (the reference), plus the Linux and macOS ports that follow the same rules. The audit is code review plus live checks on Windows (`doctor.ps1` run with the tunnel up: 0 FAIL, 0 WARN). Linux and macOS code was tested with unit tests and by building the packages. The Linux fence and the macOS pf strict mode were **not** applied on a live system during the audit; see "Not verified".

## Fixed

| Area | Finding | Fix | Where |
|------|---------|-----|-------|
| Windows settings | `autoFixDns`, exit countries and direct domains were dropped when saved | Written on save and read back on load | `windows/app/src/Core.cs` (`Settings.Save`) |
| Windows guard | Exit country was hard-coded to `DE` | The guard reads the list the tray app writes to `exit-country.txt` | `windows/app/src/Core.cs`, `windows/guard` |
| Windows guard | The watchdog force-killed protected apps at once, losing unsaved work | Close request first, then up to 8 seconds, then force | `windows/guard/guard.ps1` (`Stop-GroupGracefully`) |
| Windows guard | Shecan was restored to Automatic and running, even if it was not that before | The state recorded before the guard stopped it is restored; old records fall back to the previous behaviour | `windows/guard/common.ps1` (`Restore-Shecan`) |
| Windows guard | `language_server` matched only the exact name | Wildcard `language_server*`; old settings are migrated | `windows/guard/common.ps1`, `windows/app/src/Core.cs` (`MigrateProcs`) |
| Windows guard | Claude's real executable is in `app-<version>` and was not found | Newest `app-*\claude.exe` is used | `windows/proxy.json`, `windows/guard/guard.ps1`, `windows/app/src/Ui.cs` |
| Windows guard | Only remote addresses were checked; a connection from a non-tunnel local address was not seen | The local address of each connection is checked against the adapters | `windows/guard/guard.ps1` (`Test-GroupLeak`), `windows/doctor.ps1` |
| Windows doctor | The exit IP lookup ran while the tunnel was down, which would show the real IP | Skipped with INFO when the TUN adapter is not up | `windows/doctor.ps1` |
| Windows doctor | IPv6 DNS servers on adapters were not reported | WARN when found | `windows/doctor.ps1` |
| Windows config | TUN adapter name (`singbox_tun`) and DNS prefix were hard-coded | `tunAdapter` and `tunDnsPrefix` in `proxy.json` | `windows/proxy.json`, `windows/guard/common.ps1` |
| Windows UX | The time zone prompt had no way to continue without changing the time zone | Three choices: change, start without change, cancel | `windows/app/src/Ui.cs` (`LaunchGate`), `windows/app/src/Controls.cs` (`Dialogs.Choose`) |
| Windows UI | Mojibake (`·`, `→`, `…`, `•`) in the dashboard and guard window | Re-decoded | `windows/app/src/Controls.cs`, `windows/app/src/Guard.cs` |
| Windows build | Duplicate assembly attributes; version in several places | One `VERSION` file; `windows/build.ps1` generates the version code | `VERSION`, `windows/build.ps1`, `windows/app/src/Core.cs` |
| Windows install | The installer needed the repository next to it | `Setup.exe` embeds the payload and extracts it to a temp folder | `windows/app/src/Setup.cs` |
| Windows layout | Old scripts (`fix-leaks.ps1`, `undo-leaks.ps1`) could be run by mistake | Moved to `windows/legacy/` with a notice | `windows/legacy/` |

## Linux (new) and macOS (new) design choices

- **Linux fence:** nftables drops output of processes in the `agentnet.slice` cgroup unless it goes out through loopback or the TUN adapter. Only apps started with `agentnet run` are in the slice.
- **macOS strict mode:** pf blocks non-root traffic on physical interfaces (`en*`) once the tunnel has been seen up. Only root (the tunnel client) may use the physical links. Machine-wide, not per app: pf cannot tell apps apart.
- **Watchdog (both):** two failed checks with the tunnel down, then the protected apps are asked to exit and killed after 8 seconds.
- **IPv6 (both):** IPv6 is turned off on physical adapters while the guard runs, and the change is recorded so `restore` puts it back.
- **Pause (both):** a pause file with an expiry time, or `forever`. See [SECURITY.md](../SECURITY.md).

## Accepted risks (not fixed; documented)

- **Pause switch:** while paused, nothing is enforced. Anyone who can write to the state folder (Administrator on Windows, root on Linux and macOS) can pause the guard. This is accepted because such a user can already disable the guard.
- **DNS on Linux and macOS:** not changed automatically; `doctor` reports direct DNS servers. Automatic DNS changes would be a larger change than the audit allows.
- **Local network:** protected apps cannot reach LAN devices by design. On macOS strict mode also affects all other apps' physical traffic (see README "Limits").
- **Node and npm tools:** matched by process name only. A tool such as Claude Code may run under a process name the guard does not match.
- **Time zone option:** a user may start an app with a mismatched time zone. The prompt says so; the choice is theirs.
- **Watchdog and proxy client:** the guard cannot repair a tunnel client that crashes without restoring its own adapter.
- **Windows graceful close:** protected apps get a close request first, and the guard does not warn the user in the UI before it happens. There is no setting to turn the grace period off yet.

## Not verified

- Antigravity's `language_server` process name on a real install.
- Claude Desktop's `app-<version>` folder layout (not present on the audit machine).
- Mobile broadband adapters: the interface type list is `Wired,Wireless`; a mobile connection may not be matched.
- The nftables `socket cgroupv2 level N` match: the rule is written and the ruleset is generated and tested as text, but not applied to a live kernel during the audit.
- macOS pf strict mode and the LaunchDaemon: not run on a Mac. The menu bar app is compiled by the macOS CI job for the first time in this release.
- Windows guard daemons were not restarted during the audit (they change firewall rules and IPv6). A restart is needed to load the new code.

## Not done in v1.2.0

- Linux AppImage and an optional system tray icon.
- A Windows UI alert and setting for the graceful close.
- Automatic DNS enforcement on Linux and macOS.
