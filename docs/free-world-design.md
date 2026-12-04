# Free-world co-op on a server: design (draft, 4 Dec 2026)

Status: design only, no code yet. The host's session stays **story co-op**: 1-4 players locked to the
host (test7). This document is about the second mode: everyone playing their own game in one shared
world, with nobody acting as the host.

## Why a single host doesn't work here

Today one game is the host. Its save is the world everyone plays in, and many things come from that
game:

- the guests load the host's save (HostWorld);
- only the host can start story missions (MissionBlock stops the guests');
- time of day and weather (EnvSync);
- the law, doors and trains near it;
- shared slow motion and the group pause;
- the shared rewards and team votes.

The server (`server/relay.py`) only forwards packets, but it still makes the first player in the room
the host.

In a free world, players are spread over the map doing different things. A host in Saint Denis can't
run the world for a player in Strawberry. If the host closes their game, everyone loses the world.

## The model

**No host.** The server forwards packets and keeps the room going. Every game runs its own player's
save and the world around them.

| | Story co-op (host's session) | Free world (server) |
|---|---|---|
| Whose save | the host's (guests load it) | each player's own |
| Story missions | the host's only; guests come along | anyone can start their own; others can join |
| Where you can go | within 300 m of the host | anywhere |
| Time of day | the host's | the server's clock |
| Money, honor, progress | the host's story, mission money shared | each player's own |
| Leaves when the host leaves | everyone | nobody: the room stays up |

### Who runs a shared area

This builds on **Bubbles**, already in the code behind `[Gameplay] Bubbles` (a test setting, never
played in a real session):

- Every game always runs the world round its own player.
- When two players get within about 320 m, their games link. Each shows the other's people, animals and
  wagons as copies, and nothing of its own vanishes.
- In an overlap, only one game spawns new ambient people (now: the host, else the lowest player id).

The free-world rule replaces "the host first" with:

1. a player in a story mission (their mission's people must be real for everyone near them);
2. otherwise the player who has been in the area longest (fewer hand-overs when someone rides through);
3. then the lowest player id.

The law, doors and trains in an overlap follow the same order ("the lead", as Bubbles already calls it).

### Story and saves

Each player plays their own save, so nothing is swapped and nobody's save can be overwritten. This
removes HostWorld and the save guard from this mode, which is the riskiest part of today's guest join.

The catch: players can be in different chapters, and the world differs between them. The gang's camp
moves, some towns change, Guarma, the epilogue and the snow of chapter 1 are separate. Two players in
different chapters still see each other and each other's people, but the world they stand in may not
match. Recommended: allow it, and tell both players when their chapters differ.

### Missions

- Anyone can start their own story missions (MissionBlock is off in this mode).
- Players nearby get an invite: "Pete is starting *Americans at Rest* - J to join". Joining works like
  story co-op does today, with the mission's runner in the host's place: put beside them, their
  cutscenes and loading screens, revives, and a share of the mission money.
- A player who doesn't join and stays close sees the mission's people as copies. To keep them from
  walking into the middle of it by accident, they get a notice ("Pete's mission is here").

This is the "invite people to join us in missions" idea, and it fits this mode better than the host's
session.

### Other systems

| System | Today (host) | Free world |
|---|---|---|
| Time of day | host's clock | the server's clock, sent with the roster |
| Weather | host's, near them | each area's runner, as Bubbles does |
| Law, bounties, honor | host runs the law near them | each player's own; the law in an overlap from the lead |
| Slow motion, group pause | everyone | only players linked to each other |
| Team votes, shared rewards | the host's mission | the mission's runner and the players who joined |
| Down and revive | everyone in the session | players linked to each other |
| enRage | the host's | each player's own (no sharing at first) |
| Activities (poker, races, duels) | the host's world | whoever starts them, as today with Bubbles |

### The server

The server already exists (`server/relay.py`, Python, no dependencies). It would get a free-world
setting: `--free-world` gives nobody the host role. It would also send its clock with the roster, and
turn away builds that don't know the mode (the build check already says when builds differ).

It runs on any always-on PC the players can reach: a home PC over Tailscale, or a port opened on the
router. No third-party relay or tunnel. Up to 4 players to start, as now.

## Risks

- **Bubbles hasn't been played.** Linking and unlinking areas is where duplicate and vanishing NPCs
  come from (the oldest bug reports). This mode stands or falls on it, so it needs real sessions early.
- **Different chapters** may look odd side by side (see above).
- **Missions near other players.** A mission tuned for one player, with other players' worlds linked
  next to it, may spawn or despawn things the mission script didn't expect.
- **Performance.** Each game runs its own world plus copies of linked ones; three players in one town
  is the heaviest case.

## Steps

0. Test story co-op (test7) in real sessions first: it shares the copying, cutscene and mission code.
1. **Roam together.** The server's `--free-world` setting; a client mode with no host (own saves,
   Bubbles always on, MissionBlock off, no HostWorld); each player's missions run alone. Goal: ride
   around together for an evening with no duplicate or vanishing people.
2. **One world.** The server's clock; the lead (law, doors, trains) in overlaps; slow motion, pause,
   down and revive between linked players.
3. **Missions together.** The join invite, with the runner in the host's place (cutscenes, revives,
   mission money).
4. **Polish.** Chapter-difference notices, the "mission here" notice, logs tuned from the sessions.

## Decisions for later

- Where the server will run (which always-on PC).
- Whether players in different chapters may share a room (recommended: yes, with a notice).
- More than 4 players (the game's limits on people and models make 4 the safe start).
