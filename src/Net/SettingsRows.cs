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

        /// <summary>A row "Label: value" as the Settings tab draws it: the name left, the value right. False when the row
        /// has no value part.</summary>
        public static bool SplitValue(string row, out string label, out string value)
        {
            label = row ?? ""; value = "";
            int at = label.LastIndexOf(": ", StringComparison.Ordinal);
            if (at <= 0 || at + 2 >= label.Length) return false;
            value = label.Substring(at + 2).Trim();
            label = label.Substring(0, at).Trim();
            return value.Length > 0 && label.Length > 0;
        }

        /// <summary>A value that means "not on" (drawn quieter).</summary>
        public static bool ValueIsOff(string value)
        {
            string v = (value ?? "").Trim();
            return v.Equals("Off", StringComparison.OrdinalIgnoreCase) || v.Equals("No", StringComparison.OrdinalIgnoreCase) || v == "(none)";
        }

        const string NowPrefix = "Now: ", FilePrefix = "In RDR2Coop.ini: ", CountsPrefix = "A change counts ";

        /// <summary>A setting's details panel: what it does, then what it is now and its default, where it sits in
        /// RDR2Coop.ini, and when a change counts.</summary>
        public static string Describe(string help, string section, string key, string now, string fallback, bool nextGame)
        {
            var sb = new StringBuilder((help ?? "").Trim());
            sb.Append("\n\n").Append(NowPrefix).Append(now);
            if (!string.IsNullOrEmpty(fallback)) sb.Append(" (default ").Append(fallback).Append(')');
            sb.Append('\n').Append(nextGame ? CountsPrefix + "when you next host or join." : CountsPrefix + "at once.");
            if (!string.IsNullOrEmpty(section) && !string.IsNullOrEmpty(key)) sb.Append('\n').Append(FilePrefix).Append('[').Append(section).Append("] ").Append(key);
            return sb.ToString();
        }

        /// <summary>A details line Describe added (drawn quieter than the explanation).</summary>
        public static bool IsFootnote(string line) => line != null && (line.StartsWith(NowPrefix, StringComparison.Ordinal) || line.StartsWith(FilePrefix, StringComparison.Ordinal)
                                                         || line.StartsWith(CountsPrefix, StringComparison.Ordinal));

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
