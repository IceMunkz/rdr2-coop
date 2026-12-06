using System;
using System.Collections.Generic;
using System.Linq;
using RDR2Coop.Net;

// The population grid (src/Net/PopulationGrid.cs): one owner per 160 m square, the same on every game.
static class PopulationGridTests
{
    static Vec3 P(float x, float y) => new Vec3(x, y, 50f);

    static Dictionary<byte, Vec3> Players(params (byte id, Vec3 at)[] ps) => ps.ToDictionary(p => p.id, p => p.at);

    public static void Run(Action<bool, string> check)
    {
        const byte host = 1, a = 2, b = 3;
        float s = PopulationGrid.CellSize;

        // Squares.
        check(PopulationGrid.CellOf(P(10, 10)).Equals(new GridCell(0, 0)), "a point in the first square");
        check(PopulationGrid.CellOf(P(-1, -1)).Equals(new GridCell(-1, -1)), "just below zero is the square before (floor, not truncation)");
        check(PopulationGrid.CellOf(P(s, 2 * s + 1)).Equals(new GridCell(1, 2)), "an edge belongs to the square it starts");
        check(PopulationGrid.CellOf(P(-5000.5f, 1234f)).Equals(new GridCell((int)Math.Floor(-5000.5f / s), (int)Math.Floor(1234f / s))), "far out on the map");
        var c = PopulationGrid.Centre(new GridCell(2, -3), 77f);
        check(c.X == 2.5f * s && c.Y == -2.5f * s && c.Z == 77f, "a square's middle, at the height given");
        check(PopulationGrid.Distance(new GridCell(0, 0), P(80, 80)) == 0f, "inside: 0 m");
        check(Math.Abs(PopulationGrid.Distance(new GridCell(0, 0), P(s + 30, 50)) - 30f) < 0.01f, "beside: the gap to the side");
        check(Math.Abs(PopulationGrid.Distance(new GridCell(0, 0), P(-30, -40)) - 50f) < 0.01f, "off a corner: the gap to the corner");
        var near = PopulationGrid.Near(P(80, 80), PopulationGrid.BlockRange).ToList();
        check(near.Contains(new GridCell(0, 0)) && near.Contains(new GridCell(1, 1)) && near.Contains(new GridCell(-1, -1)), "squares round a player");
        check(near.All(n => PopulationGrid.Distance(n, P(80, 80)) <= PopulationGrid.BlockRange) && !near.Contains(new GridCell(3, 0)), "only squares within range");
        check(near.Distinct().Count() == near.Count, "each square once");
        check(PopulationGrid.VolumeRadius >= s * 0.7071f && PopulationGrid.VolumeRadius <= 120f, "the volume covers a whole square and is no bigger than the circles' 120 m volume");

        // Owner of a square.
        var cell = new GridCell(0, 0);
        check(PopulationGrid.Owner(cell, Players((a, P(80, 80))), host, 0) == a, "alone: ours");
        check(PopulationGrid.Owner(cell, new Dictionary<byte, Vec3>(), host, 0) == 0, "nobody: no owner");
        check(PopulationGrid.Owner(cell, Players((a, P(80, 80)), (host, P(100, 100))), host, 0) == host, "two in the same square: the host");
        check(PopulationGrid.Owner(cell, Players((b, P(10, 10)), (a, P(150, 150))), host, 0) == a, "two in the same square, no host: the lower id");
        check(PopulationGrid.Owner(cell, Players((host, P(400, 80)), (a, P(80, 80))), host, 0) == a, "the one standing in it beats the host further off");
        check(PopulationGrid.Owner(cell, Players((host, P(s + 100, 80)), (a, P(-50, 80))), host, 0) == a, "outside: the nearer one");

        // Hysteresis: the current owner counts Margin nearer.
        var two = Players((host, P(s + 50, 80)), (a, P(-70, 80)));   // host 50 m off, a 70 m off
        check(PopulationGrid.Owner(cell, two, host, 0) == host, "fresh: the nearer");
        check(PopulationGrid.Owner(cell, two, host, a) == a, "a keeps it while only 20 m further");
        check(PopulationGrid.Owner(cell, Players((host, P(s + 20, 80)), (a, P(-70, 80))), host, a) == host, "a loses it once more than the margin further");
        check(PopulationGrid.Owner(cell, Players((host, P(s + 30, 80)), (a, P(80, 80))), host, host) == host, "the host stepping out of a's square keeps it for the margin");
        check(PopulationGrid.Owner(cell, Players((host, P(s + 50, 80)), (a, P(80, 80))), host, host) == a, "and loses it past the margin");
        check(PopulationGrid.Owner(cell, Players((host, P(80, 80)), (a, P(80, 80))), host, a) == host, "the host in the same square takes it from a (a tie at 0 m)");
        check(PopulationGrid.Owner(cell, Players((b, P(80, 80))), host, a) == b, "a current owner that's gone: someone else");

        // A walk out of the square, jittering 8 m back and forth, with the host 20 m off its other side: the square
        // goes to the host once, and doesn't flip back and forth.
        var g = new PopulationGrid();
        var changes = new List<GridChange>();
        int flips = 0, logged = 0;
        byte last = 0;
        for (int i = 0; i < 80; i++)
        {
            float x = s - 60 + i * 2f - (i % 2 == 1 ? 8f : 0f);   // from 60 m inside to 98 m out
            var ps = Players((host, P(-20, 80)), (a, P(x, 80)));
            changes.Clear();
            g.Update(a, ps, host, changes);
            logged += changes.Count(ch => ch.Cell.Equals(cell));
            byte o = g.OwnerOf(cell);
            if (last != 0 && o != last) flips++;
            last = o;
        }
        check(flips == 1 && last == host && logged == 1, "jitter at the edge: the square changes hands once (" + flips + ")");

        // Two games with the same data agree on every square (the point of the rule).
        var three = Players((host, P(0, 0)), (a, P(250, 40)), (b, P(120, -200)));
        var gh = new PopulationGrid(); var ga = new PopulationGrid(); var gb = new PopulationGrid();
        gh.Update(host, three, host, null); ga.Update(a, three, host, null); gb.Update(b, three, host, null);
        bool agree = true;
        foreach (var n in PopulationGrid.Near(P(125, -80), 150f))
        {
            byte oh = gh.OwnerOf(n), oa = ga.OwnerOf(n), ob = gb.OwnerOf(n);
            var owners = new[] { oh, oa, ob }.Where(o => o != 0).Distinct().Count();
            if (owners > 1) agree = false;
        }
        check(agree, "three games, same positions: one owner per square");
        // Every square near anyone is owned by exactly one of them, so it's spawned by one game: each blocks what
        // the others own and the blocked sets never overlap one's own squares.
        var bh = gh.Blocked(host, three[host]); var ba = ga.Blocked(a, three[a]);
        check(bh.All(n => gh.OwnerOf(n) != host) && ba.All(n => ga.OwnerOf(n) != a), "we never block a square we own");
        check(!bh.Contains(PopulationGrid.CellOf(three[host])) && !ba.Contains(PopulationGrid.CellOf(three[a])), "players apart: our own square is ours");
        check(bh.Count > 0 && ba.Count > 0, "players 250 m apart: each blocks some squares on the other's side");
        check(bh.Count <= PopulationGrid.MaxBlocked, "never more than MaxBlocked volumes");
        check(bh.SequenceEqual(bh.OrderBy(n => PopulationGrid.Distance(n, three[host]))), "nearest first");

        // Alone: nothing blocked.
        var solo = new PopulationGrid();
        check(solo.Update(host, Players((host, P(0, 0))), host, null).Count == 0, "alone: no blocks");
        check(solo.Update(a, Players((host, P(0, 0))), host, null).Count == 0, "our own position missing: nothing (no grid)");

        // Someone linking: every square decided afresh, so two games with different histories agree.
        var g1 = new PopulationGrid(); var g2 = new PopulationGrid();
        g1.Update(host, Players((host, P(0, 0))), host, null);   // each owned everything round itself before
        g2.Update(a, Players((a, P(300, 0))), host, null);
        var met = Players((host, P(0, 0)), (a, P(300, 0)));
        var ch1 = new List<GridChange>();
        g1.Update(host, met, host, ch1); g2.Update(a, met, host, null);
        bool same = PopulationGrid.Near(P(150, 0), 150f).All(n => g1.OwnerOf(n) == 0 || g2.OwnerOf(n) == 0 || g1.OwnerOf(n) == g2.OwnerOf(n));
        check(same, "after linking both games agree, whatever each had before");
        check(ch1.Count > 0 && ch1.All(x => x.From == host && x.To == a), "the squares handed over are logged as changes");

        // Who has it on.
        var ann = new GridAnnounce();
        check(GridAnnounce.Text == "grid 160 40", "the notice says size and margin");
        check(ann.Everyone(new byte[0], 0), "alone: on");
        check(!ann.Everyone(new[] { a }, 0) && ann.Missing(new[] { a }, 0) == a, "nobody heard: off, and who's missing");
        ann.OnNotice(a, "grid 160 40", 1000);
        check(ann.Everyone(new[] { a }, 2000), "heard from everyone");
        check(!ann.Everyone(new[] { a, b }, 2000) && ann.Missing(new[] { a, b }, 2000) == b, "one still unheard (an official 0.9.1 game never sends it)");
        check(!ann.Everyone(new[] { a }, 1000 + GridAnnounce.FreshMs + 1), "not heard lately: off");
        ann.OnNotice(a, "grid 200 40", 3000);
        check(!ann.Everyone(new[] { a }, 3000), "other numbers: off");
        ann.OnNotice(a, " grid 160 40 ", 4000);
        check(ann.Everyone(new[] { a }, 4000), "spaces round it are fine");
        ann.OnNotice(b, "grid 160 40", 4000);
        ann.Everyone(new[] { a }, 4000);   // b left
        check(!ann.Everyone(new[] { a, b }, 4000), "a player who left is forgotten: their id given to someone new starts unheard");
        ann.OnNotice(a, null, 5000);
        check(!ann.Everyone(new[] { a }, 5000), "empty notice: off");
    }
}
