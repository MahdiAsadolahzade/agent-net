"""Read-only health check. Same checks as windows/doctor.ps1 where Linux allows them."""

import json
import os
import time

from . import config, netstate, system

FRESH_SECONDS = 90


def _resolv_conf_servers():
    servers = []
    try:
        with open("/etc/resolv.conf", "r") as f:
            for line in f:
                parts = line.split()
                if len(parts) >= 2 and parts[0] == "nameserver":
                    servers.append(parts[1])
    except OSError:
        pass
    return servers


def read_status(state_dir):
    path = os.path.join(state_dir, "status.json")
    try:
        age = time.time() - os.path.getmtime(path)
        with open(path, "r") as f:
            return json.load(f), age
    except (OSError, ValueError):
        return None, None


def run_checks(cfg):
    tun = cfg["tunAdapter"]
    proxy = cfg["proxy"]
    allowed = cfg.get("countries", [])
    state_dir = cfg.get("stateDir", system.STATE_DIR_DEFAULT)
    rows = []

    def add(level, name, msg):
        rows.append({"name": name, "level": level, "msg": msg})

    singbox = system.singbox_running()
    add("OK" if singbox else "FAIL", "sing-box running", "running" if singbox else "not running - start the tunnel client")

    listening = system.tcp_listening(proxy)
    add("OK" if listening else "FAIL", "proxy " + proxy, "listening" if listening else "not listening")

    tunnel = system.tunnel_up(tun)
    add("OK" if tunnel else "FAIL", "TUN adapter", tun + (" is up" if tunnel else " missing or down"))

    for target in ("8.8.8.8", "142.250.72.14"):
        dev = system.route_dev(target)
        if dev == tun:
            add("OK", "IPv4 route " + target, "via " + tun)
        else:
            add("FAIL", "IPv4 route " + target, "via %s (should be %s)" % (dev, tun))

    v6 = system.route_dev("2001:4860:4860::8888")
    if v6 is None:
        add("OK", "IPv6 route", "no route (no IPv6 leak)")
    elif v6 == tun:
        add("OK", "IPv6 route", "via " + tun)
    else:
        add("FAIL", "IPv6 route", "via %s - IPv6 LEAK" % v6)

    physical = system.physical_interfaces(tun)
    v6_on = [i for i in physical if not system.ipv6_disabled(i)]
    if v6_on:
        add("WARN", "IPv6 on adapters", ", ".join(v6_on))
    else:
        add("OK", "IPv6 on adapters", "disabled on all connected physical adapters")

    resolved = system.resolver_servers()
    if resolved:
        bad = ["%s=%s" % (ifname, "/".join(servers)) for ifname, servers in resolved.items()
               if ifname not in (tun, "lo") and ifname in physical and servers]
        if bad:
            add("WARN", "DNS on adapters", "; ".join(bad) + " - DNS may bypass the tunnel")
        else:
            add("OK", "DNS on adapters", "no direct DNS servers on connected adapters")
    else:
        direct = [s for s in _resolv_conf_servers() if not s.startswith("127.")]
        if direct:
            add("WARN", "DNS on adapters", "resolv.conf uses " + "/".join(direct) + " - DNS may bypass the tunnel")
        else:
            add("INFO", "DNS on adapters", "resolver is local (systemd-resolved stub or none set)")

    fence = system.fence_present()
    add("OK" if fence else "WARN", "fail-closed fence",
        "applied: protected apps leave only through " + tun if fence else
        "not applied - guard stopped, or no protected app seen yet")

    status, age = read_status(state_dir)
    if status is None or age is None or age > FRESH_SECONDS:
        add("WARN", "guard", "not running - sudo systemctl start agentnet-guard")
    elif status.get("paused"):
        add("INFO", "guard", "paused")
    else:
        add("OK", "guard", "running (updated %ds ago)" % int(age))

    if tunnel:
        info = system.exit_info(proxy)
        if info and info.get("country"):
            cc = info.get("country")
            level = "OK" if cc in allowed else "WARN"
            add(level, "exit IP / country", "%s / %s (%s)" % (info.get("ip", "?"), cc, info.get("org", "")))
        else:
            add("WARN", "exit IP / country", "lookup failed")
    else:
        add("INFO", "exit IP / country", "skipped: tunnel is down (the lookup would show your real IP)")

    pids = system.pids_matching(config.protected_patterns(cfg))
    if not pids:
        add("INFO", "agent connections", "no protected app running")
    else:
        conns = system.established_connections(pids)
        addresses = system.ip_addresses()
        bad = []
        for conn in conns:
            local = conn["local"]
            if local in addresses and addresses[local] not in (tun, "lo"):
                bad.append("local %s on %s" % (local, addresses[local]))
        remotes = sorted({c["remote"] for c in conns if not c["remote"].startswith(("127.", "::1"))})
        for remote in remotes:
            dev = system.route_dev(remote)
            if dev and dev != tun:
                bad.append("%s via %s" % (remote, dev))
        if bad:
            add("FAIL", "agent connections", "bypass tunnel: " + ", ".join(bad))
        else:
            add("OK", "agent connections", "%d remote IPs, all via %s" % (len(remotes), tun))

    return rows


def main(cfg, as_json=False):
    rows = run_checks(cfg)
    fails = sum(1 for r in rows if r["level"] == "FAIL")
    warns = sum(1 for r in rows if r["level"] == "WARN")
    if as_json:
        print(json.dumps(rows, indent=2))
    else:
        for r in rows:
            print("[%-4s] %-26s %s" % (r["level"], r["name"], r["msg"]))
        print("")
        print("Summary: %d FAIL, %d WARN" % (fails, warns))
    return fails
