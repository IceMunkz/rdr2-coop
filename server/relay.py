#!/usr/bin/env python3
"""RDR2 co-op relay server.

Every game connects here; the host's game stays the only real world. The
server routes packets; the only game data it reads is each player's position
and whose area they show (State) and where the NPCs in a World packet are, to
send each player only the ones near them (WorldScope below; --no-world-range
turns that off). It keeps the latest look of each player and of each NPC and
horse the games describe (Appearance, EntityLook) and sends them again to a
player who joins and to a player who starts showing another player's area
(LookCache below; --no-server-looks turns that off):

  State  -> every other player
  World  -> every other player (each game runs the area around its own player;
            the clients decide whose NPCs to show), less the NPCs and wagons
            over 424 m from each recipient
  Hit    -> the player named in `to` (the game that owns the NPC that was hit,
            or the player whose character an NPC hit)
  Party  -> every other player (mission party invites and answers)
  Appearance -> every other player (a player's clothes); kept, and sent again
            to a newcomer
  Objectives -> every other player (where the host's story mission wants players to go)
  Action -> the player named in `to` (something done to their NPC, e.g. a hogtie)
  Notice -> one player (`to`) or everyone else (enRage news, nemesis lists)
  EntityLook -> every other player (an NPC's or horse's full look; id 0 is the
            sender's own horse); kept (256 per player), and sent again: the
            horse to a newcomer, all of a player's to whoever starts showing
            their area, at most 24 a second per player
  Roster -> sent by the server whenever someone joins or leaves

Joining: Hello(version, prefer_host, name) -> Challenge(nonce) -> Auth(HMAC-SHA256
of the nonce with the room password) -> Welcome(your id, host id). Roles are
automatic: whoever joins an empty-hosted room hosts (their game is the world),
everyone else is a guest; a guest who prefers hosting is promoted when the host
leaves, and a host who prefers hosting gets the role back from a stand-in who
doesn't when it rejoins within two minutes of being dropped (a dead link). A
known address's Hello is answered with its Welcome again (the keepalive while a
game is paused). The server stamps the sender id on every packet it forwards.

  python3 relay.py --password-file password.txt [--port 27460] [--bind 0.0.0.0]
                   [--name "Room name"] [--public --list-server URL]
                   [--no-world-range] [--no-server-looks]

--public lists the room in the in-game server browser's online list (it
re-announces every minute and drops off a few minutes after the relay stops).

Python 3.6+, no other dependencies; Linux, Windows or macOS. See README-SERVER.md.
"""
import argparse
import hashlib
import hmac
import json
import os
import signal
import socket
import struct
import sys
import threading
import time
import urllib.error
import urllib.request

MAGIC = b"RDCO"
VERSION = 14
MAX_PLAYERS = 4
TIMEOUT_S = 10.0
CHALLENGE_TTL_S = 10.0
LOST_HOST_S = 120.0    # a dropped host who prefers hosting gets the role back if it rejoins within this
MAX_PENDING = 256      # half-open logins held at once
BROADCAST = 255
MAX_PACKET = 1400
MAX_NAME = 32
# Server browser, home network: a game broadcasts a query (QUERY, padded so the
# answer is never bigger than the question: no use for amplification attacks)
# and servers answer ANSWER + protocol version, players, max players, room name.
QUERY, ANSWER, QUERY_SIZE = b"RDCQ", b"RDCA", 160
DEFAULT_LIST_SERVER = "https://rdr2coop-rooms.beese.workers.dev"   # the online room list (list-server/)

HELLO, CHALLENGE, AUTH, WELCOME, REJECT, STATE, BYE, WORLD, HIT, ROSTER, PARTY, APPEARANCE, OBJECTIVES, ACTION, NOTICE, ENTITY_LOOK = range(1, 17)
GUEST, HOST = 0, 1


def header(ptype, sender, to):
    return MAGIC + bytes((ptype, sender, to))


def short_string(b):
    b = b[:MAX_NAME]
    return bytes((len(b),)) + b


def read_string(data, pos):
    n = data[pos]
    s = data[pos + 1:pos + 1 + n]
    if len(s) != n:
        raise ValueError("truncated string")
    return s.decode("utf-8", "replace"), pos + 1 + n


