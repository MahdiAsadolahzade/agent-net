"""Command line: agentnet doctor | list | run <app> | status | guard | restore | pause [minutes] | resume"""

import argparse
import datetime
import json
import os
import sys

from . import __version__, config, doctor, guard, launcher, system


def _need_root(command):
    if not system.is_root():
        print("'agentnet %s' changes system state. Run it with sudo." % command, file=sys.stderr)
        return 1
    return 0


def _set_pause(cfg, minutes):
    state_dir = cfg.get("stateDir", system.STATE_DIR_DEFAULT)
    os.makedirs(state_dir, mode=0o755, exist_ok=True)
    path = os.path.join(state_dir, "paused")
    if minutes > 0:
        end = datetime.datetime.now(datetime.timezone.utc) + datetime.timedelta(minutes=minutes)
        value = "until=" + end.isoformat()
    else:
        value = "forever"
    with open(path, "w") as f:
        f.write(value)
    os.chmod(path, 0o644)
    return value


def _clear_pause(cfg):
    path = os.path.join(cfg.get("stateDir", system.STATE_DIR_DEFAULT), "paused")
    if os.path.exists(path):
        os.remove(path)


def build_parser():
    p = argparse.ArgumentParser(prog="agentnet", description="Run AI agent apps through the tunnel and keep them from leaking.")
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
    sub.add_parser("restore", help="undo fence and IPv6 changes (root)")
    pa = sub.add_parser("pause", help="pause protection (root). Minutes, or 0 for until resumed")
    pa.add_argument("minutes", nargs="?", type=int, default=0)
    sub.add_parser("resume", help="resume protection (root)")
    return p


def main(argv=None):
    args = build_parser().parse_args(argv)
    cmd = args.command
    if cmd != "list" and not sys.platform.startswith("linux"):
        print("agentnet runs on Linux only (it uses /proc, ip, ss and nftables).", file=sys.stderr)
        return 2
    cfg = config.load()

    if cmd in ("doctor", "check"):
        return doctor.main(cfg, as_json=getattr(args, "json", False))
    if cmd == "list":
        for name, entry in config.enabled_apps(cfg):
            print("%-12s %s" % (name, entry.get("command", "")))
        return 0
    if cmd == "run":
        return launcher.run_app(cfg, args.app)
    if cmd == "status":
        status, age = doctor.read_status(cfg.get("stateDir", system.STATE_DIR_DEFAULT))
        print(json.dumps(status or {"guard": "not running"}, indent=2))
        return 0
    if cmd == "guard":
        return _need_root(cmd) or guard.main(cfg) or 0
    if cmd == "restore":
        return _need_root(cmd) or guard.restore(cfg)
    if cmd == "pause":
        if _need_root(cmd):
            return 1
        value = _set_pause(cfg, args.minutes)
        print("Guard paused: %s" % value)
        return 0
    if cmd == "resume":
        if _need_root(cmd):
            return 1
        _clear_pause(cfg)
        print("Guard resumed")
        return 0
    return 2
