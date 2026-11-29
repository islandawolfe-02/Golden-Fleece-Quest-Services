"""Step 20b (owned change O19b): the limits of the collector's POST handler. Built-in tools only (unittest).

Network rule of the work laptop: the server these tests start binds 127.0.0.1 on a port the operating system picks.
"""
import json
import os
import socket
import sys
import tempfile
import threading
import unittest
from http.server import ThreadingHTTPServer

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "..", "collector"))
import collector  # noqa: E402  (the path is added just above)

SMALL_BODY_LIMIT = 200  # a small limit so the tests stay fast; the real default is collector.MAX_BODY_BYTES
SMALL_FILE_LIMIT = 300


def raw_post(port, header_lines, body=b""):
    """Sends a POST by hand, so a missing or bad Content-Length can be sent. Returns (status, parsed JSON body)."""
    request = b"POST /v1/action-spans HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n"
    for line in header_lines:
        request += line.encode() + b"\r\n"
    request += b"\r\n" + body
    with socket.create_connection(("127.0.0.1", port), timeout=5) as connection:
        connection.sendall(request)
        reply = b""
        while True:
            chunk = connection.recv(4096)
            if not chunk:
                break
            reply += chunk
    head, _, payload = reply.partition(b"\r\n\r\n")
    status = int(head.split(b" ")[1])
    return status, json.loads(payload or b"null")


class CollectorLimitTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.out_path = os.path.join(folder.name, "spans.jsonl")
        open(self.out_path, "a", encoding="utf-8").close()
        handler = collector.make_handler(self.out_path, "", SMALL_BODY_LIMIT, SMALL_FILE_LIMIT)
        self.server = ThreadingHTTPServer(("127.0.0.1", 0), handler)
        self.port = self.server.server_address[1]
        threading.Thread(target=self.server.serve_forever, daemon=True).start()
        self.addCleanup(self.server.server_close)
        self.addCleanup(self.server.shutdown)

    def stored_lines(self):
        with open(self.out_path, encoding="utf-8") as handle:
            return [line for line in handle if line.strip()]

    def test_a_missing_content_length_is_refused_with_400_and_nothing_is_stored(self):
        status, body = raw_post(self.port, [])
        self.assertEqual(status, 400)
        self.assertEqual(body["code"], "INVALID_REQUEST")
        self.assertEqual(self.stored_lines(), [])

    def test_a_negative_or_non_integer_content_length_is_refused_with_400(self):
        for bad in ["-1", "abc", "1.5", "", "0x10"]:
            with self.subTest(value=bad):
                status, _ = raw_post(self.port, [f"Content-Length: {bad}"], b"[]")
                self.assertEqual(status, 400)
        self.assertEqual(self.stored_lines(), [])

    def test_a_content_length_over_the_limit_is_refused_with_413_before_the_body_is_read(self):
        status, body = raw_post(self.port, [f"Content-Length: {SMALL_BODY_LIMIT + 1}"])
        self.assertEqual(status, 413)
        self.assertEqual(body["code"], "PAYLOAD_TOO_LARGE")
        self.assertEqual(self.stored_lines(), [])

    def test_records_that_are_not_json_objects_are_skipped_and_the_objects_are_stored(self):
        payload = json.dumps([5, "text", None, [1], {"requestId": "r-1"}]).encode()
        status, body = raw_post(self.port, [f"Content-Length: {len(payload)}"], payload)
        self.assertEqual(status, 202)
        self.assertEqual(body["accepted"], 1)
        self.assertEqual([json.loads(line) for line in self.stored_lines()], [{"requestId": "r-1"}])

    def test_a_body_that_is_neither_an_object_nor_a_list_is_refused_with_400(self):
        payload = b"5"
        status, _ = raw_post(self.port, [f"Content-Length: {len(payload)}"], payload)
        self.assertEqual(status, 400)
        self.assertEqual(self.stored_lines(), [])

    def test_the_span_file_stops_growing_at_its_limit_and_the_reply_says_so(self):
        payload = json.dumps({"requestId": "r-" + "x" * 150}).encode()
        statuses = []
        for _ in range(5):
            status, body = raw_post(self.port, [f"Content-Length: {len(payload)}"], payload)
            statuses.append((status, body.get("fileFull")))
        self.assertEqual(statuses[0], (202, False))
        self.assertEqual(statuses[-1], (202, True))
        self.assertLessEqual(os.path.getsize(self.out_path), SMALL_FILE_LIMIT + len(payload) + 1)


if __name__ == "__main__":
    unittest.main()