class Player:
    def __init__(self, pid, addr, name, role, prefer_host, now):
        self.id, self.addr, self.name, self.role = pid, addr, name, role
        self.prefer_host = prefer_host
        self.last_heard = now


# Per-player range for World packets (the same rules as src/Net/WorldScope.cs; RedM's idea, OneSync's "focus
# zone"): each player gets only the NPCs and wagons within RANGE_RADIUS of their own player. Every part of a
# snapshot still goes out, with the same sequence, part numbers and origin, only with fewer records, so every
# game reads it like any world packet. Nothing is cut when the server can't be sure it's safe: either game in a
# story mission, a cutscene or a fade, the recipient down or dead, or a state older than RANGE_STALE_S. Hostile,
# blipped and protected NPCs and the owner's horse always go; a rider's horse and an occupant's wagon go with them;
# something shown already stays until RANGE_LEAVE. Trains always go whole.
RANGE_RADIUS, RANGE_LEAVE, RANGE_STALE_S, RANGE_REPORT_S = 424.0, 500.0, 3.0, 60.0
ENTITY_SIZE, VEHICLE_SIZE, TRAIN_SIZE = 40, 23, 16
POSITION_STEP = 0.02
# StateFlags Dead | InCutscene | ScreenFaded | Downed | InMission; EntityFlags Hostile | PlayerHorse | Blipped | Protected
SEND_ALL_STATE, ALWAYS_ENTITY = 2 | 4 | 16 | 32 | 64, 2 | 32 | 64 | 128
ENTITIES_AT = 26


class WorldScope:
    def __init__(self):
        self.players = {}   # id -> (x, y, z, flags, heard)
        self.shown = {}     # (to, frm) -> ids sent last
        self.counts = {}    # (to, frm) -> [sent, of]
        self.report_at = None

    def on_state(self, frm, packet, now):
        if len(packet) < 32:
            return
        x, y, z = struct.unpack_from("<fff", packet, 20)
        if x != x or y != y or z != z:
            return
        self.players[frm] = (x, y, z, packet[15], now)

    def forget(self, pid):
        self.players.pop(pid, None)
        for k in [k for k in self.shown if pid in k]:
            del self.shown[k]
        for k in [k for k in self.counts if pid in k]:
            del self.counts[k]

    def sure(self, pid, now):
        s = self.players.get(pid)
        if s is None or now - s[4] > RANGE_STALE_S or s[3] & SEND_ALL_STATE:
            return None
        return s[:3]

    @staticmethod
    def layout(p):
        if len(p) < ENTITIES_AT + 2 or p[4] != WORLD:
            return None
        n = p[ENTITIES_AT - 1]
        veh_at = ENTITIES_AT + n * ENTITY_SIZE
        if veh_at >= len(p):
            return None
        nv = p[veh_at]
        train_at = veh_at + 1 + nv * VEHICLE_SIZE
        if train_at >= len(p):
            return None
        nt = p[train_at]
        return (n, nv, veh_at, train_at) if train_at + 1 + nt * TRAIN_SIZE == len(p) else None

    def packet_for(self, to, frm, p, now):
        """The World packet from `frm` as player `to` gets it: the same bytes when nothing is cut."""
        lay = self.layout(p)
        if lay is None:
            return p
        n, nv, veh_at, train_at = lay
        shown = self.shown.setdefault((to, frm), set())
        me = self.sure(to, now)
        cut = me is not None and self.sure(frm, now) is not None
        ox, oy, oz = struct.unpack_from("<fff", p, 13)

        def near(at, rid):
            dx, dy, dz = struct.unpack_from("<hhh", p, at)
            d2 = (ox + dx * POSITION_STEP - me[0]) ** 2 + (oy + dy * POSITION_STEP - me[1]) ** 2 + (oz + dz * POSITION_STEP - me[2]) ** 2
            r = RANGE_LEAVE if rid in shown else RANGE_RADIUS
            return d2 <= r * r

        ents = []
        mounts, vehicles = set(), set()
        for i in range(n):
            at = ENTITIES_AT + i * ENTITY_SIZE
            rid = struct.unpack_from("<H", p, at)[0]
            keep = not cut or p[at + 2] & ALWAYS_ENTITY or near(at + 7, rid)
            ents.append([rid, at, bool(keep)])
            if keep:
                mount, veh = struct.unpack_from("<H", p, at + 19)[0], struct.unpack_from("<H", p, at + 27)[0]
                if mount:
                    mounts.add(mount)
                if veh:
                    vehicles.add(veh)
        for e in ents:   # a kept rider's horse comes along
            if not e[2] and e[0] in mounts:
                e[2] = True
        vehs = []
        for i in range(nv):
            at = veh_at + 1 + i * VEHICLE_SIZE
            rid = struct.unpack_from("<H", p, at)[0]
            vehs.append((rid, at, not cut or rid in vehicles or near(at + 6, rid)))

        kept_e = [e for e in ents if e[2]]
        kept_v = [v for v in vehs if v[2]]
        for rid, _, keep in [tuple(e) for e in ents] + vehs:
            if keep:
                shown.add(rid)
            else:
                shown.discard(rid)
        c = self.counts.setdefault((to, frm), [0, 0])
        c[0] += len(kept_e) + len(kept_v)
        c[1] += n + nv
        if len(kept_e) == n and len(kept_v) == nv:
            return p
        return (p[:ENTITIES_AT - 1] + bytes((len(kept_e),)) + b"".join(p[at:at + ENTITY_SIZE] for _, at, _ in kept_e)
                + bytes((len(kept_v),)) + b"".join(p[at:at + VEHICLE_SIZE] for _, at, _ in kept_v) + p[train_at:])

    def report(self, now, name):
        """Once a minute, a line per sender and recipient whose world was cut (for the log)."""
        if self.report_at is None:
            self.report_at = now + RANGE_REPORT_S
        if now < self.report_at:
            return []
        self.report_at = now + RANGE_REPORT_S
        lines = [f"world range: {name(frm)}'s NPCs and wagons to {name(to)}: {sent} of {of} sent in the last minute "
                 f"(the rest over {RANGE_RADIUS:.0f} m from them)"
                 for (to, frm), (sent, of) in self.counts.items() if of and sent < of]
        self.counts.clear()
        return lines


