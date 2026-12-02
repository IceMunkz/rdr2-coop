RDR2 Co-op Community Fixes (UNOFFICIAL) - easy install
======================================================

Play Red Dead Redemption 2's story with friends (PC, story mode only). This is
RDR2 Co-op 0.9.0-beta.8.8 by BigCheeseThe3st plus community fixes for most
known bugs. It is NOT made or supported by the original author: report
problems at https://github.com/IceMunkz/rdr2-coop/issues

NEVER use mods in Red Dead Online. (ScriptHookRDR2 closes the game if you try.)


INSTALL (about 2 minutes)
-------------------------
1. Close Red Dead Redemption 2.
2. Unpack this whole zip somewhere (Desktop is fine). Don't run it from inside
   the zip.
3. Double-click Install.bat.
   - Windows may say "Windows protected your PC": click "More info", then
     "Run anyway". It's a plain-text script: open install.ps1 in Notepad to
     read exactly what it does.
   - It finds your game, backs up your saves, and installs the mod.
   - ScriptHookRDR2 (the mod loader) can't be bundled, so your browser opens
     its official page (dev-c.com). Click Download, keep the zip in your
     Downloads folder, and press Enter in the installer. It checks the file
     before using it.
   - If none of your saves is past Chapter 1, it offers a STARTER SAVE at the
     start of Chapter 2 (Horseshoe Overlook, just out of the snowy
     mountains). It goes in an empty save slot and never replaces your saves.
   - It asks your name and whether you HOST or JOIN.
4. Start RDR2, load a story save that is PAST CHAPTER 1 (out of the snowy
   mountains), and press F10 twice for the co-op menu. If you took the
   starter save: Story > Load Game > "Eastward Bound (7.2%)".

Everyone in the game needs this same build.


PLAYING OVER TAILSCALE (no IP exposed, no router setup)
-------------------------------------------------------
1. Everyone installs Tailscale (https://tailscale.com/download) and signs in.
   The host invites the others to their tailnet, or shares their PC with
   them, from the Tailscale admin page.
2. HOST: run Install.bat and choose "host" and "Tailscale". It shows your
   Tailscale address (100.x.x.x) and a room password (also copied to your
   clipboard). Send both to your friends privately.
3. JOIN: run Install.bat and choose "join" and "Tailscale", then type the
   host's 100.x.x.x address and password.
4. The host loads their save first, then the others load theirs. A subtitle
   says when you've joined. The host's story and missions are the shared ones.

Without Tailscale: choose "internet" when hosting. The mod asks your router to
open UDP port 27460 (UPnP), and friends join your internet address.


UNINSTALL
---------
Close the game and double-click Uninstall.bat. It removes the mod. It asks
before removing your settings or ScriptHookRDR2, and it never touches your
saves.


IF SOMETHING GOES WRONG
-----------------------
- F10 does nothing: check that Windows Smart App Control is off (Windows
  Security > App & browser control). It blocks the mod's unsigned files.
- Can't connect: the host must be in the game with a save loaded, and
  Windows Firewall must allow RDR2 (the installer offers to add a rule; or
  click Allow when Windows asks).
- Anything else: send scripts\RDR2Coop.log from your game folder.
- Your saves before installing are in
  Documents\Rockstar Games\Red Dead Redemption 2\Profiles-backup-<date>.
- No starter save offered: RDR2 makes your profile folder the first time you
  start it. Start the game to the main menu once, close it, and run
  Install.bat again.


WHAT'S FIXED
------------
Doors the host opens now open for everyone (#45), cover (#44), fire bottles
(#7), saddles (#11), corpse carrying (#12), NPC hit stagger (#13), F10 menu
errors (#14), pelts and bodies on horses (#15), explosion ragdolls (#16),
aiming on horseback (#17), wagon explosions (#18), campfires (#19), fishing
(#20), tackling (#21), mission waypoint note (#24), AppearAs note (#25),
cutscene lip-sync, and the host's join address (#47). Credits: IceMunkz,
Erekle2909, iK4w4; the mod itself is by BigCheeseThe3st.

This build doesn't check for official updates (they would undo these fixes),
doesn't upload logs, and keeps the online room list off. Join by address.


LICENCE AND SOURCE
------------------
GPL-3.0 (LICENSE.txt, NOTICE.txt). Source code for every file in "files":
https://github.com/IceMunkz/rdr2-coop/tree/release/community-fixes
The runtime folder holds Microsoft's .NET runtime (MIT; signed by Microsoft).
The starter save (files\starter-save) is "Clean Chapter 2 Save Post-Prologue
Ultimate Edition" by HolkHugar88, from Nexus Mods
(https://www.nexusmods.com/reddeadredemption2/mods/1822), shared unchanged
with credit as its author allows. See files\starter-save\CREDITS.txt.
