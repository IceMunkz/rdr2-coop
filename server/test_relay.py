"""Tests for relay.py's routing (no sockets)."""
import hashlib
import hmac
import struct
import unittest

import relay as R


class Clock:
    def __init__(self):
        self.t = 1000.0

    def __call__(self):
        return self.t


def hello(name, prefer_host=False, version=R.VERSION):
    return R.header(R.HELLO, 0, 0) + struct.pack("<iB", version, 1 if prefer_host else 0) + R.short_string(name.encode())


def auth(nonce, password="pw"):
    return R.header(R.AUTH, 0, 0) + hmac.new(password.encode(), nonce, hashlib.sha256).digest()


def roster(pkt):
    n, pos, out = pkt[7], 8, []
    for _ in range(n):
        pid, role = pkt[pos], pkt[pos + 1]
        name, pos = R.read_string(pkt, pos + 2)
        out.append((pid, role, name))
    return out


class RelayTest(unittest.TestCase):
    def setUp(self):
        self.clock = Clock()
        self.r = R.Relay("pw", clock=self.clock, log=lambda m: None)

    def join(self, name, addr, prefer_host=False, password="pw"):
        out = self.r.handle(hello(name, prefer_host), addr)
        self.assertEqual(out[0][0][4], R.CHALLENGE)
        nonce = out[0][0][7:]
        return self.r.handle(auth(nonce, password), addr)

    def welcome_of(self, out, addr):
        pkt = next(p for p, a in out if a == addr and p[4] == R.WELCOME)
        _, my_id, host_id = struct.unpack_from("<iBB", pkt, 7)
        return my_id, host_id

    def test_first_in_hosts_others_guest(self):
        a, b = ("1.1.1.1", 5000), ("2.2.2.2", 5000)
        out = self.join("Alice", a)
        self.assertEqual(self.welcome_of(out, a), (1, 1))
        out = self.join("Friend", b)
        self.assertEqual(self.welcome_of(out, b), (2, 1))
        r = roster(next(p for p, to in out if to == a and p[4] == R.ROSTER))
        self.assertEqual(r, [(1, R.HOST, "Alice"), (2, R.GUEST, "Friend")])

    def test_join_log_names_the_mod_build(self):
        lines = []
        r = R.Relay("pw", clock=self.clock, log=lines.append)
        a, b = ("1.1.1.1", 5000), ("2.2.2.2", 5000)
        out = r.handle(hello("Al", True) + R.short_string(b"0.9.0-beta.7 net9"), a)   # mods from 0.9.0-beta.7 add their build
        r.handle(auth(out[0][0][7:]), a)
        out = r.handle(hello("Bo"), b)                                                  # older mods don't
        r.handle(auth(out[0][0][7:]), b)
        self.assertTrue(any("Al joined as host" in l and "mod 0.9.0-beta.7 net9" in l for l in lines), lines)
        self.assertTrue(any("Bo joined as guest" in l and "mod older than 0.9.0-beta.7" in l for l in lines), lines)

    def test_wrong_password_and_strangers(self):
        a = ("1.1.1.1", 5000)
        out = self.join("Bad", a, password="nope")
        self.assertEqual(out[0][0][4], R.REJECT)
        self.assertEqual(self.r.players, {})
        state = R.header(R.STATE, 0, R.BROADCAST) + b"x" * 40
        self.assertEqual(self.r.handle(state, ("9.9.9.9", 1)), [], "unknown senders are ignored")
        self.assertEqual(self.r.handle(b"junk", a), [])

    def test_auth_without_challenge_or_replayed(self):
        a = ("1.1.1.1", 5000)
        self.assertEqual(self.r.handle(auth(b"0" * 16), a), [])
        out = self.r.handle(hello("x"), a)
        nonce = out[0][0][7:]
        self.r.handle(auth(nonce), a)
        b = ("6.6.6.6", 1)
        self.assertEqual(self.r.handle(auth(nonce), b), [], "a captured Auth is useless from elsewhere")

    def test_challenge_is_not_an_amplifier(self):
        h = hello("someone")
        out = self.r.handle(h, ("3.3.3.3", 1))
        self.assertLessEqual(len(out[0][0]), len(h) + 16)

    def test_version_mismatch(self):
        out = self.r.handle(hello("old", version=2), ("1.1.1.1", 1))
        self.assertEqual(out[0][0][4], R.REJECT)
        self.assertIn(b"version", out[0][0])

    def test_routing_and_sender_stamping(self):
        h, g1, g2 = ("1.1.1.1", 1), ("2.2.2.2", 2), ("3.3.3.3", 3)
        self.join("Host", h); self.join("G1", g1); self.join("G2", g2)
        state = R.header(R.STATE, 99, R.BROADCAST) + b"s" * 40   # forged sender 99
        out = self.r.handle(state, g1)
        self.assertEqual(sorted(a for _, a in out), sorted([h, g2]))
        self.assertTrue(all(p[5] == 2 for p, _ in out), "sender stamped as G1's real id")

        world = R.header(R.WORLD, 0, R.BROADCAST) + b"w" * 100
        self.assertEqual(sorted(a for _, a in self.r.handle(world, h)), sorted([g1, g2]))
        self.assertEqual(sorted(a for _, a in self.r.handle(world, g1)), sorted([h, g2]),
                         "any game can run its own area and share it")

        hit_to_host = R.header(R.HIT, 0, 1) + b"h" * 12
        self.assertEqual([a for _, a in self.r.handle(hit_to_host, g2)], [h], "hit goes to the owner named in to")
        hit_to_g2 = R.header(R.HIT, 0, 3) + b"h" * 12
        out = self.r.handle(hit_to_g2, g1)
        self.assertEqual([a for _, a in out], [g2], "guest-owned NPCs can be hit too")
        self.assertEqual(out[0][0][5], 2, "stamped with the shooter")
        self.assertEqual(self.r.handle(R.header(R.HIT, 0, 1) + b"h" * 12, h), [], "not to yourself")
        self.assertEqual(self.r.handle(R.header(R.HIT, 0, 77) + b"h" * 12, h), [], "unknown target dropped")

        action = R.header(R.ACTION, 0, 1) + b"a" * 7
        self.assertEqual([a for _, a in self.r.handle(action, g1)], [h], "actions go to the owner named in to")
        notice_one = R.header(R.NOTICE, 0, 2) + b"\x00\x02\x00hi"
        self.assertEqual([a for _, a in self.r.handle(notice_one, h)], [g1], "a notice for one player")
        notice_all = R.header(R.NOTICE, 0, R.BROADCAST) + b"\x00\x02\x00hi"
        self.assertEqual(sorted(a for _, a in self.r.handle(notice_all, h)), sorted([g1, g2]), "news for everyone else")
        objectives = R.header(R.OBJECTIVES, 0, R.BROADCAST) + bytes((0,))
        self.assertEqual(sorted(a for _, a in self.r.handle(objectives, h)), sorted([g1, g2]), "objectives to everyone else")

    def test_party_goes_to_everyone_else(self):
        h, g1, g2 = ("1.1.1.1", 1), ("2.2.2.2", 2), ("3.3.3.3", 3)
        self.join("Host", h); self.join("G1", g1); self.join("G2", g2)
        party = R.header(R.PARTY, 0, R.BROADCAST) + bytes((1,)) + b"\x07\x00\x00\x00" + bytes((0,)) + b"\x00\x00\x00\x00"
        out = self.r.handle(party, h)
        self.assertEqual(sorted(a for _, a in out), sorted([g1, g2]))
        self.assertTrue(all(p[5] == 1 for p, _ in out))

    def test_full_room(self):
        for i in range(4):
            self.join(f"P{i}", (f"10.0.0.{i}", 1))
        out = self.join("Fifth", ("10.0.0.9", 1))
        self.assertEqual(out[0][0][4], R.REJECT)

    def test_host_leaves_preferred_guest_takes_over(self):
        h, g1, g2 = ("1.1.1.1", 1), ("2.2.2.2", 2), ("3.3.3.3", 3)
        self.join("Host", h); self.join("G1", g1); self.join("Alice", g2, prefer_host=True)
        out = self.r.handle(R.header(R.BYE, 0, 0), h)
        r = roster(out[0][0])
        self.assertEqual(r, [(2, R.GUEST, "G1"), (3, R.HOST, "Alice")])
        self.assertEqual(sorted(a for _, a in out), sorted([g1, g2]))

    def test_host_leaves_oldest_guest_takes_over(self):
        h, g1, g2 = ("1.1.1.1", 1), ("2.2.2.2", 2), ("3.3.3.3", 3)
        self.join("Host", h); self.join("G1", g1); self.join("G2", g2)
        self.clock.t += 5
        self.r.handle(R.header(R.STATE, 0, R.BROADCAST) + b"s", g1)
        self.r.handle(R.header(R.STATE, 0, R.BROADCAST) + b"s", g2)
        self.clock.t += 11       # host silent for 16 s
        out = self.r.expire()
        self.assertEqual(roster(out[0][0])[0], (2, R.HOST, "G1"))

    def test_lost_welcome_is_resent(self):
        a = ("1.1.1.1", 1)
        self.join("Alice", a)
        out = self.r.handle(hello("Alice"), a)
        self.assertEqual(out[0][0][4], R.WELCOME)

    def test_repeat_hello_same_nonce(self):
        a = ("1.1.1.1", 1)
        n1 = self.r.handle(hello("A"), a)[0][0][7:]
        self.clock.t += 2
        n2 = self.r.handle(hello("A"), a)[0][0][7:]
        self.assertEqual(n1, n2, "a repeated Hello gets the same challenge")
        self.assertEqual(self.welcome_of(self.r.handle(auth(n1), a), a), (1, 1), "the first challenge's answer is accepted")
        b = ("2.2.2.2", 2)
        m1 = self.r.handle(hello("B"), b)[0][0][7:]
        self.clock.t += 11
        m2 = self.r.handle(hello("B"), b)[0][0][7:]
        self.assertNotEqual(m1, m2, "after the challenge expired: a new one")

    def test_keepalive_hellos_keep_a_silent_player(self):
        a, b = ("1.1.1.1", 1), ("2.2.2.2", 2)
        self.join("A", a); self.join("B", b)
        state = R.header(R.STATE, 0, R.BROADCAST) + b"s" * 40
        for _ in range(30):   # A's game is paused: its link sends only Hellos, once a second
            self.clock.t += 1
            self.assertEqual(self.r.handle(hello("A"), a)[0][0][4], R.WELCOME)
            self.r.handle(state, b)
            self.assertEqual(self.r.expire(), [])
        self.assertEqual(len(self.r.players), 2)
        self.clock.t += 16
        self.r.handle(state, b)
        out = self.r.expire()
        self.assertEqual(roster(out[0][0]), [(2, R.HOST, "B")], "16 s of silence: A dropped, B told")

    def drop_host_by_timeout(self, b):
        state = R.header(R.STATE, 0, R.BROADCAST) + b"s" * 40
        self.clock.t += 5; self.r.handle(state, b)
        self.clock.t += 11; self.r.expire()   # the host silent 16 s: dropped, b stands in

    def test_prefer_host_gets_role_back_on_rejoin(self):
        a, b = ("1.1.1.1", 1), ("2.2.2.2", 2)
        self.join("Host", a, prefer_host=True); self.join("Friend", b)
        self.drop_host_by_timeout(b)
        self.assertEqual(self.r.host().name, "Friend")
        back = ("1.1.1.1", 3)   # same machine, a new socket
        out = self.join("Host", back, prefer_host=True)
        self.assertEqual(self.welcome_of(out, back), (1, 1), "the host gets its role back")
        r = roster(next(p for p, to in out if to == b and p[4] == R.ROSTER))
        self.assertEqual(r, [(1, R.HOST, "Host"), (2, R.GUEST, "Friend")])

    def test_nat_rebind_replaces_the_old_seat_no_ghost(self):
        a, b = ("1.1.1.1", 1), ("2.2.2.2", 2)
        self.join("Host", a); self.join("Friend", b)
        state = R.header(R.STATE, 0, R.BROADCAST) + b"s" * 40
        self.r.handle(state, a)   # the host was heard just now
        moved = ("1.1.1.1", 9)    # its NAT gave it a new port: the server challenges the "new" address
        self.assertEqual(self.join("Host", moved), [], "held off while the old seat was heard under 2 s ago")
        self.assertEqual(len(self.r.players), 2, "no ghost copy in the room")
        self.clock.t += 2.5       # the old port is silent now
        out = self.join("Host", moved)
        self.assertEqual(self.welcome_of(out, moved), (1, 1), "same id, still the host")
        r = roster(next(p for p, to in out if to == b and p[4] == R.ROSTER))
        self.assertEqual(r, [(1, R.HOST, "Host"), (2, R.GUEST, "Friend")])

    def test_same_name_on_one_network_still_gets_in(self):
        a, b = ("127.0.0.1", 1), ("127.0.0.1", 2)   # a Playit tunnel: everyone comes from loopback
        state = R.header(R.STATE, 0, R.BROADCAST) + b"s" * 40
        self.join("User", a)
        self.assertEqual(self.join("User", b), [], "first held off")
        for _ in range(3):   # the first User keeps playing; the second retries once a second
            self.clock.t += 1
            self.r.handle(state, a)
            self.assertEqual(self.join("User", b), [], "still held off")
        self.clock.t += 1
        self.r.handle(state, a)
        out = self.join("User", b)
        self.assertEqual(self.welcome_of(out, b), (2, 1), "a different player after the wait")
        self.assertEqual(len(self.r.players), 2)

    def test_prefer_host_is_a_guest_on_a_first_join(self):
        self.join("Host", ("1.1.1.1", 1))
        c = ("3.3.3.3", 3)
        self.assertEqual(self.welcome_of(self.join("Newcomer", c, prefer_host=True), c), (2, 1), "someone else's room: a guest")

    def test_prefer_host_does_not_take_from_a_preferring_stand_in_or_late(self):
        a, b = ("1.1.1.1", 1), ("2.2.2.2", 2)
        self.join("Host", a, prefer_host=True); self.join("Alice", b, prefer_host=True)
        self.drop_host_by_timeout(b)
        self.assertEqual(self.welcome_of(self.join("Host", a, prefer_host=True), a), (1, 2), "a stand-in who prefers hosting too keeps it")
        self.r = R.Relay("pw", clock=self.clock, log=lambda m: None)
        self.join("Host", a, prefer_host=True); self.join("Friend", b)
        self.drop_host_by_timeout(b)
        self.clock.t += 121
        self.r.handle(R.header(R.STATE, 0, R.BROADCAST) + b"s" * 40, b); self.r.expire()
        self.assertEqual(self.welcome_of(self.join("Host", a, prefer_host=True), a), (1, 2), "two minutes later: the stand-in keeps it")

    def test_status_file(self):
        import json, os, tempfile
        path = os.path.join(tempfile.mkdtemp(), "status.json")
        R.write_status(path, self.r, 123.0, 456.0)
        st = json.load(open(path))
        self.assertEqual((st["players"], st["names"], st["empty_since"], st["updated"]), (0, [], 123.0, 456.0))
        self.join("Arthur", ("10.0.0.2", 5000))
        R.write_status(path, self.r, None, 457.0)
        st = json.load(open(path))
        self.assertEqual((st["players"], st["names"], st["empty_since"]), (1, ["Arthur"], None))

    def test_ids_reused_after_leaving(self):
        a, b = ("1.1.1.1", 1), ("2.2.2.2", 2)
        self.join("A", a); self.join("B", b)
        self.r.handle(R.header(R.BYE, 0, 0), a)
        out = self.join("C", ("3.3.3.3", 3))
        self.assertEqual(self.welcome_of(out, ("3.3.3.3", 3))[0], 1)

    def test_spoofed_hello_flood_is_bounded(self):
        for i in range(2000):
            self.r.handle(hello(f"x{i}"), (f"10.{i // 250}.{i % 250}.1", 5000 + i))
        self.assertLessEqual(len(self.r.pending), R.MAX_PENDING)
        self.clock.t += 60
        self.r.expire()
        self.assertEqual(len(self.r.pending), 0, "expired logins go")
        self.assertEqual(len(self.r.hello_times), 0, "old rate-limit entries go")
        h = ("1.1.1.1", 1)
        self.join("Host", h)
        self.assertTrue(any(p.name == "Host" for p in self.r.players.values()), "real players still get in")

    def test_browser_query_answered_only_when_padded(self):
        self.join("Host", ("1.1.1.1", 1))
        self.assertEqual(self.r.handle(R.QUERY + bytes(20), ("9.9.9.9", 5)), [], "short query: no answer (amplification)")
        q = R.QUERY + bytes(R.QUERY_SIZE - 4)
        [(ans, to)] = self.r.handle(q, ("9.9.9.9", 5))
        self.assertEqual(to, ("9.9.9.9", 5))
        self.assertLessEqual(len(ans), len(q), "answer never bigger than the question")
        version, players, most = struct.unpack_from("<iBB", ans, 4)
        name, _ = R.read_string(ans, 10)
        self.assertEqual((ans[:4], version, players, most, name), (R.ANSWER, R.VERSION, 1, 4, "RDR2 Co-op server"))

    def test_hello_flood_is_rate_limited(self):
        outs = [self.r.handle(hello("spam"), ("4.4.4.4", p)) for p in range(30)]
        self.assertEqual(sum(1 for o in outs if o), 20)


