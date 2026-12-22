"""Local ZT-300AB journal and read-only LAN feed."""
import base64
import ipaddress
import json
import socket
import sqlite3
import threading
import time
import uuid
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlsplit

# Preserve frames as received. Only clients interpret the meter display.


class Journal:
    def __init__(self, path):
        self.lock = threading.Lock()
        self.db = sqlite3.connect(path, check_same_thread=False)
        self.db.executescript("""
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS events(
                id INTEGER PRIMARY KEY, session TEXT, at INTEGER, elapsed INTEGER, raw BLOB);
            CREATE TABLE IF NOT EXISTS received(session TEXT PRIMARY KEY, seq INTEGER);
        """)
        # Older tables incorrectly treated a millisecond timestamp as a packet ID.
        if self.db.execute("PRAGMA index_list(events)").fetchone():
            self.db.executescript("""
                BEGIN IMMEDIATE;
                ALTER TABLE events RENAME TO old_events;
                CREATE TABLE events(id INTEGER PRIMARY KEY, session TEXT, at INTEGER, elapsed INTEGER, raw BLOB);
                INSERT INTO events SELECT * FROM old_events;
                DROP TABLE old_events;
                COMMIT;
            """)
        self.last = self.db.execute("SELECT id,session,at,elapsed,raw FROM events ORDER BY id DESC LIMIT 1").fetchone()
        self.seen = 0

    def append(self, payload):
        seq, session, at, elapsed, encoded = payload.split(",")
        session = str(uuid.UUID(session))
        seq, at, elapsed = int(seq), int(at), int(elapsed)
        raw = base64.b64decode(encoded, validate=True)
        if raw and len(raw) != 11:
            raise ValueError("unexpected frame")
        with self.lock, self.db:
            row = self.db.execute("SELECT seq FROM received WHERE session=?", (session,)).fetchone()
            if row and row[0] >= seq:
                return
            if not self.last or self.last[1] != session or self.last[4] != raw:
                cursor = self.db.execute("INSERT INTO events(session,at,elapsed,raw) VALUES(?,?,?,?)",
                                         (session, at, elapsed, raw))
                self.db.execute("INSERT OR REPLACE INTO received VALUES(?,?)", (session, seq))
                self.db.commit()
                self.last = (cursor.lastrowid, session, at, elapsed, raw)
            self.seen = at

    @staticmethod
    def event(row):
        number, session, at, elapsed, raw = row
        return dict(id=number, session=session, at=at, elapsed=elapsed,
                    raw=base64.b64encode(raw).decode() if raw else None)

    def feed(self, after, before=0):
        with self.lock:
            if after >= 0:
                rows = self.db.execute("SELECT * FROM events WHERE id>? ORDER BY id LIMIT 250", (after,)).fetchall()
            else:
                rows = self.db.execute("SELECT * FROM events WHERE id<? ORDER BY id DESC LIMIT 80",
                                       (before or 2**63 - 1,)).fetchall()[::-1]
            latest, seen = self.last, self.seen
        online = bool(latest and latest[4] and abs(time.time() * 1000 - seen) < 6500)
        return dict(online=online, seen=seen, frame=base64.b64encode(latest[4]).decode() if online else "",
                    latest=self.event(latest) if latest else None,
                    events=[self.event(row) for row in rows])


class Handler(BaseHTTPRequestHandler):
    disable_nagle_algorithm = True

    def log_message(self, *args):
        pass

    def do_POST(self):
        if self.path != "/frame" or self.client_address[0] != "127.0.0.1" or self.headers.get("Content-Type") != "application/octet-stream":
            return self.send_error(403)
        try:
            length = int(self.headers.get("Content-Length", 0))
            if not 0 < length < 256:
                raise ValueError()
            self.server.journal.append(self.rfile.read(length).decode("ascii"))
        except (ValueError, OverflowError):
            return self.send_error(400)
        self.send_response(204)
        self.end_headers()

    def do_GET(self):
        ip = ipaddress.ip_address(self.client_address[0])
        if not (ip.is_loopback or ip in ipaddress.ip_network("192.168.1.0/24")):
            return self.send_error(403)
        url = urlsplit(self.path)
        if url.path == "/live":
            return self.stream()
        if url.path == "/clock":
            data = str(time.time_ns() // 1000000).encode()
            mime = "text/plain"
        elif url.path == "/":
            data = Path(__file__).with_name("index.html").read_bytes()
            mime = "text/html"
        elif url.path == "/feed":
            params = parse_qs(url.query)
            try:
                feed = self.server.journal.feed(int(params.get("after", [-1])[0]), int(params.get("before", [0])[0]))
            except (ValueError, OverflowError):
                return self.send_error(400)
            data = json.dumps(feed, ensure_ascii=False).encode()
            mime = "application/json"
        else:
            return self.send_error(404)
        self.send_response(200)
        self.send_header("Content-Type", mime + "; charset=utf-8")
        self.send_header("Content-Length", str(len(data)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(data)

    def stream(self):
        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream")
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.connection.settimeout(4)
        # Forward the same live frames as the native apps, independently of
        # the SQLite writer. A slow browser cannot hold the journal lock.
        try:
            with socket.create_connection(("127.0.0.1", 8799), timeout=4) as relay, relay.makefile("rb") as source:
                while True:
                    frame = source.read(19)
                    if len(frame) != 19:
                        return
                    at = int.from_bytes(frame[:8], "big")
                    raw = base64.b64encode(frame[8:]).decode() if at else None
                    payload = dict(online=bool(at), seen=at, latest=dict(raw=raw, at=at))
                    self.wfile.write(b"data: " + json.dumps(payload).encode() + b"\n\n")
        except OSError:
            pass


if __name__ == "__main__":
    server = ThreadingHTTPServer(("0.0.0.0", 8798), Handler)
    server.journal = Journal(Path(__file__).with_name("meter.db"))
    server.serve_forever()
