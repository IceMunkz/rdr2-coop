// How wide the game draws a line of text, guessed, so the co-op menu, the party list, the status line and the
// message box can wrap, cut and right-align their text. The mod uses no text-measuring native (none is proven in
// RDR2's script API), so every width here is an estimate: per character, narrow letters (i, l, t, punctuation)
// count less and wide ones (m, w, capitals) more, on top of the widths the menu used before (about 22 px a
// character at scale 1 in the game's body font on the 1280x720 grid, 19 in its title font, a quarter more in the
// plain font that GameFont=False falls back to). Unverified by eye: a box sized from it can be a little wide or tight.
// Pure: the tests run it.
using System;
using System.Collections.Generic;
using System.Text;

namespace RDR2Coop.Net
{
    /// <summary>Which of the mod's fonts a text is drawn in (Plain: the game's default font, GameFont=False).</summary>
    public enum UiFont { Body, Title, Plain }

    public static class TextFit
    {
        public const string Ellipsis = "...";

        /// <summary>Pixels per average character at scale 1 on the 1280x720 grid.</summary>
        public static float Em(UiFont font) => font == UiFont.Title ? 19f : font == UiFont.Plain ? 27.5f : 22f;

        /// <summary>A character's width against the average one.</summary>
        public static float Weight(char c, UiFont font = UiFont.Body)
        {
            if (c == ' ') return 0.55f;
            if ("il.,:;'|!`".IndexOf(c) >= 0) return 0.45f;
            if ("fjrtI()[]{}1-\"/".IndexOf(c) >= 0) return 0.65f;
            if ("mwMW%@".IndexOf(c) >= 0) return 1.55f;
            if (c >= 'A' && c <= 'Z') return font == UiFont.Title ? 1.0f : 1.25f;   // the title font is all capitals anyway
            if (c >= '0' && c <= '9') return 1.05f;
            if (c >= 'a' && c <= 'z') return 1.0f;
            return 1.0f;
        }

        /// <summary>Estimated width in grid pixels.</summary>
        public static float Width(string text, float scale, UiFont font = UiFont.Body)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            float w = 0f;
            foreach (char c in text) w += Weight(c, font);
            return w * Em(font) * scale;
        }

        /// <summary>The text whole if it fits maxPx, else cut with "..." (at a space when that keeps most of it).</summary>
        public static string Fit(string text, float maxPx, float scale, UiFont font = UiFont.Body)
        {
            text = text ?? "";
            if (Width(text, scale, font) <= maxPx) return text;
            float room = maxPx - Width(Ellipsis, scale, font);
            if (room <= 0f) return "";
            int n = 0;
            float w = 0f, unit = Em(font) * scale;
            while (n < text.Length && w + Weight(text[n], font) * unit <= room) { w += Weight(text[n], font) * unit; n++; }
            int space = text.LastIndexOf(' ', Math.Max(0, n - 1), n);
            if (space > 0 && space >= n * 0.6) n = space;
            return text.Substring(0, n).TrimEnd(' ', ',', '.', ':', ';', '-') + Ellipsis;
        }

        /// <summary>Lines of at most maxPx, cut at spaces; "\n" starts a new line; a word too long for a line is split.</summary>
        public static List<string> Wrap(string text, float maxPx, float scale, UiFont font = UiFont.Body)
        {
            var lines = new List<string>();
            foreach (var para in (text ?? "").Replace("\r", "").Split('\n'))
            {
                var line = new StringBuilder();
                foreach (var w in para.Split(' '))
                {
                    string word = w;
                    string joined = line.Length == 0 ? word : line + " " + word;
                    if (Width(joined, scale, font) <= maxPx) { line.Clear().Append(joined); continue; }
                    if (line.Length > 0) { lines.Add(line.ToString()); line.Clear(); }
                    while (Width(word, scale, font) > maxPx && word.Length > 1)   // longer than a whole line: split it
                    {
                        int k = 1;
                        while (k < word.Length && Width(word.Substring(0, k + 1), scale, font) <= maxPx) k++;
                        lines.Add(word.Substring(0, k));
                        word = word.Substring(k);
                    }
                    line.Append(word);
                }
                lines.Add(line.ToString());
            }
            return lines;
        }

        /// <summary>Lines of at most width characters, cut at spaces (the older rule some panels use); long words split.</summary>
        public static List<string> WrapChars(string text, int width)
        {
            width = Math.Max(1, width);
            var lines = new List<string>();
            foreach (var para in (text ?? "").Replace("\r", "").Split('\n'))
            {
                var line = new StringBuilder();
                foreach (var w in para.Split(' '))
                {
                    string word = w;
                    if (line.Length > 0 && line.Length + 1 + word.Length > width) { lines.Add(line.ToString()); line.Clear(); }
                    while (word.Length > width)
                    {
                        if (line.Length > 0) { lines.Add(line.ToString()); line.Clear(); }
                        lines.Add(word.Substring(0, width));
                        word = word.Substring(width);
                    }
                    if (line.Length > 0) line.Append(' ');
                    line.Append(word);
                }
                lines.Add(line.ToString());
            }
            return lines;
        }

        /// <summary>Where text starts so that it ends at right.</summary>
        public static float RightX(string text, float right, float scale, UiFont font = UiFont.Body) => right - Width(text, scale, font);
    }
}
