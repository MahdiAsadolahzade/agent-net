# Security

## Reporting a vulnerability

Please do not open a public issue for a security problem. Use GitHub's private vulnerability reporting on this repository (Security tab, "Report a vulnerability"). Include the platform, the version (`VERSION` file or `doctor` output), and the steps to reproduce. Do not include your real IP address, server names or keys.

## What AgentNet protects against

- A protected app connecting to the internet directly when the tunnel is down or not in TUN mode.
- A protected app sending traffic outside the TUN adapter (checked by route lookup and by the addresses of its connections).
- IPv6 traffic that bypasses the tunnel (IPv6 is turned off on physical adapters while the guard runs).
- Exit country outside the allowed list (the app is not started).

## What AgentNet does not protect against

- A user or program with administrator (Windows) or root (Linux, macOS) rights. Such a user can stop the guard, change the firewall, or edit the configuration.
- The tunnel client itself: a malicious or broken client can see your traffic. Use a client you trust.
- Traffic from apps that are not in the protected list.
- DNS leaks on Linux and macOS (not changed automatically; `doctor` reports them).
- Browser or account fingerprints, cookies, or logins.

## Accepted risks

### Pause switch

The guard can be paused for a set time (or until resumed). While it is paused, **nothing is enforced**: protected apps may reach the internet directly, and the watchdog does not close them.

- Windows: the pause file is in `%ProgramData%\AgentNetGuard`. Writing it needs administrator rights.
- Linux: the pause file is in `/var/lib/agentnet` (root only).
- macOS: the pause file is in `/Library/Application Support/AgentNet` (root only).

The pause always expires when its time is up. A pause of `forever` lasts until resumed. The guard writes the status to `status.json` so the tray app and menu bar app show "paused". Use a short pause, and resume as soon as you can.

The pause is a deliberate user switch, so it stays in this release. A user who can write to the state folder can already stop the guard, so the pause does not give anyone a new privilege. The risk is that a forgotten pause leaves apps unprotected, which is why it has an expiry and is shown in the tray and menu bar apps.

### Local network

Protected apps cannot reach devices on your local network. This is by design. On macOS, strict mode also blocks non-root traffic on physical interfaces for all apps, including the local network. See the README "Limits".

### Names of processes

Apps are matched by process name (and, on Windows, by executable path). A renamed or unusual executable may not match. `doctor` shows the protected processes it sees.

### Node and npm tools

Tools that run under Node are matched by their process name only. The guard may not see them.

### Shecan and DNS

Changing DNS does not route traffic through the proxy. The Windows guard may stop a DNS service (Shecan) and restores its exact previous state when it stops. On Linux and macOS DNS is not changed.

## Secrets

AgentNet stores no passwords, keys or tokens. Its configuration files (`proxy.json`, `agentnet.json`) contain no secrets. The release workflow uses the built-in GitHub token only to create the draft release.

## Supported versions

Only the latest release receives fixes.