class AnnounceTest(unittest.TestCase):
    """announce() against a local HTTP server: the body, and the key header only when given."""

    def post(self, key=None):
        import http.server, threading
        got = {}

        class Handler(http.server.BaseHTTPRequestHandler):
            def do_POST(self):
                got["path"] = self.path
                got["key"] = self.headers.get("X-Announce-Key")
                got["body"] = self.rfile.read(int(self.headers["Content-Length"]))
                self.send_response(200)
                self.end_headers()
                self.wfile.write(b"{}")

            def log_message(self, *a):
                pass

        srv = http.server.HTTPServer(("127.0.0.1", 0), Handler)
        threading.Thread(target=srv.handle_request, daemon=True).start()
        err = R.announce(f"http://127.0.0.1:{srv.server_port}", "/v1/announce", {"port": 27461}, key)
        srv.server_close()
        self.assertIsNone(err)
        return got

    def test_announce_sends_the_key_only_when_given(self):
        import json
        got = self.post("sekrit")
        self.assertEqual((got["path"], got["key"]), ("/v1/announce", "sekrit"))
        self.assertEqual(json.loads(got["body"]), {"port": 27461})
        self.assertIsNone(self.post()["key"])


def hello_fw(name, features=R.FEATURE_FREE_WORLD, build=b"b"):
    """A Hello as a build that can play a free world sends it (the features byte after the build)."""
    return hello(name) + R.short_string(build) + bytes((features,))


