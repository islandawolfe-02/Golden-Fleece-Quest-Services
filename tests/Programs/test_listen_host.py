"""Step 11b (owned change O19): the collector's LISTEN_HOST setting. Built-in tools only (unittest).

Network rule of the work laptop: every server these tests start binds 127.0.0.1. The value 0.0.0.0 is only ever
passed to the pure function below, never to a started process.
"""
import os
import socket
import subprocess
import sys
import tempfile
import time
import unittest
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
COLLECTOR_DIR = os.path.join(HERE, "..", "..", "collector")
COLLECTOR_FILE = os.path.join(COLLECTOR_DIR, "collector.py")
sys.path.insert(0, COLLECTOR_DIR)
import collector  # noqa: E402  (the path is added just above)

WAIT_SECONDS = 10  # how long a started process may take to print its line or exit


def free_port():
    """A free port picked by the operating system, so the tests never meet the dev servers on 5055-5057."""
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as probe:
        probe.bind(("127.0.0.1", 0))
        return probe.getsockname()[1]


def start_collector(extra_env, port, out_path):
    env = {key: value for key, value in os.environ.items() if key != "LISTEN_HOST"}
    env.update(extra_env)
    return subprocess.Popen(
        [sys.executable, COLLECTOR_FILE, "--port", str(port), "--out", out_path],
        env=env, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)


class ReadListenHostTests(unittest.TestCase):
    def test_collector_listen_host_defaults_to_127_0_0_1(self):
        self.assertEqual(collector.read_listen_host({}), "127.0.0.1")
        self.assertEqual(collector.read_listen_host({"LISTEN_HOST": ""}), "127.0.0.1")
        self.assertEqual(collector.read_listen_host({"LISTEN_HOST": "   "}), "127.0.0.1")

    def test_collector_uses_LISTEN_HOST_when_set(self):
        self.assertEqual(collector.read_listen_host({"LISTEN_HOST": "127.0.0.1"}), "127.0.0.1")
        # The pod value: only the pure function sees it here, no server is started with it.
        self.assertEqual(collector.read_listen_host({"LISTEN_HOST": "0.0.0.0"}), "0.0.0.0")
        self.assertEqual(collector.read_listen_host({"LISTEN_HOST": " 10.1.2.3 "}), "10.1.2.3")

    def test_collector_refuses_an_invalid_listen_host_in_the_function(self):
        for bad in ["localhost", "not-an-ip", "999.1.1.1", "1.2.3", "127.0.0.1:4319", "127.0.0.1; rm -rf", "::1", "*", "127.0.0.01", "010.0.0.1", "0127.0.0.1", "127.1", "0x7f.0.0.1", "2130706433"]:
            with self.subTest(value=bad):
                with self.assertRaises(ValueError) as caught:
                    collector.read_listen_host({"LISTEN_HOST": bad})
                self.assertIn("LISTEN_HOST", str(caught.exception))


class StartupTests(unittest.TestCase):
    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.addCleanup(self.folder.cleanup)
        self.out_path = os.path.join(self.folder.name, "spans.jsonl")

    def test_collector_refuses_an_invalid_listen_host_at_startup(self):
        process = start_collector({"LISTEN_HOST": "not-an-ip"}, free_port(), self.out_path)
        self.addCleanup(process.kill)
        try:
            code = process.wait(timeout=WAIT_SECONDS)
        except subprocess.TimeoutExpired:
            self.fail("the collector was still running; it should have refused to start")
        error_text = process.stderr.read()
        self.assertEqual(code, 2)
        self.assertIn("LISTEN_HOST", error_text)
        self.assertIn("not-an-ip", error_text)

    def check_listens_on_loopback(self, extra_env):
        port = free_port()
        process = start_collector(extra_env, port, self.out_path)
        self.addCleanup(process.kill)
        expected = f"collector bridge on http://127.0.0.1:{port}"
        line = process.stdout.readline()  # the start-up line; a hung process ends the test by the suite timeout
        self.assertIn(expected, line)
        deadline = time.time() + WAIT_SECONDS
        while True:
            try:
                with urllib.request.urlopen(f"http://127.0.0.1:{port}/healthz", timeout=2) as reply:
                    self.assertEqual(reply.status, 200)
                    return
            except OSError:
                self.assertLess(time.time(), deadline, "the collector did not answer on 127.0.0.1")
                time.sleep(0.1)

    def test_collector_without_LISTEN_HOST_listens_on_127_0_0_1(self):
        self.check_listens_on_loopback({})

    def test_collector_with_LISTEN_HOST_127_0_0_1_listens_there(self):
        self.check_listens_on_loopback({"LISTEN_HOST": "127.0.0.1"})


if __name__ == "__main__":
    unittest.main()
