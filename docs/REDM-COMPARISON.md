# How RedM does multiplayer, and what it means for RDR2 Co-op

Written 6 Dec 2026 from public sources: the Cfx.re docs and forum (linked at the end) and our own code. The RedM
internals below come from the FiveM/OneSync documentation (RedM uses the same OneSync stack) plus well-known facts
about the framework. Anything not shown in those sources is marked as an inference.

## 1. The short answer

RedM and this mod solve the same problem at two different layers.

- **RedM works at the engine layer.** It boots RDR2's own multiplayer machinery, the network object system Red
  Dead Online uses, and replaces Rockstar's servers with its own (FXServer + OneSync). Every ped, horse, wagon and
  object is one real **network object**. Exactly one client owns and simulates it, and the game itself replicates it
  to everyone else as a **clone**, using the game's own serialisation ("sync trees" made of "sync nodes").
- **This mod works at the script layer.** Story mode has no network session at all, so we run two (to four) separate
  single-player worlds and make them look alike. We stream our own snapshots (`src/Net/World.cs`, `PlayerState`),
  spawn local look-alikes (partners' **stand-ins** in `Puppet.cs`, NPC **copies** in `MirrorWorld.cs`), and steer them
  with AI tasks every frame.

So we aren't doing it "wrong". We copy, by hand and through script natives, what RedM gets from the engine. Most of
our hard bugs live exactly in that hand-copying. RedM paid a price for its approach too: it gave up story mode.
RedM servers run their own game modes, and the campaign scripts don't run there (forum threads below).

## 2. What RedM gets from the engine that we rebuild by hand

| Problem | RedM (engine netcode + OneSync) | This mod (script layer) | Where in our code |
|---|---|---|---|
| **One identity per entity** | Each entity is one network object with a global network ID, owned by one client; other players see the game's clone of *that* object | Each game has its own NPCs; we map them to stream ids, spawn copies, and hide our own duplicates when another game's copy stands on the same spot | `OwnedWorld.cs` ids, `MirrorWorld.cs`, `DoublesSync.cs`/`src/Net/Doubles.cs`, `Adopt`, `_released`, `_taken` |
| **What a ped is doing** (animation, task, ragdoll, weapon, mount) | Replicated by the game's sync nodes: the clone plays what the owner's ped plays | Approximated: pose bits and flags in `PlayerState`, then tasks (go-to, scenarios, aim, ragdoll) re-issued on the stand-in or copy | `Puppet.cs`, `Stance.cs`, `WearEmotes.cs`, `AimShots.cs`, `VehicleSteer.cs` |
| **Smoothing** | The game's own clone blending | Our interpolation and extrapolation, then steering towards the target | `src/Net/Interpolator.cs`, `WorldBuffer` |
| **Ownership changes** | Per entity: when an entity leaves its owner's range it is migrated to someone else or disowned; scripts can request control | Per *area*: one area owner within 150 m runs everyone's NPCs; single NPCs can be granted to a follower for a brawl | `src/Net/Authority.cs`, `src/Net/Migration.cs`, `MigrationTick` |
| **Who spawns ambient life** | A world grid picks one population owner per cell, so ambient peds are spawned once | Every game spawns its own; we suppress ours round higher-priority players and delete strays | `BubbleCrowd.cs` (spawn-block volumes), `OwnedWorld.Skip` |
| **Late joiners and re-followers** | The server keeps every entity's latest sync tree (server-side `GET_ENTITY_COORDS` reads it), so a newcomer in scope gets full state | We resend looks and names when followers change, and resend our look on roster changes | `SendLooks`, `_lookSender.Resend()` (and Elie-0066's follower fix in test2) |
| **Range / scope** | Per player and per entity: an entity is sent only to players within the focus zone (424 units by default); scope enter/leave events | Per area: an owner sends its whole picked set to every follower | `EntitySelector.Radius = 424`, `OwnedWorld.Tick` |
| **Damage and events** | Game events (damage, explosions...) travel as game events through the server, which can see or block them | Our own hit, explosion and action messages, applied by whoever owns the target | `TakeHits`/`SendHit`, `Explosions.cs`, `Protocol.cs` notices |
| **Who may create entities** | Server rules (entity lockdown: strict / relaxed / inactive), server-created and orphan-mode entities | Conventions in code: guests hide their own script people, the host's story wins | `MirrorWorld` hiding, `HostWorld.cs` |

### Why this explains our bug list

Most crash and desync fixes in the last two test builds are symptoms of the script-layer approach:

- **Too many native calls per frame** (create and delete volumes, item sets, CREATE_PED during a story swap, steering
  natives in a shootout): Erekle's beta.25 to beta.27 fixes and zzyrrup's host crash fixes. RedM makes none of these
  calls for replication: the engine streams clones itself.
- **Copies popping, freezing or doubling** (lost packets, restarted counters, reused ids, a dead horse made again):
  test2's world buffer keep, Elie-0066's sequence and roster fixes, `HorseStay`. With one network object per entity
  these can't happen in that form.
- **Stand-ins that don't match** (dives that didn't play, broken-off scenarios, a dead partner still steered, a
  hidden stand-in that stayed hidden): steering approximations. Clones of real network objects play the owner's
  animation state.

## 3. What we can't copy, and why