# The server remembers looks (the same rules as src/Net/LookCache.cs; RedM's idea: OneSync keeps every entity's
# latest state on the server, so a newcomer gets it at once). Kept byte for byte as forwarded (sender stamped): each
# player's latest Appearance, and their latest EntityLook per look id (NPCs and horses of the area they run; id 0 is
# their own horse), LOOKS_PER_SENDER at most (the one stored longest ago goes first). Sent again to a player who
# just joined (everyone's own look and horse tack, after Welcome and Roster) and to a player whose State starts
# naming another player as their area owner (that owner's EntityLooks, newest first: a game takes NPC looks only
# from its area owner and empties its copies when the owner changes). At most LOOKS_PER_S per player a second.
# The games keep looks by id and apply one only when its model matches, so a look sent twice changes nothing.
LOOKS_PER_SENDER, LOOKS_PER_S, LOOKS_LOG_S = 256, 24, 10.0
STATE_FOLLOWING_AT = 68   # State: header 7, seq 4, time 4, flags 1, model 4, position 12, heading 4, velocity 12,
#                           mount model 4, mount position 12, mount heading 4, then Following (Protocol.WriteState)
OWN_LOOK = 0x10000        # a queued item: the sender's Appearance (0..0xFFFF: an EntityLook id)


class LookCache:
    def __init__(self):
        self.own = {}         # sender -> Appearance packet
        self.looks = {}       # sender -> {look id: [packet, stamp]}
        self.following = {}   # player -> whose area their last State named
        self.replays = {}     # player -> {"items": [(sender, look)], "queued": set, "tokens", "filled", "sent", "owner"}
        self.done = {}        # player -> (sent, owner) not logged yet
        self.logged_at = {}
        self.stamp = 0

    def count_of(self, sender):
        return len(self.looks.get(sender, {}))

    def on_look(self, frm, packet):
        if len(packet) < 7:
            return
        if packet[4] == APPEARANCE:
            self.own[frm] = packet
            return
        if packet[4] != ENTITY_LOOK or len(packet) < 9:
            return
        lid = struct.unpack_from("<H", packet, 7)[0]
        d = self.looks.setdefault(frm, {})
        if lid not in d and len(d) >= LOOKS_PER_SENDER:
            del d[min(d, key=lambda k: d[k][1])]
        self.stamp += 1
        d[lid] = [packet, self.stamp]

    def on_join(self, pid, others):
        self.following[pid] = 0
        others = sorted(o for o in others if o != pid)
        items = [(o, OWN_LOOK) for o in others if o in self.own]
        items += [(o, 0) for o in others if 0 in self.looks.get(o, {})]
        self.queue(pid, items, 0)

    def on_state(self, frm, packet):
        """True when `frm` now shows another player's area and that player's looks were queued for them."""
        if len(packet) <= STATE_FOLLOWING_AT:
            return False
        owner = packet[STATE_FOLLOWING_AT]
        was = self.following.get(frm, 0)
        self.following[frm] = owner
        d = self.looks.get(owner)
        if owner == was or owner == 0 or owner == frm or not d:
            return False
        return self.queue(frm, [(owner, k) for k in sorted(d, key=lambda k: -d[k][1])], owner)   # newest first

    def queue(self, to, items, owner):
        if not items:
            return False
        r = self.replays.setdefault(to, {"items": [], "queued": set(), "tokens": float(LOOKS_PER_S), "filled": None, "sent": 0, "owner": 0})
        r["owner"] = owner
        for i in items:
            if i not in r["queued"]:
                r["queued"].add(i)
                r["items"].append(i)
        return True

    def find(self, item):
        sender, look = item
        if look == OWN_LOOK:
            return self.own.get(sender)
        k = self.looks.get(sender, {}).get(look)
        return k[0] if k else None

    def drain(self, to, now):
        """What is queued for `to` now, at most LOOKS_PER_S a second; the latest kept copy of each."""
        r = self.replays.get(to)
        if r is None:
            return []
        if r["filled"] is not None:
            r["tokens"] = min(float(LOOKS_PER_S), r["tokens"] + (now - r["filled"]) * LOOKS_PER_S)
        r["filled"] = now
        out, taken = [], 0
        while taken < len(r["items"]) and r["tokens"] >= 1:
            item = r["items"][taken]
            taken += 1
            r["queued"].discard(item)
            data = self.find(item)
            if data is None:
                continue
            out.append(data)
            r["tokens"] -= 1
            r["sent"] += 1
        del r["items"][:taken]
        if not r["items"]:
            del self.replays[to]
            if r["sent"]:
                self.done[to] = (self.done.get(to, (0, 0))[0] + r["sent"], r["owner"])
        return out

    def waiting(self):
        return list(self.replays)

    def lines(self, now, name):
        """Log lines for finished replays: one per player in LOOKS_LOG_S at most (later ones add up)."""
        out = []
        for to in list(self.done):
            at = self.logged_at.get(to)
            if at is not None and now - at < LOOKS_LOG_S:
                continue
            sent, owner = self.done.pop(to)
            self.logged_at[to] = now
            out.append(f"server looks: sent {sent} cached look{'' if sent == 1 else 's'} to {name(to)} "
                       + ("(joined)" if owner == 0 else f"(now in {name(owner)}'s area)"))
        return out

    def forget(self, pid):
        for d in (self.own, self.looks, self.following, self.replays, self.done, self.logged_at):
            d.pop(pid, None)


