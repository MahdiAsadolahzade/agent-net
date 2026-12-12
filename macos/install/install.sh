#!/bin/bash
# Installs AgentNet (command, guard LaunchDaemon, menu bar app). Run as: sudo bash install.sh <payload dir> <app bundle dir>
set -euo pipefail

payload="${1:?payload directory}"
app_src="${2:?app bundle directory}"

if [[ "$(id -u)" -ne 0 ]]; then
    echo "Run with sudo." >&2
    exit 1
fi

state="/Library/Application Support/AgentNet"
mkdir -p /usr/local/lib/agentnet /usr/local/bin "$state"
chmod 755 "$state"

install -m 644 "$payload/agentnet.py" /usr/local/lib/agentnet/agentnet.py
install -m 644 "$payload/agentnet.json" /usr/local/lib/agentnet/agentnet.json
printf '%s\n' '#!/bin/sh' 'exec /usr/bin/python3 /usr/local/lib/agentnet/agentnet.py "$@"' > /usr/local/bin/agentnet
chmod 755 /usr/local/bin/agentnet

# Guard LaunchDaemon: start it now and at every boot.
plist=/Library/LaunchDaemons/com.agentnet.guard.plist
install -m 644 -o root -g wheel "$payload/com.agentnet.guard.plist" "$plist"
launchctl bootout system/com.agentnet.guard >/dev/null 2>&1 || true
launchctl bootstrap system "$plist"

# Menu bar app
rm -rf /Applications/AgentNet.app
cp -R "$app_src/AgentNet.app" /Applications/AgentNet.app

echo "AgentNet installed. Check the tunnel with: sudo /usr/local/bin/agentnet doctor"
echo "Set tunAdapter in '$state/config.json' to your TUN interface (for example utun4) if it differs."
