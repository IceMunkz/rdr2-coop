#!/usr/bin/env python3
"""RDR2 co-op relay server.

Every game connects here; the host's game stays the only real world. The
server only routes packets (it never reads positions or NPC data):

  State  -> every other player
  World  -> every other player (each game runs the area around its own player;
            the clients decide whose NPCs to show)
  Hit    -> the player named in `to` (the game that owns the NPC that was hit,
            or the player whose character an NPC hit)
  Party  -> every other player (mission party invites and answers)
  Appearance -> every other player (a player's clothes)
  Objectives -> every other player (where the host's story mission wants players to go)
  Action -> the player named in `to` (something done to their NPC, e.g. a hogtie)
  Notice -> one player (`to`) or everyone else (enRage news, nemesis lists)
  EntityLook -> every other player (an NPC's or horse's full look)
  Roster -> sent by the server whenever someone joins or leaves
  FreeWorld -> free-world rooms only: between a game and the server (the clock,
            entity ids, who owns what; docs/free-world-design.md); a story
            co-op room drops it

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
                   [--free-world [--clock HH:MM] [--world-file PATH]]

--free-world (test mode) runs a free world instead of story co-op: nobody hosts,
every player plays their own save, the server keeps the time of day. Builds that
can't play one are refused from it (and only from it). In a free world the
server also reads positions: it keeps the record of who owns (runs) each shared
NPC, horse and wagon, hands them over as players move, says who may spawn where
players overlap, and keeps bodies, loose horses and wagons in a world file
(every minute and at the end) to put them back later.

--public lists the room in the in-game server browser's online list (it
re-announces every minute and drops off a few minutes after the relay stops).

Python 3.6+, no other dependencies; Linux, Windows or macOS. See README-SERVER.md.
"""
import argparse
import hashlib
import hmac
import json
import math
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
TIMEOUT_S = 15.0  # longer than a guest waits (ServerLink.TimeoutMs, 10 s): the guest decides
CHALLENGE_TTL_S = 10.0
STALE_REBIND_S = 2.0   # same IP + name reconnecting from a new port after this much silence replaces the old slot
# A player whose address changed (a NAT rebind) joins again from a new port while its old seat was heard under
# STALE_REBIND_S ago: held off this long (it retries every second) so the old seat goes stale and is replaced,
# instead of a ghost copy sitting in the room for 10 s. Two players with the same name on one network still get in.
REBIND_WAIT_S = 3.5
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

HELLO, CHALLENGE, AUTH, WELCOME, REJECT, STATE, BYE, WORLD, HIT, ROSTER, PARTY, APPEARANCE, OBJECTIVES, ACTION, NOTICE, ENTITY_LOOK, FREE_WORLD = range(1, 18)
GUEST, HOST = 0, 1

# Free world (src/Net/FreeWorld.cs is the C# twin: keep them the same).
FEATURE_FREE_WORLD = 1    # Hello, after the build: the game can play a free world
MODE_FREE_WORLD = 1       # Welcome, after the host id: this room is one
FREE_WORLD_REFUSAL = "open world: needs a newer mod"   # a Reject's reason is cut at 32 bytes
DAY_SECONDS = 86400
GAME_SECONDS_PER_REAL_SECOND = 30   # the game's own rate: 2 real seconds a game minute
CLOCK_START = 9 * 3600
CLOCK_EVERY_S = 10
FW_CLOCK = 1


def clock_at(start, elapsed):
    """The game time of day (seconds) `elapsed` real seconds after `start` (WorldClock.At)."""
    return int(start + int(max(0.0, elapsed) * GAME_SECONDS_PER_REAL_SECOND)) % DAY_SECONDS


def parse_clock(text):
    """'HH:MM' or 'HH:MM:SS' to seconds of the day, -1 if it isn't one (WorldClock.Parse)."""
    f = (text or "").strip().split(":")
    if len(f) not in (2, 3):
        return -1
    try:
        h, m, sec = int(f[0]), int(f[1]), int(f[2]) if len(f) == 3 else 0
    except ValueError:
        return -1
    if not (0 <= h <= 23 and 0 <= m <= 59 and 0 <= sec <= 59):
        return -1
    return h * 3600 + m * 60 + sec


