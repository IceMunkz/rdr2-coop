RDR2 Co-op Community (UNOFFICIAL)
=================================

Play Red Dead Redemption 2's story mode with friends (PC, story mode only),
free roam in the host's world. This is RDR2 Co-op 0.9.1-beta.9 by
BigCheeseThe3st plus community fixes. It is NOT made or supported by the
original author: report problems at https://github.com/IceMunkz/rdr2-coop/issues

NEVER use mods in Red Dead Online. (ScriptHookRDR2 closes the game if you try.)


INSTALL (a few minutes; everyone in the game does this)
-------------------------------------------------------
1. Unpack this whole zip (right-click it > Extract All). Don't run it from
   inside the zip.
2. Double-click RDR2-Coop-Setup.exe and click Yes when Windows asks for
   administrator rights (for the game folder and the firewall rule).
   - Windows may say "Windows protected your PC": click "More info", then
     "Run anyway". The program isn't signed (a certificate costs money); its
     source code is public, see SECURITY CHECKS below.
3. Answer: do you HOST or JOIN?
   - HOST: then choose how friends reach you: T = Tailscale (your IP stays
     private; each friend installs Tailscale too) or I = your own internet IP
     (friends install nothing; they can see your IP). You get a JOIN CODE like
     100.101.102.103:27460/Ab3dE7fG9hJ2kL4m (copied to your clipboard; in the
     game it's in the co-op menu too: F10 twice > Session > Invite a friend).
     Send it to your friend privately.
   - JOIN: paste the join code your host sent you. (In the game you can join
     too: F10 twice > Games > Join with the copied code, after copying the
     code from the chat. Typing it in Join with a code, the game's keyboard
     may not take : or / - use spaces: 100.101.102.103 27460 password.)
4. Setup does the rest by itself:
   - finds the game (Steam, Rockstar Games Launcher or Epic, on any drive);
   - waits for the game to close if it's running;
   - backs up your saves to
     Documents\Rockstar Games\Red Dead Redemption 2\Profiles-backup-<date>;
   - ScriptHookRDR2 (the mod loader): its author doesn't allow it to be
     bundled, so your browser opens its official page (dev-c.com). Click
     Download: setup notices the file in Downloads by itself and checks it;
   - installs the co-op mod;
   - if none of your saves is past Chapter 1 (the snowy mountains), adds a
     starter save at the start of Chapter 2 in an EMPTY save slot. It never
     replaces one of your saves. You can't join a friend from Chapter 1;
   - sets up Tailscale if you say yes (see below);
   - host: adds a Windows Firewall rule for RDR2.exe on UDP port 27460.
5. Start RDR2. The host loads a save first, then the others load theirs (the
   starter save is Story > Load Game > "Eastward Bound (7.2%)"). A subtitle
   says when you've joined. F10 shows who's here; F10 twice opens the co-op
   menu.
6. Play. Everyone roams the host's world freely: go anywhere, together or
   apart: there's no leash. The host's story missions are the shared ones.
   The mission party (as in the official mod) is on by default: partners
   come along into the host's missions and cutscenes, and when the host fast
   travels far away you're asked first ("going to <host> in 30 s"): N keeps
   you where you are for 5 minutes, Y goes now. The host can switch the party
   off in the co-op menu (F10 twice > Session). F9 takes you to your partner,
   F7 revives a downed one.

Run setup again any time: Enter updates and keeps your settings, C switches
between host and join, U uninstalls. Setup also lists itself in Windows
Settings > Apps, so you can uninstall from there after deleting the download.

Playing with friends on the official mod: players on BigCheeseThe3st's
official 0.9.1 can join a community host (and the other way round) with the
host's address, port and password (protocol 14 on both). This build doesn't
use the official online game list, so give them the join code's parts.


TAILSCALE OR YOUR OWN IP
------------------------
The host chooses (run setup again and press C to change it later).

Tailscale links your PCs privately: no IP shown in the game or the join code,
no router setup. Setup installs it (free, with winget, Windows' own app
installer) and opens Tailscale's sign-in page.
- HOST: setup opens Tailscale's Machines page. Click "..." next to your PC >
  "Share...", and send your friend that link along with the join code.
- JOIN: open the Share link your host sent and accept it. Setup checks that
  your PC can reach the host's.
Your own IP: friends install nothing. The host's router opens UDP 27460 by
itself (UPnP), and friends join the host's internet address (the co-op menu's
Invite a friend shows the code). Friends with the join code can see that IP
(roughly your town and internet provider), so don't post it publicly. If they
can't connect: turn on UPnP in your router or forward UDP 27460 to your PC. If
your router's WAN IP differs from your public IP, your provider shares one IP
between customers (CGNAT) and only Tailscale will work.


UNINSTALL (and getting your own saves back)
-------------------------------------------
Windows Settings > Apps > Installed apps > "RDR2 Co-op Community Fixes
(unofficial)" > Uninstall. (Or run RDR2-Coop-Setup.exe or the Installer.exe again and type U.) It:
1. Finishes a co-op session that never ended. If the game crashed while you
   were a guest, the host's world can still be in your save slots. Your own
   saves are put back, and the host's are moved aside, not deleted.
