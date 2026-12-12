"""Pause-state handling of the guard. Uses a temp directory only; touches no network or firewall state."""

import datetime
import os
import tempfile
import unittest

from agentnet import guard


class PauseTests(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.mkdtemp()
        self.cfg = {"tunAdapter": "tun0", "proxy": "127.0.0.1:10808", "stateDir": self.dir,
                    "apps": {"codex": {"command": "codex", "processNames": ["codex*"]}}}
        self.g = guard.Guard(self.cfg)
        self.path = os.path.join(self.dir, "paused")

    def tearDown(self):
        for name in os.listdir(self.dir):
            os.remove(os.path.join(self.dir, name))
        os.rmdir(self.dir)

    def test_not_paused_without_file(self):
        self.assertIsNone(self.g.pause_state())

    def test_forever(self):
        with open(self.path, "w") as f:
            f.write("forever")
        self.assertEqual(self.g.pause_state(), "forever")

    def test_until_future_is_paused(self):
        end = datetime.datetime.now(datetime.timezone.utc) + datetime.timedelta(minutes=10)
        with open(self.path, "w") as f:
            f.write("until=" + end.isoformat())
        state = self.g.pause_state()
        self.assertIsInstance(state, datetime.datetime)
        self.assertTrue(os.path.exists(self.path))

    def test_expired_pause_is_removed(self):
        end = datetime.datetime.now(datetime.timezone.utc) - datetime.timedelta(minutes=1)
        with open(self.path, "w") as f:
            f.write("until=" + end.isoformat())
        self.assertIsNone(self.g.pause_state())
        self.assertFalse(os.path.exists(self.path))

    def test_unreadable_time_counts_as_forever(self):
        with open(self.path, "w") as f:
            f.write("until=not-a-time")
        self.assertEqual(self.g.pause_state(), "forever")


if __name__ == "__main__":
    unittest.main()
