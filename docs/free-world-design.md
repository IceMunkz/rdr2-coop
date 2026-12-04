# Free world: one perpetual world on a server (design, 4 Dec 2026)

Status: steps 1 and 2 written (branch `freeworld`), never played. The server side (relay.py and Relay.cs:
ids, the referee, spawn order, the record, restores, the world file, the clock) is unit-tested on both
servers; the game side is written but has never run in a game. See "Step plan" at the end for what is left.

The host's session stays **story co-op** (test7): 1-4 players locked to the host, the host's save is the
world. Nothing in this document changes it: every free-world path is switched on only by a server started
as a free world, and story co-op rooms see the same packets as before.

## The idea in one paragraph

A server runs the room and nobody hosts. Every player plays their own save, story and money. The server is
the world's **record and referee**: every shared person, animal, horse and wagon has one server-wide id and
is simulated by exactly one game at a time (its owner); every other game near it shows a copy. When the
owner rides away, the server hands the entity to a game still near it, whose copy becomes the real one.
Only when no player is near does an entity go, and the things that should last (bodies, horses, wagons) are
remembered by the server and put back when someone returns. Ambient crowds are made fresh by the games, as
the game always does, but in a spot where players overlap only one game makes them. This is RedM's "entity
ownership" (OneSync) done inside story mode.

Why not the earlier "Bubbles" draft as the base: bubbles link two players' worlds and show each other's
people as copies, but nothing has an identity beyond the game that made it. In an overlap both games' people
show (duplicates) and when the link breaks every copy vanishes with it. One record of who owns what fixes both.

## What we take from RedM (and what we can't)

RedM (Cfx.re) runs RDR2 in its online (network) mode with its own server, OneSync. We can't use its code: it
drives the game's own network sync, which story mode never runs (story scripts, missions and saves don't run
under RedM), and its code is under Cfx.re's own licence, not GPL-3.0. We take its **design**, which has been
proven on thousands of servers:

| RedM / OneSync | Here |
|---|---|
| The server keeps every networked entity, with a network id | the server's record: one id per shared entity, ids handed out in blocks |
| One client owns (simulates) each entity; others get its state | the owner's game streams it (World packets, as now); others show copies (MirrorWorld) |
| Migration: when the owner leaves the entity's range, the closest client in range takes it | hand-over: the server offers it to the nearest player who has a copy, who promotes it (Migration's seed) |
| Culling radius (424 m by default) | each game streams what's within 424 m of the linked players (EntitySelector.Radius, already) |
| Orphan modes: delete when no one is relevant, delete with its owner, keep | per kind: ambient people go when nobody's near; bodies, horses, wagons are kept (dormant) |
| Entity lockdown: the server decides who may create entities | spawn order: in an overlap only the top-ranked game makes new ambient life |
| State bags: key/value state kept on the server | the persistent record (world file) and the server clock |
| Routing buckets: separate worlds on one server | later, maybe: a mission's people seen only by its party |

What RedM has that we can't copy: the game's own net objects (every animation, task and ragdoll synced by the
engine). We keep our own stream (positions, actions, scenarios, health), which is why copies are approximate
and why hand-over must be rare and calm, never a ping-pong.

## Two modes side by side

| | Story co-op (host's session) | Free world (server) |
|---|---|---|
| Started by | anyone hosting (RunServer, or relay.py) | relay.py `--free-world`, or RunServer with `[Coop] FreeWorld=Yes` |
| Whose save | the host's (guests load it) | each player's own (no HostWorld swap, no save guard) |
| Story missions | the host's only (MissionBlock stops guests') | each player's own (MissionBlock off); joining others' later |
| Where you can go | within 300 m of the host | anywhere |
| Time of day | the host's | the server's clock |
| People around you | the host's world where you're near the host | your own game's, plus copies of entities other games own |
| Money, honor, progress | the host's story; mission money shared | each player's own |
| Host role | first in hosts; handed on when the host leaves | none: HostId 0 for everyone |

## The server's record

Every entry: `id` (u16), `owner` (player id, 0 = dormant), `kind` (human, animal, horse, vehicle), `flags`
(dead, mission, ridden), `model`, position, heading, last report time, last hand-over time.

### Entity ids

- Ids are server-wide. The server leases each game **blocks of 256 ids** (blocks 1-255 of the u16 space):
  two when it joins, another when it asks (its pool below 64). A game names every entity it streams with an
  id from its blocks, so ids never clash and an entity keeps its id when its owner changes: the new owner
  streams it under the same id, and a third game moves its copy from one owner's mirror to the other's
  without a pop.
