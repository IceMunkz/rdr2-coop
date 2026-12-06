using System;
using System.Collections.Generic;
using System.Linq;
using RDR2Coop.Net;

// Which copies get their full update each frame (src/Net/FrameBudget.cs, used by MirrorWorld).
static class FrameBudgetTests
{
    static BudgetItem Item(int id, float distance, bool urgent = false) =>
        new BudgetItem { Id = (ushort)id, Distance = distance, Urgent = urgent };

    // Runs frames; returns, per id, the frames it got its full update, and the full updates per frame.
    static (Dictionary<ushort, List<int>> when, List<int> perFrame) Simulate(FrameBudget b, Func<int, List<BudgetItem>> itemsAt, int frames, bool active = true)
    {
        var when = new Dictionary<ushort, List<int>>();
        var perFrame = new List<int>();
        for (int f = 0; f < frames; f++)
        {
            var items = itemsAt(f);
            b.Plan(items, active);
            int n = 0;
            foreach (var it in items)
            {
                if (!b.Full(it.Id)) continue;
                n++;
                if (!when.TryGetValue(it.Id, out var l)) when[it.Id] = l = new List<int>();
                l.Add(f);
            }
            perFrame.Add(n);
        }
        return (when, perFrame);
    }

    // The longest gap between two full updates of any id (from frame 0, and up to the last frame).
    static int LongestGap(Dictionary<ushort, List<int>> when, IEnumerable<ushort> ids, int frames)
    {
        int worst = 0;
        foreach (var id in ids)
        {
            if (!when.TryGetValue(id, out var l)) return int.MaxValue;
            int prev = -1;
            foreach (int f in l) { worst = Math.Max(worst, f - prev); prev = f; }
            worst = Math.Max(worst, frames - prev);
        }
        return worst;
    }

