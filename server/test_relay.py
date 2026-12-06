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
        self.clock.t += 6        # host silent for 11 s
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
        self.clock.t += 11
        self.r.handle(state, b)
        out = self.r.expire()
        self.assertEqual(roster(out[0][0]), [(2, R.HOST, "B")], "11 s of silence: A dropped, B told")

    def drop_host_by_timeout(self, b):
        state = R.header(R.STATE, 0, R.BROADCAST) + b"s" * 40
        self.clock.t += 5; self.r.handle(state, b)
        self.clock.t += 6; self.r.expire()   # the host silent 11 s: dropped, b stands in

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


def npc(rid, x, flags=0, mount=0, vehicle=0):
    return (rid, flags, x, mount, vehicle)


def world_packet(seq, ents, vehs=(), trains=(), origin=(0.0, 0.0, 10.0)):
    """A World packet as the games write it (Protocol.cs): positions in 2 cm steps from the origin."""
    def steps(x, y=0.0, z=10.0):
        return (round((x - origin[0]) / 0.02), round((y - origin[1]) / 0.02), round((z - origin[2]) / 0.02))
    body = struct.pack("<IBB", seq, 0, 1) + struct.pack("<fff", *origin) + bytes((len(ents),))
    for rid, flags, x, mount, vehicle in ents:
        body += struct.pack("<HBIhhhHbbbBHIBBHbIBIB", rid, flags, 0x1234, *steps(x), 0, 0, 0, 0, 100, mount, 0, 0, 0, vehicle, -1, 0, 0, 0, 0)
    body += bytes((len(vehs),))
    for rid, x in vehs:
        body += struct.pack("<HIhhhhhhbbbBB", rid, 1, *steps(x), 0, 0, 0, 0, 0, 0, 0, 100)
    body += bytes((len(trains),))
    for rid, y in trains:
        body += struct.pack("<HIhhhhBB", rid, 7, *steps(0.0, y), 0, 0, 3)
    return R.header(R.WORLD, 0, R.BROADCAST) + body


def state_packet(x, flags=0):
    return R.header(R.STATE, 0, R.BROADCAST) + struct.pack("<IIBIfff", 1, 0, flags, 0, x, 0.0, 10.0) + bytes(60)


def world_ids(pkt):
    lay = R.WorldScope.layout(pkt)
    assert lay is not None, "a well-formed world packet"
    n, nv, veh_at, train_at = lay
    ents = {struct.unpack_from("<H", pkt, R.ENTITIES_AT + i * R.ENTITY_SIZE)[0] for i in range(n)}
    vehs = {struct.unpack_from("<H", pkt, veh_at + 1 + i * R.VEHICLE_SIZE)[0] for i in range(nv)}
    return ents | vehs, pkt[train_at]