- A block comes back for leasing only when nobody holds it as a current block, no record uses an id in it,
  and no report has used one of its ids for 5 minutes (EntityIds' 2-minute graveyard can bring an id back).
- A report for an unknown id is taken when the id isn't in a block leased to another present player.

### Reports

Each game sends the server, once a second, the entities it owns and simulates (the ones it streams to linked
players, and the lasting ones within 150 m of its player even when nobody else is near), split into packets
of at most 50. Entities it lost are sent as **gone**: *destroyed* (it vanished within 100 m of the player:
looted, picked up, deleted) or *culled* (it went out of range). An entity its owner stopped reporting for
5 s while the owner kept reporting counts as culled.

- Culled or orphaned: **lasting** entries go **dormant** (kept with their last state); others are forgotten.
- Destroyed: forgotten, lasting or not.

### Who owns, and hand-over (the referee)

Owner = the game that made the entity (or adopted it). The server checks every entry once a second
(`Handover.Decide`, pure, mirrored in relay.py):

- The owner keeps it while its player is within **150 m** of it.
- Past that, the server offers it to the nearest other player who is within **120 m** of it, at least
  **40 m** nearer than the owner, not away, and linked to the owner (within 320 m of the owner's player, so
  their game has a copy to promote).
- A **15 s cooldown** after each hand-over (skipped when the owner is gone): with the 150/120/40 m gaps, an
  entity between two players never flips back and forth.
- The owner **left or went away** (no position for 20 s; 180 s in a cutscene or fade): the nearest present
  player within 320 m of the owner's last position and 120 m of the entity gets it at once.
- Nobody can take it: lasting entries go dormant, others are forgotten (the owner's game culls them itself).
- Never handed over: mission entities (their scripts own them).
- At most 8 offers to one game per second (a town's worth of people mustn't arrive in one frame).

The hand-over is two-step, like Migration: the server **offers** (to the new owner only); the new owner
promotes its copy into a real entity, keeps its id, and answers **took** (or **refuse**: no copy). Only then
the server **commits** and tells everyone the new **owner**:

- the old owner stops streaming it; still linked to the new owner, it binds its real one to the new owner's
  stream (MirrorWorld.Bind, as Migration does); otherwise it lets the game cull it;
- a third game moves its copy from the old owner's mirror to the new owner's (same id: no pop).

An offer not answered in 4 s lapses; the entity stays where it was (or goes dormant if its owner is gone).

**Claims**: a player who gets on a copy horse (MirrorWorld already makes it theirs) claims it; the server
commits the claim at once. Later: a wagon a player drives.

### Spawn order (no duplicates in overlaps)

The server ranks the players (`SpawnRank.Order`): a player in a story mission first (their mission's people
must be real), then the one **settled longest** (their anchor: the spot they've stayed within 150 m of), then
the lowest id; away players last. It sends the order to everyone when it changes and every 5 s. Each game
applies the existing bubble crowd rule with that order instead of "host, then lowest id": within 200 m of a
higher-ranked player it stops spawning ambient life and retires its own off-screen ambient people; the
higher game's people show as copies. A rider passing through a town never outranks the player standing in it.

### What lasts (the persistent record)

| Kind | Kept when nobody is near | For |
|---|---|---|
| Body (dead human or animal) | yes | 20 min |
| Horse without an NPC rider | yes | 60 min |
| Wagon, coach, boat | yes | 6 h |
| Living ambient person or animal | no: the game makes fresh ones | - |
| Mission entity | never | - |
| Time of day | yes (the server clock) | always |
| Weather, camps, dropped loot | later (step plan) | |

At most 400 dormant entries (the soonest to expire go first). The server writes them and its clock to a text
file every minute and when it stops (relay.py `--world-file`, the built-in server `scripts\RDR2Coop.world.txt`),
and reads it at start.

**Restore**: a dormant entry dormant for at least 30 s, with a present player within **100 m**, is offered to
the nearest such player as a **restore**: their game spawns it (a dead body, a horse, a wagon), names it with
the same id and answers took. Unanswered in 5 s: tried again after 30 s.

### The clock

The server keeps the time of day: it starts from the world file (else 09:00) and runs at the game's rate
(2 real seconds a game minute). It sends it to every game at join and every 10 s; a game more than 90 s
(game time) off sets its clock (EnvSync's rule). Mini-games that run the clock their own way are left alone.

## Wire

Free world adds one packet type, **17 FreeWorld** (`kind` byte, then the body), and two optional trailing
bytes. Everything is little-endian. Protocol stays **14**: story co-op rooms and their builds don't change.

- **Hello**: a `features` byte after the build string (bit 1: "can play a free world"). Older servers stop
  reading after the build string, so they never see it.
- **Welcome** from a free-world server: a `mode` byte after the host id (1 = free world). Older builds never
  get one (they're refused first). Story co-op Welcome is byte-for-byte as before.
- **Keeping older builds out**: a free-world server refuses a Hello without the feature bit: "free world:
  needs a newer mod" (a Reject's reason is cut at 32 bytes; older builds show "disconnected (refused: ...)"). Only free-world rooms do.
- FreeWorld packets go to the server (`to` = 0) and come from it (`from` = 0); a story co-op server drops them.

| Kind | Way | Body |
|---|---|---|
| 1 clock | server -> all | u32 game seconds of the day |
| 2 ids | server -> one | u16 first id, u16 count (a block) |
| 3 rank | server -> all | u8 n, n x u8 player id (spawn order, best first) |
| 4 offer | server -> new owner | u8 n, n x (u16 id, u8 from) |
| 5 owner | server -> all | u8 n, n x (u16 id, u8 owner, u8 from) |
| 6 restore | server -> one | u8 n, n x entry |
| 20 report | game -> server | u8 n, n x entry (at most 50) |
| 21 gone | game -> server | u8 n, n x (u16 id, u8 reason: 1 culled, 2 destroyed) |
| 22 took | game -> server | u8 n, n x u16 id |
| 23 refuse | game -> server | u8 n, n x u16 id |
| 24 claim | game -> server | u8 n, n x u16 id |
| 25 need ids | game -> server | - |

Entry (24 bytes): u16 id, u8 kind (1 human, 2 animal, 3 horse, 4 vehicle), u8 flags (1 dead, 2 mission,
4 ridden by an NPC), u32 model, f32 x, y, z, f32 heading.

World, State, Hit, Action and the notices stay as they are; ids in World packets are now the server's.

## The server's job

`server/relay.py --free-world` and the built-in server (`Relay.cs`, `[Coop] FreeWorld=Yes` with RunServer)
do the same; the decisions are pure code with the same tests on both sides (`src/Net/FreeWorld.cs` and its
Python twin in relay.py):

- no host role: everyone joins as a guest, HostId 0, nobody is promoted;
- reads each player's position and flags from the State packets it forwards (it never did before);
- keeps the record, leases ids, runs the referee, the spawn order, the restore and the clock once a second;
- writes the world file.

The server simulates nothing: RDR2 only simulates around a running game's player, so where no player is,
nothing moves; the record only remembers.

## Missions in a free world (phase 3, not built)

Each player runs their own story missions. A nearby player gets "<name> is starting <mission> - J to join";
joining puts them in that mission's party with the **runner in the host's place**: the runner's cutscenes and
loading screens, revives, the mission money share, the leash to the runner for the mission's length, as
story co-op does today with the host. Mission entities are the runner's (never handed over). A player who
doesn't join and comes close sees them as copies, with a notice ("Pete's mission is here"). Open question:
hide them from non-members instead (RedM's routing bucket idea).

## Risks (for the first sessions)

- **Promotion is the delicate step.** A copy becoming real has to pick up the stream's health, task and
  look; Migration does this for one brawl target and has had little play. Hand-over makes it routine.
- **Duplicates on a conflict.** If an old owner's game still has an entity the server thought was culled
  and it was restored elsewhere, both exist (the 30 s wait before a restore makes this rare).
- **Copies moving between mirrors** (a third player) is new code.
- **Spawn order** relies on the bubble crowd rule (suppression and retiring), which has had little play.
- **Different chapters** side by side may look odd (the camp, Guarma, the epilogue). Allowed; a notice later.
- **Performance**: each game runs its own world plus copies; three players in one town is the heaviest.
- **The clock** fights mini-games and sleeping (sleep jumps the clock: the server's wins 10 s later).

## Step plan

0. Story co-op (test7) in real sessions first: it shares the copying, cutscene and mission code.
1. **Session mode**: `--free-world` / `[Coop] FreeWorld=Yes`; no host role; older builds refused from
   free-world rooms only; own saves (no HostWorld), MissionBlock off, no MissionParty leash, own enRage,
   bubbles always on, the server clock.
2. **One world**: on the server, ids, reports, the referee with hysteresis, spawn order, the record,
   restore, the world file and the clock, all pure and tested on both servers; in the game, id blocks in
   EntityIds, reports, promote on offer, give away on commit, copies moved between mirrors, spawn order in
   the crowd rule, restore of bodies, horses and wagons, claims of copy horses. **Written (never played).**
   Left from it, for after the first sessions:
   - wagons are reported, kept and restored but never handed over (their offers are refused, so they stay
     with the game that has them); dead copies aren't promoted either (bodies change owner only when kept
     and restored);
   - law, doors and trains: trains follow the server's spawn order, law and doors still follow the lowest
     id (Authority's lead);
   - a restore can't tell a model the game won't spawn from one still loading: it's refused quietly and
     tried again every 30 s;
   - the room browser and the co-op menu don't say "free world" yet; mission entities stay out of the
     record (phase 3).
3. **Missions together**: the join invite, the runner in the host's place.
4. **More that lasts**: weather from the server (each area's top-ranked game), campfires and camps, dropped
   loot, a stolen wagon kept longer; the room browser saying "free world".
5. **Polish**: chapter-difference notices, "a mission is here" notices, log lines tuned from sessions, more
   than 4 players (the game's model and people limits make 4 the safe start).

## Decisions for later

- Where the always-on server runs (a home PC over Tailscale, or a port opened on a router; never a
  third-party relay).
- Whether players in different chapters may share a room (recommended: yes, with a notice).
- Mission entities: copies for everyone near, or only the party (above).