# ---- the free world's record and referee (src/Net/WorldRecord.cs is the C# twin, with the same tests: keep them the same) ----
# One entry per shared entity: its server-wide id, the game that owns (simulates) it, what it is and where. Once a
# second the referee decides who should own what, which game may spawn ambient life where players overlap, and what's
# kept when nobody is near (bodies, loose horses, wagons) and put back later. RedM/OneSync's entity ownership, in story mode.
FW_IDS, FW_RANK, FW_OFFER, FW_OWNER, FW_RESTORE = 2, 3, 4, 5, 6                       # server -> game
FW_REPORT, FW_GONE, FW_TOOK, FW_REFUSE, FW_CLAIM, FW_NEED_IDS = 20, 21, 22, 23, 24, 25   # game -> server
HUMAN, ANIMAL, HORSE, VEHICLE = 1, 2, 3, 4
DEAD, MISSION, RIDDEN = 1, 2, 4               # entity flags
CULLED, DESTROYED = 1, 2                      # why a game says an entity is gone
SF_IN_CUTSCENE, SF_SCREEN_FADED, SF_IN_MISSION = 4, 16, 64   # a State packet's flags (Protocol.cs StateFlags)
MAX_ENTRIES, MAX_IDS, ENTRY = 50, 200, struct.Struct("<HBBI4f")   # 24 bytes an entry

KEEP_WITHIN, TAKE_WITHIN, MARGIN, LINK_RANGE = 150.0, 120.0, 40.0, 320.0   # Handover (LINK_RANGE: Bubbles.LinkAt)
COOLDOWN_S, OFFER_TTL_S, MAX_OFFERS_PER_PLAYER = 15.0, 4.0, 8
BODY_S, HORSE_S, VEHICLE_S = 20 * 60.0, 60 * 60.0, 6 * 3600.0                # Lasting
ANCHOR_MOVE = 150.0                                                          # SpawnRank
BLOCK_SIZE, MAX_CURRENT_BLOCKS, BLOCK_QUIET_S = 256, 3, 300.0                # IdBlocks
AWAY_S, QUIET_AWAY_S, STALE_S = 20.0, 180.0, 5.0
RESTORE_WAIT_S, RESTORE_RETRY_S, RESTORE_TTL_S, RESTORE_WITHIN, MAX_RESTORES_PER_PLAYER = 30.0, 30.0, 5.0, 100.0, 6
MAX_DORMANT, START_BLOCKS, RANK_EVERY_S = 400, 2, 5.0
WORLD_FILE_HEADER = "rdr2coop-world 1"
SAVE_EVERY_S = 60.0
NEVER = float("-inf")


def distance(a, b):
    return math.sqrt((a[0] - b[0]) ** 2 + (a[1] - b[1]) ** 2 + (a[2] - b[2]) ** 2)


def finite(v, limit):
    return not math.isnan(v) and not math.isinf(v) and abs(v) <= limit


# -- the wire (FreeWorldWire) --
def fw_ids(first, count):
    return bytes((FW_IDS,)) + struct.pack("<HH", first, count)


def fw_rank(order):
    order = list(order)[:255]
    return bytes((FW_RANK, len(order))) + bytes(order)


def fw_offer(offers):   # [(id, from)]
    offers = offers[:MAX_IDS]
    return bytes((FW_OFFER, len(offers))) + b"".join(struct.pack("<HB", i, f) for i, f in offers)


def fw_owner(changes):   # [(id, owner, from)]
    changes = changes[:MAX_IDS]
    return bytes((FW_OWNER, len(changes))) + b"".join(struct.pack("<HBB", i, o, f) for i, o, f in changes)


def fw_entries(kind, entries):   # entries: Rec-likes (id, kind, flags, model, pos, heading)
    entries = entries[:MAX_ENTRIES]
    return bytes((kind, len(entries))) + b"".join(
        ENTRY.pack(e.id, e.kind, e.flags, e.model, e.pos[0], e.pos[1], e.pos[2], e.heading) for e in entries)


def fw_id_list(kind, ids):
    ids = list(ids)[:MAX_IDS]
    return bytes((kind, len(ids))) + b"".join(struct.pack("<H", i) for i in ids)


def read_entries(body, kind):
    """A Report's or Restore's entries, None if it isn't one; unknown kinds and positions that aren't numbers left out."""
    if len(body) < 2 or body[0] != kind or body[1] > MAX_ENTRIES or len(body) != 2 + ENTRY.size * body[1]:
        return None
    out = []
    for i in range(body[1]):
        eid, k, flags, model, x, y, z, h = ENTRY.unpack_from(body, 2 + ENTRY.size * i)
        if eid == 0 or not HUMAN <= k <= VEHICLE or not all(finite(v, 1e5) for v in (x, y, z)):
            continue
        out.append(Rec(eid, 0, k, flags, model, (x, y, z), h if finite(h, float("inf")) else 0.0))
    return out


def read_id_list(body, kind):
    if len(body) < 2 or body[0] != kind or len(body) != 2 + 2 * body[1]:
        return None
    return [struct.unpack_from("<H", body, 2 + 2 * i)[0] for i in range(body[1])]


