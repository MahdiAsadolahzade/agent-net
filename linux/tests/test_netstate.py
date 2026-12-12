"""Unit tests for the pure parsers and rule builders. Run: python3 -m unittest discover -s linux/tests -t linux"""

import json
import unittest

from agentnet import config, netstate


LINKS = json.dumps([
    {"ifname": "lo", "operstate": "UNKNOWN", "flags": ["LOOPBACK", "UP"]},
    {"ifname": "eth0", "operstate": "UP", "flags": ["BROADCAST", "UP", "LOWER_UP"]},
    {"ifname": "tun0", "operstate": "UNKNOWN", "flags": ["POINTOPOINT", "UP", "LOWER_UP"]},
    {"ifname": "wlan0", "operstate": "DOWN", "flags": ["BROADCAST"]},
])

ADDRS = json.dumps([
    {"ifname": "eth0", "addr_info": [{"local": "192.168.1.20"}, {"local": "fe80::1"}]},
    {"ifname": "tun0", "addr_info": [{"local": "172.19.0.1"}]},
])

SS = "\n".join([
    'ESTAB 0 0 192.168.1.20:44322 142.250.72.14:443 users:(("chrome",pid=1234,fd=12))',
    'ESTAB 0 0 172.19.0.1:55000 1.2.3.4:443 users:(("claude",pid=4321,fd=7))',
    'ESTAB 0 0 [fe80::1%eth0]:50000 [2001:db8::5]:443 users:(("codex",pid=99,fd=3))',
])


class ParserTests(unittest.TestCase):
    def test_links_up_and_down(self):
        links = netstate.parse_ip_links(LINKS)
        self.assertTrue(links["eth0"]["up"])
        self.assertTrue(links["tun0"]["up"])          # TUN is UNKNOWN operstate but UP flag
        self.assertFalse(links["wlan0"]["up"])
        self.assertTrue(links["lo"]["up"])

    def test_addresses_map_to_interface(self):
        addrs = netstate.parse_ip_addresses(ADDRS)
        self.assertEqual(addrs["192.168.1.20"], "eth0")
        self.assertEqual(addrs["172.19.0.1"], "tun0")

    def test_route_dev(self):
        self.assertEqual(netstate.parse_route_dev('[{"dst":"8.8.8.8","dev":"tun0"}]'), "tun0")
        self.assertIsNone(netstate.parse_route_dev("[]"))
        self.assertIsNone(netstate.parse_route_dev("not json"))

    def test_ss_rows_with_pid_and_ipv6(self):
        rows = netstate.parse_ss(SS)
        self.assertEqual(len(rows), 3)
        self.assertEqual(rows[0]["pid"], 1234)
        self.assertEqual(rows[0]["remote"], "142.250.72.14")
        self.assertEqual(rows[2]["local"], "fe80::1")      # scope suffix removed
        self.assertEqual(rows[2]["remote"], "2001:db8::5")  # brackets removed

    def test_cgroup_path_and_slice_level(self):
        text = "0::/user.slice/user-1000.slice/user@1000.service/agentnet.slice/app-agentnet-x.scope\n"
        path = netstate.cgroup_v2_path(text)
        self.assertEqual(path, "/user.slice/user-1000.slice/user@1000.service/agentnet.slice/app-agentnet-x.scope")
        self.assertEqual(netstate.slice_level(path, "agentnet.slice"), 4)
        self.assertIsNone(netstate.slice_level("/system.slice/sshd.service", "agentnet.slice"))
        self.assertIsNone(netstate.cgroup_v2_path("1:name=systemd:/x\n"))


class RuleTests(unittest.TestCase):
    def test_fence_allows_loopback_and_tun_then_drops_slice(self):
        script = netstate.fence_ruleset("tun0", 4)
        lines = [l for l in script.splitlines() if l]
        self.assertEqual(lines[0], "add table inet agentnet")
        accept_lo = 'add rule inet agentnet output oifname "lo" accept'
        accept_tun = 'add rule inet agentnet output oifname "tun0" accept'
        drop = 'add rule inet agentnet output socket cgroupv2 level 4 "agentnet.slice" drop'
        self.assertIn(accept_lo, lines)
        self.assertIn(accept_tun, lines)
        self.assertEqual(lines[-1], drop)
        # accept rules come before the drop, so loopback and the tunnel keep working
        self.assertLess(lines.index(accept_lo), lines.index(drop))
        self.assertLess(lines.index(accept_tun), lines.index(drop))

    def test_protected_match_is_case_insensitive_and_wildcard(self):
        patterns = ["antigravity*", "language_server*", "claude*"]
        self.assertTrue(netstate.protected_match("Antigravity", "", patterns))
        self.assertTrue(netstate.protected_match("language_server_linux_x64", "", patterns))
        self.assertTrue(netstate.protected_match("claude", "", patterns))
        # Claude Code run through node is not matched by name (documented limit)
        self.assertFalse(netstate.protected_match("node", "node", patterns))
        self.assertFalse(netstate.protected_match("firefox", "firefox", patterns))


class ConfigTests(unittest.TestCase):
    def test_default_config_lists_protected_patterns(self):
        cfg = config.load()
        self.assertEqual(cfg["tunAdapter"], "tun0")
        patterns = config.protected_patterns(cfg)
        self.assertIn("language_server*", patterns)
        self.assertIn("chrome*", patterns)
        self.assertEqual(config.app_patterns(cfg, "codex"), ["codex*"])


if __name__ == "__main__":
    unittest.main()
