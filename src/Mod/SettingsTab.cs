// F10 > Settings (from upstream 0.9.0-beta.8.13, the author: "set settings on the fly via the F10 menu"; adapted to this
// build's settings): the everyday settings of scripts\RDR2Coop.ini as menu rows (no password row: hosting asks for one
// each time, and [Coop] Password is the last joined game's). Enter flips an on/off row or steps the slow motion row
// (the menu stays open), or asks for a text; each change is written to the ini at once (Ini.Set, comments kept) and
// the on/off ones take effect straight away. Name, room and hosting settings are read when you next join or host.
// Left in the file only: settings that touch story saves (HostWorld, OwnMissionsAsGuest), the testing ones, and
// upstream's networking rows (Public lists the game online, which this build has no list for; its "friends join
// without port forwarding" UPnP note doesn't apply here). Pure parts: src/Net/SettingsRows.cs.
using System;
using System.Collections.Generic;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class SettingsTab
    {
        sealed class Toggle
        {
            public string Section, Key, Label, Help; public bool Default, NextGame;
            public string AlsoKey;   // another key in the same section that can switch it off too (upstream's name for it)
        }

        static readonly Toggle[] Toggles =
        {
            T("Coop", "UPnP", "Ask my router to open the port", "When you host on your own internet address: asks your router to open UDP 27460 for friends. Off: forward it yourself, or use Tailscale.", true, true),
            T("Coop", "PreferHost", "Prefer to host the story", "Your story, missions and enRage world are the shared ones whenever you're in the game.", false, true),
            T("Gameplay", "KeepTogether", "Bring guests along (host)", "Guests come along with you into your story missions and their cutscenes. Free roam is everyone's own: when you fast travel away, a guest is asked whether to follow. Off: they aren't brought to you.", true, false),
            new Toggle { Section = "Gameplay", Key = "GroupPause", AlsoKey = "HostPauseForAll", Label = "A pause holds everyone", Default = true,
                         Help = "When a partner pauses (pause menu, map, alt-tab), your game holds still until they're back; your own pauses hold them. Off: nobody holds you, and your pauses aren't announced." },
            T("Gameplay", "Markers", "Host's mission markers on my map", "Where the host's story missions start.", true, false),
            T("Gameplay", "MissionSteps", "Call the host to a mission marker", "A guest at one of those markers can call the host over.", true, false),
            T("Gameplay", "Cutscenes", "See the host's cutscenes", "Guests with the host see the host's story cutscenes (Off: a black screen while the host watches).", true, false),
            T("Gameplay", "Dialogue", "Hear the host's conversations", "A story mission's conversations in the host's game play in yours too, spoken by the copies of the people saying them.", true, false),
            T("Gameplay", "TalkGestures", "Talking people move", "Copies of people talking in the owner's game move their face and hands.", true, false),
            T("Gameplay", "SkipVote", "Vote on skipping cutscenes", "In the host's missions, skipping a cutscene asks everyone first (Y skip / N watch). Off: the host's skip key skips alone.", true, false),
            T("Gameplay", "ChoiceVote", "Vote on mission choices", "When the host's mission offers a choice, everyone with the host votes with 1-4; a tie goes the host's way. Off: the host chooses alone.", true, false),
            T("Gameplay", "SharedRewards", "Share the host's story rewards", "What the host's story gives the host (weapons, ammo, items, cash), each guest in the mission party gets too.", true, false),
            T("Gameplay", "Trading", "Trading", "Offer a partner money, a weapon, ammo or satchel items (co-op menu). Nothing leaves you unless they say yes.", true, false),
            T("Gameplay", "DialogueSubtitles", "Subtitles for the host's conversations", "The host's mission conversations show the game's subtitles in your game too (when subtitles are on in the game's settings).", true, false),
            T("Gameplay", "GuestObjectives", "Host's mission objectives on my map", "Inside the host's mission: where it sends you, as yellow markers with a GPS route.", true, false),
            T("Gameplay", "MissionCard", "Host's mission name and objective", "When the host's mission starts and at each new objective: a line in the co-op message box.", true, false),
            T("Gameplay", "MountedAim", "Aiming from the saddle", "Partners aim from horseback and from the seat behind a rider on your screen.", true, false),
            T("Gameplay", "RideAnimations", "Get-on and get-off animations", "Riding double plays the game's own get-on and get-off behind the rider.", true, false),
            T("Gameplay", "HorseComesAlong", "My horse comes along", "When co-op moves you on foot to the host, your own horse is brought from far away to just behind you.", true, false),
            T("Gameplay", "GuestShops", "Shops in a partner's world", "Your own shopkeepers stay at their counters, so shops sell to you with your own money.", true, false),
            T("Gameplay", "GuestNemesisTraits", "enRage tags and traits", "With enRage on the host: guests see whose nemesis a person is, his rank and traits.", true, false),
            T("Gameplay", "FriendlyFire", "Friendly fire", "Partners can shoot and hurt each other. The host's setting counts for everyone.", false, false),
            T("Gameplay", "Explosions", "Shared explosions and fire", "Dynamite and fire reach everyone's game.", true, false),
            T("Gameplay", "Campfires", "Shared campfires", "Wilderness campfires set up by a player show for partners.", true, false),
            T("Gameplay", "Brawling", "Shared fist fights", "An NPC fighting a player fights them in every game.", true, false),
            T("Gameplay", "Lasso", "Shared lasso", "A lassoed NPC shows on the rope in every game.", true, false),
            T("Gameplay", "Talk", "Shared NPC talk", "Greeting, antagonizing or defusing an NPC reaches the real one.", true, false),
            T("Gameplay", "Law", "Crimes count for who did them", "The law goes after the player who did it.", true, false),
            T("Gameplay", "Doors", "Shared doors", "Doors and broken things match.", true, false),
            T("Gameplay", "Trains", "Shared trains", "Trains players drive, and ones the mod didn't know.", true, false),
            T("Gameplay", "MiniGames", "Step back for mini-games", "Co-op stands back while you play poker, fish, bathe and the like.", true, false),
            T("Visuals", "Names", "Names over players", "Your partners' names over their heads.", true, false),
            T("Visuals", "NativeNameTags", "Names in the game's font", "Partners' name tags in the game's own font.", true, false),
            T("Visuals", "HonorOnTags", "Honor on name tags", "Each partner's honor (Low to High) next to their name.", true, false),
            T("Visuals", "LockOnNames", "Names when you lock on", "Lock on to a partner (hands empty) or an enRage person to see their name.", true, false),
            T("Visuals", "Aiming", "Partners' aiming and shots", "They raise their gun, and you see and hear their shots.", true, false),
            T("Visuals", "Horses", "Partners' horses stay put", "Their horse stays where they leave it.", true, false),
            T("Visuals", "Stance", "Partners' stance", "Crouching, jumping, climbing, swimming, falling.", true, false),
            T("Visuals", "Carrying", "What partners carry", "Bodies, hogtied people, pelts and carcasses.", true, false),
            T("Visuals", "Wear", "Partners' wet or dirty clothes", "Wet, dirty or bloody clothes.", true, false),
            T("Visuals", "Emotes", "Partners sitting and leaning", "Benches, chairs, rails, campfires and bedrolls.", true, false),
            T("Convenience", "Chat", "Text chat", "In-game text chat.", true, false),
            T("Convenience", "Waypoint", "Partners' waypoints", "Your partners' map waypoints show on your map.", true, false),
            T("Convenience", "PartyList", "Party list", "Who's in the session, their health, who's down, how far away.", true, false),
            T("Convenience", "RideDouble", "Ride double", "Sit behind a partner on their horse.", true, false),
            T("Convenience", "Ping", "Pings", "A 'look here' marker your partners see for 12 s.", true, false),
            T("Convenience", "GiveMoney", "Give money", "Hand a partner some of your cash.", true, false),
            T("Convenience", "Scoreboard", "Scoreboard", "The session's kills, downs, wins and winnings.", true, false),
            T("Convenience", "Spectate", "Watch a partner when down", "Watch a partner while you're down or dead.", true, false),
            T("Convenience", "EmoteMenu", "Emotes (wave, tip hat...)", "The mod's emotes. Off: you don't see your partners' either.", true, false),
        };

        static Toggle T(string s, string k, string l, string h, bool d, bool next) => new Toggle { Section = s, Key = k, Label = l, Help = h, Default = d, NextGame = next };

        static string _path;
        static Ini _ini;
        static Action<Ini> _apply;

        public const int NameChars = 24, RoomChars = 40;

        /// <summary>Adds the rows. apply: re-reads the on/off settings into the mod (CoopScript's Visuals/Sync/Extras/Games.Load).</summary>
        public static void Register(string iniPath, Action<Ini> apply)
        {
            _path = iniPath; _apply = apply; _ini = Ini.Load(iniPath);
            Text("Coop", "Name", "Your name", NameChars, () => "Shown to the other players. Takes effect when you next join or host.");
            Text("Coop", "RoomName", "Your game's name", RoomChars, () => "When you host: its name in your home network's Join tab (empty = \"<your name>'s game\"). Takes effect when you next host.");
            ServerBrowser.Extras.Add(new MenuExtra(() => "Slow motion: " + SlowMotion(), StepSlowMotion, MenuExtra.Settings, () =>
                "Shared: Dead Eye or a kill cam slows partners near you too (3 s at most, half speed at the slowest; both need Shared). " +
                "Own: the game's own slow motion, in your game only. Off: no slow motion from the weapon wheel or scripts. Enter changes it.", keepOpen: true));
            foreach (var t in Toggles)
            {
                var row = t;
                ServerBrowser.Extras.Add(new MenuExtra(() => row.Label + ": " + (On(row) ? "On" : "Off"), () => Flip(row), MenuExtra.Settings,
                    () => row.Help + (row.NextGame ? " Takes effect when you next host or join." : ""), keepOpen: true));
            }
        }

        static void Text(string section, string key, string label, int max, Func<string> help)
        {
            ServerBrowser.Extras.Add(new MenuExtra(() =>
            {
                string v = _ini.Get(section, key, "");
                return label + ": " + (v.Length == 0 ? "(none)" : v);
            }, () => PickList.AskFor(label, "Type it, then Enter (Esc keeps the old one)", false, max, v =>
            {
                if (v == null) return;
                v = SettingsRows.Clean(v, max);
                if (key == "Name" && v.Length == 0) { Notify.Say("A name can't be empty.", SayLevel.Normal); return; }
                if (Save(section, key, v)) Notify.Say(label + ": " + (v.Length == 0 ? "(none)" : v) + ".", SayLevel.Normal);
            }), MenuExtra.Settings, help));
        }

        // As Visuals.Load reads it (SlowMoRules.Parse), the old NoSlowMotion and upstream's SharedSlowMotion included.
        static SlowMoMode SlowMotion() =>
            SlowMoRules.Parse(_ini.Get("Gameplay", "SlowMotion", ""), _ini.Get("Gameplay", "NoSlowMotion", ""), _ini.Get("Gameplay", "SharedSlowMotion", ""));

        static void StepSlowMotion()
        {
            var next = SettingsRows.Next(SlowMotion());
            if (Save("Gameplay", "SlowMotion", next.ToString())) CoopScript.Log($"settings: Gameplay SlowMotion = {next} (F10 > Settings)");
        }

        static bool On(Toggle t) => SettingsRows.IsOn(_ini.Get(t.Section, t.Key, ""), t.Default)
                                    && (t.AlsoKey == null || SettingsRows.IsOn(_ini.Get(t.Section, t.AlsoKey, ""), true));

        static void Flip(Toggle t)
        {
            bool now = !On(t);
            var values = new Dictionary<string, string> { { t.Key, now ? "Yes" : "No" } };
            if (now && t.AlsoKey != null && !SettingsRows.IsOn(_ini.Get(t.Section, t.AlsoKey, ""), true)) values[t.AlsoKey] = "Yes";   // or it stays off
            if (Save(t.Section, values)) CoopScript.Log($"settings: {t.Section} {t.Key} = {(now ? "Yes" : "No")} (F10 > Settings)");
        }

        static bool Save(string section, string key, string value) => Save(section, new Dictionary<string, string> { { key, value } });

        static bool Save(string section, Dictionary<string, string> values)
        {
            try
            {
                Ini.Set(_path, section, values);
                _ini = Ini.Load(_path);
                _apply?.Invoke(_ini);
                return true;
            }
            catch (Exception e)
            {
                CoopScript.Log("settings: couldn't save " + string.Join(", ", values.Keys) + " (" + e.Message + ")");
                Notify.Say("Couldn't save the setting: " + e.Message, SayLevel.Important);
                return false;
            }
        }
    }
}