**Using RDR2's own network objects inside story mode.** This is what would fix the most, and it isn't reachable from
here:
- Story mode never starts a network session, so the game's network object manager isn't running. ScriptHook natives
  (`NETWORK_*`) don't create one.
- RedM gets there with a large native (C++) framework: its own launcher, hooks deep in the game's networking and
  serialisation, sync node layouts reverse-engineered from the game's code (the OneSync docs say so), and a server
  that understands every node. That is a different project, not a feature of this one, and it breaks our rule of
  only using proven natives.
- **Inference:** even with it, the story scripts weren't written for a networked session. RedM doesn't run the
  campaign, and forum users say a dependency of the game scripts isn't met there. Shared story missions, this mod's
  whole point, would still need what we do today.

## 4. What we *can* borrow, within story mode and protocol 14

In rough order of value against effort. None of these needs the engine netcode.

1. **A server that remembers.** *Built (next test build): `src/Net/LookCache.cs` and `LookCache` in `server/relay.py`, for looks (players' clothes, horse tack, NPC looks); names not yet.* Let the built-in server and `relay.py` keep the latest look and name per entity and
   per player (they already relay those messages), and replay them to a newcomer or re-follower at once. That's
   OneSync's server-side copy of state in miniature. It ends the "resend everything when followers change" class of
   bug. It only touches the server and stays wire-compatible, because it replays messages the official build
   already understands.
2. **Per-recipient scope.** *Built (next test build): `src/Net/WorldScope.cs` and `WorldScope` in `server/relay.py`.* Send each follower only the entities within its own range, as OneSync's focus zone does,
   instead of the owner's whole picked set to everyone. That means less traffic in towns and fewer copies to make
   (the FFFFF crash and spawn pacing). For a protocol-compatible version, the server filters a world packet per
   recipient by distance, if packet splitting allows. Needs a design.
3. **Per-entity owners where it matters most.** *Built (next test build, off by default: `[Gameplay] LendFightingNpcs`): `src/Net/EntityOwners.cs` and `src/Mod/AreaLoans.cs`, for NPCs a guest fights up close or has on a rope; riding next to one isn't covered.* The area-owner model hands a whole area over at once (hence the
   flip-flop margins in `Authority.cs`). OneSync migrates single entities. We already do it for brawls
   (`Migration.cs`). Extending that to "the player fighting or riding next to it owns it" would cut steering
   artifacts on the things players touch most. That's a big change, so test it on its own build.
4. **A population grid.** *Built (next test build, [Gameplay] PopulationGrid, off by default): `src/Net/PopulationGrid.cs` and `src/Mod/BubbleCrowd.cs`.* Pick one population owner per map cell (deterministic, by the same rule on every game),
   instead of suppression bubbles around players. Others block ambient spawns in that cell. This replaces
   `BubbleCrowd`'s volumes and doubles hiding with one rule. Medium effort.
5. **Fewer, cheaper natives per tick.** *Built (next test build): `src/Net/FrameBudget.cs`, used by `MirrorWorld` (bubble mirrors too); far copies steered every 2nd or 4th frame, a cap a frame, `[Gameplay] FrameBudget`.* RedM's lesson by contrast: replication shouldn't cost native calls. Budget our
   per-frame native work (spawning is paced already; extend that to steering, look reads and scans) and keep the
   world gate and scene quiet guards on everything that creates or steers.
6. **Server-side rules for creating things** (RedM's lockdown modes). *Built (next test build): `src/Net/SpawnRules.cs`, decided in each game (no server change), same behaviour as before, with the table at its top.* A clear rule for which game may create a
   networked entity in which situation, enforced in one place instead of scattered conventions.

## 5. Bottom line

RedM is better at *replication* because it uses the game's own netcode. That's also why it can't do story mode. This
mod's approach is the only one that keeps the campaign, so the way forward isn't to become RedM. It's to borrow its
architecture ideas: a server that keeps state, per-recipient scope, per-entity ownership, a single population rule
and a native budget. And keep hardening the copy-and-steer layer, as the test1 and test2 fixes do.

## Sources
- OneSync reference (sync trees and nodes, the player 31 relay, focus zone, culling, lockdown, server-created entities): https://docs.fivem.net/docs/scripting-reference/onesync/
- RedM OneSync technical preview (RedM supports only OneSync "infinity"; early limits): https://forum.cfx.re/t/technical-preview-onesync-now-available-for-redm/4413410
- Routing buckets: https://docs.fivem.net/docs/cookbook/2020/11/27/routing-buckets-split-game-state/
- State bags: https://docs-backend.fivem.net/docs/scripting-manual/networking/state-bags
- Server-side persistence and unowned entities: https://docs.fivem.net/docs/cookbook/2020/07/10/a-quick-note-about-onesync-server-side-persistence/
- Ownership and migration problems reported by users (trains, vehicles): https://forum.cfx.re/t/trains-behaviour-in-redm-onesync/5248684, https://forum.cfx.re/t/onesync-severe-vehicle-entity-desync-with-repeated-ownership-migration-and-invalid-uniqifier-reproducible-on-clean-server/5422910
- Story mode not available in RedM: https://forum.cfx.re/t/feature-request-nohelp-redm-singleplayer/1639651, https://forum.cfx.re/t/storymode-redm/1470888
- The Cfx.re source (FiveM, RedM, FXServer): https://github.com/citizenfx/fivem