class Relay:
    """All routing logic, with no sockets, so tests can drive it directly.
    handle() returns a list of (bytes, addr) to send."""

    def __init__(self, password, clock=time.monotonic, log=print, name="RDR2 Co-op server", world_range=True, server_looks=True):
        self.key = password.encode()
        self.name = name
        self.clock = clock
        self.log = log
        self.players = {}        # addr -> Player
        self.pending = {}        # addr -> (nonce, role, name, expires)
        self.hello_times = {}    # ip -> recent hello timestamps
        self.last_sweep = 0.0
        self.lost_host = None    # (ip, until): the last host dropped while preferring the role
        self.scope = WorldScope() if world_range else None   # each player gets the NPCs near them
        self.looks = LookCache() if server_looks else None   # looks kept and sent again to newcomers and new followers

    # -- helpers ---------------------------------------------------------
    def host(self):
        return next((p for p in self.players.values() if p.role == HOST), None)

    def free_id(self):
        used = {p.id for p in self.players.values()}
        return next(i for i in range(1, 255) if i not in used)

    def roster_packet(self):
        body = bytes((len(self.players),))
        for p in sorted(self.players.values(), key=lambda p: p.id):
            body += bytes((p.id, p.role)) + short_string(p.name.encode())
        return header(ROSTER, 0, BROADCAST) + body

    def replays(self, p):
        return [(d, p.addr) for d in self.looks.drain(p.id, self.clock())]

    def to_all(self, data, except_addr=None):
        return [(data, p.addr) for p in self.players.values() if p.addr != except_addr]

    def reject(self, addr, reason):
        return [(header(REJECT, 0, 0) + short_string(reason.encode()), addr)]

    def rate_limited(self, ip, now):
        times = [t for t in self.hello_times.get(ip, []) if now - t < 10]
        times.append(now)
        self.hello_times[ip] = times
        return len(times) > 20

    # -- main entry ------------------------------------------------------
    def handle(self, data, addr):
        now = self.clock()
        if len(data) >= QUERY_SIZE and data[:4] == QUERY:
            return [(ANSWER + struct.pack("<iBB", VERSION, len(self.players), MAX_PLAYERS) + short_string(self.name.encode()), addr)]
        if len(data) < 7 or len(data) > MAX_PACKET or data[:4] != MAGIC:
            return []
        ptype, to = data[4], data[6]
        body = data[7:]
        player = self.players.get(addr)

        if player is None:
            try:
                if ptype == HELLO:
                    return self.on_hello(body, addr, now)
                if ptype == AUTH:
                    return self.on_auth(body, addr, now)
            except (ValueError, IndexError, struct.error):
                pass
            return []   # strangers get nothing else

        player.last_heard = now
        if ptype == HELLO:
            # Our Welcome was lost; say it again.
            return [(self.welcome(player), addr)]
        if ptype == BYE:
            return self.drop(player, "left")
        if ptype not in (STATE, WORLD, HIT, PARTY, APPEARANCE, OBJECTIVES, ACTION, NOTICE, ENTITY_LOOK):
            return []

        out = header(ptype, player.id, to) + body
        if ptype == STATE and self.scope:
            self.scope.on_state(player.id, out, now)
        if ptype == WORLD and self.scope:
            return [(self.scope.packet_for(p.id, player.id, out, now), p.addr) for p in self.players.values() if p.addr != addr]
        if self.looks and ptype in (APPEARANCE, ENTITY_LOOK):
            self.looks.on_look(player.id, out)
        if self.looks and ptype == STATE and self.looks.on_state(player.id, out):
            return self.to_all(out, except_addr=addr) + self.replays(player)   # the new area owner's looks, after the state
        if ptype in (STATE, WORLD, PARTY, APPEARANCE, OBJECTIVES, ENTITY_LOOK) or (ptype == NOTICE and to == BROADCAST):
            return self.to_all(out, except_addr=addr)
        # HIT, ACTION: to the one player named in `to`
        target = next((p for p in self.players.values() if p.id == to and p is not player), None)
        return [(out, target.addr)] if target else []

    def on_hello(self, body, addr, now):
        # Spoofed-address floods: per-address limit, and a cap on half-open logins.
        if self.rate_limited(addr[0], now) or (addr not in self.pending and len(self.pending) >= MAX_PENDING):
            return []
        version, role = struct.unpack_from("<iB", body, 0)
        name, pos = read_string(body, 5)
        name = "".join(ch for ch in name if ch.isprintable())[:32]   # names go into logs and rosters
        build = ""   # the mod version and build, sent from 0.9.0-beta.7 on: the join log shows who runs what
        if pos < len(body):
            try:
                build = "".join(ch for ch in read_string(body, pos)[0] if ch.isprintable())[:32]
            except ValueError:
                pass
        if version != VERSION:
            return self.reject(addr, f"version mismatch: server {VERSION}, you {version}")
        # A repeated Hello (its Challenge lost or late) gets the same challenge, so whichever Auth arrives is right.
        pend = self.pending.get(addr)
        nonce = pend[0] if pend and now <= pend[3] else os.urandom(16)
        self.pending[addr] = (nonce, role == 1, name or "player", now + CHALLENGE_TTL_S, build)
        return [(header(CHALLENGE, 0, 0) + nonce, addr)]

    def on_auth(self, body, addr, now):
        pend = self.pending.pop(addr, None)
        if pend is None or now > pend[3] or len(body) != 32:
            return []
        nonce, prefer_host, name, _, build = pend
        if not hmac.compare_digest(body, hmac.new(self.key, nonce, hashlib.sha256).digest()):
            self.log(f"wrong password from {addr[0]}")
            return self.reject(addr, "wrong password")
        if len(self.players) >= MAX_PLAYERS:
            return self.reject(addr, "server full (4 players)")
        # The player set up as the host (prefer_host) gets the role back when it rejoins soon after being
        # dropped (a dead link, a suspended machine); the stand-in host hands it over. Not on a first join:
        # a prefer_host player joining someone else's room stays a guest.
        host, lost = self.host(), self.lost_host
        take_host = host is None or (prefer_host and not host.prefer_host and lost is not None and lost[0] == addr[0] and now <= lost[1])
        if take_host and host is not None:
            host.role = GUEST
            self.log(f"{host.name} (id {host.id}) hands the host role back to {name}")
        role = HOST if take_host else GUEST
        p = Player(self.free_id(), addr, name, role, prefer_host, now)
        self.players[addr] = p
        self.log(f"{name} joined as {'host' if role == HOST else 'guest'} (id {p.id}) from {addr[0]}, mod {build or 'older than 0.9.0-beta.7'}")
        out = [(self.welcome(p), addr)] + self.to_all(self.roster_packet())
        if self.looks:   # everyone's look and horse tack, after Welcome and Roster
            self.looks.on_join(p.id, [o.id for o in self.players.values()])
            out += self.replays(p)
        return out

    def welcome(self, p):
        h = self.host()
        return header(WELCOME, 0, p.id) + struct.pack("<iBB", VERSION, p.id, h.id if h else 0)

    def drop(self, player, why):
        self.players.pop(player.addr, None)
        if self.scope:
            self.scope.forget(player.id)
        if self.looks:
            self.looks.forget(player.id)
        self.log(f"{player.name} (id {player.id}) {why}")
        if player.role == HOST and player.prefer_host:
            self.lost_host = (player.addr[0], self.clock() + LOST_HOST_S)
        if player.role == HOST and self.players:
            # Hand the world to whoever prefers hosting, else the longest-joined guest.
            nxt = min(self.players.values(), key=lambda p: (not p.prefer_host, p.id))
            nxt.role = HOST
            self.log(f"{nxt.name} (id {nxt.id}) is now the host")
        return self.to_all(self.roster_packet())

    def expire(self):
        now = self.clock()
        if now - self.last_sweep < 1.0:   # a flood mustn't make every packet scan everything
            return []
        self.last_sweep = now
        for ip in [ip for ip, ts in self.hello_times.items() if now - ts[-1] >= 10]:
            del self.hello_times[ip]
        out = []
        for p in [p for p in self.players.values() if now - p.last_heard > TIMEOUT_S]:
            out += self.drop(p, "timed out")
        for addr in [a for a, v in self.pending.items() if now > v[3]]:
            del self.pending[addr]
        names = {p.id: p.name for p in self.players.values()}
        name = lambda i: names.get(i, f"player {i}")
        if self.scope:
            for line in self.scope.report(now, name):
                self.log(line)
        if self.looks:
            by_id = {p.id: p for p in self.players.values()}
            for pid in self.looks.waiting():   # the rest of a replay, LOOKS_PER_S a second (this runs once a second)
                if pid in by_id:
                    out += self.replays(by_id[pid])
                else:
                    self.looks.forget(pid)
            for line in self.looks.lines(now, name):
                self.log(line)
        return out


