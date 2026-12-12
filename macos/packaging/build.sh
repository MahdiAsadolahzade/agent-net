#!/bin/bash
# Builds the macOS release on a macOS runner: macos/dist/AgentNet-<version>.dmg and .zip
# Needs Xcode command line tools (swiftc, hdiutil, codesign, ditto).
set -euo pipefail

here="$(cd "$(dirname "$0")/.." && pwd)"     # macos/
repo="$(cd "$here/.." && pwd)"
version="$(tr -d ' \r\n' < "$repo/VERSION")"
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "VERSION must be MAJOR.MINOR.PATCH, got '$version'" >&2; exit 1; }

dist="$here/dist"
build="$here/build"
rm -rf "$dist" "$build"
mkdir -p "$dist" "$build/AgentNet.app/Contents/MacOS" "$build/AgentNet.app/Contents/Resources" "$build/stage/payload"

# 1. Python core: compile check, then ship the source
python3 -m py_compile "$here/agentnet/agentnet.py"
cp "$here/agentnet/agentnet.py" "$here/agentnet.json" "$build/stage/payload/"
cp "$here/launchd/com.agentnet.guard.plist" "$here/install/install.sh" "$here/install/uninstall.sh" "$build/stage/payload/"
chmod 755 "$build/stage/payload/install.sh" "$build/stage/payload/uninstall.sh"

# 2. Menu bar app bundle (ad-hoc signed: there is no Apple Developer ID in this project)
swiftc -O -o "$build/AgentNet.app/Contents/MacOS/AgentNet" "$here/app/AgentNetMenu.swift" -framework Cocoa
sed "s/__VERSION__/$version/g" "$here/app/Info.plist" > "$build/AgentNet.app/Contents/Info.plist"
codesign --force --deep --sign - "$build/AgentNet.app"

# 3. Disk image contents: the app, the installer and a double-clickable Install.command
cp -R "$build/AgentNet.app" "$build/stage/"
cat > "$build/stage/Install AgentNet.command" <<'EOF'
#!/bin/bash
# Double-click in Finder. Asks for your administrator password through sudo in Terminal.
dir="$(cd "$(dirname "$0")" && pwd)"
sudo bash "$dir/payload/install.sh" "$dir/payload" "$dir"
EOF
chmod 755 "$build/stage/Install AgentNet.command"
cat > "$build/stage/Uninstall AgentNet.command" <<'EOF'
#!/bin/bash
dir="$(cd "$(dirname "$0")" && pwd)"
sudo bash "$dir/payload/uninstall.sh"
EOF
chmod 755 "$build/stage/Uninstall AgentNet.command"

# 4. Image and zip
dmg="$dist/AgentNet-$version.dmg"
hdiutil create -volname "AgentNet $version" -srcfolder "$build/stage" -ov -format UDZO "$dmg" >/dev/null
ditto -c -k --sequesterRsrc --keepParent "$build/stage" "$dist/AgentNet-$version-macos.zip"

( cd "$dist" && shasum -a 256 "AgentNet-$version.dmg" "AgentNet-$version-macos.zip" > SHA256SUMS-macos.txt )
cat "$dist/SHA256SUMS-macos.txt"