class FreeWorldTest(unittest.TestCase):
    """--free-world: no host, older builds refused (only there), the server's clock (FreeWorld.cs is the twin)."""

    def setUp(self):
        self.clock = Clock()
        self.lines = []
        self.r = R.Relay("pw", clock=self.clock, log=self.lines.append, free_world=True)

    def join(self, name, addr, features=R.FEATURE_FREE_WORLD, prefer_host=False):
        out = self.r.handle(hello_fw(name, features) if not prefer_host else
                            hello(name, True) + R.short_string(b"b") + bytes((features,)), addr)
        if out[0][0][4] != R.CHALLENGE:
            return out
        return self.r.handle(auth(out[0][0][7:]), addr)

    def test_nobody_hosts_and_welcome_says_free_world(self):
        a, b = ("1.1.1.1", 5000), ("2.2.2.2", 5000)
        out = self.join("Al", a, prefer_host=True)
        w = next(p for p, to in out if to == a and p[4] == R.WELCOME)
        self.assertEqual(struct.unpack_from("<iBBB", w, 7), (R.VERSION, 1, 0, R.MODE_FREE_WORLD))
        out = self.join("Bo", b)
        self.assertEqual(roster(next(p for p, to in out if to == a and p[4] == R.ROSTER)), [(1, R.GUEST, "Al"), (2, R.GUEST, "Bo")])
        out = self.r.handle(R.header(R.BYE, 0, 0), a)
        self.assertEqual(roster(out[0][0]), [(2, R.GUEST, "Bo")], "nobody is promoted")
        self.assertTrue(any("a player in the free world" in l for l in self.lines))

    def test_older_builds_are_refused_here_only(self):
        a = ("1.1.1.1", 5000)
        for old in (hello("Old"), hello("Old") + R.short_string(b"b"), hello_fw("Old", 0)):
            out = self.r.handle(old, a)
            self.assertEqual(out[0][0][4], R.REJECT)
            self.assertEqual(R.read_string(out[0][0], 7)[0], R.FREE_WORLD_REFUSAL)
        self.assertLessEqual(len(R.FREE_WORLD_REFUSAL), R.MAX_NAME, "the whole reason fits a Reject")
        story = R.Relay("pw", clock=self.clock, log=lambda m: None)
        self.assertEqual(story.handle(hello("Old"), a)[0][0][4], R.CHALLENGE, "a story co-op room still lets them in")

    def test_clock_at_join_and_every_10_s(self):
        a = ("1.1.1.1", 5000)
        self.r.set_clock(6 * 3600)
        out = self.join("Al", a)
        clocks = [p for p, to in out if to == a and p[4] == R.FREE_WORLD and p[7] == R.FW_CLOCK]
        self.assertEqual(len(clocks), 1)
        self.assertEqual((clocks[0][5], clocks[0][7]), (0, R.FW_CLOCK))
        self.assertEqual(struct.unpack_from("<I", clocks[0], 8)[0], 6 * 3600)
        self.clock.t += 9.5
        self.assertEqual([p for p, _ in self.r.expire() if p[4] == R.FREE_WORLD and p[7] == R.FW_CLOCK], [])
        self.clock.t += 1
        ticks = [p for p, _ in self.r.expire() if p[4] == R.FREE_WORLD and p[7] == R.FW_CLOCK]
        self.assertEqual(len(ticks), 1)
        self.assertEqual(struct.unpack_from("<I", ticks[0], 8)[0], 6 * 3600 + 315, "at the game's rate")

    def test_clock_rules_match_the_twin(self):
        self.assertEqual(R.clock_at(9 * 3600, 120), 10 * 3600)
        self.assertEqual(R.clock_at(23 * 3600, 240), 3600)
        self.assertEqual(R.clock_at(0, 48 * 60), 0)
        self.assertEqual(R.clock_at(100, -5), 100)
        self.assertEqual(R.parse_clock("06:30"), 6 * 3600 + 1800)
        self.assertEqual(R.parse_clock("23:59:59"), 86399)
        for bad in ("24:00", "noon", "", "1:2:3:4", None):
            self.assertEqual(R.parse_clock(bad), -1)

    def test_story_rooms_unchanged(self):
        r = R.Relay("pw", clock=self.clock, log=lambda m: None)
        a, b = ("1.1.1.1", 5000), ("2.2.2.2", 5000)
        out = r.handle(hello_fw("Al"), a)   # a new build in a story co-op room
        out = r.handle(auth(out[0][0][7:]), a)
        w = next(p for p, to in out if to == a and p[4] == R.WELCOME)
        self.assertEqual(len(w), 13, "Welcome byte for byte as before")
        self.assertEqual(struct.unpack_from("<iBB", w, 7), (R.VERSION, 1, 1))
        self.assertFalse(any(p[4] == R.FREE_WORLD for p, _ in out))
        out = r.handle(hello("Bo"), b)
        r.handle(auth(out[0][0][7:]), b)
        self.assertEqual(r.handle(R.header(R.FREE_WORLD, 0, 0) + bytes((R.FW_CLOCK, 0, 0, 0, 0)), b), [], "dropped")
        self.clock.t += 30
        self.assertFalse(any(p[4] == R.FREE_WORLD for p, _ in r.expire()))