    public static void Run(Action<bool, string> check)
    {
        // Tiers.
        check(FrameBudget.EveryFor(Item(1, 10)) == 1, "near: every frame");
        check(FrameBudget.EveryFor(Item(1, 70)) == FrameBudget.MidEvery, "50-100 m: every 2nd frame");
        check(FrameBudget.EveryFor(Item(1, 300)) == FrameBudget.FarEvery, "beyond: every 4th frame");
        check(FrameBudget.EveryFor(Item(1, 300, urgent: true)) == 1, "far but in a fight (or a mission's): every frame");
        check(FrameBudget.CapFor(10) == FrameBudget.Cap && FrameBudget.CapFor(1000) == 125, "the cap rises only when MaxWait needs it");

        // Near ones always, and urgent far ones.
        {
            var b = new FrameBudget();
            var items = Enumerable.Range(1, 20).Select(i => Item(i, i * 2f)).Concat(new[] { Item(500, 400, urgent: true) }).ToList();
            var r = Simulate(b, f => items, 30);
            check(items.All(it => r.when[it.Id].Count == 30), "near and urgent copies: a full update every frame");
        }

        // Far ones rotated, spread over the frames by id.
        {
            var b = new FrameBudget();
            var far = Enumerable.Range(1, 40).Select(i => Item(i, 250)).ToList();
            var r = Simulate(b, f => far, 41);
            check(r.perFrame[0] == 40, "new copies: all get their first update at once while under the cap");
            var steady = r.perFrame.Skip(5).ToList();
            check(steady.All(n => n == 10), $"40 far copies: 10 a frame, spread (got {string.Join(",", steady)})");
            check(far.All(it => r.when[it.Id].Skip(2).Zip(r.when[it.Id].Skip(3), (a, c) => c - a).All(d => d == FrameBudget.FarEvery)), "each far copy exactly every 4th frame");
            var mid = Enumerable.Range(1, 30).Select(i => Item(i, 75)).ToList();
            var r2 = Simulate(new FrameBudget(), f => mid, 21);
            check(r2.perFrame.Skip(4).All(n => n == 15), "50-100 m: half of them a frame");
        }

        // Every copy within MaxWait frames, whatever the mix, and the cap held.
        {
            var rng = new Random(7);
            foreach (int count in new[] { 30, 192, 400 })
            {
                var b = new FrameBudget();
                var dist = Enumerable.Range(0, count).Select(i => (float)rng.NextDouble() * 420f).ToArray();
                var r = Simulate(b, f =>
                {
                    // Copies walk about; a few start or stop fighting.
                    var list = new List<BudgetItem>();
                    for (int i = 0; i < count; i++)
                    {
                        dist[i] = Math.Max(0f, Math.Min(420f, dist[i] + (float)(rng.NextDouble() * 6 - 3)));
                        list.Add(Item(i + 1, dist[i], urgent: (i + f / 50) % 9 == 0));
                    }
                    return list;
                }, 600);
                var ids = Enumerable.Range(1, count).Select(i => (ushort)i).ToList();
                int gap = LongestGap(r.when, ids, 600);
                check(gap <= FrameBudget.MaxWait, $"{count} copies at mixed distances: none waits more than {FrameBudget.MaxWait} frames (longest {gap})");
                int most = r.perFrame.Max();
                check(most <= FrameBudget.CapFor(count), $"{count} copies: at most {FrameBudget.CapFor(count)} full updates a frame (most {most})");
            }
        }

        // The cap, with too many near ones: rotated fairly, nobody past MaxWait.
        {
            foreach (int count in new[] { 120, 192, 600 })
            {
                var b = new FrameBudget();
                var near = Enumerable.Range(1, count).Select(i => Item(i, 20)).ToList();
                var r = Simulate(b, f => near, 200);
                int cap = FrameBudget.CapFor(count);
                check(r.perFrame.All(n => n <= cap), $"{count} near copies: never more than {cap} a frame (most {r.perFrame.Max()})");
                check(r.perFrame.Skip(10).All(n => n == cap), $"{count} near copies: the cap is used in full");
                int gap = LongestGap(r.when, near.Select(i => i.Id), 200);
                check(gap <= FrameBudget.MaxWait, $"{count} near copies: none waits more than {FrameBudget.MaxWait} frames (longest {gap})");
            }
            // Near ones before far ones of the same wait, when short.
            var b2 = new FrameBudget();
            var mixed = Enumerable.Range(1, 60).Select(i => Item(i, i * 0.5f)).Concat(Enumerable.Range(61, 60).Select(i => Item(i, 300))).ToList();
            b2.Plan(mixed, true);
            check(Enumerable.Range(1, 48).All(i => b2.Full((ushort)i)) && Enumerable.Range(61, 60).All(i => !b2.Full((ushort)i)),
                  "short on the first frame: the nearest new copies first");
        }

        // Off, or a story scene: everything every frame, beyond the cap.
        {
            var b = new FrameBudget();
            var many = Enumerable.Range(1, 192).Select(i => Item(i, 300)).ToList();
            var r = Simulate(b, f => many, 10, active: false);
            check(r.perFrame.All(n => n == 192), "inactive: every copy every frame");
            b.Plan(many, true);
            check(many.Count(it => b.Full(it.Id)) < 192, "active again: rotated from the next frame");
        }

        // Stats for the once-a-minute log line; copies that went are forgotten.
        {
            var b = new FrameBudget();
            var items = Enumerable.Range(1, 8).Select(i => Item(i, 300)).ToList();
            for (int f = 0; f < 8; f++) b.Plan(items, true);
            check(b.Frames == 8 && b.Items == 8 && b.Updates > 0 && b.Average < 8, $"stats: {b.Frames} frames, {b.Average:0.0} a frame");
            b.Report();
            check(b.Frames == 0 && b.Updates == 0 && b.MostInOneFrame == 0, "stats reset by Report");
            for (int f = 0; f < 5; f++) b.Plan(new List<BudgetItem>(), true);
            b.Plan(items, true);
            check(items.All(it => b.Full(it.Id)), "a copy seen again after a while: updated at once");
        }
    }
}
