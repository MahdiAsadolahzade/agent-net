# Troubleshooting

| Symptom | Check | Fix |
|---|---|---|
| Red banner: "Chrome was blocked" | Press Show evidence. Compare destination and interface with TUN. | Start the tunnel (v2rayN → Enable TUN), then press Unblock and confirm. |
| App is blocked again right after Unblock | The app still connects through a physical interface. | Start it with "Launch … via proxy", or check its proxy settings. |
| Yellow "Exit country not in your allowed list" | Exit IP country on the dashboard vs Settings → Allowed exit countries. | Pick another exit in v2rayN, or add the country to the list. |
| Fix button does nothing | Setup was not run as administrator. | Settings → Repair → Reinstall, accept the prompt, then Refresh. |
| Tray shield is amber, dashboard says ATTENTION | Find the row with a triangle or cross glyph. | Fix that row, then press Refresh. Run doctor for detail. |
| Local proxy: "Not listening" | Is the tunnel running? Does the port match Settings? | Start the tunnel. In Settings → Connection, correct `host:port` and press Test. |
| Egress IP shows your real location | IPv4 route is not "Via TUN", or Antigravity shows connections marked direct. | Resume the guard if paused, restart the tunnel, then start the app with "Launch Antigravity via proxy". |
| IPv6 is not "Blocked" | Settings → Guard → "Turn off IPv6 on physical adapters". | Turn it on, Save, Refresh. |
| Shecan shows "Running" | Settings → Guard → "Stop Shecan DNS service". | Turn it on, Save. Make sure the guard is not paused. |
| Tray shield is a grey outline with pause bars | The guard is paused. | Tray menu → Resume guard. |
| Windows asks for permission every time | The guard task was not registered at install. | Run Setup again and accept the prompt once. |
