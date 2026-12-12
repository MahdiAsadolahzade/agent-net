"""Parsers and rule builders. Pure functions only: no system calls, so they can be unit tested anywhere."""

import json
import re

_PID_RE = re.compile(r"pid=(\d+)")


def parse_ip_links(text):
    """`ip -j link show` -> {ifname: {"up": bool, "state": str}}."""
    out = {}
    for item in json.loads(text or "[]"):
        state = item.get("operstate", "")
        flags = item.get("flags", [])
        out[item.get("ifname", "")] = {"up": ("UP" in flags and state not in ("DOWN", "LOWERLAYERDOWN")), "state": state}
    return out


def parse_ip_addresses(text):
    """`ip -j addr show` -> {address: ifname} for every IPv4 and IPv6 address."""
    out = {}
    for item in json.loads(text or "[]"):
        for info in item.get("addr_info", []):
            local = info.get("local")
            if local:
                out[local] = item.get("ifname", "")
    return out


def parse_route_dev(text):
    """`ip -j route get <addr>` -> outgoing device name, or None when there is no route."""
    try:
        data = json.loads(text or "[]")
    except ValueError:
        return None
    if not data:
        return None
    return data[0].get("dev")


def split_address(value):
    """'[2001:db8::1]:443' / '1.2.3.4:443' / 'fe80::1%eth0:443' -> host without port, brackets or scope."""
    host, _, _ = value.rpartition(":")
    host = host.strip("[]")
    if "%" in host:
        host = host.split("%", 1)[0]
    return host


def parse_ss(text):
    """`ss -H -t -n -p` lines -> [{"state", "local", "remote", "pid"}]."""
    rows = []
    for line in (text or "").splitlines():
        parts = line.split()
        if len(parts) < 5:
            continue
        m = _PID_RE.search(line)
        rows.append({
            "state": parts[0],
            "local": split_address(parts[3]),
            "remote": split_address(parts[4]),
            "pid": int(m.group(1)) if m else None,
        })
    return rows


def cgroup_v2_path(proc_cgroup_text):
    """Contents of /proc/<pid>/cgroup -> the cgroup v2 path ('/user.slice/...'), or None."""
    for line in (proc_cgroup_text or "").splitlines():
        if line.startswith("0::"):
            return line[3:].strip()
    return None


def slice_level(cgroup_path, slice_name):
    """Depth (1-based, counted from the root) of slice_name in a cgroup path, or None if it is not there.

    nftables matches `socket cgroupv2 level N "name"` against the component at depth N, so the depth
    must be taken from a real process in the slice, not guessed.
    """
    if not cgroup_path:
        return None
    parts = [p for p in cgroup_path.split("/") if p]
    for index, part in enumerate(parts):
        if part == slice_name:
            return index + 1
    return None


def fence_ruleset(tun, level, slice_name="agentnet.slice"):
    """nft script for the fail-closed fence. Processes in the slice may send only through the TUN (and loopback).

    The table is replaced as a whole, so applying it twice is safe. Applied with `nft -f -`.
    """
    return "\n".join([
        "add table inet agentnet",
        "flush table inet agentnet",
        "add chain inet agentnet output { type filter hook output priority 0; policy accept; }",
        'add rule inet agentnet output oifname "lo" accept',
        'add rule inet agentnet output oifname "%s" accept' % tun,
        'add rule inet agentnet output socket cgroupv2 level %d "%s" drop' % (level, slice_name),
        "",
    ])


def protected_match(name, exe_name, patterns):
    """True when a process name or executable name matches one of the protected patterns (case-insensitive, * wildcard)."""
    import fnmatch
    names = [n.lower() for n in (name, exe_name) if n]
    for pattern in patterns:
        p = pattern.lower()
        for n in names:
            if fnmatch.fnmatchcase(n, p):
                return True
    return False
