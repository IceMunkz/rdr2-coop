# Free roam on 0.9.1: what came over from the story track, and what didn't

Branch `freeroam`, cut from `upstream/main` = BigCheeseThe3st's RDR2 Co-op 0.9.1-beta.6 (`2d97701`), with his
0.9.1-beta.7, beta.8 and beta.9 merged since (6 Dec 2026; test2 is on beta.8, test3 on beta.9). Goal: the
community build's main line, free roam in the host's world as the official mod plays it, plus the community fixes
that suit free roam. The mod is free roam co-op with mission support. Linear story co-op (`coop-seamless`, last
`v0.9.0-beta.8.8-community.5-test10`) was dropped for good on 6 Dec 2026 and is kept only as history
(`docs/TRACKS.md`). Written 5 Dec 2026.

## 1. How the official 0.9.1 free roam works (the survey)

- **Hosting.** The host's game runs the server (`RunServer=Yes`, `src/Net/Relay.cs`, UPnP from `src/Net/Upnp.cs`);
  `PreferHost=Yes` takes the role back after a drop. `server/relay.py` is the standalone server. Officially,
  joining without port forwarding goes through STUN, a rendezvous on its room list and a Cloudflare TURN relay
  (`src/Net/HostRendezvous.cs`, `src/Net/Stun.cs`); the community build turns that off (section 3).
- **Joining.** F10 twice opens the co-op menu (`src/Mod/ServerBrowser.cs`): Session (update, mission party, host
  here, partner actions), Games (LAN broadcast and the official online list, `list-server/`), Settings, More. A
  room's password is typed on the game's keyboard. `Server=` may also name a room.
- **The world.** The host's story is the shared one: a guest's saves are backed up and the guest is restored into
  the host's story globals through the game's own checkpoint restore, then streamed changes
  (`src/Mod/HostWorld.cs`, `src/Net/WorldShare.cs`, `src/Net/SaveGuard.cs`); leaving brings the guest's own story
  back. A guest's own story missions are blocked (`src/Mod/MissionBlock.cs`). There is **no leash**: everyone
  roams freely.