class WorldRangeTest(unittest.TestCase):
    """The per-player range (WorldScope): the same cases as tests/WorldScopeTests.cs."""
    HOST, GUEST = 1, 2

    def scope(self, host_flags=0, guest_flags=0):
        s = R.WorldScope()
        s.on_state(self.HOST, state_packet(0, host_flags), 0)
        s.on_state(self.GUEST, state_packet(0, guest_flags), 0)
        return s

    def test_cuts_far_bystanders_only(self):
        s = self.scope()
        ents = [npc(10, 100), npc(11, 600), npc(12, 450), npc(13, 600, 2), npc(14, 600, 64), npc(15, 600, 128), npc(16, 600, 32),
                npc(20, 430), npc(21, 100, mount=20), npc(22, 100, vehicle=30)]
        pkt = world_packet(2, ents, vehs=[(30, 600), (31, 600), (32, 50)], trains=[(40, -600)])
        out = s.packet_for(self.GUEST, self.HOST, pkt, 0)
        ids, trains = world_ids(out)
        self.assertEqual(ids, {10, 13, 14, 15, 16, 20, 21, 22, 30, 32})
        self.assertEqual(trains, 1, "trains go whole")
        self.assertEqual(out[:25], pkt[:25], "same header, snapshot number, part and origin")
        i = pkt.index(struct.pack("<H", 10) + bytes((0,)))
        self.assertIn(pkt[i:i + R.ENTITY_SIZE], out, "kept records unchanged")

    def test_no_flicker_at_the_edge(self):
        s = self.scope()
        sent = lambda seq, x: 50 in world_ids(s.packet_for(self.GUEST, self.HOST, world_packet(seq, [npc(50, x), npc(51, 0)]), 0))[0]
        self.assertTrue(sent(1, 400))
        self.assertTrue(sent(2, 470), "shown: kept until the leave radius")
        self.assertFalse(sent(3, R.RANGE_LEAVE + 10))
        self.assertFalse(sent(4, 470), "not shown: needs the join radius again")
        self.assertTrue(sent(5, 420))

    def test_whole_when_unsure(self):
        pkt = world_packet(1, [npc(10, 600)])
        self.assertIs(R.WorldScope().packet_for(self.GUEST, self.HOST, pkt, 0), pkt, "no positions yet")
        for flags in (64, 4, 16, 32, 2):   # in a mission, a cutscene, a fade, down, dead
            self.assertIs(self.scope(guest_flags=flags).packet_for(self.GUEST, self.HOST, pkt, 0), pkt, flags)
        self.assertIs(self.scope(host_flags=4).packet_for(self.GUEST, self.HOST, pkt, 0), pkt, "the sender in a cutscene")
        s = self.scope()
        self.assertIsNot(s.packet_for(self.GUEST, self.HOST, pkt, R.RANGE_STALE_S - 0.5), pkt)
        self.assertIs(s.packet_for(self.GUEST, self.HOST, pkt, R.RANGE_STALE_S + 0.5), pkt, "stale state")
        s.forget(self.GUEST)
        self.assertIs(s.packet_for(self.GUEST, self.HOST, pkt, 0), pkt, "forgotten")
        junk = R.header(R.WORLD, 1, R.BROADCAST) + b"\x00\x00"
        self.assertIs(s.packet_for(self.GUEST, self.HOST, junk, 0), junk, "malformed: as it came")

    def test_an_emptied_part_still_goes(self):
        s = self.scope()
        out = s.packet_for(self.GUEST, self.HOST, world_packet(1, [npc(60, 1300)], origin=(1300.0, 0.0, 10.0)), 0)
        self.assertEqual(world_ids(out), (set(), 0), "the game waits for every part: an empty one is sent")

    def test_through_the_relay(self):
        clock = Clock()
        r = R.Relay("pw", clock=clock, log=lambda m: None)
        a, b = ("1.1.1.1", 5000), ("2.2.2.2", 5000)
        for name, addr in (("Host", a), ("Guest", b)):
            out = r.handle(hello(name), addr)
            r.handle(auth(out[0][0][7:]), addr)
        r.handle(state_packet(0), a)
        r.handle(state_packet(30), b)
        out = r.handle(world_packet(1, [npc(10, 100), npc(11, 600)]), a)
        self.assertEqual([to for _, to in out], [b])
        self.assertEqual(world_ids(out[0][0])[0], {10})
        self.assertEqual(out[0][0][5], 1, "the sender is stamped")
        off = R.Relay("pw", clock=clock, log=lambda m: None, world_range=False)
        self.assertIsNone(off.scope, "--no-world-range: everything whole")

    def test_report_once_a_minute(self):
        s = self.scope()
        s.packet_for(self.GUEST, self.HOST, world_packet(1, [npc(10, 100), npc(11, 600)]), 0)
        names = {1: "Host", 2: "Guest"}.get
        self.assertEqual(s.report(0, names), [])
        lines = s.report(R.RANGE_REPORT_S, names)
        self.assertEqual(len(lines), 1)
        self.assertIn("Host's NPCs and wagons to Guest: 1 of 2", lines[0])



def full_state(following, x=0.0):
    """A State packet laid out field by field as Protocol.WriteState writes it (0.9.0-beta.9: every field)."""
    return (R.header(R.STATE, 0, R.BROADCAST)
            + struct.pack("<IiBI", 1, 0, 0, 0) + struct.pack("<fff", x, 0.0, 10.0) + struct.pack("<f", 0.0)
            + struct.pack("<fff", 0, 0, 0) + struct.pack("<I", 0) + struct.pack("<fff", 0, 0, 0) + struct.pack("<f", 0.0)
            + struct.pack("<BHbI", following, 0, -1, 7)                                    # Following, VehicleId, Seat, Weapon
            + struct.pack("<HB", 0, 0) + struct.pack("<fff", 0, 0, 0) + struct.pack("<II", 0, 0)   # Pose, Shots, AimAt, Scenario, Carrying
            + bytes((0, 0, 0, 200, 0, 0)))                                                 # CarryKind, Wet, Dirt, Health, RidingWith, VehicleOwner