class E:
    """An entry for a Report (Rec-like)."""

    def __init__(self, eid, x, kind=R.HUMAN, flags=0, y=0.0):
        self.id, self.kind, self.flags, self.model, self.pos, self.heading = eid, kind, flags, 0xABCD1234, (float(x), float(y), 0.0), 90.0


def report(*es):
    return R.fw_entries(R.FW_REPORT, list(es))


def kinds(sends, to, kind):
    return [b for t, b in sends if t == to and b[0] == kind]


def offer_ids(body):
    return [struct.unpack_from("<HB", body, 2 + 3 * i) for i in range(body[1])]


def P(x, y=0.0):
    return (float(x), float(y), 0.0)


class FreeWorldRulesTest(unittest.TestCase):
    """The record's rules: the same cases as tests/NetTests.cs (FreeWorldHandover ... FreeWorldIdBlocks)."""

    def test_handover(self):
        d = lambda owner_x, seats, handed=-1000, now=0, here=True: R.decide(P(0), here, P(owner_x), [(i, P(x), a) for i, x, a in seats], handed, now)
        self.assertEqual(d(140, [(2, 10, False)]), ("stay", 0), "the owner within 150 m keeps it")
        self.assertEqual(d(160, [(2, -125, False)]), ("stay", 0), "a taker past 120 m doesn't")
        self.assertEqual(d(160, [(2, 119, False)]), ("offer", 2))
        self.assertEqual(d(155, [(2, 119, False)]), ("stay", 0), "not 40 m nearer")
        self.assertEqual(d(160, [(2, 10, True)]), ("stay", 0), "an away player takes nothing")
        self.assertEqual(d(300, [(2, -15, False)]), ("offer", 2), "315 m from the owner: linked")
        self.assertEqual(d(300, [(2, -30, False)]), ("stay", 0), "330 m: not linked")
        self.assertEqual(d(200, [(2, 10, False)], handed=0, now=14), ("stay", 0), "the cooldown")
        self.assertEqual(d(200, [(2, 10, False)], handed=0, now=15), ("offer", 2))
        self.assertEqual(d(200, [(3, 50, False), (2, -50, False), (4, 20, False)]), ("offer", 4), "the nearest")
        self.assertEqual(d(200, [(3, 50, False), (2, -50, False)]), ("offer", 2), "a tie: the lowest id")
        self.assertEqual(d(500, []), ("stay", 0))
        self.assertEqual(d(10, [(2, 100, False)], handed=0, now=1, here=False), ("offer", 2), "owner gone: no cooldown, no margin")
        self.assertEqual(d(10, [(2, 130, False)], handed=0, now=1, here=False), ("orphan", 0))
        self.assertEqual(d(-300, [(2, 100, False)], handed=0, now=1, here=False), ("orphan", 0), "not linked to the owner's last spot")

    def test_lasting_and_rank(self):
        self.assertTrue(R.lasts(R.HUMAN, R.DEAD) and R.lasts(R.ANIMAL, R.DEAD) and R.lasts(R.HORSE, 0) and R.lasts(R.VEHICLE, 0))
        self.assertFalse(R.lasts(R.HUMAN, 0) or R.lasts(R.HORSE, R.RIDDEN) or R.lasts(R.VEHICLE, R.MISSION) or R.lasts(R.HUMAN, R.DEAD | R.MISSION))
        self.assertEqual((R.keep_s(R.HUMAN, R.DEAD), R.keep_s(R.HORSE, 0), R.keep_s(R.VEHICLE, R.DEAD)), (1200, 3600, 6 * 3600))
        seats = [(1, False, False, 50), (2, False, False, 10), (3, False, True, 90), (4, True, False, 0), (5, False, False, 10)]
        self.assertEqual(R.spawn_order(seats), [3, 2, 5, 1, 4], "mission, settled longest, lowest id, away last")

    def test_id_blocks(self):
        b, none = R.IdBlocks(), (lambda i: False)
        self.assertEqual([b.lease(1, 0, none), b.lease(1, 0, none), b.lease(2, 0, none)], [1, 2, 3])
        self.assertTrue(b.held_by_other(300, 2) and not b.held_by_other(300, 1) and not b.held_by_other(5000, 2))
        b.lease(1, 1, none)
        b.lease(1, 2, none)
        self.assertTrue(b.held_by_other(512, 2) and not b.held_by_other(256, 2), "a fourth block retires the oldest")
        b.touch(260, 100)
        self.assertNotEqual(b.lease(2, 300, none), 1, "used in the last 5 min")
        b.retire_all(2, 400)
        self.assertFalse(b.held_by_other(768, 1))
        fresh = R.IdBlocks()
        for i in range(255):
            fresh.lease(1 + i % 200, 0, none)
        self.assertEqual(fresh.lease(1, 1, none), -1, "all in use")
        for i in range(1, 201):
            fresh.retire_all(i, 0)
        self.assertEqual(fresh.lease(1, 100, none), -1, "quiet for 5 min first")
        self.assertEqual(fresh.lease(1, 1000, lambda x: x in (1, 2)), 3, "then back, not those a record still uses")

    def test_wire(self):
        e = R.read_entries(report(E(300, 1.5, R.HORSE, R.DEAD)), R.FW_REPORT)
        self.assertEqual((e[0].id, e[0].kind, e[0].flags, e[0].model, e[0].pos, e[0].heading), (300, R.HORSE, R.DEAD, 0xABCD1234, (1.5, 0.0, 0.0), 90.0))
        bad = bytearray(report(E(300, 1), E(301, 2)))
        bad[2 + 24 + 2] = 9   # a kind this build doesn't know
        self.assertEqual([x.id for x in R.read_entries(bytes(bad), R.FW_REPORT)], [300])
        self.assertIsNone(R.read_entries(report(E(300, 1))[:-1], R.FW_REPORT))
        self.assertEqual(R.read_id_list(R.fw_id_list(R.FW_TOOK, [5, 600]), R.FW_TOOK), [5, 600])
        self.assertEqual(R.read_gone(bytes((R.FW_GONE, 2)) + struct.pack("<HBHB", 7, R.CULLED, 8, 9)), [(7, R.CULLED)], "a later build's reason left out")


