// Fewer game calls a frame for the copies of another game's people (MirrorWorld, and the bubble mirrors, which are
// MirrorWorlds too). RedM's lesson: replication shouldn't cost script natives; and OneSync sends far entities less
// often than near ones. Several crashes were too many native calls in one frame (Erekle2909's beta.25-27 fixes,
// zzyrrup's host crashes), and a guest's copies made about a dozen calls each, every frame, up to 192 of them.
// Now a copy's steering and acting-out (its "full update") runs every frame only for near copies (under 50 m) and for
// any in a fight, on the owner's map (a mission's), protected (a mission ally) or the owner's horse; from 50 to 100 m
// every 2nd frame, beyond every 4th, each far copy on its own frame (by id) so they spread out. At most Cap full
// updates a frame (more only when there are so many copies that Cap would make one wait longer than MaxWait), and
// no copy waits more than MaxWait frames. A copy skipped this frame keeps doing its last task (the walk to a point,
// the scenario): tasks run on by themselves. Its hits are still read every frame (MirrorWorld.Tick).
// [Gameplay] FrameBudget=No: every copy every frame, as before. Pure: MirrorWorld asks Full(id) after Plan.
using System;
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public struct BudgetItem
    {
        public ushort Id;
        public float Distance;   // from our player, metres
        public bool Urgent;      // in a fight, a mission's, the owner's horse: every frame, like a near one
    }

    public sealed class FrameBudget
    {
        public const float NearRange = 50f, MidRange = 100f;
        public const int MidEvery = 2, FarEvery = 4;
        /// <summary>Full updates a frame at most (unless MaxWait needs more: CapFor).</summary>
        public const int Cap = 48;
        /// <summary>No copy goes longer than this many frames without its full update.</summary>
        public const int MaxWait = 8;

        struct Due
        {
            public ushort Id;
            public long Wait;
            public bool Near;
            public float Distance;
        }

        readonly Dictionary<ushort, long> _last = new Dictionary<ushort, long>();   // frame of each copy's last full update
        readonly HashSet<ushort> _full = new HashSet<ushort>();
        readonly List<Due> _due = new List<Due>();
        long _frame;

        /// <summary>Frames planned, full updates given, and the most in one frame, since the last Report.</summary>
        public int Frames { get; private set; }
        public long Updates { get; private set; }
        public int MostInOneFrame { get; private set; }
        /// <summary>Copies in the last plan.</summary>
        public int Items { get; private set; }

        /// <summary>Every how many frames a copy gets its full update when nothing is short.</summary>
        public static int EveryFor(BudgetItem i) =>
            i.Urgent || i.Distance < NearRange ? 1 : i.Distance < MidRange ? MidEvery : FarEvery;

        /// <summary>The cap for this many copies: Cap, or more if Cap would make some wait longer than MaxWait.</summary>
        public static int CapFor(int count) => Math.Max(Cap, (count + MaxWait - 1) / MaxWait);

        /// <summary>Plans one frame. active false (switched off, a story scene, a fade): every copy gets its full update.</summary>
        public void Plan(IList<BudgetItem> items, bool active)
        {
            _frame++;
            _full.Clear();
            _due.Clear();
            int forced = 0;
            foreach (var it in items)
            {
                // A new copy: due now, but counted as waiting one frame, so a whole town arriving at once is spread
                // over the next frames by the cap instead of all coming due together MaxWait frames later.
                bool fresh = !_last.TryGetValue(it.Id, out long last);
                if (fresh) _last[it.Id] = last = _frame - 1;
                long wait = _frame - last;
                int every = EveryFor(it);
                bool must = wait >= MaxWait;
                // Its own frame of the every (by id, so far copies spread out), or it missed that frame (the cap).
                bool due = !active || fresh || must || every == 1 || wait > every || (_frame + it.Id) % every == 0;
                if (!due) continue;
                if (must) forced++;
                _due.Add(new Due { Id = it.Id, Wait = wait, Near = every == 1, Distance = it.Distance });
            }
            int take = _due.Count;
            if (active && take > CapFor(items.Count))
            {
                // Short: the longest waiting first (so nobody waits past MaxWait), then near ones, then the nearest.
                _due.Sort((a, b) => a.Wait != b.Wait ? b.Wait.CompareTo(a.Wait)
                                  : a.Near != b.Near ? (a.Near ? -1 : 1)
                                  : a.Distance.CompareTo(b.Distance));
                take = Math.Max(CapFor(items.Count), forced);   // MaxWait wins over the cap
            }
            for (int i = 0; i < take; i++)
            {
                _full.Add(_due[i].Id);
                _last[_due[i].Id] = _frame;
            }
            // Copies that went: forgotten (now and then, not every frame).
            if (_last.Count > items.Count * 2 + 64)
            {
                var keep = new HashSet<ushort>();
                foreach (var it in items) keep.Add(it.Id);
                var gone = new List<ushort>();
                foreach (var id in _last.Keys) if (!keep.Contains(id)) gone.Add(id);
                foreach (var id in gone) _last.Remove(id);
            }
            Items = items.Count;
            Frames++;
            Updates += _full.Count;
            if (_full.Count > MostInOneFrame) MostInOneFrame = _full.Count;
        }

        /// <summary>Whether this copy gets its full update this frame (one Plan ago).</summary>
        public bool Full(ushort id) => _full.Contains(id);

        /// <summary>Full updates a frame on average since the last Report.</summary>
        public double Average => Frames == 0 ? 0 : (double)Updates / Frames;

        public void Report()
        {
            Frames = 0;
            Updates = 0;
            MostInOneFrame = 0;
        }

        /// <summary>A copy no longer shown: its next one starts fresh.</summary>
        public void Clear()
        {
            _last.Clear();
            _full.Clear();
        }
    }
}
