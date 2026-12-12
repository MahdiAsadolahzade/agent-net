"""System access: processes, tunnel, firewall, sysctl. Everything that touches the machine lives here."""

import json
import os
import signal
import socket
import subprocess
import time
import urllib.request

from . import netstate

STATE_DIR_DEFAULT = "/var/lib/agentnet"


def run(cmd, timeout=10, stdin=None):
    """Run a command. Returns (returncode, stdout, stderr). Never raises for a missing binary."""
    try:
        p = subprocess.run(cmd, input=stdin, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                           universal_newlines=True, timeout=timeout)
        return p.returncode, p.stdout, p.stderr
    except (OSError, subprocess.TimeoutExpired) as exc:
        return 127, "", str(exc)


def is_root():
    return os.geteuid() == 0


def tcp_listening(address):
    """'host:port' accepts a TCP connection within 2 seconds."""
    host, _, port = address.rpartition(":")
    try:
        with socket.create_connection((host, int(port)), timeout=2):
            return True
    except (OSError, ValueError):
        return False


# ---------- processes ----------

def _read(path):
    try:
        with open(path, "r") as f:
            return f.read()
    except OSError:
        return ""


def _exe_name(pid):
    try:
        return os.path.basename(os.readlink("/proc/%d/exe" % pid))
    except OSError:
        return ""


def pids_matching(patterns):
    """PIDs whose command name or executable name matches one of the patterns."""
    found = []
    if not patterns:
        return found
    for entry in os.listdir("/proc"):
        if not entry.isdigit():
            continue
        pid = int(entry)
        comm = _read("/proc/%d/comm" % pid).strip()
        if netstate.protected_match(comm, _exe_name(pid), patterns):
            found.append(pid)
    return found


def cgroup_path(pid):
    return netstate.cgroup_v2_path(_read("/proc/%d/cgroup" % pid))


def alive(pid):
    return os.path.exists("/proc/%d" % pid)


def stop_group(pids, grace_seconds=8):
    """Ask the processes to exit (SIGTERM, so apps can save), wait, then SIGKILL what is left.

    Returns (asked, killed). The fence is already dropping their traffic, so the grace is only for saving work.
    """
    asked = 0
    for pid in pids:
        try:
            os.kill(pid, signal.SIGTERM)
            asked += 1
        except OSError:
            pass
    deadline = time.time() + grace_seconds
    while time.time() < deadline and any(alive(p) for p in pids):
        time.sleep(0.5)
    killed = 0
    for pid in pids:
        if alive(pid):
            try:
                os.kill(pid, signal.SIGKILL)
                killed += 1
            except OSError:
                pass
    return asked, killed


# ---------- network ----------

def ip_links():
    rc, out, _ = run(["ip", "-j", "link", "show"])
    return netstate.parse_ip_links(out) if rc == 0 else {}


def ip_addresses():
    rc, out, _ = run(["ip", "-j", "addr", "show"])
    return netstate.parse_ip_addresses(out) if rc == 0 else {}


def route_dev(address):
    family = ["-6"] if ":" in address else []
    rc, out, _ = run(["ip", "-j"] + family + ["route", "get", address])
    return netstate.parse_route_dev(out) if rc == 0 else None


def tunnel_up(tun):
    link = ip_links().get(tun)
    return bool(link and link["up"])


def singbox_running():
    return bool(pids_matching(["sing-box"]))


def established_connections(pids):
    """Established TCP connections owned by the given PIDs."""
    if not pids:
        return []
    rc, out, _ = run(["ss", "-H", "-t", "-n", "-p", "state", "established"])
    if rc != 0:
        return []
    wanted = set(pids)
    return [row for row in netstate.parse_ss(out) if row["pid"] in wanted]


def ipv6_disabled(ifname):
    return _read("/proc/sys/net/ipv6/conf/%s/disable_ipv6" % ifname).strip() == "1"


def set_ipv6(ifname, disabled):
    try:
        with open("/proc/sys/net/ipv6/conf/%s/disable_ipv6" % ifname, "w") as f:
            f.write("1" if disabled else "0")
        return True
    except OSError:
        return False


def physical_interfaces(tun):
    """Up interfaces that are not loopback, not the TUN, and not virtual bridges or containers."""
    out = []
    for name, link in ip_links().items():
        if not link["up"] or name in ("lo", tun):
            continue
        if name.startswith(("docker", "br-", "veth", "virbr", "tailscale", "wg")):
            continue
        out.append(name)
    return out


def fence_apply(tun, level, slice_name="agentnet.slice"):
    rc, _, err = run(["nft", "-f", "-"], stdin=netstate.fence_ruleset(tun, level, slice_name))
    return rc == 0, err.strip()


def fence_remove():
    rc, _, err = run(["nft", "delete", "table", "inet", "agentnet"])
    # A missing table is already the desired state.
    return rc == 0 or "No such file" in err or "does not exist" in err


def fence_present():
    rc, _, _ = run(["nft", "list", "table", "inet", "agentnet"])
    return rc == 0


def exit_info(proxy, timeout=15):
    """Public IP and country as seen through the proxy. Returns a dict or None."""
    handler = urllib.request.ProxyHandler({"http": "http://" + proxy, "https": "http://" + proxy})
    opener = urllib.request.build_opener(handler)
    try:
        with opener.open("https://ipinfo.io/json", timeout=timeout) as resp:
            return json.loads(resp.read().decode("utf-8"))
    except (OSError, ValueError):
        return None


def resolver_servers():
    """{ifname: [servers]} from systemd-resolved, or {} when it is not in use."""
    rc, out, _ = run(["resolvectl", "status", "--no-pager"])
    if rc != 0:
        return {}
    result, current = {}, None
    for line in out.splitlines():
        stripped = line.strip()
        if stripped.startswith("Link ") and "(" in stripped and stripped.endswith(")"):
            current = stripped[stripped.rfind("(") + 1:-1]
            result.setdefault(current, [])
        elif current and ("DNS Servers:" in stripped or "Current DNS Server:" in stripped):
            value = stripped.split(":", 1)[1].strip()
            result[current].extend([v for v in value.split() if v])
    return result
