RDR2 Co-op - play Red Dead Redemption 2's story with friends (unofficial mod)
==========================================================================

You need:
  - RDR2 (Steam, Rockstar Games Launcher or Epic).
  - ScriptHookRDR2 (https://www.dev-c.com/rdr2/scripthookrdr2/). Most
    script-mod users have it already; the installers set it up if not.
  - No .NET to install: the mod brings its own.
  - Nothing else: the host's game runs the co-op server (see PLAYING
    TOGETHER below). A separate server is optional.

INSTALL (Windows and Linux, 5 minutes)
  1. ScriptHookRDR2 (https://www.dev-c.com/rdr2/scripthookrdr2/): put
     dinput8.dll and ScriptHookRDR2.dll from its bin folder in the game folder
     (the one with RDR2.exe).
  2. Put RDR2Coop.asi and the RDR2Coop folder from this download in the game
     folder, and scripts\RDR2Coop.ini in the game's scripts folder (make it if
     it isn't there).
  3. Had the mod before? Delete scripts\RDR2Coop.dll (keep RDR2Coop.ini: your
     settings are in it). Only one copy of the mod may be installed.
  4. Edit scripts/RDR2Coop.ini: Name, Port, Password, and (see below) either
     RunServer=Yes + PreferHost=Yes (the host) or Server= (everyone else).
  5. Linux only (Steam + Proton):
     Steam > Red Dead Redemption 2 > Properties:
       Launch options:  WINEDLLOVERRIDES="dinput8=n,b" %command%
       Compatibility:   Proton Experimental
  Installers that do all of this and ask for the settings: on GitHub,
  https://github.com/BigCheeseThe3st/rdr2-coop/releases (Windows: double-click
  RDR2CoopSetup.exe; Linux: python3 setup.py).

