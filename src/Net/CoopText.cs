// The words and order of what the mod puts on screen (Mod/Notify.cs, the co-op menu, the status key), pure so
// the tests run them without the game.
// SayQueue: every "Co-op: ..." line goes through one queue instead of straight onto the game's objective line,
// where each new line replaced the last (and the game's own mission objective) and lines said every 2-4 s
// buried everything else. A line stays up long enough to read, a more important one goes first, the same line
// again is dropped while it keeps coming, and old chatter is dropped rather than shown late. Kept lines (a
// countdown, "you're down", a Y/N question) are refreshed by their feature and sit above the news while they last.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace RDR2Coop.Net
{
    public enum SayLevel { Chatter = 0, Normal = 1, Important = 2, Urgent = 3, Never = 9 }

    public sealed class SayQueue
    {
        public const int RepeatMs = 8000;    // the same line again within this of the last time it came: dropped
        public const int MaxWaiting = 5;
        public const int StaleMs = 15000;    // chatter and news waiting longer than this is old: dropped
        public const int StaleImportantMs = 60000;
        const int FadeInMs = 200, FadeOutMs = 350;

        sealed class Item { public string Text; public SayLevel Level; public long Added; public long Seen; }
        sealed class Kept { public string Text; public SayLevel Level; public long Until, Set; }

        readonly List<Item> _waiting = new List<Item>();
        readonly Dictionary<string, long> _lastCame = new Dictionary<string, long>();
        readonly Dictionary<string, Kept> _kept = new Dictionary<string, Kept>();
        Item _current;
        long _lastTick = -1;

        /// <summary>How long a line stays up with nothing waiting: time to read it.</summary>
        public static int ShowMs(string text, SayLevel level) =>
            Math.Max(3500, Math.Min(9000, 2000 + 60 * (text ?? "").Length)) + (level >= SayLevel.Important ? 1500 : 0);

        /// <summary>The least it stays up before a line of its own level or lower, waiting, takes its place.</summary>
        public static int MinMs(SayLevel level) => level == SayLevel.Chatter ? 2000 : 3000;

        /// <summary>A line of news. False when it was dropped (a repeat, or empty).</summary>
        public bool Add(string text, SayLevel level, long now)
        {
            if (string.IsNullOrWhiteSpace(text) || level >= SayLevel.Never) return false;
            bool repeat = _lastCame.TryGetValue(text, out long last) && now - last < RepeatMs;
            _lastCame[text] = now;
            if (_lastCame.Count > 64)   // forget the ones long gone
                foreach (var k in _lastCame.Where(kv => now - kv.Value >= RepeatMs).Select(kv => kv.Key).ToList()) _lastCame.Remove(k);
            if (repeat || (_current != null && _current.Text == text) || _waiting.Any(i => i.Text == text)) return false;
            _waiting.Add(new Item { Text = text, Level = level, Added = now });
            while (_waiting.Count > MaxWaiting)   // the least important, oldest first
                _waiting.Remove(_waiting.OrderBy(i => i.Level).ThenBy(i => i.Added).First());
            return true;
        }

        /// <summary>A line its feature keeps up by setting it again (every few seconds); gone ttlMs after the last time.</summary>
        public void Keep(string key, string text, SayLevel level, long now, int ttlMs)
        {
            if (string.IsNullOrEmpty(key)) return;
            if (string.IsNullOrWhiteSpace(text)) { _kept.Remove(key); return; }
            _kept[key] = new Kept { Text = text, Level = level, Until = now + Math.Max(500, ttlMs), Set = now };
        }

        public void Drop(string key) { if (key != null) _kept.Remove(key); }

        /// <summary>Every frame. floor: the least important line that may show now (Never: nothing shows, nothing is used up).</summary>
        public void Tick(long now, SayLevel floor)
        {
            long dt = _lastTick < 0 ? 0 : Math.Max(0, Math.Min(1000, now - _lastTick));   // a long gap (loading) uses up nothing
            _lastTick = now;
            foreach (var k in _kept.Where(kv => now >= kv.Value.Until).Select(kv => kv.Key).ToList()) _kept.Remove(k);
            _waiting.RemoveAll(i => now - i.Added > (i.Level >= SayLevel.Important ? StaleImportantMs : StaleMs));
            if (_current != null && _current.Level >= floor) _current.Seen += dt;
            if (_current != null && _current.Seen >= ShowMs(_current.Text, _current.Level)) _current = null;

            var next = _waiting.Where(i => i.Level >= floor).OrderByDescending(i => i.Level).ThenBy(i => i.Added).FirstOrDefault();
            if (next == null) return;
            bool take = _current == null
                     || next.Level > _current.Level                                        // more important: now
                     || _current.Level < floor                                             // the one up can't show now
                     || _current.Seen >= MinMs(_current.Level);                            // it's been up long enough to read
            if (!take) return;
            if (_current != null && _current.Seen < MinMs(_current.Level)) { _current.Added = now; _waiting.Add(_current); }   // barely seen: after this one
            _waiting.Remove(next);
            _current = next;
        }

        /// <summary>The news line up now and its opacity (fading in and out), or null.</summary>
        public string Current(SayLevel floor, out float alpha)
        {
            alpha = 0f;
            if (_current == null || _current.Level < floor) return null;
            int show = ShowMs(_current.Text, _current.Level);
            alpha = Math.Max(0f, Math.Min(1f, Math.Min((_current.Seen + 1) / (float)FadeInMs, (show - _current.Seen) / (float)FadeOutMs)));
            return _current.Text;
        }

        /// <summary>The kept line to show: the most important, then the newest. Null when none.</summary>
        public string Prompt(SayLevel floor)
        {
            var k = _kept.Values.Where(v => v.Level >= floor).OrderByDescending(v => v.Level).ThenByDescending(v => v.Set).FirstOrDefault();
            return k?.Text;
        }

        public int Waiting => _waiting.Count;

        /// <summary>How important the news line is (the box shows Important and Urgent ones stronger).</summary>
        public SayLevel CurrentLevel => _current?.Level ?? SayLevel.Normal;

        /// <summary>How important the kept line Prompt(floor) gives is.</summary>
        public SayLevel PromptLevel(SayLevel floor) =>
            _kept.Values.Where(v => v.Level >= floor).OrderByDescending(v => v.Level).ThenByDescending(v => v.Set).Select(v => v.Level).DefaultIfEmpty(SayLevel.Normal).First();
    }

    // A host's join code, as the community installer makes it: address:port/password (the port may be left out).
    // The game's on-screen keyboard won't type ':' for some players (Dec 2026 report), so a space, ';' or ',' does
    // for it, and a space, '\' ';' or ',' for the '/': "100.101.102.103 27460 password" reads the same.
    public static class JoinCode
    {
        static readonly Regex Code = new Regex(@"^\s*([A-Za-z0-9.\-]+|\[[0-9A-Fa-f:]+\])(?:\s*[:;,\s]\s*(\d{1,5}))?(?:\s*[/\\;,\s]\s*(\S+))?\s*$");
        // A whole code somewhere in pasted chat text ("here's my code: 100.101.102.103:27460/abc").
        static readonly Regex InText = new Regex(@"(?<![\w.\-])((?:\d{1,3}\.){3}\d{1,3}|\[[0-9A-Fa-f:]+\]|[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)+):(\d{1,5})/([^\s`""']+)");
        static readonly char[] Quotes = { '`', '"', '\'' };

        /// <summary>A code from the clipboard: the whole text as a code (quotes or backticks around it dropped), else the
        /// first whole address:port/password inside it. False when there's none with a password.</summary>
        public static bool FindIn(string text, int defaultPort, out string address, out int port, out string password)
        {
            string t = (text ?? "").Trim().Trim(Quotes).Trim();
            // The whole text read as a code only when its address looks like one (a dot or an IPv6 colon), so copied chat
            // like "hello there" isn't taken for the address "hello" and the password "there".
            if (t.Length > 0 && t.Length <= 300 && t.IndexOf('\n') < 0 && TryParse(t, defaultPort, out address, out port, out password)
                && password.Length > 0 && (address.IndexOf('.') > 0 || address.IndexOf(':') >= 0)) return true;
            address = null; port = defaultPort; password = "";
            var m = InText.Match(text ?? "");
            if (!m.Success || !int.TryParse(m.Groups[2].Value, out port) || port < 1 || port > 65535) { port = defaultPort; return false; }
            address = m.Groups[1].Value.Trim('[', ']');
            password = m.Groups[3].Value;
            return true;
        }

        public static string Format(string address, int port, string password) =>
            (address ?? "") + ":" + port + (string.IsNullOrEmpty(password) ? "" : "/" + password);

        /// <summary>A code typed or pasted in game. False when it isn't one (the port defaults to defaultPort).</summary>
        public static bool TryParse(string code, int defaultPort, out string address, out int port, out string password)
        {
            address = null; password = ""; port = defaultPort;
            var m = Code.Match(code ?? "");
            if (!m.Success) return false;
            address = m.Groups[1].Value.Trim('[', ']');
            if (address.Length == 0 || !address.Any(char.IsLetterOrDigit)) return false;
            if (m.Groups[2].Success && (!int.TryParse(m.Groups[2].Value, out port) || port < 1 || port > 65535)) return false;
            if (m.Groups[3].Success) password = m.Groups[3].Value;
            return true;
        }

        /// <summary>The address friends use: the router's internet address when it gave a usable one, else this PC's
        /// Tailscale address (100.64.0.0/10), else its home-network one (same network only: sameNetwork true).</summary>
        public static string PickAddress(string routerIp, IEnumerable<string> localIps, out bool sameNetwork)
        {
            sameNetwork = false;
            if (Usable(routerIp)) return routerIp;
            var locals = (localIps ?? Enumerable.Empty<string>()).Where(a => !string.IsNullOrEmpty(a)).ToList();
            var ts = locals.FirstOrDefault(Tailscale);
            if (ts != null) return ts;
            var home = locals.FirstOrDefault(a => Private(a) && !a.StartsWith("169.254."));
            sameNetwork = home != null;
            return home;
        }

        static byte[] V4(string ip)
        {
            var p = (ip ?? "").Split('.');
            if (p.Length != 4) return null;
            var b = new byte[4];
            for (int i = 0; i < 4; i++) if (!byte.TryParse(p[i], out b[i])) return null;
            return b;
        }

        public static bool Tailscale(string ip) { var b = V4(ip); return b != null && b[0] == 100 && b[1] >= 64 && b[1] < 128; }

        static bool Private(string ip)
        {
            var b = V4(ip);
            return b != null && (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] < 32) || (b[0] == 192 && b[1] == 168));
        }

        // An internet address friends can reach: not private, shared (CGNAT), loopback, link-local or empty.
        static bool Usable(string ip)
        {
            var b = V4(ip);
            return b != null && !Private(ip) && !Tailscale(ip) && b[0] != 127 && b[0] != 0 && !(b[0] == 169 && b[1] == 254);
        }
    }

    // Lines for players: short, no addresses, no jargon. The log keeps the details.
    public static class CoopText
    {
        /// <summary>A line as the message box shows it: no "Co-op: " in front (the box says co-op), no game markup.</summary>
        public static string Plain(string text)
        {
            var t = Regex.Replace(text ?? "", @"~[A-Za-z0-9_]{0,12}~", "");   // the game's colour codes (enRage's lines carry them) go whole
            t = new string(t.Where(c => c != '~' && c != '<' && c != '>' && !char.IsControl(c)).ToArray()).Trim();
            if (t.StartsWith("Co-op:", StringComparison.OrdinalIgnoreCase)) t = t.Substring(6).TrimStart();
            return t.Length > 0 ? char.ToUpperInvariant(t[0]) + t.Substring(1) : t;
        }

        /// <summary>Who came and who went, from the names before and after a roster change (us: our own name).</summary>
        public static string RosterNews(IList<string> before, IList<string> after, string us, string host)
        {
            before = before ?? new List<string>(); after = after ?? new List<string>();
            var came = after.Where(n => n != us && !before.Contains(n)).ToList();
            var went = before.Where(n => n != us && !after.Contains(n)).ToList();
            if (before.Count == 0 || !before.Contains(us))   // we just got in
                return after.Count <= 1 ? null
                     : host != null && host != us ? $"Co-op: you're in {host}'s game" + (after.Count > 2 ? $" with {Names(after.Where(n => n != us && n != host).ToList())}" : "")
                     : $"Co-op: {Names(after.Where(n => n != us).ToList())} {(after.Count > 2 ? "are" : "is")} here";
            var parts = new List<string>();
            if (came.Count > 0) parts.Add($"{Names(came)} joined");
            if (went.Count > 0) parts.Add($"{Names(went)} left");
            return parts.Count == 0 ? null : "Co-op: " + string.Join(", ", parts);
        }

        static string Names(IList<string> names) =>
            names.Count == 0 ? "" : names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[names.Count - 1];

        /// <summary>Why the link dropped, in words a player can act on. havePassword: ours isn't empty (an empty one
        /// is the real problem behind "wrong password"). Which side is older and what happened to the host are said
        /// too (wording after Erekle2909's fork's ConnectHelp). Each line stays under 160 characters (subtitles cut).</summary>
        public static string Disconnect(string reason, bool havePassword = true)
        {
            string r = reason ?? "";
            if (r.Contains("wrong password"))
                return havePassword ? "Co-op: the game refused you: wrong password (capitals count). Check the join code (F10 twice / Join)."
                                    : "Co-op: you have no room password. Ask the host for their join code, then F10 twice / Join.";
            if (r.Contains("version mismatch"))
            {
                var v = System.Text.RegularExpressions.Regex.Match(r, @"server (\d+), you (\d+)");
                if (v.Success && int.Parse(v.Groups[2].Value) < int.Parse(v.Groups[1].Value))
                    return "Co-op: your co-op version is older than the host's. Update the mod (F10 menu / Update), then join again.";
                if (v.Success) return "Co-op: the host's co-op version is older than yours. Ask them to update, then join again.";
                return "Co-op: the host has a different version of the mod. Both of you need the same one.";
            }
            if (r.Contains("server full")) return "Co-op: that game is full (4 players). Join again once someone leaves.";
            if (r.Contains("not answering")) return $"Co-op: lost the host for {ServerLink.TimeoutMs / 1000} s (their game closed or crashed, or the connection dropped). Reconnecting...";
            if (r.Contains("forgot us")) return "Co-op: the host's co-op server restarted (they loaded a save or reloaded mods). Joining it again...";
            return "Co-op: disconnected (" + r + ")";
        }

        /// <summary>The status key's line: how many are here and where the menu is. Details go to the log.</summary>
        public static string Status(bool connected, int players, string connecting, string statusKey, bool twiceOpensMenu, string extra)
        {
            string s = !connected ? $"Co-op: not connected yet{(string.IsNullOrEmpty(connecting) ? "" : " (" + connecting + ")")}"
                     : players <= 1 ? "Co-op: nobody else is here yet"
                     : $"Co-op: {players} players here";
            if (twiceOpensMenu) s += $" - {statusKey} again opens the co-op menu";
            return string.IsNullOrEmpty(extra) ? s : s + ". " + extra;
        }

        /// <summary>The keys a player needs, one per line, for the menu's help row. null keys are left out.</summary>
        public static string KeysHelp(string menu, string chat, string revive, string teleport, string reload)
        {
            var sb = new StringBuilder();
            void Line(string key, string what) { if (!string.IsNullOrEmpty(key) && key != "None") sb.Append(key).Append(": ").Append(what).Append('\n'); }
            Line(menu, "the co-op menu (twice), who's here (once)");
            Line(chat, "chat to everyone");
            Line(revive, "revive a partner who's down, next to them");
            Line(teleport, "go to your partner (while down: watch them)");
            sb.Append("Y / N: answer a question on screen\n");
            Line(reload, "reload the mod");
            return sb.ToString().TrimEnd('\n');
        }
    }

    // The co-op menu's tabs and which one each kind of row goes in.
    public static class CoopMenu
    {
        public const string Players = "Players", Join = "Join", More = "More";
        public const string Settings = "Settings";   // the everyday RDR2Coop.ini settings (src/Mod/SettingsTab.cs, from upstream 0.9.0-beta.8.13)
        public const string Help = "Help";       // how-tos and fixes, what fits the moment first (src/Net/HelpBook.cs)
        public static readonly string[] Tabs = { Players, Join, Settings, Help, More };

        public enum Row { Party, HostHere, ByCode, Update, Server, Extra }

        /// <summary>The tab a row is listed under. extraSection: a feature row's own (MenuExtra.Section).</summary>
        public static string TabOf(Row row, string extraSection = null)
        {
            switch (row)
            {
                case Row.Party: return Players;
                case Row.HostHere: case Row.ByCode: case Row.Server: return Join;
                case Row.Update: return More;
                default: return extraSection == More ? More : extraSection == Join ? Join : extraSection == Settings ? Settings : extraSection == Help ? Help : Players;
            }
        }

        /// <summary>The host's switch for taking friends into story missions (the mission party).</summary>
        public static string PartyLabel(bool on) => on ? "Friends join your missions: On" : "Friends join your missions: Off";

        public const string PartyHelp = "On: when you start a story mission, your friends come with you. While you're in a cutscene their " +
            "screen waits, then they're put next to you. A friend far away is asked first (Y goes now, N stays). " +
            "Off: everyone plays on their own. Enter switches it.";
    }
}
