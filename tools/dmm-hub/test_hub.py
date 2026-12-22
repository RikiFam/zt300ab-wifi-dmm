import base64
import tempfile
import unittest
import uuid
from pathlib import Path

from hub import Journal


class JournalTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.path = Path(folder.name) / "test.db"
        self.session = uuid.uuid4()
        self.journal = Journal(self.path)
        self.addCleanup(lambda: self.journal.db.close())

    def send(self, seq, frame):
        raw = base64.b64encode(frame).decode()
        self.journal.append(f"{seq},{self.session},123456,{seq},{raw}")

    def test_same_timestamp_replay_restart(self):
        a, b = b"a" * 11, b"b" * 11
        self.send(1, a)
        self.send(2, a)
        self.send(3, b)
        self.send(4, a)
        self.journal.db.close()
        self.journal = Journal(self.path)
        self.send(3, b)
        self.send(4, a)
        self.send(5, b"")
        self.session = uuid.uuid4()
        self.send(1, a)
        events = self.journal.feed(0)["events"]
        self.assertEqual([e["elapsed"] for e in events], [1, 3, 4, 5, 1])
        self.assertIsNone(events[3]["raw"])
        self.assertEqual(self.journal.feed(3)["events"], events[3:])

    def test_paginated_sync(self):
        for i in range(1, 254):
            self.send(i, bytes([i]) * 11)
        page = self.journal.feed(0)["events"]
        self.assertEqual(len(page), 250)
        self.assertEqual([e["id"] for e in self.journal.feed(page[-1]["id"])["events"]],
                         [251, 252, 253])
        self.assertEqual(self.journal.feed(-1, 100)["events"], page[19:99])

    def test_invalid_packet(self):
        with self.assertRaises(ValueError):
            self.send(1, b"short")
        self.assertEqual(self.journal.feed(0)["events"], [])
