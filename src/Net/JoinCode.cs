// A host's join code: address:port/password, one line a friend can paste or type (community build, from the story
// track's co-op menu, branch coop-seamless). Pure, so the tests run it without the game.
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace RDR2Coop.Net
{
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
}