PLAYING TOGETHER
  The host's game runs the server; nobody needs anything else.
  Host, in scripts/RDR2Coop.ini:
       RunServer=Yes
       PreferHost=Yes
       Password=pick-a-password      (tell your friends)
     When the game starts, the mod asks your router to open UDP port 27460
     (UPnP). Once your save is loaded, F10 twice > Players > Invite a friend
     shows your join code (address:port/password); Enter copies it, to paste
     into a chat. Send it privately: it has your password in it.
     If it says it has no address for your friends: turn UPnP on in the
     router, forward UDP 27460 to your PC by hand, or use Tailscale.
     Windows: the first time, Windows asks whether RDR2 may use the network;
     the box can hide behind the game, so alt-tab and click Allow (tick
     Public too). The Windows installer sets this up for you.
  Friends: paste the host's join code into the co-op setup, or in game press
     F10 twice for the co-op menu, open its Join tab (Q / E switch tabs) and
     pick Join with the copied code (copy the code from the chat first:
     nothing to type) or Join with a code. The game's keyboard may not type
     : or / - use spaces instead: 100.101.102.103 27460 password. The same
     tab lists co-op games on your home
     network (and games listed online, where the online list is on): pick one
     with the arrow keys (F searches by name), press Enter and type its
     password. The choice is saved, so next time you join it straight away.
     Or by hand, in scripts/RDR2Coop.ini:
       Server=the address the host gives you
       Password=the host's password
     On the same home network, use the host PC's local address (192.168...).
  Listing your game online (host): Public=Yes (the installers ask), and
     RoomName= for its name. Anyone can then see it and your internet address
     in the browser; they still need your password to join. It drops off a
     few minutes after your game closes.
  If the host's game closes, the session ends for everyone until it's back.
     A guest stays in the host's story for 30 seconds in case they're back
     (it says so), then goes back to their own. When the host loads another
     save or comes back from the menu, guests take their story again and are
     put next to them by themselves ("<host>'s game started again").
  Dropped connection (new, not yet tried in game): a blip of up to 8 seconds
     carries on as if nothing happened. After that your game keeps trying by
     itself ("reconnecting to <host>... 12 s") and says "back with <host>"
     when it's in.
  Your horse (new, not yet tried in game): when co-op moves you on foot to
     the host (their mission, their story, a mission marker), your own horse
     comes too if it was left more than 120 m away. HorseComesAlong=No under
     [Gameplay] turns it off.
  Different builds: when a partner's co-op build isn't the same as yours
     (say community.5-test2 and -test3), both games say so once on screen.
     Update both, or some things won't work.
  Nobody can host (the router won't open the port)? Start a free dedicated
     server from the Discord (see HELP below): in #find-a-partner, open
     "Dedicated servers (start one here)", press Start a dedicated server and
     pick a name and a password. Within a minute it's in the co-op menu
     (F10 twice > Join) as "name (dedicated)". Up to 15 run at once, one per person;
     it stops after 30 minutes empty, after 12 hours, or when you press Stop.

RUNNING A SEPARATE SERVER (optional: always on, e.g. a Raspberry Pi or VPS)
  1. Unpack the "Server" download anywhere and install Python 3 (python.org;
     on Windows tick "Add python.exe to PATH"). Nothing else is needed.
  2. In a terminal in the server folder:
       Windows:        py relay.py --password YOUR-ROOM-PASSWORD
       Linux / macOS:  python3 relay.py --password YOUR-ROOM-PASSWORD
     Leave that window open while you play. It uses UDP port 27460.
     Windows: when Windows Firewall asks about Python the first time, click
     Allow (tick Public as well if friends join over the internet).
  3. Friends outside your home: forward UDP port 27460 on your router to that
     computer and give them your public IP address. On the same home network,
     use the computer's local IP.
  4. Everyone (the host too) puts the address, 27460 and the password in
     scripts/RDR2Coop.ini, with RunServer=No. Same computer as the server:
     Server=127.0.0.1
  More (running it as a Linux service, VPS, security): server/README-SERVER.md

IN GAME
  Load your story save. A small box at the top of the screen says what co-op
  is doing ("Pete95 joined", "you're down"...): one message at a time, the
  important ones first, and a question you answer with Y or N stays up while
  it asks. Nothing shows over the pause menu or the co-op menu, and only
  questions show over a story cutscene. The keys a message asks for show
  as key caps under it ([Y] go now). Messages=Subtitles under [Visuals]
  in RDR2Coop.ini puts the messages back on the game's own line at the
  bottom, as before.

  ON YOUR SCREEN (new, not yet seen in game: the layout may need tuning)
  - The first time you join a game, and the first time you host, a welcome
    card says in five lines how story co-op works and shows the keys that
    matter. Enter closes it. Help > Show the welcome card again brings it
    back; Welcome=No under [Visuals] never shows it.
  - The party list, top right (F10): a card per player with a health bar,
    HOST / YOU, what's up with them (DOWN, paused, away, loading, in a
    cutscene...), how they travel, how far and which way, and their signal
    (good, uneven, slow, lost). A partner who goes down or is lost turns
    orange and pops the list up.
  - The status line, above it: "With Arthur - 3 of 4" or "Hosting - 2 of 4",
    and first, in orange, what needs you: a partner down, no word from the
    host, nearing the 300 m limit. It hides in the pause menu, cutscenes and
    menus. StatusLine=Alerts under [Visuals] shows only the orange part,
    StatusLine=No never shows it.
  - GameTextures=No under [Visuals] draws the co-op panels as plain dark
    boxes instead of the game's ink textures, if one looks wrong.

  KEYS (change them under [Keys] in RDR2Coop.ini; the co-op menu lists them
  too: Help > Keys)
    F10 ........ who's here, for a few seconds (the list top right)
    F10 twice .. the co-op menu
    T .......... chat to everyone (Enter sends, Esc cancels)
    F7 ......... hold 2.5 s next to a partner who's down to revive them
    F9 ......... go to your partner (while you're down: watch them)
    Y / N ...... answer a question on screen
    Insert ..... reload the mod
    F11 ........ guests: the host's enRage nemeses who hold a grudge on you

  THE CO-OP MENU (F10 twice; Q and E switch tabs, Enter picks, F10 closes)
    Players  Who's here: everyone's health, who's down, how far and which
             way. Then: Invite a friend (host: your join code), Friends join
             your missions (host: see MISSIONS below), Lift the black screen
             (a guest, while one is up), Emote, Ping where I'm
             looking, Give money to a partner, Watch <name> (while you're
             down) and Take a seat at the host's poker table (near it).
             Rows that don't apply right now aren't shown.
    Join     Rejoin <host>'s game (the last friend's game you joined, with
             the code you used, after you hosted your own or were refused),
             Join with the copied code, Join with a code, Host your own
             game here (after joining
             someone else's), and the co-op games on your home network.
    Settings Your name and the everyday settings of RDR2Coop.ini, in groups:
             Connection, Playing the story together, The shared world, On your
             screen, Tools. Each shows its value on the right; the panel beside
             it says what it does, what it is now and by default, when a change
             counts and where it is in the file. Enter changes one; it's saved
             to the file and works at once (your name, UPnP and PreferHost at
             your next join or host).
    Help     How-tos and fixes, with your own keys: what fits the moment
             first, in orange under "Right now" (you're down, a partner is
             down, your screen is black, you're near the 300 m edge, no word
             from the host), then how story co-op works, keys, inviting and
             joining, reviving, riding double, chat and pings, money and trade,
             pausing, votes, an invisible partner, lag, logs, and Show the
             welcome card again.
    More     Things you rarely need.

  WHOSE STORY
  Everyone plays their own save, and the host's story is the one you share
  (as a guest your own story missions don't start; the host's do):
  the player whose story you want to play hosts, and the others come along
  (their own saves don't change). Whatever chapter each of you is in, a guest
  is pulled into the host's story and put next to the host behind a black
  screen (in a free seat if they sit in a wagon, stagecoach, boat or train),
  with no question asked: a guest in Chapter 1, or in a mission of
  their own, has that mission stopped first (their saves are untouched; when
  they go back to their own story they're told to load their last save to
  carry on with it). The one exception is the epilogue: if the host plays
  John and you play Arthur (or the other way round), you keep your own story
  and are told so, and you still go everywhere with the host (leash, fast
  travel, cutscenes, missions). Load a save with the same character to share
  theirs; when the host does, you're asked in again by yourself.
  New and not yet tried in game: if a guest in Chapter 1
  still ends up stuck in the snow, load a save from the start of Chapter 2
  (setup adds one) and rejoin. A host in Chapter 1 is fine.
  Story co-op (new, not yet tried in game): 1-4 players locked to the host.
  Playing together needs nothing from you: a guest is always with the host.
  - Roam up to 300 m from the host: shops, hunting, a look round town. Past
    that a 10-second countdown says "back with <host>" and puts you next to
    them (Y: go now).
  - When the host fast travels, sleeps, is in a cutscene or loading, or the
    game moves them far (after they die, or in a mission), your screen goes
    black with a line saying what the host is doing (or the cutscene plays
    in your game too), and you're put next to them when it ends. If they sit in a wagon, stagecoach, boat or train seat, you're put
    in a free seat with them.
  - When the host starts a story mission, you're brought to it the same
    way: a 10-second countdown, then next to them.
  - Missed the host's train or stagecoach? Left on foot as it pulls away,
    you get a 5-second countdown, then a seat on it (Y: now). Not when
    you're riding alongside on a horse or in a wagon of your own.
  - If the game respawns you away from the host after a death, you're put
    back next to them as soon as its screen fades in.
  - Ever stuck on a black screen? F10 twice > Lift the black screen frees
    you (it also lifts by itself if the host's game stops answering for 2
    minutes).
  Playing apart in a shared world is for a server mode of its own (planned).
  The host has nothing to switch. KeepTogether=No under [Gameplay] in the
  host's RDR2Coop.ini stops guests being brought along (for power users).
  Team votes (new, not yet tried in game): in the host's missions, skipping a
  cutscene asks everyone first - hold the skip key (Space) a second, then Y
  skip / N watch; it skips when more say skip than watch. When the mission
  offers a choice (how to answer someone, choke or spare), everyone votes with
  1-4 within 15 s; most votes wins and a tie goes the host's way. SkipVote=No
  or ChoiceVote=No in RDR2Coop.ini turns either off.
  In the host's missions a guest can't take the reins of the mission's own
  wagon or the host's (you're moved to a free passenger seat, with a note);
  stranger missions that are part of the story count as story missions too.
  Guests see where the host's story missions start: yellow markers named
  "<host>'s mission". Get to a start marker first and the host can press Y to
  join you there.
  Inside the host's running mission (new, not yet tried in game), a guest with
  the host sees where the mission sends you as yellow "<host>'s objective"
  markers on the map, with a GPS route to the nearest while you have no
  waypoint of your own (a few missions aren't covered yet: follow the host
  there). When the host's mission starts you see its name, and at each new
  objective the objective line ("Ride to the saloon in Valentine"), in the
  co-op message box. GuestObjectives=No or MissionCard=No under [Gameplay] in
  RDR2Coop.ini turns either off.
  Story talk (not yet tried in game): a guest near the host hears the host's
  mission conversations in their own game, with the game's own subtitles
  when subtitles are on in the game's settings. A line may start a moment
  after the host's. Dialogue=No or DialogueSubtitles=No in RDR2Coop.ini turns
  the talk or its subtitles off.

  DOWN AND REVIVE
  With a partner in the session, low health puts you down instead of dead.
  A partner revives you by holding F7 next to you (your name over your head says
  so on their screen); otherwise you get up when the fight is over, or after
  3 minutes the game's own death goes ahead. While you're down, F9 (or the
  co-op menu > Watch <name>) watches a partner from behind them; F9 again
  goes to the next one, Esc stops, and getting up brings your own view back.

  WHILE YOU PLAY A GAME
  While you fish, play a mini-game (poker, blackjack, dominoes, five finger
  fillet), take a bath, sit in the barber's chair or watch a show, co-op leaves
  your game alone until you're done (no fades or moves, your own world around
  you) and tells your partners what you're doing. MiniGames=No in RDR2Coop.ini
  turns that off. At one of the story's poker tables, a partner can take a
  card player's seat: co-op menu > Take a seat at <host>'s poker table.

  MORE
  The party list (F10 once) pops up by itself when someone joins, leaves or
  goes down. PartyList= under [Keys] sets a key that keeps it on.
  Emote: wave, tip your hat, point, come here, clap, laugh, nod or wave it
  off, and your partners see you do it (you can keep walking). EmoteMenu=
  under [Keys] gives it a key.
  Ping where I'm looking marks the spot you look at (up to 200 m) on your
  partners' maps and in their world for 12 seconds. Ping= under [Keys] gives
  it a key.
  Give money to a partner hands them some of your cash ($10,000 at most); if
  their game doesn't take it within 10 seconds you get it back.
  Friendly fire (new, not yet tried in game; off by default): co-op menu >
  More > Friendly fire, or FriendlyFire=Yes under [Gameplay] in RDR2Coop.ini.
  Partners can then shoot and hurt each other. The host's setting counts for
  everyone: guests see "friendly fire is on in <host>'s game" when it is.
  Chat (T): everyone in the session sees your message for 10 seconds, in a
  panel on the left.
  Name tags (new, not yet tried in game): your partners' names float over them
  in the game's own lettering, with their honor after the name ("Pete - High
  honor"). Hold aim at a partner with your hands empty and the game's lock-on
  prompt names them too; with enRage on the host, its people are named that
  way as well, and guests see under their names whose nemesis they are, their
  rank and their traits (F11 lists the traits too). NativeNameTags,
  HonorOnTags, LockOnNames (under [Visuals]) and GuestNemesisTraits (under
  [Gameplay]) in RDR2Coop.ini turn each off.
  Next to a partner on their horse, F (the mount button) sits you behind them;
  dismount to get off. RideDouble= under [Keys] gives it a key of its own.
  Getting on and off plays the game's own animation on both screens
  (RideAnimations=No puts you on and off at once, as before), and either of
  you can aim and shoot from the horse: the other sees it (MountedAim=No
  turns the horseback aim off).
  Shops work in a partner's world too: your own shopkeeper stays behind the
  counter and you buy with your own money (GuestShops=No turns that off).
  The mod's own card and dice tables, contests (races, duels...) are not in
  the menu in this version; Scoreboard= under [Keys] still shows the session's
  scoreboard (kills, downs, revives, winnings).
  AppearAs= in scripts/RDR2Coop.ini lets partners see you as another character
  model (e.g. CS_charlessmith). Outfits are only copied for your own character
  model, so setting AppearAs= shows that model's default look instead.
  Updates and logs: this community build never updates itself and never
  uploads anything; your logs stay in the game's scripts folder.

