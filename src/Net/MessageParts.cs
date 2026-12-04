// The key hints at the end of a co-op line (the in-game UI overhaul, Dec 2026), split off so the message box can show
// them as key caps, the way the game shows its own prompts: "...in 8 s.   Y: go now" -> "...in 8 s." with [Y] go now;
// "...?   Y: yes   N: no" -> [Y] yes [N] no; "X offers you a rifle: Y accept / N decline" -> [Y] accept [N] decline.
// A line without a hint at its end stays whole. With Messages=Subtitles the line goes on the game's line as written.
// Pure: the tests run it.
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace RDR2Coop.Net
{
    public static class MessageParts
    {
        // A key as lines name it: a letter or digit, F1-F12, or a word key.
        const string Key = @"(?:[A-Z0-9]|F[1-9]|F1[0-2]|Enter|Esc|Space|Tab|Insert)";
        static readonly Regex Spaced = new Regex(@"^(" + Key + @"):\s+(\S.{0,23})$");                       // "Y: go now" (after 3 spaces)
        static readonly Regex Slashed = new Regex(@"^(.*\S)\s*:\s+(" + Key + @") ([a-z][a-z ]{0,15}?) / (" + Key + @") ([a-z][a-z ]{0,15})$");   // "...: Y accept / N decline"

        /// <summary>The line without its trailing key hints, and the hints (key, what). No hints: the line as it was.</summary>
        public static (string text, List<(string key, string what)> hints) Split(string line)
        {
            var hints = new List<(string, string)>();
            line = (line ?? "").TrimEnd();
            var parts = line.Split(new[] { "   " }, System.StringSplitOptions.None);
            if (parts.Length > 1)
            {
                int first = parts.Length;
                for (int i = parts.Length - 1; i >= 1; i--)
                {
                    var m = Spaced.Match(parts[i].Trim());
                    if (!m.Success) break;
                    first = i;
                }
                if (first < parts.Length && string.Join("   ", parts, 0, first).Trim().Length > 0)
                {
                    for (int i = first; i < parts.Length; i++) { var m = Spaced.Match(parts[i].Trim()); hints.Add((m.Groups[1].Value, m.Groups[2].Value.Trim())); }
                    return (string.Join("   ", parts, 0, first).TrimEnd(), hints);
                }
            }
            var s = Slashed.Match(line);
            if (s.Success)
            {
                hints.Add((s.Groups[2].Value, s.Groups[3].Value.Trim()));
                hints.Add((s.Groups[4].Value, s.Groups[5].Value.Trim()));
                return (s.Groups[1].Value, hints);
            }
            return (line, hints);
        }
    }
}
