"""Starts a protected app through the proxy, inside agentnet.slice, after the same checks as the Windows launcher."""

import datetime
import os
import shutil
import subprocess
import sys

from . import config, system

GUARD_FRESH_SECONDS = 90


def _gate(cfg, name):
    """Returns None when the app may start, otherwise a message that says why not."""
    tun = cfg["tunAdapter"]
    proxy = cfg["proxy"]
    if not system.tunnel_up(tun) or not system.singbox_running():
        return "Tunnel is down (%s or sing-box). %s was NOT started. Start the tunnel client with TUN mode." % (tun, name)
    if not system.tcp_listening(proxy):
        return "Proxy %s is not listening. %s was NOT started." % (proxy, name)

    status, age = _guard_status(cfg)
    if status is None or age is None or age > GUARD_FRESH_SECONDS:
        return "The guard is not running, so protection would not hold. Start it: sudo systemctl start agentnet-guard"
    if status.get("paused"):
        return "The guard is paused. Resume it first: sudo agentnet resume"

    info = system.exit_info(proxy)
    country = (info or {}).get("country")
    if not country:
        return "Exit country is unknown. Check the tunnel, then try again. %s was NOT started." % name
    if country not in cfg.get("countries", []):
        return "Exit country %s is not in the allowed list (%s). %s was NOT started." % (
            country, ", ".join(cfg.get("countries", [])), name)
    return None


def _guard_status(cfg):
    from .doctor import read_status
    return read_status(cfg.get("stateDir", system.STATE_DIR_DEFAULT))


def run_app(cfg, name):
    entry = cfg.get("apps", {}).get(name)
    if not entry or not entry.get("enabled", True):
        print("Unknown or disabled app '%s'. See: agentnet list" % name, file=sys.stderr)
        return 1

    exe = shutil.which(entry.get("command", ""))
    if not exe:
        print("'%s' was not found in PATH." % entry.get("command"), file=sys.stderr)
        return 1
    if not shutil.which("systemd-run"):
        print("systemd-run is needed so the app runs inside agentnet.slice. Refusing to start it without the fence.", file=sys.stderr)
        return 1

    problem = _gate(cfg, name)
    if problem:
        print(problem, file=sys.stderr)
        return 1

    running = system.pids_matching(entry.get("processNames", []))
    if running:
        print("%s is already running. Close it fully, then run again (a second instance would ignore the proxy)." % name, file=sys.stderr)
        return 1

    url = "http://" + cfg["proxy"]
    env_pairs = []
    for key in ("HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "http_proxy", "https_proxy", "all_proxy"):
        env_pairs.append("--setenv=%s=%s" % (key, url))
    env_pairs.append("--setenv=NO_PROXY=localhost,127.0.0.1,::1")
    env_pairs.append("--setenv=no_proxy=localhost,127.0.0.1,::1")

    unit = "agentnet-%s-%s" % (name, datetime.datetime.now().strftime("%H%M%S"))
    args = [a.replace("{proxy}", url) for a in entry.get("args", [])]
    cmd = ["systemd-run", "--user", "--scope", "--quiet", "--slice=agentnet.slice", "--unit=" + unit] + env_pairs + [exe] + args

    devnull = open(os.devnull, "r+b")
    subprocess.Popen(cmd, stdin=devnull, stdout=devnull, stderr=devnull, start_new_session=True)
    print("%s started through %s (slice agentnet.slice)" % (name, url))
    return 0
