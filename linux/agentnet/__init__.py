"""AgentNet for Linux: guard, launcher and doctor for AI agent apps behind a TUN tunnel."""

import os


def _read_version():
    here = os.path.dirname(os.path.abspath(__file__))
    # Installed: VERSION next to the package. Source checkout: the repository root VERSION.
    for path in (os.path.join(here, "VERSION"), "/usr/lib/agentnet/VERSION", os.path.join(here, "..", "..", "VERSION")):
        try:
            with open(path, "r") as f:
                return f.read().strip()
        except OSError:
            continue
    return "unknown"


__version__ = _read_version()
