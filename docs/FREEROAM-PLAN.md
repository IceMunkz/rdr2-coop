# Free roam on 0.9.1: what came over from the story track, and what didn't

Branch `freeroam`, cut from `upstream/main` = BigCheeseThe3st's RDR2 Co-op 0.9.1-beta.6 (`2d97701`). Goal: the
community build's main line, free roam in the host's world as the official mod plays it, plus the community fixes
that suit free roam. Story co-op (`coop-seamless`, latest `v0.9.0-beta.8.8-community.5-test10`) is parked as an
option for later (`docs/TRACKS.md`). Written 5 Dec 2026.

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
  texts describe story co-op and would need rewriting.
- **Guests hear the host's story talk** (62331f6, 0f485db, notice 40): reads mission memory on the host; only
  worth it once free roam missions are played.
- **Trading** (the trade half of f40f6c7, notice 45): money and items between players.

## 5. Story-only: deliberately not ported

These lock guests to the host or replace the official mission flow; free roam must not have them.

- The 300 m leash and "no playing apart", "Lift the black screen": 20d5c85, 6ac0de0.
- "Always together" in place of the mission party: 083cc2f, c84342a; `src/Net/Together.cs`.
- Pulling guests into the host's story at any stage, and join placement next to the host: b8052b8, a3da2db,
  dabbdcf, 4fbaf99, 160b067, d36202c.
- Host-owned fades, cutscenes and fast travel taking guests along: 067b353, 0f1d42d, befaa79, 49e0a9f, c1f9ad7,
  c4a6e42 (train/coach countdown), 721beeb (time skips), f64cff7 (horse comes along), 324c0f7;
  `src/Net/StoryTravel.cs`, `src/Net/Transition.cs`.
- Mission party votes: 2e60f91, 32cfb43 (team votes on skips and choices).
- Story rewards shared to guests: the rewards half of f40f6c7 (`SharedRewards`).
- Mission card and objectives for guests: 772717c, 2a473aa (story-mission UI; could return with story co-op).
- Story-mission rules: 8c5f6a4 (companion kept), b2446ae (bystanders), b371f44 (down in own mission), 2a06070
  (epilogue refusal), the story-gaps / story-missions merges, 849f4c7 (rcm_* missions; only its intro-script
  helper came over).
- The earlier free-roam attempt on the story track and its revert: 734792c, 68d6d5b. The free-world design draft
  8c01f81 lives on `freeworld`.

## 6. Decisions and open questions

- **Mission party default.** Kept as the official mod has it: on by default, and when the host fast travels far
  away a partner gets a 30 s "going to <host>" with N to stay for 5 minutes. That is softer than the story track's
  leash but still pulls people together. If free roam should never move anyone unasked, the change is small: start
  the party only when the host switches it on (`MissionParty.cs`, the auto start). Left for the user to decide.
- **Online room list.** Off in the community build (the official list is the official mod's channel). Players find
  each other with join codes, LAN, or a `ListServer=` of our own later.
- **net48.** Only the net9.0 build is checked here; the .NET 4.8 build (mono csc) can't be built on this PC. The
  code stays C# 7.3.

## 7. Needs testing in game

Nothing here has been played yet. In particular:

1. Host + guest on this build: join with Invite a friend > paste > Join with the copied code; and by typing the
   code with spaces.
2. A guest on the official 0.9.1-beta.6 joining a community host by address (and the other way round): no errors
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