def write_status(path, relay, empty_since, now):
    """Who's in the room, for whatever runs this relay (the dedicated-server helper stops rooms nobody uses)."""
    tmp = path + ".tmp"
    with open(tmp, "w") as f:
        json.dump({"players": len(relay.players), "names": sorted(p.name[:32] for p in relay.players.values()),
                   "empty_since": empty_since, "updated": now}, f)
    os.replace(tmp, path)


def serve(port, password, bind="0.0.0.0", name="RDR2 Co-op server", list_server=None, status_file=None, list_key=None, world_range=True,
          server_looks=True):
    relay = Relay(password, log=lambda m: print(time.strftime("%H:%M:%S"), m, flush=True), name=name, world_range=world_range,
                  server_looks=server_looks)
    stop = threading.Event()
    if list_server:   # player counts are read without a lock: a stale count for a minute is fine
        threading.Thread(target=keep_listed, args=(list_server, name, port, relay, stop, list_key), daemon=True).start()
    try:
        run(relay, port, bind, status_file)
    finally:
        stop.set()
        if list_server:
            announce(list_server, "/v1/remove", {"port": port}, list_key)


def run(relay, port, bind, status_file=None):
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.bind((bind, port))
    sock.settimeout(1.0)
    print(f"relay on udp/{port}, protocol {VERSION}", flush=True)
    empty_since, last_status = time.time(), 0.0
    while True:
        try:
            data, addr = sock.recvfrom(2048)
            out = relay.handle(data, addr)
        except socket.timeout:
            out = []
        except ConnectionResetError:
            continue
        for pkt, to in out + relay.expire():
            try:
                sock.sendto(pkt, to)
            except OSError:
                pass
        if status_file:
            now = time.time()
            if relay.players:
                empty_since = None
            elif empty_since is None:
                empty_since = now
            if now - last_status >= 5:
                last_status = now
                try:
                    write_status(status_file, relay, empty_since, now)
                except OSError:
                    pass