def read_gone(body):
    if len(body) < 2 or body[0] != FW_GONE or len(body) != 2 + 3 * body[1]:
        return None
    out = []
    for i in range(body[1]):
        eid, why = struct.unpack_from("<HB", body, 2 + 3 * i)
        if why in (CULLED, DESTROYED):   # a later build's reason: not ours to guess
            out.append((eid, why))
    return out


def state_position(body):
    """A State packet body's (flags, position), None if it isn't one (Protocol.WriteState: seq, time, flags, model, position)."""
    if len(body) < 25:
        return None
    flags = body[8]
    pos = struct.unpack_from("<3f", body, 13)
    return (flags, pos) if all(finite(v, 20000.0) for v in pos) else None


# -- the rules (Handover, Lasting, SpawnRank) --
def decide(at, owner_here, owner_pos, others, handed_at, now):
    """Who should own an entity at `at` now: ("stay", 0), ("offer", to) or ("orphan", 0). others: [(id, pos, away)]."""
    owner_d = distance(owner_pos, at)
    if owner_here and (owner_d <= KEEP_WITHIN or now - handed_at < COOLDOWN_S):
        return "stay", 0
    best_d, to = float("inf"), 0
    for sid, pos, away in others:
        if away:
            continue
        d = distance(pos, at)
        if d > TAKE_WITHIN or distance(pos, owner_pos) > LINK_RANGE:
            continue
        if owner_here and d + MARGIN >= owner_d:
            continue
        if d < best_d or (d == best_d and sid < to):
            best_d, to = d, sid
    if to:
        return "offer", to
    return ("stay", 0) if owner_here else ("orphan", 0)


def lasts(kind, flags):
    if flags & MISSION:
        return False
    if kind == VEHICLE or flags & DEAD:
        return True
    return kind == HORSE and not flags & RIDDEN   # a loose horse


def keep_s(kind, flags):
    return VEHICLE_S if kind == VEHICLE else BODY_S if flags & DEAD else HORSE_S


def spawn_order(seats):
    """seats: [(id, away, in_mission, anchor_since)]: a player in a mission first, then the one settled longest, then by id."""
    return [s[0] for s in sorted(seats, key=lambda s: (s[1], not s[2], s[3], s[0]))]


