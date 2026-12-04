// The co-op menu's Help tab and the welcome card (the in-game UI overhaul, Dec 2026): how-tos and troubleshooting in
// a player's words, with the keys from [Keys] (KeyBook), never hard-coded ones. The Help tab puts first what fits the
// moment: you're down -> how to get revived; a partner is down -> how to revive them; your screen is black -> how to
// lift it; you're near the 300 m edge -> what happens; no word from the host -> connection help. Then what fits your
// role (a host alone: invite a friend; a guest: how story co-op works), then the rest in a fixed order.
// In an open world (the server mode with no host) "How open world works" replaces the story, leash, black-screen and
// vote topics, and the welcome card has its own words and its own role ("openworld") in WelcomeSeen.
// The welcome card shows once per role (guest, host) the first time you're in a session; WelcomeSeen in
// [Visuals] remembers it. Pure: the tests run it. No ~ < > anywhere: the game reads those as markup, so a menu path is
// written "co-op menu / Players / Invite a friend".
using System;
using System.Collections.Generic;
using System.Linq;

namespace RDR2Coop.Net
{
    /// <summary>What's going on now, for the order of the Help tab.</summary>
    public sealed class HelpContext
    {
        public bool Connected, Host, MeDown, Blacked, LinkTrouble;
        public bool OpenWorld;           // the server runs an open world: no host, no leash, everyone in their own save
        public int Players;
        public string HostName;          // the host's name (a guest's view), null when unknown
        public string DownPartner;       // a partner who's down now, or null
        public float HostDistance = -1f; // a guest: metres to the host; -1 unknown
        public float Leash = 300f;       // a guest past this is brought back (GuestTogether.FarM)
    }

    public sealed class HelpTopic
    {
        public string Id, Title, Body;
        public bool Now;                 // fits what's going on right now: listed first, marked
    }

    public static class HelpBook
    {
        /// <summary>A guest this close to the leash's edge sees the "too far" help first (two thirds of the way).</summary>
        public static bool NearEdge(HelpContext c) => c.Connected && !c.Host && c.HostDistance >= 0f && c.HostDistance >= c.Leash * 2f / 3f;