- **Areas and NPCs.** Each game runs the area round its player and shares it when players are within 150 m (the
  host's game first): `src/Mod/OwnedWorld.cs` sends its NPCs and vehicles, `src/Mod/MirrorWorld.cs` draws the owner's
  as copies. 0.9.1-beta.1: up to 192 NPCs from up to 424 m.
- **Partners.** Each partner is a stand-in ped (and horse) steered from their snapshots (`src/Mod/Puppet.cs`,
  `src/Net/Interpolator.cs`): aim, shots, stance, cover (#44), carrying, emotes, name tags.
- **Mission party** (`src/Mod/MissionParty.cs`): on by default once a second player is in; members follow the host
  into missions, are faded during the host's cutscenes and put next to the host afterwards, or when the host ends
  up far away (fast travel). A member far away is asked first ("going to <host> in 30 s": N stays for 5 minutes, Y
  goes now). The host can switch it off. This is the official behaviour and stays as it is (see section 6).
- **Pause and pace.** Any player's pause menu pauses every game (0.9.1-beta.1, `HostPauseForAll`); shared slow
  motion (`SharedSlowMotion`, notice 27); pause on notice 28.
- **Saves.** The guest's own saves are guarded the whole time it's in the host's story; `SaveFolder=` and the
  search of the usual places (beta.4) find them.

## 2. Already in the official 0.9.1 (nothing to port)

| Community change | Official |
|---|---|
| Doors open for guests (#45, IceMunkz) | 0.9.1-beta.5 |
| Partners' cover on stand-ins (#44, IceMunkz) | 0.9.1-beta.5 |
| More NPCs for guests, further away (community fork's idea) | 0.9.1-beta.1 (192 NPCs, 424 m) |
| A body dead for the host doesn't stand up on one "alive" reading | 0.9.1-beta.1 (two readings) |
| Stand-ins stuck against something only in your game | 0.9.1-beta.4 (#98, moved after 1.5 s) |
| Partners' guns on stand-ins (story track 8cca653) | 0.9.1-beta.6 (#97, its own fix) |
| Group pause (story track 12b3d8d, notice 41) | 0.9.1-beta.1: any player's pause pauses everyone (notice 28) |
| Co-op slow motion (story track acfc98f, notice 46) | 0.9.0-beta.8.9: shared slow motion (notice 27) |
| Empty / 0.0.0.0 join address | 0.9.0-beta.8.14 (merged with iK4w4's fix, section 3) |

## 3. Ported to `freeroam` (track-neutral)

Cherry-picked with authorship kept (`git cherry-pick -x`, so each names its source commit), or hand-ported where
the story track had rebuilt the surroundings.

| Commit here | From | What |
|---|---|---|
| `774eef1` | c87c2b6, Erekle2909 | Cutscene lip sync and missing actors |
| `30b0f0f` | 8de827e, Erekle2909 | Campfires show for partners (#19), **notice 53** (his fork used 27 = official slow motion) |
| `8691546` | 2f2d50b, Erekle2909 | Pelts, carcasses, people on a partner's horse (#15), **notice 54** (was 27/28) |
| `a703306` | 98aa176, Erekle2909 | Tackling and grappling (#21), action kind 11 |
| `8e124cf` | d5b8d20, iK4w4 | Empty or stale join address; merged with the official 8.14 fix |
| `852c701` .. `9934372` | Erekle2909, #11 #25 #16 #7 #24 #14 #17 #13 #12 #18 #20 | Saddle, AppearAs note, explosion ragdolls, fire bottles, waypoint note, F10 menu hardening, horseback aim, hit stagger, corpse carry, wagon explosions, fishing |
| `4d02c8e` | eaf5c38, Erekle2909 | Crash fix: item sets made once and reused (CREATE_ITEMSET) |
| `4dc5f98` | 1448544 | NPC copies dropping dead while alive for the owner (#50), merged with the official two-readings rule |
| `e8e16e4` | 0e5ea8d | New NPC copies paced 4 a frame, nearest first (#51, #43, FFFFF crash) |
| `dd63820` | 8600e24 + f2b80f0 (hand-port) | Join codes: Invite a friend (host, copies the code), Join with the copied code, Join with a code (spaces for `:` `/`); UPnP lease renewal past 24.9 days (Erekle2909) |
| `43d3f22` | 7485d22 (hand-port) | Community build: no official update or channel switch, no log upload, no official room list unless `ListServer=`, no STUN/TURN relay |
| `042ca84`, `bec7328`, `58842e7` | fa18316, 15a5bd6, Erekle2909; 849f4c7 | Guests' own story mission intros stopped (force cleanup) so they can't start next to the host's |
| `4d90a55`, `3b80770` | 2e15a92, 198848a, Erekle2909 | Wagons: only real wrecks explode; a wreck is never copied whole |
| `18c4a28` | cfbe848, Erekle2909 | Log the people copies count; writhe check sends only its own people |
| `cefc5ff` | bb19782, 85d57dd, 450c600, 0b8ebd5, 7fa99d6, 9f9d0d1, 87d717f, 6de6a57, 2606292 | Community setup, single-file installer, `package-test.sh`, LF shell scripts; README rewritten for free roam |
| **test2** | | |
| `b762266` | upstream 5b50d89, b97b343, 56f6b3f | Merge of the official 0.9.1-beta.7 and beta.8 (no bumping partners over #103, missing-file message, crash trace, malformed world packet cap) |
| `e0679d5` | 294c1a9, Erekle2909 (beta.26) | Entity scan: one search volume moved and resized, backs off 5 s when refused, released on stop. `BubbleCrowd` already keeps one volume per player and moves it: unchanged |
| `8ede463` | b126852, Erekle2909 (beta.27) | World gate (`src/Net/WorldGate.cs`, tested): no peds, NPC-copy vehicles or trains made during a story swap or loading screen, nor 2 s after |
| `a168afe` | 4d4ea4f, Erekle2909 (beta.25) | `SceneQuiet`: shared pause and slow motion wait out cutscenes, mission scenes, fades and loading; a hidden stand-in is shown again within 1 s and rebuilt if it keeps hiding. On 0.9.1 the pause lives in `SlowMo` and is sent only from the pause menu, so his "a game held in a load doesn't report a pause" was already true |
| `d2d8e41` | 2706a11, Elie-0066 (Lyriiie fork; = b005896 on RAZORRZR0/all-in-one) | Sync gaps: hit/action sequence numbers forgotten on leave or reused id; a sequence jumping back > 1000 is a restart; NPC looks again when the followers change; our horse's look to newcomers at once; dives count as moves; broken-off scenarios replayed. With its tests |
| `1807afc` | zzyrrup 4cfdb3c (hand-port) | Host crash fixes: owned-area line's tick (no second vehicle-pool walk, no looks/names, law/doors/hits next tick); wagon steer no natives while the gate is closed or in a mission scene; downed controls taken once per 2 s, not in a load or mission scene. Their "quiet hold" = our world gate |
| `f7326a4` | zzyrrup cfd52de, bfac1c6, 16fe14e | `WorldBuffer`: an NPC, wagon, boat or train left out of up to 4 world packets stays (the official code had no one-packet keep); tested |
| `8aec946` | zzyrrup 027a71a, 05044f9 | A down or dead partner's stand-in lies where they are and holds its fire (`PartyDown.OnGround`, tested) |
| `4d1ec36` | zzyrrup b11efee | A dead player horse with no body here isn't made again (`HorseStay.LeaveDead`, tested) |

**zzyrrup's fork (protocol 13): what was taken and what wasn't.** Only fixes that need no wire change and apply
to the official code were hand-ported (above). Skipped:
- 756e140 (a wrecked wagon wrecked once): already covered by the copy's `Destroyed` flag in `MirrorWorld` (from
  Erekle's #18 port and the official code).
- f0ea4ab, c52e73e (speech frames not replayed, a missing frame doesn't move the mouth, late lines not shown
  again, gestures on the emote packet): the official 0.9.1 has no speech streaming (`SpeechPace`/`SpeechTap`) or
  `PossePlay` conversation lines, so there is nothing for them to fix here.
- Anything with pose bits, notice kinds, packet fields or protocol-13 numbering: lasso, hogtie and reload pose
  bits, the conversation event (notice 34), posse jobs, HUD, loot, combat and team support (notices 35-38),
  cover facing bytes, the tackle pose bit, horse health/stamina and the wanted score on the state packet.
- Story flow: host fast travel bringing the guest, mission ready checks, keeping the guest in the host's
  mission, the guest's mission complete card, the mission coach rules.
- The rest of their squashed 4cfdb3c (lasso and movement work, shared horse get-on/off, mounted aim, wounds and
  blood sharing): feature work rather than crash fixes, much of it on new wire fields.

**Protocol.** Still 14. New messages only: notices 53 (campfire) and 54 (horse load), action 11 (tackle). The
official 0.9.1 reads unknown notice and action kinds and ignores them (`Protocol.Read` casts, the handlers have no
branch for them), so official and community players play together; they just don't see each other's campfires,
horse loads and tackles. The legacy readers of 27/28 as campfire/horse load (story track) were left out on purpose:
on free roam 27 and 28 are the official slow motion and pause.

## 4. Track-neutral, not ported yet (follow-ups, in rough order of value)

Each sits on story-track rewrites, so it needs a careful hand-port rather than a cherry-pick:

- **Guest cutscenes** (088020b, 132b47e, Erekle2909): show hidden cast members, wait 1.5 s for the host's cast,
  stop our own story cutscene while the host's plays. `Cutscenes.cs` on the story track has catch-up and retry
  logic the official one doesn't.
- **Fist fights** (1c5d5ea, 08bc516, ae55dcf, 45c86a8, Erekle2909): limp without the get-up loop, bare fists stay
  bare, getting up where you lie, no law of your own in another game's area. Built on the story track's revive and
  `PosseCombat.cs`.
- **Riding along in a partner's wagon** (e5fce05, eb03d16, 885e5f1, 12727b3, Erekle2909; 9d2d65a, 6bcb60b): needs
  the story track's ride-double net layer (`src/Net/RideDouble.cs`).
- **Landing on clear floor** (cf05d76, Erekle2909): F9 teleport and getting up land on floor, not tables or roofs;
  also used by the party moves. `Landing.cs` + `src/Net/Landing.cs`, conflicts in MissionParty/DownState.
- **Wagon copy remade after a blast** (74198a1, Erekle2909): small; conflicts only in MissionParty/CoopScript.
- **Links ride out quiet spells** (bed655b, 0aa2dcf, Erekle2909): longer timeouts and reasons for drops; the same
  commit also has story pull bits to leave behind. The server timeout must match relay.py.
- **Smoother sessions** (0faa51e, eb1e124): reconnect line, differing-build notice (notice 55), rejoin your last
  game, wait times in the log.
- **Optional friendly fire** (a232b91 from Erekle2909's fork, 0faa51e): a pose flag (2048), the host's setting wins.
- **Combat feel** (fc2497a, de26128): hit markers, sure kills drop at once, shared fire.
- **Names and HUD** (3a22c01, 0b03010): name tags in the game's lettering with honor, lock-on names, enRage tags,
  talking faces on copies.
- **The co-op UI rework** (f2b80f0, 8ae4f55, 44c543a, 81b96f9, 9905c16, 1d1815d, f2f2cb7, d412a63): one message
  queue, menu with widths and scroll bar, Help tab, status line, player cards. Large; its welcome card and help
  texts describe linear co-op and must be rewritten for free roam.
- **Guests hear the host's story talk** (62331f6, 0f485db, notice 40): reads mission memory on the host; only
  worth it once free roam missions are played.
- **Trading** (the trade half of f40f6c7, notice 45): money and items between players.

## 5. Linear co-op: dropped, never ported

These lock guests to the host or replace the official mission flow. Linear co-op was dropped for good on 6 Dec 2026:
none of this comes over, in any form or as an option.

- The 300 m leash and "no playing apart", "Lift the black screen": 20d5c85, 6ac0de0.
- "Always together" in place of the mission party: 083cc2f, c84342a; `src/Net/Together.cs`.
- Pulling guests into the host's story at any stage, and join placement next to the host: b8052b8, a3da2db,
  dabbdcf, 4fbaf99, 160b067, d36202c.
- Host-owned fades, cutscenes and fast travel taking guests along: 067b353, 0f1d42d, befaa79, 49e0a9f, c1f9ad7,
  c4a6e42 (train/coach countdown), 721beeb (time skips), f64cff7 (horse comes along), 324c0f7;
  `src/Net/StoryTravel.cs`, `src/Net/Transition.cs`.
- Mission party votes: 2e60f91, 32cfb43 (team votes on skips and choices).
- Story rewards shared to guests: the rewards half of f40f6c7 (`SharedRewards`).
- Mission card and objectives for guests: 772717c, 2a473aa (story-mission UI built for the lock-step party).
- Story-mission rules: 8c5f6a4 (companion kept), b2446ae (bystanders), b371f44 (down in own mission), 2a06070
  (epilogue refusal), the story-gaps / story-missions merges, 849f4c7 (rcm_* missions; only its intro-script
  helper came over).
- The earlier free-roam attempt on the story track and its revert: 734792c, 68d6d5b. The free-world design draft
  8c01f81 lives on `freeworld`.

## 6. Decisions and open questions

- **Mission party default: decided, keep the official default** (the user, 5 Dec 2026). On by default, and when the
  host fast travels far away a partner gets a 30 s "going to <host>" with N to stay for 5 minutes; the host can
  switch the party off. Softer than the story track's leash, and it's how the official mod plays. Don't change it
  to start only when the host switches it on unless the user asks again.
- **Online room list.** Off in the community build (the official list is the official mod's channel). Players find
  each other with join codes, LAN, or a `ListServer=` of our own later.
- **net48.** Only the net9.0 build is checked here; the .NET 4.8 build (mono csc) can't be built on this PC. The
  code stays C# 7.3.

## 7. Needs testing in game

Played so far (5 Dec 2026, test1, host only, against `tools/FakePlayer.cs` as a stand-in partner): the build
starts and hosts, UPnP opens the port, the stand-in joins and is seen, NPCs/clock/looks/mission party sync to it,
no update/upload/relay lines in the log, and **campfires pass** (spawned, removed, spawned again on schedule). The
horse-load test was cut short; the rest of the list below is unplayed, and none of test2's changes are played yet.

1. Host + guest on this build: join with Invite a friend > paste > Join with the copied code; and by typing the
   code with spaces.
2. A guest on the official 0.9.1-beta.8 joining a community host by address (and the other way round): no errors
   in either log from notices 53/54 or action 11.
3. Free roam apart: no leash, nobody moved without the mission party's prompt; the party's N works.
4. Campfire set up by one player shows for the other; a pelt put on a partner's horse; a tackle.
5. Riding into Valentine / Rhodes as a guest with many NPCs: no freeze or FFFFF crash; the log's "copies: ... put
   off" lines.
6. A guest standing at a story mission's start next to the host: its own intro doesn't start ("own missions:
   stopped" in the log).
7. The setup and installer on a clean PC (host with Tailscale, host with own IP, join), and uninstall putting the
   saves back.
8. No "update" row, no log question, no relay lines in the log (`rendezvous:`/`join:` via relay).
9. test2: a story mission with cutscenes as host with a guest (no mod stop; "entity scan:" and "time scale: left
   alone" lines); a guest leaving and rejoining (no stop; "world gate: closed/open again"); pausing and Dead Eye
   during a fade (no hang); a partner hidden after a cutscene ("was out of sight ... shown again").
10. Next build, the per-player range (src/Net/WorldScope.cs, from docs/REDM-COMPARISON.md): host with two guests,
   one in town and one 400-500 m out; no copies popping at the edge, nothing missing in a mission or cutscene,
   and the host's log has "server: world range: ..." lines. With WorldRange=No everything is as before.
11. Next build, the spawn rules (src/Net/SpawnRules.cs, from docs/REDM-COMPARISON.md): nothing should look
   different. As a guest following the host into a town: copies, wagons and trains appear as before, our own
   people and trains stay away, and the log has "spawn rules: no OwnAmbient (following another game's area)" once
   (not every 10 s) and "spawn rules: no NpcCopy (this frame's spawn budget is used)" at most every 10 s; a guest
   rejoining shows "spawn rules: ... (world gate closed)" only if something asked during the swap. In bubbles near
   the host: "no OwnTrains (a higher-priority game is linked)". A campfire set during a story scene waits for it.
12. Next build, the server's kept looks (src/Net/LookCache.cs, from docs/REDM-COMPARISON.md): a guest joining a
   host who rides a saddled horse in town sees the host's clothes and saddle and the NPCs' clothes within a
   second or two; a guest who rides away into their own area and back gets the NPCs' clothes again at once
   (also against an official 0.9.1 host); the host's log has "server: server looks: sent N cached looks to ...
   (joined)" and "(now in ...'s area)" lines. No NPC in the wrong clothes. With ServerLooks=No it is as before.
13. Next build, the frame budget (src/Net/FrameBudget.cs, idea 5 of docs/REDM-COMPARISON.md): a guest riding into
   Saint Denis or Valentine behind the host, and watching a gunfight from 80-150 m. Far copies walk and ride
   smoothly (no stutter, no standing still, no sliding), near ones and fighters react as before, hits on copies
   still count, a story mission's cutscene is unchanged, and the guest's log has "frame budget: ..." lines once a
   minute. With FrameBudget=No everything is as before.
14. Next build, the population grid (src/Net/PopulationGrid.cs, [Gameplay] Bubbles=Yes and PopulationGrid=Yes on
   every game): host and guest in Valentine, then 150-300 m apart on the plains. Each log says "population grid:
   every player has it on", then "on"; the "changed owner" lines name the same squares and owners on both games;
   no doubled passers-by and no empty patch between the players; the guest's side has its own people again. With
   one game on PopulationGrid=No, both logs say "not for now ... circles instead". In a host story mission: "not
   for now, the host's story mission".
15. Next build, area loans (src/Net/EntityOwners.cs, src/Mod/AreaLoans.cs, from docs/REDM-COMPARISON.md): host and
   guest both with LendFightingNpcs=Yes under [Gameplay], the guest 30+ m from the host. The guest starts a fist
   fight with a stranger, then a gunfight, then lassoes and hogties one: after a second the host's log has
   "area loan: offered ... taken by" and the guest's "lent us"; the NPC fights, falls and struggles smoothly for
   the guest, and the host sees it follow the guest's fight (hits from the host's side land, a death shows on
   both); it goes back ("handed back" / "took ... back") when the fight stops for 5 s, the guest walks 25 m off,
   the host walks up to it, or either player enters a cutscene or a fade. Check no doubled or vanished NPC after
   a handback, a third player sees it too, and a guest on the official 0.9.1 (or with the switch off) gets
   "never answered" on the host and nothing changes for them. With LendFightingNpcs=No nothing changes.