class FreeWorldRecordTest(unittest.TestCase):
    """The record and referee: the same cases as tests/NetTests.cs (FreeWorldRecord*)."""

    def two(self):
        w = R.WorldRecord()
        w.join(1, 0)
        w.join(2, 0)
        return w

    def test_handover(self):
        w, t = self.two(), 0
        w.on_state(1, P(0), 0, t)
        w.on_state(2, P(30), 0, t)
        w.on_message(1, report(E(300, 10), E(301, 15)), t)
        self.assertEqual(w.recs[300].owner, 1)
        w.on_message(2, report(E(310, 40)), t)
        self.assertNotIn(310, w.recs, "another game's id isn't believed")
        w.on_message(2, report(E(300, 99)), t)
        self.assertEqual(w.recs[300].pos[0], 10, "someone else's entity can't be moved")
        t += 1
        self.assertEqual(kinds(w.tick(t), 2, R.FW_OFFER), [])
        t += 1
        w.on_state(1, P(-200), 0, t)
        w.on_state(2, P(30), 0, t)
        w.on_message(1, report(E(300, 10), E(301, 15)), t)
        offers = kinds(w.tick(t), 2, R.FW_OFFER)
        self.assertEqual(len(offers), 2)
        self.assertEqual(offer_ids(offers[0])[0][1], 1, "from player 1")
        self.assertEqual(kinds(w.tick(t + 1), 2, R.FW_OFFER), [], "no second offer while one waits")
        t += 1
        s = w.on_message(2, R.fw_id_list(R.FW_TOOK, [300]), t)
        owner = kinds(s, R.BROADCAST, R.FW_OWNER)
        self.assertEqual(struct.unpack_from("<HBB", owner[0], 2), (300, 2, 1))
        w.on_message(2, R.fw_id_list(R.FW_REFUSE, [301]), t)
        self.assertEqual((w.recs[301].owner, w.recs[301].offer_to), (1, 0), "refused: stays")
        # The owner leaves: the nearest player gets its entities; nobody near: the body kept, the living forgotten.
        w.on_state(2, P(40), 0, t)
        w.on_message(1, report(E(301, 15), E(302, 900, R.HUMAN, R.DEAD), E(303, 900)), t)
        s = w.leave(1, t)
        self.assertEqual(len(kinds(s, 2, R.FW_OFFER)), 1, "left: offered to the player near it")
        self.assertEqual((w.recs[302].owner, 303 in w.recs), (0, False))
        # Eight offers a second, at most.
        m, t = self.two(), 0
        m.on_state(1, P(0), 0, t)
        m.on_state(2, P(5), 0, t)
        many = [E(300 + i, i) for i in range(12)]
        m.on_message(1, report(*many), t)
        t += 1
        m.on_state(1, P(200), 0, t)
        m.on_message(1, report(*many), t)
        self.assertEqual(len(kinds(m.tick(t), 2, R.FW_OFFER)), R.MAX_OFFERS_PER_PLAYER)
        self.assertEqual(len(kinds(m.tick(t + 1), 2, R.FW_OFFER)), 4)

    def test_lasting_restore_claim(self):
        w, t = self.two(), 0
        w.on_state(1, P(0), 0, t)
        w.on_state(2, P(5000), 0, t)
        w.on_message(1, report(E(300, 10, R.HUMAN, R.DEAD), E(301, 20, R.HORSE), E(302, 30), E(303, 40, R.VEHICLE),
                               E(304, 50, R.HUMAN, R.MISSION | R.DEAD)), t)
        w.on_message(1, bytes((R.FW_GONE, 3)) + struct.pack("<HBHBHB", 300, R.CULLED, 302, R.CULLED, 303, R.DESTROYED), t)
        self.assertEqual((w.recs[300].owner, 302 in w.recs, 303 in w.recs), (0, False, False))
        for i in range(1, 7):
            w.on_message(1, report(E(305, 60)), t + i)
            w.tick(t + i)
        self.assertEqual((w.recs[301].owner, 304 in w.recs), (0, False), "stale: the loose horse kept, the mission's body never")
        t += 6
        self.assertEqual(kinds(w.tick(t), 1, R.FW_RESTORE), [], "not before 30 s")
        t += 30
        w.on_state(1, P(500), 0, t)
        w.on_state(2, P(25), 0, t)
        w.on_message(1, report(E(305, 500)), t)
        restore = kinds(w.tick(t), 2, R.FW_RESTORE)
        self.assertEqual(sorted(e.id for e in R.read_entries(restore[0], R.FW_RESTORE)), [300, 301])
        w.on_message(2, R.fw_id_list(R.FW_TOOK, [300]), t)
        self.assertEqual(w.recs[300].owner, 2)
        t += R.RESTORE_TTL_S
        w.on_message(2, report(E(300, 10, R.HUMAN, R.DEAD)), t)
        w.on_message(1, report(E(305, 500)), t)
        w.tick(t)
        self.assertEqual((w.recs[301].owner, w.recs[301].offer_to), (0, 0), "an unanswered restore lapses")
        self.assertEqual(kinds(w.tick(t + 1), 2, R.FW_RESTORE), [])
        w.on_state(2, P(25), 0, t + 31)
        self.assertEqual(len(kinds(w.tick(t + 31), 2, R.FW_RESTORE)), 1, "tried again after 30 s")
        w.on_message(1, report(E(301, 20, R.HORSE), E(305, 500)), t + 31)
        self.assertEqual((w.recs[301].owner, w.recs[301].offer_to), (1, 0), "its old owner had it all along")
        s = w.on_message(2, R.fw_id_list(R.FW_CLAIM, [301]), t + 32)
        self.assertEqual((w.recs[301].owner, len(kinds(s, R.BROADCAST, R.FW_OWNER))), (2, 1), "a claim is committed at once")
        w.leave(2, t + 40)
        w.leave(1, t + 40)
        w.tick(t + 40 + R.BODY_S + 1)
        self.assertEqual((300 in w.recs, 301 in w.recs), (False, True), "a body goes after 20 min, a horse lasts longer")

    def test_rank_ids_and_file(self):
        w = R.WorldRecord()
        self.assertEqual(len(kinds(w.join(1, 0), 1, R.FW_IDS)), 2)
        w.join(2, 0)
        w.on_state(1, P(0), 0, 0)
        w.on_state(2, P(10), R.SF_IN_MISSION, 0)
        rank = kinds(w.tick(1), R.BROADCAST, R.FW_RANK)
        self.assertEqual(rank, [bytes((R.FW_RANK, 2, 2, 1))])
        self.assertEqual(kinds(w.tick(2), R.BROADCAST, R.FW_RANK), [], "not again while the same ...")
        self.assertEqual(len(kinds(w.tick(6), R.BROADCAST, R.FW_RANK)), 1, "... except every 5 s")
        need = kinds(w.on_message(1, bytes((R.FW_NEED_IDS,)), 7), 1, R.FW_IDS)
        first, count = struct.unpack_from("<HH", need[0], 1)
        self.assertTrue(count == 256 and first % 256 == 0 and first >= 256)
        w.on_message(1, report(E(300, 1.5, R.HORSE), E(301, 2), E(302, -3.25, R.VEHICLE, R.DEAD)), 50)
        text = w.save(6 * 3600 + 5, 50)
        self.assertTrue(text.startswith(R.WORLD_FILE_HEADER) and "clock 21605" in text and "e 301 " not in text, text)
        back = R.WorldRecord()
        self.assertEqual(back.load(text + "e junk\ne 5 9 0 1 0 0 0 0 10\ne 6 1 0 1 nan 0 0 0 10\n", 1000), 6 * 3600 + 5)
        self.assertEqual(sorted(back.recs), [300, 302])
        self.assertEqual((back.recs[300].owner, back.recs[300].kind, back.recs[302].pos[0], back.recs[302].expires_at),
                         (0, R.HORSE, -3.25, 1000 + R.VEHICLE_S))
        self.assertEqual((R.WorldRecord().load("not a world file\nclock 5", 0), R.WorldRecord().load(None, 0)), (-1, -1))

    def test_same_file_as_the_twin(self):
        """A world file the C# server wrote reads back here (and the other way: the same format)."""
        cs = "rdr2coop-world 1\nclock 21605\ne 300 3 0 2882343476 1.50 0.00 0.00 90.0 3600\ne 302 4 1 2882343476 -3.25 0.00 0.00 90.0 21600\n"
        w = R.WorldRecord()
        self.assertEqual(w.load(cs, 0), 21605)
        self.assertEqual(w.save(21605, 0), cs)