def announce(list_server, path, body, key=None):
    """POST to the online room list; None when done, else why not."""
    headers = {"Content-Type": "application/json",
               # Cloudflare refuses Python's default user agent (error 1010)
               "User-Agent": f"rdr2coop-relay/{VERSION}"}
    if key:   # the dedicated-server machine's key lifts the list's per-address limit
        headers["X-Announce-Key"] = key
    req = urllib.request.Request(list_server.rstrip("/") + path, data=json.dumps(body).encode(),
                                 headers=headers, method="POST")
    try:
        with urllib.request.urlopen(req, timeout=10):
            return None
    except urllib.error.HTTPError as e:
        return e.read().decode(errors="replace")[:200]
    except OSError as e:
        return str(e)


def keep_listed(list_server, name, port, relay, stop, key=None):
    last = ""
    while True:
        err = announce(list_server, "/v1/announce", {"name": name, "port": port, "players": len(relay.players),
                                                      "max": MAX_PLAYERS, "version": VERSION}, key)
        if err != last:
            print(time.strftime("%H:%M:%S"), f"listed online as '{name}'" if err is None else f"couldn't list online: {err}", flush=True)
            last = err
        if stop.wait(60):
            return


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--port", type=int, default=27460, help="UDP port (default 27460)")
    ap.add_argument("--bind", default="0.0.0.0", help="address to listen on (default: all)")
    ap.add_argument("--name", default="RDR2 Co-op server", help="room name in the server browser")
    ap.add_argument("--public", action="store_true", help="list the room in the online server browser")
    ap.add_argument("--list-server", default=DEFAULT_LIST_SERVER, help="online room list URL")
    ap.add_argument("--list-key", default=os.environ.get("ROOM_LIST_KEY"),
                    help="the list server's announce key (default: the ROOM_LIST_KEY environment variable)")
    ap.add_argument("--status-file", help="write who's in the room to this JSON file every few seconds")
    ap.add_argument("--no-world-range", action="store_true",
                    help="send every world packet whole to everyone (default: each player gets the NPCs near them)")
    ap.add_argument("--no-server-looks", action="store_true",
                    help="keep no looks and send none again (default: newcomers and new followers get the kept looks at once)")
    g = ap.add_mutually_exclusive_group(required=True)
    g.add_argument("--password")
    g.add_argument("--password-file")
    a = ap.parse_args()
    password = a.password if a.password is not None else open(a.password_file).read().strip()
    if not password:
        sys.exit("empty password")
    if a.public and not a.list_server:
        sys.exit("--public needs --list-server URL (the online room list)")
    signal.signal(signal.SIGTERM, lambda *_: sys.exit(0))   # service stop: still leave the online list
    serve(a.port, password, a.bind, a.name, a.list_server if a.public else None, a.status_file, a.list_key, not a.no_world_range,
          not a.no_server_looks)


if __name__ == "__main__":
    main()
