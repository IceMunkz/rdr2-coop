// F10 > Settings (src/Mod/SettingsTab.cs, from upstream 0.9.0-beta.8.13): the parts that need no game. How a row
// reads its value from RDR2Coop.ini (the way the mod itself reads it), the three-way slow motion row, and cleaning
// a typed name so it can't break the file.
using System;
using System.Text;

namespace RDR2Coop.Net
{
    public static class SettingsRows
    {
        /// <summary>Read the way the mod reads it: empty = the default; a default-on setting is off only for "No...",
        /// a default-off one is on only for "Yes...".</summary>
        public static bool IsOn(string value, bool fallback)
        {
            string v = (value ?? "").Trim();
            if (v.Length == 0) return fallback;
            return fallback ? !v.StartsWith("n", StringComparison.OrdinalIgnoreCase) : v.StartsWith("y", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>[Gameplay] SlowMotion's row: Shared, then Own, then Off, then Shared again.</summary>
        public static SlowMoMode Next(SlowMoMode mode) =>
            mode == SlowMoMode.Shared ? SlowMoMode.Own : mode == SlowMoMode.Own ? SlowMoMode.Off : SlowMoMode.Shared;

        /// <summary>One line, trimmed, no ini-breaking characters, at most max characters.</summary>
        public static string Clean(string v, int max)
        {
            var s = new StringBuilder();
            foreach (char c in v ?? "") if (c >= ' ' && c != '\u007f') s.Append(c);
            string r = s.ToString().Trim();
            return r.Length > max ? r.Substring(0, max).Trim() : r;
        }
    }
}