class IdBlocks:
    """The server's id blocks: 256 ids each, blocks 1-255 (block 0 would hold id 0, "none")."""

    class Block:
        def __init__(self):
            self.holder, self.current, self.last_use, self.leased_at = 0, False, None, 0.0

    def __init__(self):
        self.blocks = [None] + [IdBlocks.Block() for _ in range(255)]

    def lease(self, player, now, in_use):
        pick = -1
        for i in range(1, 256):
            b = self.blocks[i]
            if b.current or (b.last_use is not None and now - b.last_use < BLOCK_QUIET_S) or in_use(i):
                continue
            if pick < 0 or self._older(b, self.blocks[pick]):
                pick = i
        if pick < 0:
            return -1
        got = self.blocks[pick]
        got.holder, got.current, got.last_use, got.leased_at = player, True, now, now
        mine = sorted((i for i in range(1, 256) if self.blocks[i].current and self.blocks[i].holder == player),
                      key=lambda i: (self.blocks[i].leased_at, i))
        for i in mine[:max(0, len(mine) - MAX_CURRENT_BLOCKS)]:
            self._retire(i, now)
        return pick

    @staticmethod
    def _older(a, b):   # never used first (lowest index), then the longest unused
        if a.last_use is None:
            return b.last_use is not None
        return b.last_use is not None and a.last_use < b.last_use

    def _retire(self, i, now):
        b = self.blocks[i]
        b.current = False
        b.last_use = now if b.last_use is None else max(b.last_use, now)

    def retire_all(self, player, now):
        for i in range(1, 256):
            if self.blocks[i].current and self.blocks[i].holder == player:
                self._retire(i, now)

    def touch(self, eid, now):
        b = self.blocks[eid // BLOCK_SIZE]
        if b is not None and (b.last_use is None or now > b.last_use):
            b.last_use = now

    def held_by_other(self, eid, player):
        b = self.blocks[eid // BLOCK_SIZE]
        return b is not None and b.current and b.holder != player


class Rec:
    def __init__(self, eid, owner, kind, flags, model, pos, heading):
        self.id, self.owner, self.kind, self.flags, self.model, self.pos, self.heading = eid, owner, kind, flags, model, pos, heading
        self.seen_at = 0.0
        self.handed_at = NEVER
        self.offer_to, self.offer_until, self.restoring = 0, 0.0, False
        self.dormant_since = self.expires_at = self.retry_at = 0.0


class WorldPlayer:
    def __init__(self, pid, now):
        self.id, self.pos, self.has_pos, self.in_mission, self.quiet = pid, (0.0, 0.0, 0.0), False, False, False
        self.heard_at, self.last_report_at, self.anchor_since, self.anchor = now, NEVER, now, (0.0, 0.0, 0.0)


class WorldRecord:
    """Every method returns [(to, body)]: to = BROADCAST for everyone."""

    def __init__(self, log=lambda m: None):
        self.recs, self.players, self.blocks, self.log = {}, {}, IdBlocks(), log
        self.rank_sent, self.rank_sent_at = [], NEVER

    def dormant_count(self):
        return sum(1 for r in self.recs.values() if r.owner == 0)

    # -- players --
    def join(self, pid, now):
        out = []
        known = self.players.get(pid)   # the same game back from a new address keeps what the record knew
        if known is not None:
            known.heard_at = now
        else:
            self.players[pid] = WorldPlayer(pid, now)
        for _ in range(START_BLOCKS):
            self._lease(pid, now, out)
        return out

    def _lease(self, pid, now, out):
        block = self.blocks.lease(pid, now, lambda b: any(k // BLOCK_SIZE == b for k in self.recs))
        if block < 0:
            self.log(f"free world: no id block free for player {pid}")
            return
        out.append((pid, fw_ids(block * BLOCK_SIZE, BLOCK_SIZE)))

    def leave(self, pid, now):
        out = []
        gone = self.players.pop(pid, None)
        if gone is None:
            return out
        self.blocks.retire_all(pid, now)
        offers = {}
        for r in [r for r in self.recs.values() if r.owner == pid]:
            self._referee(r, gone, False, now, offers, out)
        for r in [r for r in self.recs.values() if r.offer_to == pid]:
            self._lapse(r, now)
        return out

    def on_state(self, pid, pos, flags, now):
        p = self.players.get(pid)
        if p is None:
            return
        p.pos, p.heard_at = pos, now
        p.in_mission = bool(flags & SF_IN_MISSION)
        p.quiet = bool(flags & (SF_IN_CUTSCENE | SF_SCREEN_FADED))
        if not p.has_pos or distance(p.anchor, pos) > ANCHOR_MOVE:
            p.anchor, p.anchor_since = pos, now
        p.has_pos = True

    def _away(self, p, now):
        return not p.has_pos or now - p.heard_at > (QUIET_AWAY_S if p.quiet else AWAY_S)

    # -- messages from a game --
    def on_message(self, frm, body, now):
        out = []
        player = self.players.get(frm)
        if player is None or not body:
            return out
        kind = body[0]
        if kind == FW_REPORT:
            entries = read_entries(body, FW_REPORT)
            if entries is not None:
                self._on_report(player, entries, now, out)
        elif kind == FW_GONE:
            for eid, why in read_gone(body) or []:
                r = self.recs.get(eid)
                if r is not None and r.owner == frm:
                    if why == DESTROYED:
                        self._forget(r)
                    else:
                        self._orphan(r, now)
        elif kind == FW_TOOK:
            commits = []
            for eid in read_id_list(body, FW_TOOK) or []:
                r = self.recs.get(eid)
                if r is not None and (r.offer_to == frm or (r.owner == 0 and r.offer_to == 0)):
                    self._commit(r, frm, now, commits)
            self._send_owners(commits, out)
        elif kind == FW_REFUSE:
            for eid in read_id_list(body, FW_REFUSE) or []:
                r = self.recs.get(eid)
                if r is not None and r.offer_to == frm:
                    o = self.players.get(r.owner) if r.owner else None
                    owner_here = o is not None and not self._away(o, now)
                    self._lapse(r, now)
                    if r.owner and not owner_here:
                        self._orphan(r, now)   # nobody else had a copy of it
                    elif r.owner:
                        r.handed_at = now      # not offered again for a while
        elif kind == FW_CLAIM:
            commits = []
            for eid in read_id_list(body, FW_CLAIM) or []:
                r = self.recs.get(eid)
                if r is not None and r.owner and r.owner != frm and not r.flags & MISSION:
                    self._commit(r, frm, now, commits)
            self._send_owners(commits, out)
        elif kind == FW_NEED_IDS:
            self._lease(frm, now, out)
        return out

    def _on_report(self, frm, entries, now, out):
        frm.last_report_at = now
        commits = []
        for e in entries:
            r = self.recs.get(e.id)
            if r is None:
                if self.blocks.held_by_other(e.id, frm.id):
                    continue   # another game's id: not this game's to name
                r = self.recs[e.id] = Rec(e.id, frm.id, e.kind, e.flags, e.model, e.pos, e.heading)
            elif r.owner != frm.id:
                if r.offer_to == frm.id:
                    self._commit(r, frm.id, now, commits)   # it promoted our offer: its Took is on the way
                elif r.owner == 0 and r.offer_to == 0:
                    r.owner, r.handed_at = frm.id, now      # dormant, and its old owner still had it
                elif r.owner == 0 and r.restoring:
                    self._lapse(r, now)                     # ... a restore was on its way: called off
                    r.owner, r.handed_at = frm.id, now
                else:
                    continue                                # someone else's
            r.kind, r.flags, r.model, r.pos, r.heading = e.kind, e.flags, e.model, e.pos, e.heading
            r.seen_at = now
            self.blocks.touch(e.id, now)
        self._send_owners(commits, out)

    def _commit(self, r, to, now, commits):
        commits.append((r.id, to, r.owner))
        r.owner, r.offer_to, r.restoring, r.handed_at, r.seen_at = to, 0, False, now, now
        self.blocks.touch(r.id, now)

    @staticmethod
    def _send_owners(commits, out):
        for i in range(0, len(commits), MAX_IDS):
            out.append((BROADCAST, fw_owner(commits[i:i + MAX_IDS])))

    def _lapse(self, r, now):
        if r.restoring:
            r.retry_at = now + RESTORE_RETRY_S
        r.offer_to, r.restoring = 0, False

    def _forget(self, r):
        self.recs.pop(r.id, None)

    def _orphan(self, r, now):
        """Nobody has it any more: kept (dormant) if it lasts, else forgotten."""
        if not lasts(r.kind, r.flags):
            self._forget(r)
            return
        r.owner, r.offer_to, r.restoring = 0, 0, False
        r.dormant_since, r.expires_at, r.retry_at = now, now + keep_s(r.kind, r.flags), now

    # -- once a second --
    def tick(self, now):
        out = []
        for r in [r for r in self.recs.values() if r.offer_to and now >= r.offer_until]:   # offers nobody answered
            owner_gone = r.owner != 0 and r.owner not in self.players
            self._lapse(r, now)
            if owner_gone:
                self._orphan(r, now)
        offers = {}
        for r in [r for r in self.recs.values() if r.owner and not r.offer_to]:   # the referee
            owner = self.players.get(r.owner)
            if owner is None or owner.last_report_at - r.seen_at > STALE_S:   # gone without a Leave, or no longer reported: culled
                self._orphan(r, now)
                continue
            if r.flags & MISSION:
                continue
            self._referee(r, owner, not self._away(owner, now), now, offers, out)
        restores = {}
        for r in [r for r in self.recs.values() if r.owner == 0]:   # dormant: expired, or put back near a player
            if now >= r.expires_at:
                self._forget(r)
                continue
            if r.offer_to or now - r.dormant_since < RESTORE_WAIT_S or now < r.retry_at:
                continue
            best, best_d = 0, RESTORE_WITHIN
            for p in self.players.values():
                if self._away(p, now):
                    continue
                d = distance(p.pos, r.pos)
                if d <= best_d and (best == 0 or d < best_d or p.id < best):
                    best, best_d = p.id, d
            if not best:
                continue
            batch = restores.setdefault(best, [])
            if len(batch) >= MAX_RESTORES_PER_PLAYER:
                continue
            batch.append(r)
            r.offer_to, r.offer_until, r.restoring = best, now + RESTORE_TTL_S, True
        for pid, batch in restores.items():
            out.append((pid, fw_entries(FW_RESTORE, batch)))
        over = self.dormant_count() - MAX_DORMANT   # too many kept: the soonest to go, first
        if over > 0:
            for r in sorted((r for r in self.recs.values() if r.owner == 0 and not r.offer_to), key=lambda r: (r.expires_at, r.id))[:over]:
                self._forget(r)
        order = spawn_order([(p.id, self._away(p, now), p.in_mission, p.anchor_since) for p in self.players.values()])
        if order != self.rank_sent or now - self.rank_sent_at >= RANK_EVERY_S:
            self.rank_sent, self.rank_sent_at = order, now
            if order:
                out.append((BROADCAST, fw_rank(order)))
        return out

    def _referee(self, r, owner, owner_here, now, offers, out):
        seats = [(p.id, p.pos, self._away(p, now)) for p in self.players.values() if p.id != r.owner and p.has_pos]
        verdict, to = decide(r.pos, owner_here, owner.pos, seats, r.handed_at, now)
        if verdict == "orphan":
            self._orphan(r, now)
            return
        if verdict != "offer" or offers.get(to, 0) >= MAX_OFFERS_PER_PLAYER:   # full: next second
            return
        offers[to] = offers.get(to, 0) + 1
        r.offer_to, r.offer_until, r.restoring = to, now + OFFER_TTL_S, False
        out.append((to, fw_offer([(r.id, r.owner)])))

    # -- the world file --
    def save(self, clock_seconds, now):
        """What lasts, as text: the clock and every lasting entry (as dormant, with the time it has left)."""
        lines = [WORLD_FILE_HEADER, f"clock {clock_seconds}"]
        for r in sorted(self.recs.values(), key=lambda r: r.id):
            if not lasts(r.kind, r.flags):
                continue
            left = r.expires_at - now if r.owner == 0 else keep_s(r.kind, r.flags)
            if left <= 0:
                continue
            lines.append(f"e {r.id} {r.kind} {r.flags} {r.model} {r.pos[0]:.2f} {r.pos[1]:.2f} {r.pos[2]:.2f} {r.heading:.1f} {left:.0f}")
        return "\n".join(lines) + "\n"

    def load(self, text, now):
        """Reads a world file: its entries come back dormant. Returns the clock it held, -1 if none (or not one)."""
        lines = (text or "").replace("\r", "").split("\n")
        if not lines or lines[0].strip() != WORLD_FILE_HEADER:
            return -1
        clock = -1
        for line in lines[1:]:
            f = line.strip().split(" ")
            if len(f) == 2 and f[0] == "clock" and f[1].isdigit() and int(f[1]) < DAY_SECONDS:
                clock = int(f[1])
                continue
            if len(f) != 10 or f[0] != "e" or not all(x.isdigit() for x in f[1:5]):
                continue
            eid, kind, flags, model = (int(x) for x in f[1:5])
            try:
                x, y, z, h, left = (float(v) for v in f[5:10])
            except ValueError:
                continue
            if not (0 < eid <= 0xFFFF and HUMAN <= kind <= VEHICLE and flags <= 255 and model <= 0xFFFFFFFF) \
                    or not all(finite(v, 1e5) for v in (x, y, z, h)) or not left > 0 or math.isinf(left):
                continue
            if not lasts(kind, flags) or eid in self.recs:
                continue
            r = self.recs[eid] = Rec(eid, 0, kind, flags, model, (x, y, z), h)
            r.dormant_since = r.retry_at = now
            r.expires_at = now + min(left, keep_s(kind, flags))
        return clock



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


class Relay:
    """All routing logic, with no sockets, so tests can drive it directly.
    handle() returns a list of (bytes, addr) to send."""

    def __init__(self, password, clock=time.monotonic, log=print, name="RDR2 Co-op server", free_world=False):
        self.free_world = free_world   # no host role, older builds refused, the server's clock
        self.clock_start = CLOCK_START
        self.clock_zero = self.last_clock_sent = clock()
        self.key = password.encode()
        self.name = name
        self.clock = clock
        self.log = log
        self.players = {}        # addr -> Player
        self.pending = {}        # addr -> (nonce, role, name, expires)
        self.hello_times = {}    # ip -> recent hello timestamps
        self.held_since = {}     # addr -> first held-off login (REBIND_WAIT_S)
        self.last_sweep = 0.0
        self.lost_host = None    # (ip, name, until): the last host dropped while preferring the role
        self.world = WorldRecord(log) if free_world else None   # free world: the record and referee

    # -- helpers ---------------------------------------------------------
    def clock_seconds(self):
        return clock_at(self.clock_start, self.clock() - self.clock_zero)

    def set_clock(self, seconds):
        self.clock_start = max(0, min(DAY_SECONDS - 1, seconds))
        self.clock_zero = self.clock()

    def clock_packet(self, to):
        return header(FREE_WORLD, 0, to) + bytes((FW_CLOCK,)) + struct.pack("<I", self.clock_seconds())

    def out(self, sends):
        """The record's messages as packets: to one player, or to everyone."""
        packets = []
        for to, body in sends:
            pkt = header(FREE_WORLD, 0, to) + body
            if to == BROADCAST:
                packets += self.to_all(pkt)
            else:
                packets += [(pkt, p.addr) for p in self.players.values() if p.id == to]
        return packets

    def save_world(self):
        """The world file's text (what lasts, the clock), None in story co-op."""
        return self.world.save(self.clock_seconds(), self.clock()) if self.world else None

    def load_world(self, text):
        if self.world is None:
            return
        clock = self.world.load(text, self.clock())
        if clock >= 0:
            self.set_clock(clock)
        self.log(f"free world: {len(self.world.recs)} kept things read back" + (f", the time {clock // 3600:02d}:{clock // 60 % 60:02d}" if clock >= 0 else ""))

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

    def to_all(self, data, except_addr=None):
        return [(data, p.addr) for p in self.players.values() if p.addr != except_addr]

    def reject(self, addr, reason):
        return [(header(REJECT, 0, 0) + short_string(reason.encode()), addr)]

    def rate_limited(self, ip, now):
        times = [t for t in self.hello_times.get(ip, []) if now - t < 10]
        times.append(now)
        self.hello_times[ip] = times
        limit = 20 * MAX_PLAYERS if ip in ("127.0.0.1", "::1") else 20   # Playit / local tunnels share loopback across all players
        return len(times) > limit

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
            # Resend Welcome and Roster so a dropped UDP Welcome or Roster self-heals on keepalive.
            return [(self.welcome(player), addr), (self.roster_packet(), addr)]
        if ptype == BYE:
            return self.drop(player, "left")
        if ptype == FREE_WORLD:   # the record's, never forwarded
            return self.out(self.world.on_message(player.id, body, now)) if self.world else []
        if ptype == STATE and self.world:
            st = state_position(body)   # free world: the referee needs everyone's position
            if st:
                self.world.on_state(player.id, st[1], st[0], now)
        if ptype not in (STATE, WORLD, HIT, PARTY, APPEARANCE, OBJECTIVES, ACTION, NOTICE, ENTITY_LOOK):
            return []

        out = header(ptype, player.id, to) + body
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
        features = 0  # after the build: what the game can play (free world)
        if pos < len(body):
            try:
                raw, pos = read_string(body, pos)
                build = "".join(ch for ch in raw if ch.isprintable())[:32]
                if pos < len(body):
                    features = body[pos]
            except ValueError:
                pass
        if version != VERSION:
            return self.reject(addr, f"version mismatch: server {VERSION}, you {version}")
        if self.free_world and not features & FEATURE_FREE_WORLD:
            return self.reject(addr, FREE_WORLD_REFUSAL)   # only free-world rooms keep older builds out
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
        # Reconnect / NAT rebind: if the same IP and name has a silent slot from an old port, evict it before the full check.
        same = next((o for o in self.players.values() if o.addr[0] == addr[0] and o.name == name), None)
        stale = same if same is not None and now - same.last_heard > STALE_REBIND_S else None
        if same is not None and stale is None:
            since = self.held_since.setdefault(addr, now)
            if now - since < REBIND_WAIT_S:
                return []   # its old seat may be about to go quiet: wait for the next try
        self.held_since.pop(addr, None)
        was_host = stale is not None and stale.role == HOST
        old_id = stale.id if stale is not None else 0
        if stale is not None:
            if was_host:
                stale.role = GUEST   # no hand-over to someone else for the moment it takes to come back
            self.drop(stale, "replaced (it came back from a new address)", keep_world=True)   # the same game: its entities stay its own
        if len(self.players) >= MAX_PLAYERS:
            return self.reject(addr, "server full (4 players)")
        # The player set up as the host (prefer_host) gets the role back when it rejoins soon after being
        # dropped (a dead link, a suspended machine); the stand-in host hands it over. Not on a first join:
        # a prefer_host player joining someone else's room stays a guest. A replaced seat keeps its role.
        host, lost = self.host(), self.lost_host
        take_host = not self.free_world and (host is None or was_host or (prefer_host and not host.prefer_host and lost is not None and lost[0] == addr[0] and lost[1] == name and now <= lost[2]))   # free world: nobody hosts
        if take_host and host is not None:
            host.role = GUEST
            self.log(f"{host.name} (id {host.id}) hands the host role back to {name}")
        role = HOST if take_host else GUEST
        pid = old_id if old_id and all(o.id != old_id for o in self.players.values()) else self.free_id()   # a replaced seat keeps its id
        p = Player(pid, addr, name, role, prefer_host, now)
        self.players[addr] = p
        self.log(f"{name} joined as {'a player in the free world' if self.free_world else 'host' if role == HOST else 'guest'} (id {p.id}) from {addr[0]}, mod {build or 'older than 0.9.0-beta.7'}")
        out = [(self.welcome(p), addr)] + self.to_all(self.roster_packet())
        if self.free_world:
            out.append((self.clock_packet(p.id), addr))
            if old_id and old_id != p.id:
                out += self.out(self.world.leave(old_id, now))   # came back under another id
            out += self.out(self.world.join(p.id, now))           # its id blocks
        return out

    def welcome(self, p):
        h = self.host()
        welcome = header(WELCOME, 0, p.id) + struct.pack("<iBB", VERSION, p.id, h.id if h else 0)
        return welcome + bytes((MODE_FREE_WORLD,)) if self.free_world else welcome   # a story co-op Welcome stays as it was

    def drop(self, player, why, keep_world=False):
        self.players.pop(player.addr, None)
        self.log(f"{player.name} (id {player.id}) {why}")
        # Free world: its entities go to whoever is near them, before the roster says it's gone (their copies are still there).
        handed = self.out(self.world.leave(player.id, self.clock())) if self.world and not keep_world else []
        if player.role == HOST and player.prefer_host:
            self.lost_host = (player.addr[0], player.name, self.clock() + LOST_HOST_S)
        if player.role == HOST and self.players:
            # Hand the world to whoever prefers hosting, else the longest-joined guest.
            nxt = min(self.players.values(), key=lambda p: (not p.prefer_host, p.id))
            nxt.role = HOST
            self.log(f"{nxt.name} (id {nxt.id}) is now the host")
        return handed + self.to_all(self.roster_packet())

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
        for addr in [a for a, t in self.held_since.items() if now - t > 30]:
            del self.held_since[addr]
        if self.free_world and now - self.last_clock_sent >= CLOCK_EVERY_S:
            self.last_clock_sent = now
            out += self.to_all(self.clock_packet(BROADCAST))
        if self.world:
            out += self.out(self.world.tick(now))   # the referee, once a second
        return out


def write_status(path, relay, empty_since, now):
    """Who's in the room, for whatever runs this relay (the dedicated-server helper stops rooms nobody uses)."""
    tmp = path + ".tmp"
    with open(tmp, "w") as f:
        json.dump({"players": len(relay.players), "names": sorted(p.name[:32] for p in relay.players.values()),
                   "empty_since": empty_since, "updated": now}, f)
    os.replace(tmp, path)


def serve(port, password, bind="0.0.0.0", name="RDR2 Co-op server", list_server=None, status_file=None, list_key=None,
          free_world=False, clock_start=None, world_file=None):
    relay = Relay(password, log=lambda m: print(time.strftime("%H:%M:%S"), m, flush=True), name=name, free_world=free_world)
    if not free_world:
        world_file = None
    if world_file and os.path.exists(world_file):
        try:
            with open(world_file, encoding="utf-8") as f:
                relay.load_world(f.read())
        except (OSError, UnicodeDecodeError) as e:
            print(f"free world: couldn't read the world file: {e}", flush=True)
    if free_world:
        if clock_start is not None:   # --clock wins over the world file's time
            relay.set_clock(clock_start)
        print(f"free world (test mode): no host, everyone in their own save; the time is {relay.clock_seconds() // 3600:02d}:{relay.clock_seconds() // 60 % 60:02d}", flush=True)
    stop = threading.Event()
    if list_server:   # player counts are read without a lock: a stale count for a minute is fine
        threading.Thread(target=keep_listed, args=(list_server, name, port, relay, stop, list_key), daemon=True).start()
    try:
        run(relay, port, bind, status_file, world_file)
    finally:
        if world_file:
            save_world(relay, world_file)
        stop.set()
        if list_server:
            announce(list_server, "/v1/remove", {"port": port}, list_key)


def save_world(relay, path):
    """Free world: what lasts and the clock, written whole (a .tmp first, so a crash mid-write keeps the old one)."""
    text = relay.save_world()
    if text is None:
        return
    try:
        with open(path + ".tmp", "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
        os.replace(path + ".tmp", path)
    except OSError as e:
        print(f"free world: couldn't write the world file: {e}", flush=True)


def run(relay, port, bind, status_file=None, world_file=None):
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.bind((bind, port))
    sock.settimeout(1.0)
    print(f"relay on udp/{port}, protocol {VERSION}", flush=True)
    empty_since, last_status, saved_at = time.time(), 0.0, time.monotonic()
    while True:
        if world_file and time.monotonic() - saved_at >= SAVE_EVERY_S:
            saved_at = time.monotonic()
            save_world(relay, world_file)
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
    ap.add_argument("--free-world", "--open-world", dest="free_world", action="store_true",
                    help="test mode: a free world (no host, everyone in their own save, the server's clock)")
    ap.add_argument("--clock", help="free world: the time of day to start at, HH:MM (default: the world file's, else 09:00)")
    ap.add_argument("--world-file", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "free-world.txt"),
                    help="free world: what lasts (bodies, loose horses, wagons) and the time, kept between runs "
                         "(default: free-world.txt beside relay.py)")
    g = ap.add_mutually_exclusive_group(required=True)
    g.add_argument("--password")
    g.add_argument("--password-file")
    a = ap.parse_args()
    password = a.password if a.password is not None else open(a.password_file).read().strip()
    if not password:
        sys.exit("empty password")
    if a.public and not a.list_server:
        sys.exit("--public needs --list-server URL (the online room list)")
    clock_start = None
    if a.clock is not None:
        clock_start = parse_clock(a.clock)
        if clock_start < 0:
            sys.exit("--clock wants a time of day, HH:MM")
    signal.signal(signal.SIGTERM, lambda *_: sys.exit(0))   # service stop: still leave the online list
    serve(a.port, password, a.bind, a.name, a.list_server if a.public else None, a.status_file, a.list_key,
          a.free_world, clock_start, a.world_file)


if __name__ == "__main__":
    main()
