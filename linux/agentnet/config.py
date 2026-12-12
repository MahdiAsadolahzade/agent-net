"""Configuration. Later files override earlier ones: packaged default, /etc/agentnet, then the user's own file."""

import copy
import json
import os

PACKAGED = "/usr/lib/agentnet/agentnet.json"
REPO_DEFAULT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "agentnet.json")
SYSTEM = "/etc/agentnet/config.json"
USER = os.path.join(os.path.expanduser("~"), ".config", "agentnet", "config.json")


def _merge(base, extra):
    for key, value in extra.items():
        if isinstance(value, dict) and isinstance(base.get(key), dict):
            _merge(base[key], value)
        else:
            base[key] = value
    return base


def load(extra_paths=()):
    cfg = {}
    candidates = [PACKAGED if os.path.exists(PACKAGED) else REPO_DEFAULT, SYSTEM, USER] + list(extra_paths)
    for path in candidates:
        if path and os.path.exists(path):
            with open(path, "r") as f:
                _merge(cfg, json.load(f))
    if not cfg:
        raise SystemExit("No agentnet.json found (looked in %s)" % ", ".join(candidates))
    return cfg


def enabled_apps(cfg):
    """[(name, entry)] for apps that are enabled in the config."""
    out = []
    for name, entry in cfg.get("apps", {}).items():
        if entry.get("enabled", True):
            out.append((name, copy.deepcopy(entry)))
    return out


def protected_patterns(cfg):
    """Process name patterns for every enabled app. These are the processes the guard protects."""
    patterns = []
    for _, entry in enabled_apps(cfg):
        patterns.extend(entry.get("processNames", []))
    return patterns


def app_patterns(cfg, name):
    entry = cfg.get("apps", {}).get(name)
    if not entry:
        raise SystemExit("Unknown app '%s'. Run: agentnet list" % name)
    return entry.get("processNames", [])