2. Lists the save backups setup made and asks:
   - Enter keeps your saves as they are now (your co-op progress stays);
   - R puts back the saves you had before co-op was first installed;
   - a number puts back that backup instead.
   Before putting any back, your saves as they are now are backed up too
   (Profiles-before-restore-<date>), so nothing is lost either way. Only
   save files are replaced; the game's other files are left alone.
3. Removes the mod and the firewall rule, and ScriptHookRDR2 too (say N to
   keep it for other story-mode mods). It asks before removing your settings.
4. Checks the game folder for anything still loading mods (ScriptHookRDR2,
   .asi files, dinput8.dll, scripts\*.dll, lml) and lists it. When nothing is
   left it says so: Red Dead Online is safe to play again.
The single-file installer (RDR2-Coop-...-Installer.exe) does the same: run it
on a game that has co-op and type U.
The backups stay in Documents\Rockstar Games\Red Dead Redemption 2 as
Profiles-before-coop-<date> (made at the first install), Profiles-backup-<date>
(each later run) and Profiles-before-restore-<date>: delete them yourself
when you're happy. Tailscale stays installed (remove it in Settings > Apps).
If the Rockstar Games Launcher or Steam asks about a save conflict after a
put-back, choose the saves on this PC.


IF SOMETHING GOES WRONG
-----------------------
- F10 does nothing: check that Windows Smart App Control is off (Windows
  Security > App & browser control). It blocks the mod's unsigned files.
- Can't connect: the host must be in the game with a save loaded. Over
  Tailscale, the guest must have accepted the host's Share link.
- No starter save added: RDR2 makes your profile folder the first time it
  runs. Start the game to the main menu once, quit, and run setup again.
- Anything else: send scripts\RDR2Coop.log from your game folder with your
  report. This build never uploads logs anywhere by itself.


SECURITY CHECKS
---------------
What this build does and doesn't do:
- It connects only to the game you join (and your router, by UPnP, if you
  host without Tailscale). It has no update check, no log uploads, no online
  room list, and doesn't use the official mod's connection relay.
- Setup downloads nothing itself. You download ScriptHookRDR2 from its
  official site, and setup installs it only if its SHA-256 matches the exact
  file this build was tested with. winget downloads Tailscale, only if you
  say yes. Nothing is sent anywhere.
- Saves: backed up before anything changes, including before an uninstall
  puts old ones back. The starter save only ever goes into an empty slot.
  Nothing setup does deletes a save without a copy of it existing first.
- Windows' app list: setup copies itself to
  %LOCALAPPDATA%\rdr2-coop-community\RDR2-Coop-Uninstall.exe and adds one
  entry for your Windows account. Uninstalling removes both.
- Each release's notes on GitHub list the checks made for it (source review,
  Microsoft Defender scan, file hashes). ScriptHookRDR2 is closed source, as
  it is for every RDR2 mod.
Check your download: SHA256SUMS.txt lists every file's SHA-256. In PowerShell:
Get-FileHash .\RDR2-Coop-Setup.exe


WHAT'S IN IT
------------
Everything in the official 0.9.1-beta.9, plus: join codes (Invite a friend,
Join with the copied code, Join with a code), campfires (#19), pelts and
bodies on partners' horses (#15), tackling (#21), saddles (#11), corpse
carrying (#12), NPC hit stagger (#13), explosion ragdolls (#16), aiming on
horseback (#17), wagon explosions and wrecks (#18), fishing (#20), fire
bottles (#7), F10 menu errors (#14), mission waypoint note (#24), AppearAs
note (#25), cutscene lip-sync, the host's join address (#47), NPC copies that
kept dropping dead (#50), new copies paced in busy towns (#51, #43), an item
set crash, and guests' own mission intros kept from starting.
New in test2: crash fixes for busy cutscenes, rejoining and loading screens
(no spawning while the world reloads; shared pause and slow motion wait out
cutscenes and fades; a partner who vanished after a cutscene comes back),
host crash fixes, rejoin and look sync fixes, and NPCs, wagons and trains
that no longer pop when a packet is lost.
New in test3 (ideas borrowed from RedM): the server sends each player only
the NPCs near them and remembers everyone's looks for newcomers; far NPC
copies are moved less often (fewer game calls a frame); one rule for what
each game may create. To try (off unless you switch them on, in
scripts\RDR2Coop.ini under [Gameplay]): LendFightingNpcs=Yes (an NPC you
fight up close runs in your own game; both players) and PopulationGrid=Yes
(with Bubbles=Yes; everyone). The full list is in CHANGELOG.md.
Credits: IceMunkz, Erekle2909, iK4w4, Elie-0066 (the Lyriiie fork),
zzyrrup's fork; the mod itself is by BigCheeseThe3st.


LICENCE, SOURCE AND CREDITS
---------------------------
GPL-3.0 (LICENSE.txt, NOTICE.txt). Source code for every file here:
https://github.com/IceMunkz/rdr2-coop/tree/freeroam
(setup: tools/community-install/Setup). The runtime folder holds Microsoft's
.NET runtime (MIT; signed by Microsoft).
The starter save (files\starter-save) is "Clean Chapter 2 Save Post-Prologue
Ultimate Edition" by HolkHugar88, from Nexus Mods
(https://www.nexusmods.com/reddeadredemption2/mods/1822), shared unchanged
with credit as its author allows. See files\starter-save\CREDITS.txt.
