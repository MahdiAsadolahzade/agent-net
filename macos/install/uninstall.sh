#!/bin/bash
# Removes AgentNet. First restores the network (strict mode, IPv6), then stops the guard, then deletes files.
set -uo pipefail

if [[ "$(id -u)" -ne 0 ]]; then
    echo "Run with sudo." >&2
    exit 1
fi

if [[ -x /usr/local/bin/agentnet ]]; then
    /usr/local/bin/agentnet restore || true
fi
launchctl bootout system/com.agentnet.guard >/dev/null 2>&1 || true
rm -f /Library/LaunchDaemons/com.agentnet.guard.plist
rm -rf /usr/local/lib/agentnet /usr/local/bin/agentnet /Applications/AgentNet.app
rm -f "/Library/Application Support/AgentNet/status.json" "/Library/Application Support/AgentNet/paused"
echo "AgentNet removed. Logs and config are kept in /Library/Application Support/AgentNet."