def look_packet(model, pieces=1, look_id=None):
    """An Appearance (look_id None) or EntityLook packet as the games write them (Protocol.WriteLook)."""
    body = struct.pack("<IB", model, pieces) + b"".join(struct.pack("<IIIIIBBB", 100 + i, 2, 3, 4, 5, 1, 0, 0) for i in range(pieces))
    if look_id is None:
        return R.header(R.APPEARANCE, 0, R.BROADCAST) + body
    return R.header(R.ENTITY_LOOK, 0, R.BROADCAST) + struct.pack("<H", look_id) + body


def stamped(pkt, sender):
    return pkt[:5] + bytes((sender,)) + pkt[6:]


def is_look(pkt):
    return pkt[4] in (R.APPEARANCE, R.ENTITY_LOOK)


def look_id(pkt):
    return struct.unpack_from("<H", pkt, 7)[0]


class ServerLooksTest(unittest.TestCase):
    """The kept looks (LookCache): the same cases as tests/ServerLooksTests.cs."""
    HOST, GUEST = 1, 2
    H, G, C = ("1.1.1.1", 5000), ("2.2.2.2", 5000), ("3.3.3.3", 5000)

    def setUp(self):
        self.clock = Clock()
        self.log = []
        self.r = R.Relay("pw", clock=self.clock, log=self.log.append)

    def join(self, r, name, addr):
        out = r.handle(hello(name), addr)
        return r.handle(auth(out[0][0][7:]), addr)

    def looks_to(self, out, addr):
        return [p for p, a in out if a == addr and is_look(p)]

    def keep_alive(self):
        self.r.handle(full_state(0), self.H)
        self.r.handle(full_state(self.HOST), self.G)   # the guest stays in the host's area

    def lines(self):
        return [m for m in self.log if m.startswith("server looks")]

    def test_following_offset(self):
        self.assertEqual(len(full_state(3)), 105, "as long as a real one (tests/ServerLooksTests.cs: Protocol.State is 105 bytes)")
        self.assertEqual(full_state(3)[R.STATE_FOLLOWING_AT], 3)
        self.assertEqual(state_packet(0)[R.STATE_FOLLOWING_AT], 0, "the world range tests' state: own area")

    def test_newcomer_and_follower(self):
        r, H, G = self.r, self.H, self.G
        self.join(r, "Host", H)
        r.handle(look_packet(0xAAAA, 3), H)
        r.handle(look_packet(0xBBBB, look_id=0), H)
        r.handle(look_packet(0x5555, look_id=5), H)
        r.handle(look_packet(0x6666, look_id=6), H)
        r.handle(look_packet(0x5556, look_id=5), H)   # NPC 5 changed clothes: the latest is kept

        out = self.join(r, "Guest", G)
        mine = [p for p, a in out if a == G]
        self.assertEqual([p[4] for p in mine], [R.WELCOME, R.ROSTER, R.APPEARANCE, R.ENTITY_LOOK], "Welcome and Roster first")
        self.assertEqual(mine[2], stamped(look_packet(0xAAAA, 3), self.HOST), "the host's look, byte for byte, sender stamped")
        self.assertEqual(mine[3], stamped(look_packet(0xBBBB, look_id=0), self.HOST), "and its horse tack")
        self.assertEqual(self.looks_to(out, H), [], "nothing of its own back to the host")

        out = r.handle(full_state(self.HOST), G)
        self.assertEqual([p[4] for p, a in out if a == H], [R.STATE], "the state still goes")
        replay = self.looks_to(out, G)
        self.assertEqual([look_id(p) for p in replay], [5, 6, 0], "the owner's looks, newest first")
        self.assertEqual(replay[0], stamped(look_packet(0x5556, look_id=5), self.HOST), "NPC 5's latest look")
        self.assertEqual(self.looks_to(r.handle(full_state(self.HOST), G), G), [], "same owner: nothing")
        self.assertEqual(self.looks_to(r.handle(full_state(0), G), G), [], "own area: nothing")
        self.assertEqual(len(self.looks_to(r.handle(full_state(self.HOST), G), G)), 3, "following again: again")
        self.assertEqual(self.looks_to(r.handle(full_state(self.GUEST), G), G), [])
        self.assertEqual(self.looks_to(r.handle(full_state(9), G), G), [], "a player with no looks: nothing")

        self.clock.t += 1
        r.expire()
        self.assertEqual(self.lines(), ["server looks: sent 8 cached looks to Guest (now in Host's area)"])
        r.handle(full_state(0), G)
        r.handle(full_state(self.HOST), G)
        self.clock.t += 1
        r.expire()
        self.assertEqual(len(self.lines()), 1, "rate-limited")
        self.clock.t += R.LOOKS_LOG_S - 1
        self.keep_alive()
        r.expire()
        self.assertEqual(self.lines()[1:], ["server looks: sent 3 cached looks to Guest (now in Host's area)"])

    def test_cap_and_pacing(self):
        c = R.LookCache()
        for i in range(R.LOOKS_PER_SENDER + 50):
            c.on_look(self.HOST, stamped(look_packet(0x7777, look_id=1000 + i), self.HOST))
        self.assertEqual(c.count_of(self.HOST), R.LOOKS_PER_SENDER, "capped, the oldest out")
        self.assertTrue(c.on_state(self.GUEST, full_state(self.HOST)))
        first = c.drain(self.GUEST, 0)
        self.assertEqual(len(first), R.LOOKS_PER_S)
        self.assertEqual(look_id(first[0]), 1000 + R.LOOKS_PER_SENDER + 49, "newest first")
        self.assertEqual(len(c.drain(self.GUEST, 0.5)), R.LOOKS_PER_S // 2, "half a second: half as many")
        total, seconds = len(first) + R.LOOKS_PER_S // 2, 0
        while self.GUEST in c.waiting() and seconds < 100:
            seconds += 1
            total += len(c.drain(self.GUEST, 0.5 + seconds))
        self.assertEqual(total, R.LOOKS_PER_SENDER)
        self.assertEqual(seconds, (R.LOOKS_PER_SENDER - R.LOOKS_PER_S * 3 // 2 + R.LOOKS_PER_S - 1) // R.LOOKS_PER_S)

    def test_big_replay_through_the_sweeps_and_forget(self):
        r, H, G = self.r, self.H, self.G
        self.join(r, "Host", H)
        self.join(r, "Guest", G)
        for i in range(R.LOOKS_PER_SENDER + 50):
            r.handle(look_packet(0x7777, look_id=1000 + i), H)
        out = r.handle(full_state(self.HOST), G)
        got = len(self.looks_to(out, G))
        self.assertEqual(got, R.LOOKS_PER_S, "the first second's worth with the state")
        for _ in range(20):
            self.clock.t += 1
            self.keep_alive()
            got += len(self.looks_to(r.expire(), G))
        self.assertEqual(got, R.LOOKS_PER_SENDER, "the rest with the once-a-second sweeps")

        r.handle(full_state(0), G)
        r.handle(full_state(self.HOST), G)   # a new replay under way
        r.handle(R.header(R.BYE, 0, 0), H)
        self.clock.t += 1
        self.assertEqual(self.looks_to(r.expire(), G), [], "the owner left: the rest is dropped")
        out = self.join(r, "Third", self.C)
        self.assertEqual(self.looks_to(out, self.C), [], "nothing kept of a player who left (even under the same id)")

    def test_switch_off(self):
        off = R.Relay("pw", clock=self.clock, log=lambda m: None, server_looks=False)
        self.assertIsNone(off.looks)
        self.join(off, "Host", self.H)
        off.handle(look_packet(0xAAAA), self.H)
        off.handle(look_packet(0x5555, look_id=5), self.H)
        out = self.join(off, "Guest", self.G)
        self.assertEqual([p[4] for p, a in out if a == self.G], [R.WELCOME, R.ROSTER], "--no-server-looks: as before")
        self.assertEqual(self.looks_to(off.handle(full_state(self.HOST), self.G), self.G), [])


if __name__ == "__main__":
    unittest.main()
