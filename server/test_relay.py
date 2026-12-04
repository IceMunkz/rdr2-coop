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
        clocks = [p for p, to in out if to == a and p[4] == R.FREE_WORLD]
        self.assertEqual(len(clocks), 1)
        self.assertEqual((clocks[0][5], clocks[0][7]), (0, R.FW_CLOCK))
        self.assertEqual(struct.unpack_from("<I", clocks[0], 8)[0], 6 * 3600)
        self.clock.t += 9.5
        self.assertEqual([p for p, _ in self.r.expire() if p[4] == R.FREE_WORLD], [])
        self.clock.t += 1
        ticks = [p for p, _ in self.r.expire() if p[4] == R.FREE_WORLD]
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


if __name__ == "__main__":
    unittest.main()
