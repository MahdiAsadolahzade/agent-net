#!/usr/bin/env python3
"""AgentNet for macOS: guard (pf strict mode, watchdog, IPv6), launcher and doctor. Python 3 standard library only.

macOS pf cannot filter by application, so protection works in two layers:
- strict mode (pf anchor com.agentnet): traffic on physical interfaces is blocked for every non-root process.
  Only the TUN (utunN), loopback, and root processes (the tunnel client) may send. Applied once the tunnel has
  been seen up, so the guard never locks a Mac that starts without the tunnel.
- watchdog: when the tunnel is gone for two checks in a row, the protected apps are asked to exit, then killed.

Commands: doctor | list | run <app> | status | guard | restore | pause [minutes] | resume
"""

import argparse
import datetime
import fnmatch
import json
import os
import re
import shutil
import signal
import socket
import subprocess
import sys
import time
import urllib.request

__version__ = "1.2.0"

STATE_DEFAULT = "/Library/Application Support/AgentNet"
PACKAGED_CONFIG = "/usr/local/lib/agentnet/agentnet.json"
ANCHOR = "com.agentnet"
FRESH_SECONDS = 90


# ---------- configuration ----------

def _merge(base, extra):
    for key, value in extra.items():
        if isinstance(value, dict) and isinstance(base.get(key), dict):
            _merge(base[key], value)
        else:
            base[key] = value
    return base


def load_config():
    cfg = {}
    paths = [PACKAGED_CONFIG, os.path.join(STATE_DEFAULT, "config.json"),
             os.path.join(os.path.expanduser("~"), "Library", "Application Support", "AgentNet", "config.json")]
    for path in paths:
        if os.path.exists(path):
            with open(path, "r") as f:
                _merge(cfg, json.load(f))
    if not cfg:
        raise SystemExit("No agentnet.json found. Reinstall AgentNet.")
    return cfg


def enabled_apps(cfg):
    return [(name, entry) for name, entry in cfg.get("apps", {}).items() if entry.get("enabled", True)]


def protected_patterns(cfg):
    patterns = []
    for _, entry in enabled_apps(cfg):
        patterns.extend(entry.get("processNames", []))
    return patterns


# ---------- system helpers ----------

def run(cmd, timeout=15, stdin=None):
    try:
        p = subprocess.run(cmd, input=stdin, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                           universal_newlines=True, timeout=timeout)
        return p.returncode, p.stdout, p.stderr
    except (OSError, subprocess.TimeoutExpired) as exc:
        return 127, "", str(exc)


def is_root():
    return os.geteuid() == 0


def tcp_listening(address):
    host, _, port = address.rpartition(":")
    try:
        with socket.create_connection((host, int(port)), timeout=2):
            return True
    except (OSError, ValueError):
        return False


# ---------- parsers (pure, unit tested) ----------

def parse_ps(text):
    """`ps -axo pid=,comm=` -> [(pid, executable path)]. The path may contain spaces."""
    rows = []
    for line in (text or "").splitlines():
        parts = line.strip().split(None, 1)
        if len(parts) == 2 and parts[0].isdigit():
            rows.append((int(parts[0]), parts[1]))
    return rows


def parse_route_interface(text):
    """`route -n get <addr>` -> interface name, or None."""
    m = re.search(r"^\s*interface:\s*(\S+)", text or "", re.MULTILINE)
    return m.group(1) if m else None


def parse_ifconfig_addresses(text):
    """`ifconfig -a` -> {address: interface} for inet and inet6 addresses."""
    out = {}
    current = None
    for line in (text or "").splitlines():
        if line and not line[0].isspace():
            current = line.split(":", 1)[0]
            continue
        m = re.match(r"\s+inet6? (\S+)", line)
        if m and current:
            addr = m.group(1).split("%", 1)[0]
            out[addr] = current
    return out