        public static List<HelpTopic> Topics(KeyBook k, HelpContext c)
        {
            k = k ?? new KeyBook();
            c = c ?? new HelpContext();
            string host = Plain(c.HostName).Length == 0 || c.Host ? "the host" : Plain(c.HostName);
            string menu = k.MenuKeys, leash = ((int)c.Leash).ToString();
            string revive = KeyBook.Has(k.Revive) ? KeyBook.Show(k.Revive) : "the revive key ([Keys] Revive)";
            string reload = KeyBook.Has(k.Reload) ? KeyBook.Show(k.Reload) : "Insert";
            var all = new Dictionary<string, HelpTopic>();
            void Add(string id, string title, string body) => all[id] = new HelpTopic { Id = id, Title = title, Body = body };

            Add("down", "You're down",
                $"A partner gets you up by holding {revive} right next to you for 2.5 s: they see a marker on their map and a red beam over you." +
                "\n\nNobody coming? You get up by yourself once no enemy is near for 10 s; after 3 minutes down the game's own death goes ahead." +
                (KeyBook.Has(k.Teleport) ? $"\n\nMeanwhile {KeyBook.Show(k.Teleport)} watches a partner ({KeyBook.Show(k.Teleport)} again: the next one, Esc stops)." : ""));
            Add("revive", c.DownPartner != null ? $"{Plain(c.DownPartner)} is down: revive them" : "Reviving a partner",
                "With a partner in the session nobody dies at once: low health puts you down instead. A downed partner shows DOWN in " +
                $"the party list, a red beam over them and a Revive marker on your map.\n\nGo right next to them and hold {revive} for 2.5 s.");
            Add("black", "Stuck on a black screen",
                $"Your screen goes black while {host} is in a cutscene, loading or fast travelling, with a line saying why, and comes back " +
                $"when they're done (you're put next to them).\n\nIf it stays black: co-op menu ({menu}) / Players / Lift the black screen. " +
                $"It also lifts by itself when {host}'s game stops answering for 2 minutes.");
            Add("leash", c.Host ? "Guests stay near you" : $"Too far from {host}",
                c.Host ? $"Guests can roam up to {leash} m from you. Past that a 10-second countdown brings them back next to you."
                       : $"Story co-op keeps you within {leash} m of {host}. Past that a 10-second countdown brings you back next to them: " +
                         $"Y goes at once, and riding back inside {leash} m calls it off.\n\nThe status line top right shows how far you are as you near the edge.");
            Add("connection", "Connection trouble",
                "The Players tab shows each partner's signal: slow or lost means their positions arrive late or not at all (the host's " +
                "game froze, alt-tabbed, or the connection dropped). A short drop reconnects by itself (\"reconnecting...\").\n\n" +
                "Can't get in? The host must be in the game with a save loaded; you both need the same co-op version (the message " +
                "says which side is older); \"wrong password\" means check the join code. Over Tailscale, accept the host's Share link first.");
            Add("story", "How story co-op works", c.Host
                ? "Your story is the shared one: friends who join play it with you, in your chapter, camp and missions." +
                  $"\n\nYour fast travel, sleep, cutscenes, loading screens and story missions take your guests along, and a guest who " +
                  $"strays past {leash} m is brought back after a 10-second countdown. There's nothing to switch on."
                : $"You play {host}'s story with them: their chapter, camp and missions. Your own cash, horse, clothes and items stay " +
                  "yours, and your own saves are kept safe." +
                  $"\n\nRoam up to {leash} m from {host}. Their fast travel, sleep, cutscenes and missions take you along: your screen goes " +
                  "black for a moment (or the cutscene plays for you too) and you're put next to them. Your own story missions don't start.");
            Add("openworld", "How open world works",
                "Everyone here plays their own save: your own story, chapter, missions, money and horse. There's no host and no " +
                "distance limit: ride where you like, and partners show wherever you meet.\n\nThe people, horses and wagons around " +
                "you are shared: one game runs each, and when its player rides off another game nearby takes it over, so nobody sees " +
                "doubles. The server keeps the time of day and remembers what's left behind (bodies, loose horses, wagons) to put back " +
                "when someone returns.\n\nYour own story missions start as usual; partners nearby see them but can't join them yet. " +
                "Open world is a test mode: send scripts\\RDR2Coop.log if something looks wrong.");
            Add("keys", "Keys", string.Join("\n", k.List().Select(x => x.key + ": " + x.what)) + "\n\nChange them under [Keys] in scripts\\RDR2Coop.ini.");
            Add("invite", "Invite a friend",
                "Players / Invite a friend copies your join code (address:port/password) to paste into a private chat: it has your " +
                "password in it. Your friend types it in their co-op menu: Join / Join with a code.\n\nNo address shown? Turn on UPnP in " +
                "your router, forward UDP 27460 to this PC, or use Tailscale (run the co-op setup again).");
            Add("join", "Join a friend's game",
                $"Ask the host for their join code. In the co-op menu ({menu}) open Join (Q and E switch tabs) and pick Join with a " +
                "code, or pick their game from the list.\n\nNext time, Join / Rejoin (their name)'s game takes you straight back.");
            Add("ride", "Ride double and wagons",
                "Next to a partner on their horse, the game's mount key (F) sits you behind them; get off the usual way. By a wagon or " +
                "coach a partner drives, F seats you as a passenger." +
                (KeyBook.Has(k.RideDouble) ? $" {KeyBook.Show(k.RideDouble)} does it too." : "") +
                $"\n\nIn {(c.Host ? "your" : host + "'s")} missions a guest can't take the reins of the mission's wagon: they're moved to a free seat.");
            Add("social", "Chat, emotes and pings",
                (KeyBook.Has(k.Chat) ? $"{KeyBook.Show(k.Chat)}: chat to everyone (Enter sends, Esc cancels).\n\n" : "") +
                "Players / Emote: wave, tip your hat, point, clap and more; your partners see it" +
                (KeyBook.Has(k.Emote) ? $" ({KeyBook.Show(k.Emote)} opens it too)." : ".") +
                "\n\nPlayers / Ping where I'm looking marks the spot on your partners' map and in their world for 12 s" +
                (KeyBook.Has(k.Ping) ? $" ({KeyBook.Show(k.Ping)} does it too)." : "."));
            Add("money", "Give money and trade",
                "Players / Give money to a partner hands them up to $10,000; it comes back if their game doesn't take it within 10 s.\n\n" +
                "Players / Trade with a partner offers money, a weapon, ammo or satchel items. They answer Y or N, and nothing leaves you unless they say yes.");
            Add("pause", "Pausing together",
                "When a partner pauses (pause menu, map, alt-tab), your game holds still with a line saying who, and play goes on when " +
                "they're back (5 minutes at most).\n\nPlayers / Pause everyone holds every game at once; Play on stops waiting for someone.");
            Add("votes", "Skipping cutscenes and mission choices",
                $"In {(c.Host ? "your" : host + "'s")} missions, skipping a cutscene asks everyone first: hold the skip key a second, then " +
                "Y skip or N watch.\n\nWhen a mission offers a choice, everyone with the host votes with 1-4 within 15 s; most votes win " +
                "and a tie goes the host's way.");
            Add("invisible", "Partner invisible or in the wrong place",
                "Over 400 m away a partner has no stand-in in your game: a marker on your map shows where they are.\n\nClose by but not " +
                $"there: give it a few seconds while their model loads. Still wrong? {reload} reloads the mod, and it rejoins by itself.");
            Add("desync", "Lag and things out of step",
                "Movement that stutters while the signal reads good: raise SmoothingMs under [Net] in RDR2Coop.ini to 100-150.\n\n" +
                $"People, doors or wagons out of step after a long session: {reload} reloads the mod and rejoins by itself.");
            Add("logs", "Logs and bug reports",
                "The mod writes scripts\\RDR2Coop.log in the game folder (with RDR2Coop.Core.log and RDR2Coop.Host.log). Send those " +
                "three with a bug report and say roughly when it happened.\n\nThey hold internet addresses: share them privately.");

            // The order: what fits now, then the role's first steps, then everything else.
            var now = new List<string>();
            if (c.MeDown) now.Add("down");
            if (c.DownPartner != null) now.Add("revive");
            if (c.Blacked && !c.Host && !c.OpenWorld) now.Add("black");
            if (!c.OpenWorld && NearEdge(c)) now.Add("leash");
            if (c.LinkTrouble) now.Add("connection");
            var role = !c.Connected ? new[] { "join", "invite" }
                     : c.OpenWorld ? new[] { "openworld", "keys" }
                     : c.Host ? (c.Players <= 1 ? new[] { "invite", "story" } : new[] { "story", "invite" })
                     : new[] { "story", "keys" };
            var rest = new[] { "story", "keys", "leash", "revive", "down", "black", "ride", "social", "money", "pause", "votes",
                               c.Host ? "invite" : "join", "invisible", "desync", "connection", "logs" };
            var order = new List<string>();
            foreach (var id in now.Concat(role).Concat(rest)) if (!order.Contains(id)) order.Add(id);
            if (c.Host) order.Remove("black");   // the host's own screen isn't blacked by co-op
            if (c.OpenWorld) foreach (var id in new[] { "story", "leash", "black", "votes" }) order.Remove(id);   // no host to follow
            else order.Remove("openworld");
            return order.Select(id => { var t = all[id]; t.Now = now.Contains(id); return t; }).ToList();
        }

        // ---- the welcome card ----------------------------------------------------------------------------------------

        /// <summary>The welcome card: a title, a few short lines, and the keys to show as caps.</summary>
        public static (string title, List<string> lines, List<(string key, string what)> keys) Welcome(KeyBook k, bool host, string hostName, float leash = 300f, bool openWorld = false)
        {
            k = k ?? new KeyBook();
            string h = Plain(hostName).Length == 0 ? "the host" : Plain(hostName), m = ((int)leash).ToString();
            string revive = KeyBook.Has(k.Revive) ? KeyBook.Show(k.Revive) : "the revive key";
            var lines = openWorld
                ? new List<string>
                {
                    "Everyone plays their own save here: your story, missions, money and horse stay yours.",
                    "No host and no distance limit: ride where you like. Partners show wherever you meet.",
                    "People, horses and wagons near you are shared, and the server remembers what's left behind.",
                    "Your own story missions start as usual; partners can't join them yet (test mode).",
                    $"Down instead of dead: a partner revives you by holding {revive} next to you.",
                }
                : host
                ? new List<string>
                {
                    "It's your story: friends who join play it with you, in your chapter, camp and missions.",
                    "Your fast travel, cutscenes and missions take them along. Nothing to switch on.",
                    $"Guests roam up to {m} m from you; further out a countdown brings them back.",
                    "Invite a friend: co-op menu / Players / Invite a friend copies your join code.",
                    $"Down instead of dead: a partner revives you by holding {revive} next to you.",
                }
                : new List<string>
                {
                    $"You play {h}'s story: their chapter, camp and missions. Your own cash, horse and items stay yours.",
                    $"Stay within {m} m of {h}. Further out, a 10-second countdown brings you back.",
                    "Their fast travel, cutscenes and missions take you along: the screen may go black for a moment.",
                    $"Down instead of dead: a partner revives you by holding {revive} next to you.",
                    "Stuck on black? Co-op menu / Players / Lift the black screen.",
                };
            var keys = new List<(string, string)>();
            if (KeyBook.Has(k.Status)) keys.Add((KeyBook.Show(k.Status), "who's here"));
            keys.Add((k.MenuKeys, "co-op menu and Help"));
            if (KeyBook.Has(k.Chat)) keys.Add((KeyBook.Show(k.Chat), "chat"));
            if (KeyBook.Has(k.Revive)) keys.Add((KeyBook.Show(k.Revive), "revive"));
            return (openWorld ? "Open world (test mode)" : host ? "You're hosting story co-op" : $"Story co-op with {h}", lines, keys);
        }

        /// <summary>[Visuals] WelcomeSeen holds the roles already welcomed ("guest", "host"): show the card for this one?</summary>
        public static bool WelcomeDue(string seen, bool host, bool openWorld = false) => !Roles(seen).Contains(Role(host, openWorld));

        /// <summary>The role a welcome card is for: openworld (no host there), host or guest.</summary>
        public static string Role(bool host, bool openWorld) => openWorld ? "openworld" : host ? "host" : "guest";

        /// <summary>The value to write once the card was read.</summary>
        public static string WelcomeRead(string seen, bool host, bool openWorld = false)
        {
            var roles = Roles(seen);
            string r = Role(host, openWorld);
            if (!roles.Contains(r)) roles.Add(r);
            return string.Join(",", roles.OrderBy(x => x, StringComparer.Ordinal));
        }

        /// <summary>A player's name without the game's markup (a name is whatever they typed), at most 20 letters.</summary>
        static string Plain(string name) => string.IsNullOrWhiteSpace(name) ? "" : PlayerCard.CleanName(name);

        static List<string> Roles(string seen) =>
            (seen ?? "").Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim().ToLowerInvariant())
                        .Where(s => s == "guest" || s == "host" || s == "openworld").Distinct().ToList();
    }
}
