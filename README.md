# RDR2 Co-op Community Fixes (unofficial)

> **This branch is an unofficial community build** of RDR2 Co-op 0.9.0-beta.8.8 with fixes for most open bug
> reports. It isn't made or supported by the mod's author, BigCheeseThe3st: report problems
> [here](https://github.com/IceMunkz/rdr2-coop/issues), not upstream. Story mode only; never use mods in Red Dead Online.
> The original project's README follows the community section.

## Install (one program, one question)
1. Download **`RDR2-Coop-Community-Fixes-<version>-Installer.exe`** from this fork's
   [Releases](https://github.com/IceMunkz/rdr2-coop/releases): one file, nothing to unpack. It carries that release's
   zip byte for byte, checks it, and runs the setup inside it ([`tools/community-install/Installer`](tools/community-install/Installer)).
   (Or download the `.zip`, unpack it and run `RDR2-Coop-Setup.exe` from it.)
2. Double-click it and click Yes for administrator rights. If Windows says
   "Windows protected your PC": *More info*, then *Run anyway* (it's unsigned; the source is in
   [`tools/community-install/Setup`](tools/community-install/Setup)).
3. Say whether you **host** or **join**. A host then picks **Tailscale** (their IP stays private, and each friend
   installs Tailscale) or **their own internet IP** (friends install nothing, UPnP opens the port, and friends can see
   the IP). The host gets a join code (`address:27460/password`, copied to the clipboard) to send privately; the
   guest pastes it.

Setup does everything else by itself:
- **Finds the game:** Steam libraries, the Rockstar Games Launcher, Epic, Windows' installed-programs list, then the
  usual game folders on every drive.
- **Before changing anything:** waits for the game to close and backs up your saves.
- **ScriptHookRDR2:** its author doesn't allow bundling, so setup opens the official page and picks the download up
  from Downloads by itself, after a SHA-256 check.
- **Installs the mod and a starter save:** if none of your saves is past Chapter 1, it adds one at the start of
  Chapter 2, in an empty slot.
- **Networking:** sets up Tailscale (installed with winget) when the host chose it or the host's address is a
  Tailscale one, and adds the host's firewall rule.

Run it again to update (settings kept), switch host/join, or uninstall.

**When you're done:** uninstall it from Windows **Settings > Apps** ("RDR2 Co-op Community Fixes (unofficial)") or by
running setup and typing U. It puts your own saves back:
- **An unfinished guest session:** if the game crashed while you were a guest, the host's world can still be in your
  save slots. Uninstalling finishes the session with the mod's own save guard: your saves are put back and the host's
  are moved aside.
- **Your choice of saves:** Enter keeps your saves as they are, R puts back the saves from before co-op was first
  installed, and a number picks any other backup.
- **Nothing is lost:** your saves as they are now are backed up before anything is replaced, and only save files are
  touched.

## Security checks
Done before release. The release notes list the hashes.

| Check | Result |
|---|---|
| Source review: the whole mod searched for program launching, registry changes, downloads, command lines and encoded data; network and file code read | Nothing harmful. It connects only to the game you join (and your router by UPnP when hosting without Tailscale). This build has **no update check, no log uploads, no online room list** (`src/Mod/CommunityBuild.cs`). The two long encoded strings are the author's public update-signing key and test data. |
| Official binaries vs their published source | `RDR2Coop.dll` byte-for-byte identical. `RDR2Coop.Api.dll`, `RDR2Coop.Core.dll`, `System.Windows.Forms.dll` and `ScriptHookRDRNetAPI.dll` (type-forwarding shims from `api/Compat`) differ only in build ID, timestamp and commit name. |
| This build's `RDR2Coop.dll` and `RDR2-Coop-Setup.exe` | Built from this branch. |
| Signatures | All 187 bundled .NET runtime files carry valid Microsoft/.NET signatures. The mod's own files and setup are unsigned. |
| Microsoft Defender | No threats in the release zips or anything they install. |
| ScriptHookRDR2 | Not bundled. Setup installs it only if its SHA-256 matches the tested 1.0.1491.17 file from dev-c.com. |
| Setup's own behaviour | It downloads nothing itself (winget fetches Tailscale only if you say yes) and sends nothing anywhere. It changes only the game folder, your saves folder (backups, and the starter save in an empty slot), one firewall rule (RDR2.exe, UDP 27460) and one per-user entry in Windows' app list with its uninstaller copy in `%LOCALAPPDATA%\rdr2-coop-community`. It never replaces a save without backing it up first. |
| Tests | 165 network, 15 core and 23 relay tests pass. Setup was tested on dummy game folders: fresh host, join by code, update, switch, uninstall, a bad join code, and fake or renamed downloads. Uninstalling was tested putting saves back after a simulated crashed guest session, keeping saves, and with the game folder already deleted. |
| **Not covered** | `RDR2Coop.asi` (the native loader) wasn't rebuilt for comparison: its source was read and Defender scanned it. ScriptHookRDR2 is closed source, as for every RDR2 mod. This was a careful review, not a line-by-line audit, and the gameplay fixes have had little in-game testing. |

Credits: the mod is by BigCheeseThe3st. The fixes are by IceMunkz, Erekle2909 and iK4w4. The Chapter 2 starter
save is by HolkHugar88 ([Nexus mod 1822](https://www.nexusmods.com/reddeadredemption2/mods/1822), shared with credit).

---

# RDR2 Co-op (story mode)

Play Red Dead Redemption 2's story mode with up to 3 friends (unofficial mod,
early access). The host's world, missions and save are shared: ride together,
fight side by side, join mission parties and revive each other. Built on
ScriptHookRDR2DotNet V2, so it runs alongside other script mods such as enRage.
Nexus page: https://www.nexusmods.com/reddeadredemption2/mods/11238
Source (GPL-3.0): this repository, the released version only (the downloads are under Releases).

## Download
From [Releases](https://github.com/BigCheeseThe3st/rdr2-coop/releases):
- **Windows:** `RDR2-Coop-Windows-<version>.zip`: the mod, the server, the
  unofficial enRage co-op patch and `RDR2CoopSetup.exe`, which installs everything
  (see README-WINDOWS.txt inside).
- **Linux:** `RDR2-Coop-Full-<version>.zip`: the mod, the server, the Linux
  installer (`python3 setup.py`) and the unofficial enRage co-op patch.
- `RDR2-Coop-<version>.zip`, `RDR2-Coop-Server-<version>.zip`,
  `RDR2-Coop-Linux-Installer-<version>.zip`: the same, as separate pieces
  (the mod and server are also on Nexus).
- Optional, host only: `RDR2-Coop-enRage-Patch-<version>.zip`, the unofficial
  enRage co-op patch (shares the host's enRage world with the party). With the
  current mod you don't run it: install the official enRage 0.9.6 (Nexus mod
  10967) the way its own instructions say and the mod applies the co-op patch
  itself, in memory, when the game starts. Not made or supported by enRage's
  author.

You also need ScriptHookRDR2 (https://www.dev-c.com/rdr2/scripthookrdr2/) —
nothing else: the mod brings its own .NET and script host. The installers set
ScriptHookRDR2 up if it's missing. Don't install ScriptHookRDR2DotNet
(ScriptHookRDRDotNet.asi): with it there, it runs enRage instead and the
co-op link is off.

## Install
- **Windows:** unpack the Windows zip and double-click `RDR2CoopSetup.exe` (it's
  unsigned: "More info", then "Run anyway").
- **Linux (Steam + Proton):** unpack the Full zip and run `python3 setup.py` in
  it. It finds the game, sets up the script hooks, asks your name, the server,
  the room password and whether you usually host. Nothing to install in the Proton
  prefix: the mod brings its own .NET (only the enRage option needs .NET 4.8 there). `python3 setup.py --uninstall`
  takes it all out again. Then set the Steam launch options to
  `WINEDLLOVERRIDES="dinput8=n,b" %command%`.
- **By hand (either):** put ScriptHookRDR2's `dinput8.dll` and `ScriptHookRDR2.dll`
  in the game folder (the one with RDR2.exe), then `RDR2Coop.asi` and the
  `RDR2Coop` folder from the mod zip into the same folder, and
  `scripts/RDR2Coop.ini` into the game's `scripts` folder (make it if it isn't
  there; keep your old ini if you have one: your settings are in it). Details:
  "INSTALL" in README-PLAYERS.txt.

Load a story save; a subtitle says when you've joined. Settings live in
`scripts/RDR2Coop.ini`, the logs in `scripts/` (`RDR2Coop.log` the mod, `RDR2Coop.Host.log` the loader,
`RDR2Coop.Core.log` the script host) in the game folder.

Everyone plays their own save, and the host's story is the one you share: the player whose
story you want to play hosts, and the others come along (their own saves don't change). Whatever
chapter each player is in, a guest is pulled into the host's story and put next to the host behind
a black screen; a guest in Chapter 1 or in a mission of their own has that mission stopped first
(`src/Net/StoryPull.cs`, `src/Mod/HostWorld.cs`). Not yet tried in game: if a guest in Chapter 1
still stays in the snow, load a save from the start of Chapter 2 and rejoin. A host in Chapter 1 is fine.

## Server
The host's game runs it: `RunServer=Yes` in their RDR2Coop.ini (`src/Net/Relay.cs`,
with UPnP from `src/Net/Upnp.cs`); friends point `Server=` at the host, or find it with
the in-game server browser (F10 twice): servers on their network answer a broadcast, and
hosts with `Public=Yes` appear in the online room list (`list-server/`, a Cloudflare
Worker; `src/Net/RoomList.cs` is the game's side).

For an always-on room there's the standalone `server/relay.py` (Python 3, no
dependencies; Windows, macOS or Linux): `python3 relay.py --password YOUR-PASSWORD`
(Windows: `py relay.py ...`; `--name`, `--public` for the browser), and forward UDP
port 27460 for friends over the internet. See `server/README-SERVER.md` (Windows
steps, `setup-server.sh` service install, security).

Players who can't host can start a dedicated room from the Discord's #find-a-partner
(name and password of their choice; it stops after 30 minutes empty). `rooms-server/` is
the Discord side (a Cloudflare Worker), `server/rooms/` the helper that runs the rooms.

The first player in hosts (PreferHost=Yes takes over when the host leaves, and gets
the role back after dropping out, unless the stand-in prefers hosting too); every
game runs the area around its player and shares it when players are within 150 m
(the host's game first).

## Build
`./build.sh` compiles the ScriptHookRDR2DotNet build `dist/shdn/scripts/RDR2Coop.dll`
with mono's csc against the .NET 4.8 reference assemblies, the .NET 9 build
`dist/RDR2Coop.asi` (the loader, `host/`) + `dist/RDR2Coop/` (the API port `api/`, the
mod and the runtime), builds `build/FakePlayer.exe` and runs the tests (no game needed).
`dist/scripts/` holds only the ini. `tools/make-release.sh` makes the downloads in `release/upload`
(needs the private enRage build in ~/enrage-private for the patch).
`tools/publish-nexus.py [coop|server|installer|enrage-patch] --go` uploads them to the Nexus page as new file versions with their changelog
(API key in ~/.config/rdr2-coop/nexus-api-key; without --go it only shows what it would do). Solo test: start the game as host, then
`mono build/FakePlayer.exe 127.0.0.1 27460 <password> partner walk|run|ride` (more modes at the top of
`tools/FakePlayer.cs`). Insert reloads scripts in-game.

## Help, ideas, bugs
Discord: [discord.gg/NAYzjAaQDs](https://discord.gg/NAYzjAaQDs) for help (we can look at your screen together), people to play with, and news.
Questions and ideas: the [Discord](https://discord.gg/NAYzjAaQDs) (#help for questions, #bug-reports for bugs).
Bugs: a private thread in the Discord's #bug-reports (each report is copied here automatically), or [Issues](https://github.com/BigCheeseThe3st/rdr2-coop/issues), with `scripts/RDR2Coop.log` from your game folder (and `RDR2Coop.Host.log` + `RDR2Coop.Core.log` if the mod didn't start).

## Support
RDR2 Co-op is free and stays free: tips don't buy features or early access. If you'd like to chip in:
[ko-fi.com/rdr2_coop](https://ko-fi.com/rdr2_coop). Every tip goes to the
[Wildlife Conservation Society](https://www.wcs.org) (all of it, after the card payment fee); each month's total is posted in the Discord. The mod's Nexus
Donation Points go there too, apart from 10% to enRage's author.

## Licence
GPL-3.0 (see LICENSE; third-party notes in NOTICE). Building it yourself: BUILDING.md.