class FreeWorldRelayRecordTest(unittest.TestCase):
    """Relay + record: ids at join, positions to the referee, offers routed, a leaver's things offered before the roster."""

    def setUp(self):
        self.clock = Clock()
        self.r = R.Relay("pw", clock=self.clock, log=lambda m: None, free_world=True)

    def join(self, name, addr):
        out = self.r.handle(hello_fw(name), addr)
        return self.r.handle(auth(out[0][0][7:]), addr)

    def state(self, x, addr):
        body = struct.pack("<IiBI3f", 1, 0, 0, 7, x, 0.0, 0.0) + bytes(40)
        return self.r.handle(R.header(R.STATE, 0, R.BROADCAST) + body, addr)

    def fw(self, body, addr):
        return self.r.handle(R.header(R.FREE_WORLD, 0, 0) + body, addr)

    @staticmethod
    def fw_to(out, addr, kind):
        return [p[7:] for p, to in out if to == addr and p[4] == R.FREE_WORLD and p[5] == 0 and p[7] == kind]

    def test_relay_runs_the_record(self):
        a, b = ("1.1.1.1", 5000), ("2.2.2.2", 5000)
        ids = self.fw_to(self.join("Al", a), a, R.FW_IDS)
        self.assertEqual(len(ids), 2, "two id blocks with the Welcome")
        first = struct.unpack_from("<H", ids[0], 1)[0]
        self.join("Bo", b)
        self.state(0, a)
        self.state(30, b)
        e1, e2 = first + 1, first + 2
        out = self.fw(report(E(e1, 10), E(e2, -190, R.HUMAN, R.DEAD)), a)
        self.assertFalse(any(to == b for _, to in out), "never forwarded")
        self.assertEqual(self.r.world.recs[e1].owner, 1)
        self.assertTrue(any(to == b and p[4] == R.STATE for p, to in self.state(-200, a)), "positions still forwarded")
        self.clock.t += 1
        self.fw(report(E(e1, 10), E(e2, -190, R.HUMAN, R.DEAD)), a)
        offers = self.fw_to(self.r.expire(), b, R.FW_OFFER)
        self.assertEqual([offer_ids(o)[0] for o in offers], [(e1, 1)])
        took = self.fw(R.fw_id_list(R.FW_TOOK, [e1]), b)
        self.assertEqual((len(self.fw_to(took, a, R.FW_OWNER)), len(self.fw_to(took, b, R.FW_OWNER)), self.r.world.recs[e1].owner), (1, 1, 2))
        self.state(5, a)
        bye = self.r.handle(R.header(R.BYE, 0, 0), b)
        kinds_to_a = [(p[4], p[7] if p[4] == R.FREE_WORLD else None) for p, to in bye if to == a]
        self.assertEqual(kinds_to_a, [(R.FREE_WORLD, R.FW_OFFER), (R.ROSTER, None)], "offered before the roster")
        # A rebind (new port): same id, still owns its body, more ids.
        a2 = ("1.1.1.1", 5009)
        self.clock.t += 3
        out = self.join("Al", a2)
        w = next(p for p, to in out if to == a2 and p[4] == R.WELCOME)
        self.assertEqual((w[11], self.r.world.recs[e2].owner, len(self.fw_to(out, a2, R.FW_IDS))), (1, 1, 2))
        text = self.r.save_world()
        self.assertIn(f"e {e2} ", text)
        back = R.Relay("pw", clock=self.clock, log=lambda m: None, free_world=True)
        back.load_world(text)
        self.assertEqual(back.world.recs[e2].owner, 0)
        self.assertLessEqual(abs(back.clock_seconds() - self.r.clock_seconds()), 1)
        story = R.Relay("pw", clock=self.clock, log=lambda m: None)
        self.assertIsNone(story.world)
        self.assertIsNone(story.save_world())


if __name__ == "__main__":
    unittest.main()
