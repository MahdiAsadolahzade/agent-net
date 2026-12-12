#!/usr/bin/env bash
# Builds the Linux release: linux/dist/agentnet-linux-<version>.tar.gz and agentnet_<version>_all.deb
# Needs: bash, tar, gzip, sha256sum, and dpkg-deb for the .deb (Debian and Ubuntu runners have it).
set -euo pipefail

here="$(cd "$(dirname "$0")/.." && pwd)"          # linux/
repo="$(cd "$here/.." && pwd)"
version="$(tr -d ' \r\n' < "$repo/VERSION")"
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "VERSION must be MAJOR.MINOR.PATCH, got '$version'" >&2; exit 1; }

dist="$here/dist"
stage="$here/build/stage"
rm -rf "$stage" "$dist"
mkdir -p "$stage/usr/lib/agentnet" "$stage/usr/bin" "$stage/lib/systemd/system" \
         "$stage/usr/share/applications" "$dist"

# Checkouts on Windows drives report 777 for everything. Set sane modes so dpkg-deb accepts the tree.
normalize() {
    find "$1" -type d -exec chmod 755 {} +
    find "$1" -type f -exec chmod 644 {} +
}

# Python package (no tests, no caches)
cp -r "$here/agentnet" "$stage/usr/lib/agentnet/agentnet"
find "$stage/usr/lib/agentnet/agentnet" -name '__pycache__' -prune -exec rm -rf {} +
cp "$here/agentnet.json" "$stage/usr/lib/agentnet/agentnet.json"
printf '%s\n' "$version" > "$stage/usr/lib/agentnet/VERSION"

# Command wrapper
cat > "$stage/usr/bin/agentnet" <<'EOF'
#!/bin/sh
PYTHONPATH=/usr/lib/agentnet exec python3 -m agentnet "$@"
EOF
chmod 755 "$stage/usr/bin/agentnet"

cp "$here/systemd/agentnet-guard.service" "$stage/lib/systemd/system/"
cp "$here"/desktop/*.desktop "$stage/usr/share/applications/"
normalize "$stage"
chmod 755 "$stage/usr/bin/agentnet"

# Plain archive: extract at / with sudo tar -xzf
tarball="$dist/agentnet-linux-$version.tar.gz"
tar -C "$stage" -czf "$tarball" --owner=0 --group=0 usr lib
echo "built $tarball"

# Debian package
deb_root="$here/build/deb"
rm -rf "$deb_root"
cp -a "$stage" "$deb_root"
mkdir -p "$deb_root/DEBIAN"
installed_kb="$(du -sk "$deb_root/usr" "$deb_root/lib" | awk '{s+=$1} END {print s}')"
cat > "$deb_root/DEBIAN/control" <<EOF
Package: agentnet
Version: $version
Section: net
Priority: optional
Architecture: all
Maintainer: AgentNet contributors <noreply@example.invalid>
Installed-Size: $installed_kb
Depends: python3 (>= 3.8), nftables, iproute2, systemd
Homepage: https://github.com/MahdiAsadolahzade/agent-net
Description: Run AI agent apps through a TUN tunnel without leaking your IP
 AgentNet launches Antigravity, Claude, Chrome and Codex through the proxy and
 keeps them inside agentnet.slice. An nftables fence drops their traffic unless
 it leaves through the tunnel. A watchdog closes them when the tunnel drops.
EOF
cat > "$deb_root/DEBIAN/postinst" <<'EOF'
#!/bin/sh
set -e
systemctl daemon-reload >/dev/null 2>&1 || true
exit 0
EOF
cat > "$deb_root/DEBIAN/prerm" <<'EOF'
#!/bin/sh
set -e
if [ "$1" = "remove" ] || [ "$1" = "deconfigure" ]; then
    systemctl stop agentnet-guard.service >/dev/null 2>&1 || true
fi
exit 0
EOF
chmod 755 "$deb_root/DEBIAN/postinst" "$deb_root/DEBIAN/prerm"
normalize "$deb_root/usr"
normalize "$deb_root/lib"
chmod 755 "$deb_root/usr/bin/agentnet"
chmod 755 "$deb_root/DEBIAN"
chmod 644 "$deb_root/DEBIAN/control"
deb="$dist/agentnet_${version}_all.deb"
dpkg-deb --build --root-owner-group "$deb_root" "$deb" >/dev/null
echo "built $deb"

( cd "$dist" && sha256sum agentnet-linux-"$version".tar.gz agentnet_"$version"_all.deb > SHA256SUMS-linux.txt )
cat "$dist/SHA256SUMS-linux.txt"
