// The co-op menu's list as a window onto its rows (src/Mod/ServerBrowser.cs draws it): which rows show when there are
// more than fit, where the scroll bar's thumb goes, and Up/Down stepping that skips group headings. Pure: tested.
using System;
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public struct MenuWindow
    {
        public int First, Last;          // rows First..Last-1 show
        public bool Scrolls;             // more rows than fit: a scroll bar
        public float ThumbStart, ThumbSize;   // the scroll bar's thumb, as fractions of its track
        public int Shown => Last - First;
    }

    public static class MenuView
    {
        /// <summary>The rows to show: the chosen one kept near the middle, the window never past either end.</summary>
        public static MenuWindow Window(int count, int selected, int maxRows)
        {
            count = Math.Max(0, count);
            maxRows = Math.Max(1, maxRows);
            int at = Math.Max(0, Math.Min(selected, count - 1));
            int first = Math.Max(0, Math.Min(at - maxRows / 2, count - maxRows));
            int last = Math.Min(count, first + maxRows);
            var w = new MenuWindow { First = first, Last = last, Scrolls = count > maxRows };
            if (w.Scrolls) { w.ThumbStart = first / (float)count; w.ThumbSize = (last - first) / (float)count; }
            else w.ThumbSize = 1f;
            return w;
        }

        /// <summary>From row at, by rows (+1 down, -1 up), to the next one that can be picked, round the ends.
        /// at -1 (nothing chosen): the first (by +1) or last (by -1) that can. -1 when none can.</summary>
        public static int Step(IList<bool> pickable, int at, int by)
        {
            int n = pickable?.Count ?? 0;
            if (n == 0) return -1;
            int dir = by < 0 ? -1 : 1;
            int i = at < 0 || at >= n ? (dir > 0 ? -1 : n) : at;
            for (int k = 0; k < n; k++)
            {
                i = ((i + dir) % n + n) % n;
                if (pickable[i]) return i;
            }
            return -1;
        }
    }
}
