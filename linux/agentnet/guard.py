"""Guard daemon. Runs as root under systemd (agentnet-guard.service).

- Fence: an nftables table lets processes in agentnet.slice send only through the TUN (and loopback).
  Once a protected app has been seen, the fence stays up, so a dropped tunnel leaves the app with no route.
- Watchdog: when the TUN or sing-box is gone for two checks in a row, protected processes are asked to exit
  (SIGTERM, then SIGKILL after a grace period). Once per outage. Nothing is restarted.
- Enforce (every 15 s): IPv6 off on physical interfaces (recorded, undone by restore).
- Leak check (every 5 s): sockets of protected processes whose route or source address is not the TUN are logged.
- Pause: /var/lib/agentnet/paused holds "until=<UTC ISO time>" or "forever". While paused the fence and IPv6
  changes are released and the watchdog does nothing.
- Status: /var/lib/agentnet/status.json every 2 s, read by `agentnet doctor` and `agentnet run`.
"""

import datetime
import json
import os
import sys
import time

from . import config, netstate, system

SLICE = "agentnet.slice"


class Guard:
    def __init__(self, cfg):
        self.cfg = cfg
        self.tun = cfg["tunAdapter"]
        self.grace = int(cfg.get("guard", {}).get("watchdogGraceSeconds", 8))
        self.ipv6_enabled = bool(cfg.get("guard", {}).get("ipv6", True))
        self.state_dir = cfg.get("stateDir", system.STATE_DIR_DEFAULT)
        self.status_path = os.path.join(self.state_dir, "status.json")
        self.pause_path = os.path.join(self.state_dir, "paused")
        self.changes_path = os.path.join(self.state_dir, "changes.json")
        self.log_path = os.path.join(self.state_dir, "guard.log")
        self.patterns = config.protected_patterns(cfg)
        self.level = None
        self.fence_ok = False
        self.ipv6_changed = []
        self.outage = False
        self.down_ticks = 0
        self.was_paused = False
        self.leaks = []
        self.last_enforce = 0.0
        self.last_leak = 0.0
        self.last_status = 0.0

    # ---------- logging and state ----------

    def log(self, message):
        stamp = datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S")
        line = "%s %s" % (stamp, message)
        sys.stderr.write(line + "\n")
        try:
            with open(self.log_path, "a") as f:
                f.write(line + "\n")
        except OSError:
            pass

    def _save_changes(self):
        self._write_json(self.changes_path, {"ipv6": self.ipv6_changed})

    def _load_changes(self):
        try:
            with open(self.changes_path, "r") as f:
                self.ipv6_changed = list(json.load(f).get("ipv6", []))
        except (OSError, ValueError):
            self.ipv6_changed = []

    def _write_json(self, path, data):
        tmp = path + ".tmp"
        with open(tmp, "w") as f:
            json.dump(data, f)
        os.chmod(tmp, 0o644)
        os.replace(tmp, path)

    # ---------- pause ----------

    def pause_state(self):
        """None when not paused, 'forever', or the UTC datetime the pause ends."""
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

    # ---------- enforcement ----------

    def sync_fence(self, pids):
        level = self.level
        for pid in pids:
            found = netstate.slice_level(system.cgroup_path(pid), SLICE)
            if found is not None:
                level = found
                break
        if level is None:
            return
        if level == self.level and self.fence_ok:
            return
        ok, err = system.fence_apply(self.tun, level, SLICE)
        if ok:
            self.level = level
            self.fence_ok = True
            self.log("FENCE applied: slice level %d" % level)
        else:
            self.fence_ok = False
            self.log("FENCE FAILED: %s" % (err or "nft error"))

    def enforce_ipv6(self):
        if not self.ipv6_enabled:
            return
        for ifname in system.physical_interfaces(self.tun):
            if not system.ipv6_disabled(ifname):
                if system.set_ipv6(ifname, True):
                    if ifname not in self.ipv6_changed:
                        self.ipv6_changed.append(ifname)
                        self._save_changes()
                    self.log("IPv6 disabled on %s" % ifname)

    def release(self, reason):
        """Undo the fence and IPv6 changes. Used by restore and by pause."""
        system.fence_remove()
        self.fence_ok = False
        for ifname in list(self.ipv6_changed):
            if system.set_ipv6(ifname, False):
                self.log("RESTORE IPv6 on %s (%s)" % (ifname, reason))
        self.ipv6_changed = []
        self._save_changes()

    # ---------- watchdog ----------

    def tunnel_ok(self):
        return system.tunnel_up(self.tun) and system.singbox_running()

    def watchdog(self, pids):
        if self.tunnel_ok():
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
            asked, killed = system.stop_group(pids, self.grace)
            self.log("WATCHDOG tunnel down: asked %d protected process(es) to exit, %d force-stopped" % (asked, killed))
        else:
            self.log("WATCHDOG tunnel down: no protected app running")

    # ---------- leak check ----------

    def leak_check(self, pids):
        conns = system.established_connections(pids)
        addresses = system.ip_addresses()
        bad = []
        for conn in conns:
            local = conn["local"]
            if local in addresses and addresses[local] not in (self.tun, "lo"):
                bad.append("local %s on %s" % (local, addresses[local]))
        for remote in sorted({c["remote"] for c in conns if not c["remote"].startswith(("127.", "::1"))}):
            dev = system.route_dev(remote)
            if dev and dev != self.tun:
                bad.append("%s via %s" % (remote, dev))
        if bad and bad != self.leaks:
            self.log("LEAK: " + "; ".join(bad))
        self.leaks = bad

    # ---------- status ----------

    def write_status(self, pids, pause):
        if pause is None:
            pause_text = None
        elif pause == "forever":
            pause_text = "forever"
        else:
            pause_text = pause.isoformat()
        data = {
            "time": datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S"),
            "paused": pause is not None,
            "pauseUntil": pause_text,
            "tunUp": system.tunnel_up(self.tun),
            "singbox": system.singbox_running(),
            "fenceOk": self.fence_ok,
            "fenceLevel": self.level,
            "ipv6Changed": self.ipv6_changed,
            "protectedProcesses": len(pids),
            "outage": self.outage,
            "leaks": self.leaks,
        }
        self._write_json(self.status_path, data)

    # ---------- main loop ----------

    def tick(self):
        now = time.time()
        pause = self.pause_state()
        paused = pause is not None
        if paused and not self.was_paused:
            self.release("paused")
            self.log("paused: enforcement released (watchdog off)")
        self.was_paused = paused

        pids = system.pids_matching(self.patterns)
        self.watchdog(pids)

        if now - self.last_enforce >= 15:
            if not paused:
                self.sync_fence(pids)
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
        os.makedirs(self.state_dir, mode=0o755, exist_ok=True)
        self._load_changes()
        self.log("guard started (tunnel %s, protected: %s)" % (self.tun, ", ".join(self.patterns)))
        while True:
            try:
                self.tick()
            except Exception as exc:  # keep the guard alive; the error is in the log
                self.log("ERROR %s" % exc)
            time.sleep(1)


def main(cfg):
    if not system.is_root():
        raise SystemExit("The guard must run as root: sudo agentnet guard (or systemctl start agentnet-guard)")
    Guard(cfg).run()


def restore(cfg):
    """Undo everything the guard changed. Safe to run at any time."""
    state_dir = cfg.get("stateDir", system.STATE_DIR_DEFAULT)
    os.makedirs(state_dir, mode=0o755, exist_ok=True)
    guard = Guard(cfg)
    guard._load_changes()
    guard.release("restore")
    guard.log("RESTORE done")
    return 0