ENRAGE (optional, host only)
  The unofficial enRage co-op patch comes with the mod, and the mod applies it
  itself, in memory, each time the game starts. Install the official enRage
  0.9.6 from Nexus the way its own instructions say (its files go in the
  game's scripts folder) and that's all: no installer, and your enRage file is
  never changed. scripts\RDR2Coop.Core.log says whether the patch went on.
  Another enRage version runs as normal, without the co-op link.
  Don't install ScriptHookRDR2DotNet (ScriptHookRDRDotNet.asi) for enRage:
  when it's there, it runs enRage instead and the co-op link is off.
  The installers switch it off (ScriptHookRDRDotNet.asi.off), and the old
  ScriptHookRDR2DotNet version of co-op moves itself onto the loader the first
  time it starts, then asks you to restart the game.

UNINSTALL
  Windows: run RDR2CoopSetup.exe again and type U, or by hand delete
           RDR2Coop.asi, the RDR2Coop folder and scripts\RDR2Coop.ini (on the
           ScriptHookRDR2DotNet version: scripts\RDR2Coop.dll and the ini).
  Linux:   python3 setup.py --uninstall (also puts your official enRage back).

IF F10 DOES NOTHING
  - On a laptop F10 may be a media key: press Fn+F10, or set ShowStatus= in
    scripts/RDR2Coop.ini to another key.
  - Had the mod before? If it does nothing now, delete scripts\RDR2Coop.dll
    (the old ScriptHookRDR2DotNet copy): with both installed only that one
    runs, and scripts\RDR2Coop.Core.log says so.
  - The mod writes three logs in the game's scripts folder: RDR2Coop.Host.log
    (the loader), RDR2Coop.Core.log (the script host) and RDR2Coop.log (the
    mod). "Aborted script" there is normal after pressing Insert (that key
    reloads the mod) or quitting the game. Anything else: send us the three.
    On the ScriptHookRDR2DotNet version it's ScriptHookRDRDotNet.log in the
    game folder and scripts\RDR2Coop.log, as before.

HELP
  Discord: https://discord.gg/NAYzjAaQDs (help, screen-share fixes, people to play with)
  Questions and ideas: the Discord, https://discord.gg/NAYzjAaQDs
  Bugs: a private thread in the Discord's #bug-reports (copied to GitHub for you), or
       https://github.com/BigCheeseThe3st/rdr2-coop/issues (attach scripts/RDR2Coop.log)

Credits: ScriptHookRDR2 by Alexander Blade (not included; link above). The
mod's script API is a port of ScriptHookRDR2DotNet V2 by crosire and Halen84
(zlib licence, see RDR2Coop\NOTICE.txt), and it ships the .NET runtime
(Microsoft, MIT, see RDR2Coop\runtime\LICENSE.TXT).
The optional enRage co-op patch is unofficial and needs your own enRage
download; all credit for enRage to its author.
