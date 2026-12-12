# FAQ

**Why does Windows ask for administrator permission?**
Setup registers the guard task and changes network rules (IPv6, DNS). That needs elevation. It asks once, during install.

**What does Pause do?**
It pauses the guard for a while. The tunnel stays up, but IPv6 and DNS protection are not enforced until you press Resume. The tray icon turns grey with a pause mark.

**Why is Shecan "Stopped" a good thing?**
The Shecan DNS service is stopped on purpose, so DNS cannot go around the tunnel. "Stopped" shows a check. "Running" would show a warning.

**Which apps are supported?**
Antigravity today. Claude and Codex desktop apps are planned for a later release.

**What does the kill-switch do?**
If a protected app connects outside the tunnel, AgentNet closes that app's traffic and shows BLOCKED. Other apps keep running. It stays blocked until you unblock it.

**How do I unblock an app?**
Dashboard banner → Unblock, or tray menu → Unblock <app>. Check the evidence first: destination and interface. A dialog repeats the reason before it unblocks.

**What do Restart guard, Reinstall and Uninstall do?**
Settings → Repair. Restart guard stops and starts the guard task. Reinstall runs Setup again and keeps your settings. Uninstall removes AgentNet and asks you twice.

**Why is "Auto-fix DNS" off by default?**
It changes adapter DNS without asking. That can break captive portals and VPN DNS. Use the "Use tunnel DNS" fix button when you want it once.

**Does the allowed-countries list block anything?**
No. It only shows a warning when the exit country is not in your list.

**Where are the logs?**
Tray menu → Open logs. Set the level in Settings → Advanced.

**Is there a Persian interface?**
Not yet. The layout already supports right-to-left and longer labels, so Persian strings can be added later.
