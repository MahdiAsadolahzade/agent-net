# AgentNet

Run AI coding agents (Antigravity, Claude, Codex, Chrome and others) through a proxy tunnel, and keep them from leaking your real IP address.

AgentNet is a guard and launcher. It watches the tunnel, blocks the protected apps from reaching the internet directly, and closes them if the tunnel drops.

## Repository layout

```
windows/   Windows app: WinForms tray + dashboard, PowerShell guard, install scripts
shared/    Platform-independent assets: design system, logos, icons, docs
docs/      Release process and repository conventions
```

Planned: `macos/` and `ios/` will be added as separate platform folders. Each platform is versioned and released on its own (see [docs/RELEASING.md](docs/RELEASING.md)).

## Windows

Requirements: Windows 10 or 11, a proxy client with a TUN adapter (for example v2rayN with sing-box), and administrator rights for the first install.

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

Installed builds are published on the [Releases page](../../releases) as `AgentNet-Setup-<version>.exe`. The installer asks for administrator rights.

### Configuration

`windows/proxy.json` holds the proxy address, DNS test names and the app list. It contains no secrets. Executable paths may use environment variables such as `%LOCALAPPDATA%`.

To add an app, add an entry under `apps`:
- `"exe": "full path"` if the app has a known executable (environment variables are expanded).
- `"command": "name"` if the app runs from `PATH`.
- `processName` is used to avoid starting the app twice.
- `args` may contain `{proxy}`.

## Limits

- AgentNet only controls apps started through it. For a full lock, the proxy client must run in TUN mode and the firewall rules must be in place.
- Changing the system DNS (for example Shecan) does not route traffic through the proxy. It is not enough on its own.
- Devices on the local network are unreachable from protected apps by design.

## Building from source

The Windows app uses the .NET Framework C# compiler (`csc.exe`) that ships with Windows. From `windows\app`:

```powershell
csc /nologo /target:winexe /codepage:65001 /win32manifest:app.manifest /win32icon:assets\agentnet.ico /out:build\AgentNet.exe src\Core.cs src\Guard.cs src\Ui.cs src\Controls.cs
```

The installer (`Setup.exe`, from `src\Setup.cs`) is not part of this command yet. Its build is handled by the release pipeline.

Build outputs (`*.exe`, `build/`) are not committed. Official binaries are attached to releases.

## Contributing

Issues and pull requests are welcome. Please do not include personal paths, IP addresses, server names or keys in issues or commits.

## License

MIT. See [LICENSE](LICENSE).