def parse_active_interfaces(text):
    """`ifconfig -a` -> names of interfaces with 'status: active'."""
    names = []
    current = None
    for line in (text or "").splitlines():
        if line and not line[0].isspace():
            current = line.split(":", 1)[0]
        elif current and "status: active" in line and current not in names:
            names.append(current)
    return names


def parse_lsof(text):
    """`lsof -nP -iTCP -sTCP:ESTABLISHED -F pn` -> [{"pid", "local", "remote"}]."""
    rows = []
    pid = None
    for line in (text or "").splitlines():
        if line.startswith("p"):
            pid = int(line[1:]) if line[1:].isdigit() else None
        elif line.startswith("n") and "->" in line and pid is not None:
            left, right = line[1:].split("->", 1)
            rows.append({"pid": pid, "local": _host(left), "remote": _host(right)})
    return rows


def _host(endpoint):
    host, _, _ = endpoint.rpartition(":")
    return host.strip("[]")


def pf_anchor_rules(tun, physical):
    """Strict-mode rules for the anchor. Root (the tunnel client and the guard) may use the physical links."""
    lines = ["pass out quick on lo0 all", "pass out quick on %s all" % tun]
    for iface in physical:
        lines.append("pass out quick on %s user 0" % iface)
        lines.append("block drop out quick on %s all" % iface)
    return "\n".join(lines) + "\n"


def pf_main_config(original, anchor_file):
    """The system pf.conf plus our anchor, so the anchor is evaluated."""
    extra = 'anchor "%s"\nload anchor "%s" from "%s"\n' % (ANCHOR, ANCHOR, anchor_file)
    return original.rstrip("\n") + "\n" + extra


def parse_service_list(text):
    services = []
    for line in (text or "").splitlines():
        if not line or line.startswith("An asterisk") or line.startswith("*"):
            continue
        services.append(line.strip())
    return services


def protected_match(comm, patterns):
    base = os.path.basename(comm).lower()
    for pattern in patterns:
        if fnmatch.fnmatchcase(base, pattern.lower()):
            return True
    return False


# ---------- system state ----------

def ps_rows():
    rc, out, _ = run(["ps", "-axo", "pid=,comm="])
    return parse_ps(out) if rc == 0 else []


def pids_matching(patterns):
    if not patterns:
        return []
    return [pid for pid, comm in ps_rows() if protected_match(comm, patterns)]


def interface_active(name):
    rc, out, _ = run(["ifconfig", name])
    return rc == 0 and "status: active" in out


def route_dev(address):
    flag = ["-inet6"] if ":" in address else ["-inet"]
    rc, out, _ = run(["route", "-n", "get"] + flag + [address])
    return parse_route_interface(out) if rc == 0 else None


def physical_interfaces():
    rc, out, _ = run(["ifconfig", "-a"])
    if rc != 0:
        return []
    return [n for n in parse_active_interfaces(out) if re.match(r"^en\d+$", n)]


def interface_addresses():
    rc, out, _ = run(["ifconfig", "-a"])
    return parse_ifconfig_addresses(out) if rc == 0 else {}


def tunnel_up(tun, processes):
    return interface_active(tun) and bool(pids_matching(processes))


def established(pids):
    if not pids:
        return []
    rc, out, _ = run(["lsof", "-nP", "-iTCP", "-sTCP:ESTABLISHED", "-F", "pn"])
    if rc not in (0, 1):
        return []
    wanted = set(pids)
    return [r for r in parse_lsof(out) if r["pid"] in wanted]


def stop_group(pids, grace):
    asked = 0
    for pid in pids:
        try:
            os.kill(pid, signal.SIGTERM)
            asked += 1
        except OSError:
            pass
    deadline = time.time() + grace
    while time.time() < deadline and any(_alive(p) for p in pids):
        time.sleep(0.5)
    killed = 0
    for pid in pids:
        if _alive(pid):
            try:
                os.kill(pid, signal.SIGKILL)
                killed += 1
            except OSError:
                pass
    return asked, killed


