"""Unit tests for the macOS parsers and pf rule builders. Run: python3 -m unittest discover -s macos/tests"""

import os
import sys
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "agentnet"))

import agentnet  # noqa: E402


IFCONFIG = """lo0: flags=8049<UP,LOOPBACK,RUNNING,MULTICAST> mtu 16384
\tinet 127.0.0.1 netmask 0xff000000
\tinet6 ::1 prefixlen 128
en0: flags=8863<UP,BROADCAST,SMART,RUNNING,SIMPLEX,MULTICAST> mtu 1500
\tinet 192.168.1.20 netmask 0xffffff00 broadcast 192.168.1.255
\tstatus: active
en1: flags=8862<BROADCAST,SIMPLEX,MULTICAST> mtu 1500
\tstatus: inactive
utun4: flags=8051<UP,POINTOPOINT,RUNNING,MULTICAST> mtu 1380
\tinet 172.19.0.1 --> 172.19.0.1 netmask 0xff000000
\tinet6 fe80::1%utun4 prefixlen 64
\tstatus: active
"""

SS_LSOF = """p1234
n192.168.1.20:44322->142.250.72.14:443
p4321
n172.19.0.1:55000->1.2.3.4:443
p99
n[fe80::1]:50000->[2001:db8::5]:443
"""


class ParserTests(unittest.TestCase):
    def test_ps_rows_keep_paths_with_spaces(self):
        text = "  123 /Applications/Google Chrome.app/Contents/MacOS/Google Chrome\n  45 /usr/sbin/cfprefsd\n"
        rows = agentnet.parse_ps(text)
        self.assertEqual(rows[0], (123, "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"))
        self.assertEqual(rows[1], (45, "/usr/sbin/cfprefsd"))

    def test_protected_match_uses_basename(self):
        patterns = ["google chrome*", "antigravity*", "language_server*"]
        self.assertTrue(agentnet.protected_match("/Applications/Google Chrome.app/Contents/MacOS/Google Chrome", patterns))
        self.assertTrue(agentnet.protected_match("/Applications/Antigravity.app/Contents/MacOS/Antigravity", patterns))
        self.assertTrue(agentnet.protected_match("/x/language_server_macos_arm", patterns))
        self.assertFalse(agentnet.protected_match("/usr/bin/python3", patterns))

    def test_route_interface(self):
        text = "   route to: 8.8.8.8\n   interface: utun4\n      flags: <UP,GATEWAY>\n"
        self.assertEqual(agentnet.parse_route_interface(text), "utun4")
        self.assertIsNone(agentnet.parse_route_interface("route: not in table"))

    def test_active_interfaces_and_addresses(self):
        # lo0 has no "status:" line on macOS, so it is never reported as active
        self.assertEqual(agentnet.parse_active_interfaces(IFCONFIG), ["en0", "utun4"])
        addrs = agentnet.parse_ifconfig_addresses(IFCONFIG)
        self.assertEqual(addrs["192.168.1.20"], "en0")
        self.assertEqual(addrs["172.19.0.1"], "utun4")
        self.assertEqual(addrs["fe80::1"], "utun4")

    def test_lsof_rows(self):
        rows = agentnet.parse_lsof(SS_LSOF)
        self.assertEqual(rows[0], {"pid": 1234, "local": "192.168.1.20", "remote": "142.250.72.14"})
        self.assertEqual(rows[2], {"pid": 99, "local": "fe80::1", "remote": "2001:db8::5"})

    def test_service_list_skips_header_and_disabled(self):
        text = "An asterisk (*) denotes that a network service is disabled.\nWi-Fi\n*Thunderbolt Bridge\nEthernet\n"
        self.assertEqual(agentnet.parse_service_list(text), ["Wi-Fi", "Ethernet"])


class RuleTests(unittest.TestCase):
    def test_strict_rules_allow_loopback_tunnel_and_root_only_on_physical(self):
        rules = agentnet.pf_anchor_rules("utun4", ["en0"]).splitlines()
        self.assertEqual(rules[0], "pass out quick on lo0 all")
        self.assertEqual(rules[1], "pass out quick on utun4 all")
        self.assertIn("pass out quick on en0 user 0", rules)
        self.assertIn("block drop out quick on en0 all", rules)
        # the root pass must come before the block, or the tunnel client could not reach its server
        self.assertLess(rules.index("pass out quick on en0 user 0"), rules.index("block drop out quick on en0 all"))

    def test_main_config_references_anchor(self):
        text = agentnet.pf_main_config("pass all\n", "/x/anchor.conf")
        self.assertIn('anchor "com.agentnet"', text)
        self.assertIn('load anchor "com.agentnet" from "/x/anchor.conf"', text)
        self.assertTrue(text.startswith("pass all\n"))

    def test_no_physical_interface_means_only_tunnel_rules(self):
        rules = agentnet.pf_anchor_rules("utun4", [])
        self.assertNotIn("block", rules)


class ConfigTests(unittest.TestCase):
    def test_protected_patterns_from_default_config(self):
        cfg = {"apps": {"chrome": {"processNames": ["google chrome*"]}, "off": {"processNames": ["x"], "enabled": False}}}
        self.assertEqual(agentnet.protected_patterns(cfg), ["google chrome*"])


if __name__ == "__main__":
    unittest.main()
