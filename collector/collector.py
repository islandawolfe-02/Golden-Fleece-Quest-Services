#!/usr/bin/env python3
"""Supplied local collector bridge for W5.07 (standard library only).

The API's JSON exporter POSTs span records here. The bridge:
  * appends every record to action-spans.jsonl (local evidence), and
  * translates records into Loki push data (POST <loki>/loki/api/v1/push) when --loki is given.
This bridge is deliberately simple and is NOT an OTLP receiver.

Without --loki it runs in LOCAL MOCK mode and answers GET /mock/query?requestId=... from its own file.
That mock answer is NOT Grafana/Loki evidence and run.py labels it so.

    python collector.py --port 4319 --out action-spans.jsonl [--loki http://127.0.0.1:3100]
"""
import argparse
import ipaddress  # P5 owned: O19
import json
import os  # P5 owned: O19
import sys  # P5 owned: O19
import threading
import time
import urllib.parse
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

LOCK = threading.Lock()

# >>> P5 owned: O19b, limits on what a caller can make the collector read and store.
# Why: the handler used to read whatever Content-Length said and append without end, so one bad caller could use all memory
# or fill the disk of the pod. 1 MB is far above a batch of span records; the file cap is what a demo day needs, and a full
# file is reported in every reply and in the log, never silent. shortcut: no rotation; restart the pod to start a new file.
MAX_BODY_BYTES = 1_000_000
MAX_FILE_BYTES = 50_000_000
# <<< P5 owned


def make_handler(out_path, loki, max_body=MAX_BODY_BYTES, max_file=MAX_FILE_BYTES):
    class Handler(BaseHTTPRequestHandler):
        def log_message(self, *args):
            pass

        def reply(self, status, body):
            data = json.dumps(body).encode()
            self.send_response(status)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            self.wfile.write(data)

        def do_GET(self):
            url = urllib.parse.urlparse(self.path)
            if url.path == "/healthz":
                return self.reply(200, {"status": "Healthy", "loki": loki or "local-mock"})
            if url.path == "/mock/query":
                wanted = urllib.parse.parse_qs(url.query).get("requestId", [""])[0]
                with LOCK, open(out_path, encoding="utf-8") as fh:
                    rows = [json.loads(line) for line in fh if line.strip()]
                return self.reply(200, {"mode": "local-mock (NOT Grafana/Loki evidence)",
                                        "records": [r for r in rows if r.get("requestId") == wanted]})
            self.reply(404, {"code": "NOT_FOUND"})

        def do_POST(self):
            if self.path != "/v1/action-spans":
                return self.reply(404, {"code": "NOT_FOUND"})
            # >>> P5 owned: O19b (the length was read as int(... or 0) with no limit; records of any type were written)
            text = self.headers.get("Content-Length")
            if text is None or not text.isascii() or not text.isdigit():
                return self.reply(400, {"code": "INVALID_REQUEST", "message": "A numeric Content-Length is required."})
            length = int(text)
            if length > max_body:
                return self.reply(413, {"code": "PAYLOAD_TOO_LARGE"})
            try:
                records = json.loads(self.rfile.read(length) or b"[]")
            except json.JSONDecodeError:
                return self.reply(400, {"code": "INVALID_REQUEST"})
            if isinstance(records, dict):
                records = [records]
            if not isinstance(records, list):
                return self.reply(400, {"code": "INVALID_REQUEST", "message": "Expected a JSON object or a list of objects."})
            records = [r for r in records if isinstance(r, dict)]
            with LOCK:
                file_full = os.path.getsize(out_path) >= max_file
                if file_full:
                    print(f"collector: the span file reached {max_file} bytes; new records are not written to it", flush=True)
                else:
                    with open(out_path, "a", encoding="utf-8") as fh:
                        for r in records:
                            fh.write(json.dumps(r) + "\n")
            # <<< P5 owned
            if loki and records:
                push(loki, records)
            self.reply(202, {"accepted": len(records), "fileFull": file_full})

    return Handler


def push(loki, records):
    """Loki push format: streams of [nanosecond timestamp, log line] with low-cardinality labels."""
    streams = {}
    for r in records:
        labels = {"job": r.get("job", "academy-w5-actions"), "session": str(r.get("session", "local"))}
        key = json.dumps(labels, sort_keys=True)
        streams.setdefault(key, {"stream": labels, "values": []})["values"].append(
            [str(time.time_ns()), json.dumps(r)])
    body = json.dumps({"streams": list(streams.values())}).encode()
    req = urllib.request.Request(loki.rstrip("/") + "/loki/api/v1/push", data=body, method="POST",
                                 headers={"Content-Type": "application/json"})
    try:
        urllib.request.urlopen(req, timeout=5).read()
    except Exception as err:  # delivery failure is visible in the collector log, never invented
        print(f"collector: Loki push failed: {err}", flush=True)


# >>> P5 owned: O19, the optional LISTEN_HOST setting.
# Why: a pod that listens on 127.0.0.1 cannot be reached by its Service, so the pod's environment (and only that) sets
# LISTEN_HOST=0.0.0.0, inside the pod's private network. Everywhere else, for example on a laptop, the default stays 127.0.0.1.
DEFAULT_LISTEN_HOST = "127.0.0.1"


def read_listen_host(env):
    """The address to listen on: LISTEN_HOST from env, or 127.0.0.1 when it is unset or blank.

    Only an IPv4 address in its canonical form is accepted; anything else raises ValueError naming LISTEN_HOST and the bad value.
    shortcut: IPv6 addresses are refused; allow them if the cluster is ever IPv6-only.
    """
    raw = env.get("LISTEN_HOST")
    if raw is None or raw.strip() == "":
        return DEFAULT_LISTEN_HOST
    host = raw.strip()
    # Only the canonical form is accepted: the parsed address must print as the text that was given. Older Python versions
    # accept a leading zero ("127.0.0.01"), which some systems read as octal, so the same text could mean two addresses.
    try:
        canonical = str(ipaddress.IPv4Address(host))
    except ValueError:
        canonical = None
    if canonical != host:
        raise ValueError(f"Invalid LISTEN_HOST '{raw}'. Use an IPv4 address such as 127.0.0.1 (the default) "
                         "or 0.0.0.0 (inside a container only).")
    return host
# <<< P5 owned


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--port", type=int, default=4319)
    parser.add_argument("--out", default="action-spans.jsonl")
    parser.add_argument("--loki", default="")
    args = parser.parse_args()
    # >>> P5 owned: O19 (the address was the fixed 127.0.0.1); a bad value stops the start-up with exit code 2
    try:
        host = read_listen_host(os.environ)
    except ValueError as error:
        print(error, file=sys.stderr)
        sys.exit(2)
    # <<< P5 owned
    open(args.out, "a", encoding="utf-8").close()
    server = ThreadingHTTPServer((host, args.port), make_handler(args.out, args.loki))
    print(f"collector bridge on http://{host}:{args.port}/v1/action-spans -> "
          f"{args.loki or 'LOCAL MOCK (no Loki)'}; file {args.out}", flush=True)
    server.serve_forever()


if __name__ == "__main__":
    main()
