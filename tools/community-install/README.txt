RDR2 Co-op Community Fixes (UNOFFICIAL)
=======================================

Play Red Dead Redemption 2's story with friends (PC, story mode only). This is
RDR2 Co-op 0.9.0-beta.8.8 by BigCheeseThe3st plus community fixes for most
known bugs. It is NOT made or supported by the original author: report
problems at https://github.com/IceMunkz/rdr2-coop/issues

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
     100.101.102.103:27460/Ab3dE7fG9hJ2kL4m (copied to your clipboard; on
     your own IP the address part is shown in the co-op menu, F10 twice).
     Send it to your friend privately.
   - JOIN: paste the join code your host sent you. (In the game you can join
     too: F10 twice / Join / Join with the copied code, after copying the code
     from the chat. Typing it, the game's keyboard may not take : or / - use
     spaces: 100.101.102.103 27460 password.)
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
     replaces one of your saves. A guest in Chapter 1 should now be pulled
     into the host's story anyway (new, not yet tried in game); the starter
     save is the fallback if you stay stuck in the snow;
   - sets up Tailscale if you say yes (see below);
   - host: adds a Windows Firewall rule for RDR2.exe on UDP port 27460.
5. Start RDR2. The host loads a save first, then the others load theirs (the
   starter save is Story > Load Game > "Eastward Bound (7.2%)"). Press F10
   twice for the co-op menu. A message at the top says when you've joined,
   and the first time a welcome card says how it works (Enter closes it).
   The menu's Help tab (Q / E switch tabs) explains the rest, with your keys.
6. Play. There's nothing to set up to be together: story co-op keeps 1-4
   players with the host. A guest plays in the host's story and is put next
   to the host. Roam up to 300 m from them; past that a 10-second countdown
   brings you back (Y: go now). The host's fast travel, sleep, cutscenes,
   loading screens and story missions take you along (into a free seat of
   their wagon, stagecoach or boat if they sit in one). Left on the platform
   by their train or coach, you're put aboard after a 5-second countdown.

Run setup again any time: Enter updates and keeps your settings, C switches
between host and join, U uninstalls. Setup also lists itself in Windows
Settings > Apps, so you can uninstall from there after deleting the download.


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
itself (UPnP), and friends join the host's internet address, shown in the
co-op menu (F10). Friends with the join code can see that IP (roughly your
town and internet provider), so don't post it publicly. If they can't
connect: turn on UPnP in your router or forward UDP 27460 to your PC. If your
router's WAN IP differs from your public IP, your provider shares one IP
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
- A guest stuck on a black screen: F10 twice > Lift the black screen frees
  you (until the host's cutscene or loading is over). After 15 s with no word
  from the host, the black screen says so.
- "<host> plays John (the epilogue) and you play Arthur": the two characters
  can't share one story yet, so the guest keeps their own and is still taken
  along. To share it, both load a save with the same character.
- No starter save added: RDR2 makes your profile folder the first time it
  runs. Start the game to the main menu once, quit, and run setup again.
- A co-op panel looks wrong (a texture missing or odd): GameTextures=No under
  [Visuals] in scripts\RDR2Coop.ini draws plain boxes instead. The status line
  top right goes with StatusLine=No, the welcome card with Welcome=No.
- Anything else: the co-op menu's Help tab has the common fixes; or send
  scripts\RDR2Coop.log from your game folder.


SECURITY CHECKS
---------------
What was checked before release (details and hashes are in the GitHub release
notes):
- Source review: the whole mod was searched for program launching, registry
  changes, downloads, command lines and encoded data; every part that touches
  the network or your files was read. It connects only to the game you join
  (and your router, by UPnP, if you host without Tailscale). This build has
  no update check, no log uploads and no online room list.
- The files match their source: the official RDR2Coop.dll is byte-for-byte
  what its published source builds. RDR2Coop.Api.dll, RDR2Coop.Core.dll and
  the two small compatibility files (System.Windows.Forms.dll,
  ScriptHookRDRNetAPI.dll) differ only in the build ID and commit name.
  This build's RDR2Coop.dll and RDR2-Coop-Setup.exe are built from the
  source on the release/community-fixes branch.
- Signatures: the 187 .NET runtime files carry valid Microsoft/.NET
  signatures. The mod's own files and setup are unsigned.
- Microsoft Defender: no threats in this zip or in anything it installs.
- Downloads: setup downloads nothing itself. You download ScriptHookRDR2
  from its official site, and setup installs it only if its SHA-256 matches
  the exact file this build was tested with. winget downloads Tailscale,
  only if you say yes. Nothing is sent anywhere.
- Saves: backed up before anything changes, including before an uninstall
  puts old ones back. The starter save only ever goes into an empty slot.
  Nothing setup does deletes a save without a copy of it existing first.
- Windows' app list: setup copies itself to
  %LOCALAPPDATA%\rdr2-coop-community\RDR2-Coop-Uninstall.exe and adds one
  entry for your Windows account. Uninstalling removes both.
- Not covered: RDR2Coop.asi (the loader) couldn't be rebuilt to compare, so
  its source was read and Defender scanned it. ScriptHookRDR2 is closed
  source, as it is for every RDR2 mod. This was a careful check, not a
  line-by-line audit.
Check your download: SHA256SUMS.txt lists every file's SHA-256. In PowerShell:
Get-FileHash .\RDR2-Coop-Setup.exe


WHAT'S FIXED
------------
Doors the host opens now open for everyone (#45), cover (#44), fire bottles
(#7), saddles (#11), corpse carrying (#12), NPC hit stagger (#13), F10 menu
errors (#14), pelts and bodies on horses (#15), explosion ragdolls (#16),
aiming on horseback (#17), wagon explosions (#18), campfires (#19), fishing
(#20), tackling (#21), mission waypoint note (#24), AppearAs note (#25),
cutscene lip-sync, and the host's join address (#47). Credits: IceMunkz,
Erekle2909, iK4w4; the mod itself is by BigCheeseThe3st.


LICENCE, SOURCE AND CREDITS
---------------------------
GPL-3.0 (LICENSE.txt, NOTICE.txt). Source code for every file here:
https://github.com/IceMunkz/rdr2-coop/tree/release/community-fixes
(setup: tools/community-install/Setup). The runtime folder holds Microsoft's
.NET runtime (MIT; signed by Microsoft).
The starter save (files\starter-save) is "Clean Chapter 2 Save Post-Prologue
Ultimate Edition" by HolkHugar88, from Nexus Mods
(https://www.nexusmods.com/reddeadredemption2/mods/1822), shared unchanged
with credit as its author allows. See files\starter-save\CREDITS.txt.