def _alive(pid):
    try:
        os.kill(pid, 0)
        return True
    except OSError:
        return False


def exit_info(proxy, timeout=15):
    handler = urllib.request.ProxyHandler({"http": "http://" + proxy, "https": "http://" + proxy})
    try:
        with urllib.request.build_opener(handler).open("https://ipinfo.io/json", timeout=timeout) as resp:
            return json.loads(resp.read().decode("utf-8"))
    except (OSError, ValueError):
        return None


def ipv6_off_services():
    rc, out, _ = run(["networksetup", "-listallnetworkservices"])
    if rc != 0:
        return {}
    info = {}
    for svc in parse_service_list(out):
        rc2, text, _ = run(["networksetup", "-getinfo", svc])
        if rc2 == 0:
            info[svc] = text
    return info


def pf_enabled():
    rc, out, _ = run(["pfctl", "-s", "info"])
    return rc == 0 and "Status: Enabled" in out


def pf_anchor_rule_count():
    rc, out, _ = run(["pfctl", "-a", ANCHOR, "-sr"])
    return len([l for l in out.splitlines() if l.strip()]) if rc == 0 else 0


# ---------- guard ----------

class Guard:
    def __init__(self, cfg):
        self.cfg = cfg
        self.tun = cfg["tunAdapter"]
        self.processes = cfg.get("tunnelProcesses", ["sing-box"])
        self.patterns = protected_patterns(cfg)
        g = cfg.get("guard", {})
        self.strict = bool(g.get("strict", True))
        self.ipv6 = bool(g.get("ipv6", True))
        self.grace = int(g.get("watchdogGraceSeconds", 8))
        self.state = cfg.get("stateDir", STATE_DEFAULT)
        self.status_path = os.path.join(self.state, "status.json")
        self.pause_path = os.path.join(self.state, "paused")
        self.changes_path = os.path.join(self.state, "changes.json")
        self.log_path = os.path.join(self.state, "guard.log")
        self.anchor_path = os.path.join(self.state, "anchor.conf")
        self.pf_orig = os.path.join(self.state, "pf.conf.orig")
        self.pf_gen = os.path.join(self.state, "pf.conf.agentnet")
        self.pf_applied_text = None
        self.pf_enabled_by_us = False
        self.ipv6_changed = []
        self.seen_tunnel = False
        self.outage = False
        self.down_ticks = 0
        self.was_paused = False
        self.leaks = []
        self.last_enforce = 0.0
        self.last_leak = 0.0
        self.last_status = 0.0

    # logging and files
    def log(self, message):
        line = "%s %s" % (datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S"), message)
        sys.stderr.write(line + "\n")
        try:
            with open(self.log_path, "a") as f:
                f.write(line + "\n")
        except OSError:
            pass

    def _write_json(self, path, data):
        tmp = path + ".tmp"
        with open(tmp, "w") as f:
            json.dump(data, f)
        os.chmod(tmp, 0o644)
        os.replace(tmp, path)

    def _load_changes(self):
        try:
            with open(self.changes_path, "r") as f:
                self.ipv6_changed = list(json.load(f).get("ipv6", []))
        except (OSError, ValueError):
            self.ipv6_changed = []

    def _save_changes(self):
        self._write_json(self.changes_path, {"ipv6": self.ipv6_changed})

    # pause
    def pause_state(self):
        if not os.path.exists(self.pause_path):
            return None
        try:
            with open(self.pause_path, "r") as f:
                raw = f.read().strip()
        except OSError:
            return None
        if raw.startswith("until="):
            try:
                end = datetime.datetime.fromisoformat(raw[len("until="):])
            except ValueError:
                return "forever"
            if end.tzinfo is None:
                end = end.replace(tzinfo=datetime.timezone.utc)
            if datetime.datetime.now(datetime.timezone.utc) >= end:
                try:
                    os.remove(self.pause_path)
                except OSError:
                    pass
                self.log("pause expired: protection resumed")
                return None
            return end
        return "forever"

    # strict mode (pf)
    def _pf_setup_files(self):
        os.makedirs(self.state, mode=0o755, exist_ok=True)
        if not os.path.exists(self.pf_orig):
            with open("/etc/pf.conf", "r") as f:
                orig = f.read()
            with open(self.pf_orig, "w") as f:
                f.write(orig)

    def apply_strict(self, physical):
        self._pf_setup_files()
        rules = pf_anchor_rules(self.tun, physical)
        if rules == self.pf_applied_text:
            return
        with open(self.anchor_path, "w") as f:
            f.write(rules)
        with open(self.pf_orig, "r") as f:
            main = pf_main_config(f.read(), self.anchor_path)
        with open(self.pf_gen, "w") as f:
            f.write(main)
        rc, _, err = run(["pfctl", "-f", self.pf_gen])
        if rc != 0:
            self.log("STRICT FAILED: pfctl -f: %s" % err.strip())
            return
        if not pf_enabled():
            rc, _, err = run(["pfctl", "-e"])
            if rc == 0:
                self.pf_enabled_by_us = True
        self.pf_applied_text = rules
        self.log("STRICT applied: physical %s, tunnel %s" % (", ".join(physical) or "none", self.tun))

    def release_strict(self, reason):
        run(["pfctl", "-a", ANCHOR, "-F", "all"])
        if os.path.exists(self.pf_orig):
            run(["pfctl", "-f", self.pf_orig])
        if self.pf_enabled_by_us:
            run(["pfctl", "-d"])
            self.pf_enabled_by_us = False
        if self.pf_applied_text is not None:
            self.log("RESTORE strict mode released (%s)" % reason)
        self.pf_applied_text = None

    # IPv6
    def enforce_ipv6(self):
        if not self.ipv6:
            return
        for svc in ipv6_services_on():
            rc, _, _ = run(["networksetup", "-setv6off", svc])
            if rc == 0:
                self.log("IPv6 off on %s" % svc)
                if svc not in self.ipv6_changed:
                    self.ipv6_changed.append(svc)
                    self._save_changes()

    def release_ipv6(self, reason):
        for svc in list(self.ipv6_changed):
            rc, _, _ = run(["networksetup", "-setv6automatic", svc])
            if rc == 0:
                self.log("RESTORE IPv6 on %s (%s)" % (svc, reason))
        self.ipv6_changed = []
        self._save_changes()

    # watchdog
    def tunnel_ok(self):
        return tunnel_up(self.tun, self.processes)

    def watchdog(self, pids):
        if self.tunnel_ok():
            self.seen_tunnel = True
            if self.outage:
                self.log("tunnel back up: watchdog re-armed")
            self.down_ticks = 0
            self.outage = False
            return
        self.down_ticks += 1
        if self.down_ticks < 2 or self.outage:
            return
        self.outage = True
        if self.pause_state() is not None:
            self.log("tunnel down while paused: no process stopped")
            return
        if pids:
            asked, killed = stop_group(pids, self.grace)
            self.log("WATCHDOG tunnel down: asked %d protected process(es) to exit, %d force-stopped" % (asked, killed))
        else:
            self.log("WATCHDOG tunnel down: no protected app running")

    # leak check
    def leak_check(self, pids):
        conns = established(pids)
        addresses = interface_addresses()
        bad = []
        for conn in conns:
            if conn["local"] in addresses and addresses[conn["local"]] not in (self.tun, "lo0"):
                bad.append("local %s on %s" % (conn["local"], addresses[conn["local"]]))
        for remote in sorted({c["remote"] for c in conns if not c["remote"].startswith(("127.", "::1"))}):
            dev = route_dev(remote)
            if dev and dev != self.tun:
                bad.append("%s via %s" % (remote, dev))
        if bad and bad != self.leaks:
            self.log("LEAK: " + "; ".join(bad))
        self.leaks = bad

    def write_status(self, pids, pause):
        if pause is None:
            pause_text = None
        elif pause == "forever":
            pause_text = "forever"
        else:
            pause_text = pause.isoformat()
        self._write_json(self.status_path, {
            "time": datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S"),
            "paused": pause is not None,
            "pauseUntil": pause_text,
            "tunUp": interface_active(self.tun),
            "tunnelRunning": self.tunnel_ok(),
            "strict": self.pf_applied_text is not None,
            "ipv6Changed": self.ipv6_changed,
            "protectedProcesses": len(pids),
            "outage": self.outage,
            "leaks": self.leaks,
        })

    def tick(self):
        now = time.time()
        pause = self.pause_state()
        paused = pause is not None
        if paused and not self.was_paused:
            self.release_strict("paused")
            self.release_ipv6("paused")
            self.log("paused: enforcement released (watchdog off)")
        self.was_paused = paused

        pids = pids_matching(self.patterns)
        self.watchdog(pids)

        if now - self.last_enforce >= 15:
            if not paused:
                if self.strict and self.seen_tunnel:
                    self.apply_strict(physical_interfaces())
                self.enforce_ipv6()
            self.last_enforce = now

        if now - self.last_leak >= 5:
            if not paused and pids:
                self.leak_check(pids)
            elif not pids:
                self.leaks = []
            self.last_leak = now

        if now - self.last_status >= 2:
            self.write_status(pids, pause)
            self.last_status = now

    def run(self):
        os.makedirs(self.state, mode=0o755, exist_ok=True)
        self._load_changes()
        self.log("guard started (tunnel %s, strict %s)" % (self.tun, "on" if self.strict else "off"))
        while True:
            try:
                self.tick()
            except Exception as exc:
                self.log("ERROR %s" % exc)
            time.sleep(1)


def restore(cfg):
    state = cfg.get("stateDir", STATE_DEFAULT)
    os.makedirs(state, mode=0o755, exist_ok=True)
    g = Guard(cfg)
    g._load_changes()
    g.release_strict("restore")
    g.release_ipv6("restore")
    g.log("RESTORE done")
    return 0


# ---------- launcher ----------

def gate(cfg, name):
    proxy = cfg["proxy"]
    if not tunnel_up(cfg["tunAdapter"], cfg.get("tunnelProcesses", ["sing-box"])):
        return "Tunnel is down (%s). %s was NOT started. Turn on TUN mode in your tunnel client." % (cfg["tunAdapter"], name)
    if not tcp_listening(proxy):
        return "Proxy %s is not listening. %s was NOT started." % (proxy, name)
    status = read_status(cfg)
    if status is None:
        return "The guard is not running. Start it from the AgentNet menu or: sudo launchctl kickstart system/com.agentnet.guard"
    if status.get("paused"):
        return "The guard is paused. Resume it first: sudo agentnet resume"
    info = exit_info(proxy)
    country = (info or {}).get("country")
    if not country:
        return "Exit country is unknown. Check the tunnel, then try again. %s was NOT started." % name
    if country not in cfg.get("countries", []):
        return "Exit country %s is not in the allowed list. %s was NOT started." % (country, name)
    return None


def read_status(cfg):
    path = os.path.join(cfg.get("stateDir", STATE_DEFAULT), "status.json")
    try:
        if time.time() - os.path.getmtime(path) > FRESH_SECONDS:
            return None
        with open(path, "r") as f:
            return json.load(f)
    except (OSError, ValueError):
        return None


def run_app(cfg, name):
    entry = cfg.get("apps", {}).get(name)
    if not entry or not entry.get("enabled", True):
        print("Unknown or disabled app '%s'. See: agentnet list" % name, file=sys.stderr)
        return 1
    exe = entry.get("exe") or shutil.which(entry.get("command", ""))
    if not exe or not os.path.exists(exe):
        print("Executable not found for %s: %s" % (name, exe or entry.get("command")), file=sys.stderr)
        return 1
    problem = gate(cfg, name)
    if problem:
        print(problem, file=sys.stderr)
        return 1
    if pids_matching(entry.get("processNames", [])):
        print("%s is already running. Quit it fully, then run again (a second instance would ignore the proxy)." % name, file=sys.stderr)
        return 1
    url = "http://" + cfg["proxy"]
    env = dict(os.environ)
    for key in ("HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "http_proxy", "https_proxy", "all_proxy"):
        env[key] = url
    env["NO_PROXY"] = env["no_proxy"] = "localhost,127.0.0.1,::1"
    args = [a.replace("{proxy}", url) for a in entry.get("args", [])]
    devnull = open(os.devnull, "r+b")
    subprocess.Popen([exe] + args, env=env, stdin=devnull, stdout=devnull, stderr=devnull, start_new_session=True)
    print("%s started through %s" % (name, url))
    return 0


# ---------- doctor ----------

def doctor(cfg, as_json=False):
    rows = []

    def add(level, name, msg):
        rows.append({"name": name, "level": level, "msg": msg})

    tun = cfg["tunAdapter"]
    proxy = cfg["proxy"]
    procs = cfg.get("tunnelProcesses", ["sing-box"])

    running = bool(pids_matching(procs))
    add("OK" if running else "FAIL", "tunnel client", "running" if running else "not running - start it with TUN mode")
    listening = tcp_listening(proxy)
    add("OK" if listening else "FAIL", "proxy " + proxy, "listening" if listening else "not listening")
    up = interface_active(tun)
    add("OK" if up else "FAIL", "TUN interface", tun + (" is active" if up else " missing or inactive"))

    for target in ("8.8.8.8", "1.1.1.1"):
        dev = route_dev(target)
        add("OK" if dev == tun else "FAIL", "IPv4 route " + target,
            ("via " + tun) if dev == tun else "via %s (should be %s)" % (dev, tun))
    v6 = route_dev("2001:4860:4860::8888")
    if v6 is None or v6 == tun:
        add("OK", "IPv6 route", "no route" if v6 is None else "via " + tun)
    else:
        add("FAIL", "IPv6 route", "via %s - IPv6 LEAK" % v6)

    v6_on = ipv6_services_on()
    add("WARN" if v6_on else "OK", "IPv6 services", (", ".join(v6_on) + " - IPv6 not off") if v6_on else "off on all services")

    pf = pf_enabled()
    rules = pf_anchor_rule_count()
    if cfg.get("guard", {}).get("strict", True):
        add("OK" if rules else "WARN", "strict mode (pf)",
            "%d rule(s) loaded" % rules if rules else "not loaded - the guard is stopped or the tunnel has not been seen yet")
    else:
        add("INFO", "strict mode (pf)", "disabled in config")
    add("INFO", "pf firewall", "enabled" if pf else "disabled")

    status = read_status(cfg)
    if status is None:
        add("WARN", "guard", "not running - start it from the AgentNet menu")
    elif status.get("paused"):
        add("INFO", "guard", "paused")
    else:
        add("OK", "guard", "running")

    if up:
        info = exit_info(proxy)
        if info and info.get("country"):
            cc = info["country"]
            add("OK" if cc in cfg.get("countries", []) else "WARN", "exit IP / country",
                "%s / %s (%s)" % (info.get("ip", "?"), cc, info.get("org", "")))
        else:
            add("WARN", "exit IP / country", "lookup failed")
    else:
        add("INFO", "exit IP / country", "skipped: tunnel is down (the lookup would show your real IP)")

    pids = pids_matching(protected_patterns(cfg))
    if not pids:
        add("INFO", "agent connections", "no protected app running")
    else:
        conns = established(pids)
        addresses = interface_addresses()
        bad = ["local %s on %s" % (c["local"], addresses[c["local"]]) for c in conns
               if c["local"] in addresses and addresses[c["local"]] not in (tun, "lo0")]
        for remote in sorted({c["remote"] for c in conns if not c["remote"].startswith(("127.", "::1"))}):
            dev = route_dev(remote)
            if dev and dev != tun:
                bad.append("%s via %s" % (remote, dev))
        if bad:
            add("FAIL", "agent connections", "bypass tunnel: " + ", ".join(bad))
        else:
            add("OK", "agent connections", "%d connection(s), all via %s" % (len(conns), tun))

    fails = sum(1 for r in rows if r["level"] == "FAIL")
    warns = sum(1 for r in rows if r["level"] == "WARN")
    if as_json:
        print(json.dumps(rows, indent=2))
    else:
        for r in rows:
            print("[%-4s] %-24s %s" % (r["level"], r["name"], r["msg"]))
        print("")
        print("Summary: %d FAIL, %d WARN" % (fails, warns))
    return fails


def ipv6_services_on():
    """Network services whose IPv6 is not Off (from `networksetup -getinfo`)."""
    return [name for name, info in ipv6_off_services().items() if "IPv6: Off" not in info]


# ---------- command line ----------

def _root_only(command):
    if not is_root():
        print("'agentnet %s' changes system state. Run it with sudo." % command, file=sys.stderr)
        return 1
    return 0


def main(argv=None):
    p = argparse.ArgumentParser(prog="agentnet", description="Run AI agent apps through the tunnel without leaking your IP.")
    p.add_argument("--version", action="version", version="agentnet " + __version__)
    sub = p.add_subparsers(dest="command", required=True)
    d = sub.add_parser("doctor", help="read-only health check")
    d.add_argument("--json", action="store_true")
    sub.add_parser("check", help="same as doctor")
    sub.add_parser("list", help="configured apps")
    r = sub.add_parser("run", help="start a protected app through the proxy")
    r.add_argument("app")
    sub.add_parser("status", help="guard status (JSON)")
    sub.add_parser("guard", help="run the guard in the foreground (root)")
    sub.add_parser("restore", help="undo strict mode and IPv6 changes (root)")
    pa = sub.add_parser("pause", help="pause protection (root). Minutes, or 0 until resumed")
    pa.add_argument("minutes", nargs="?", type=int, default=0)
    sub.add_parser("resume", help="resume protection (root)")
    args = p.parse_args(argv)
    cmd = args.command
    cfg = load_config()

    if cmd in ("doctor", "check"):
        return doctor(cfg, as_json=getattr(args, "json", False))
    if cmd == "list":
        for name, entry in enabled_apps(cfg):
            print("%-12s %s" % (name, entry.get("exe") or entry.get("command", "")))
        return 0
    if cmd == "run":
        return run_app(cfg, args.app)
    if cmd == "status":
        print(json.dumps(read_status(cfg) or {"guard": "not running"}, indent=2))
        return 0
    if cmd == "guard":
        if _root_only(cmd):
            return 1
        Guard(cfg).run()
        return 0
    if cmd == "restore":
        return 1 if _root_only(cmd) else restore(cfg)
    if cmd == "pause":
        if _root_only(cmd):
            return 1
        state = cfg.get("stateDir", STATE_DEFAULT)
        os.makedirs(state, mode=0o755, exist_ok=True)
        if args.minutes > 0:
            end = datetime.datetime.now(datetime.timezone.utc) + datetime.timedelta(minutes=args.minutes)
            value = "until=" + end.isoformat()
        else:
            value = "forever"
        with open(os.path.join(state, "paused"), "w") as f:
            f.write(value)
        print("Guard paused: " + value)
        return 0
    if cmd == "resume":
        if _root_only(cmd):
            return 1
        path = os.path.join(cfg.get("stateDir", STATE_DEFAULT), "paused")
        if os.path.exists(path):
            os.remove(path)
        print("Guard resumed")
        return 0
    return 2


if __name__ == "__main__":
    sys.exit(main())
