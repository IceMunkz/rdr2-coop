using System;
using RDR2Coop.Net;

// A guest's rejoin while their own story was being put back crashed the script in CREATE_PED (4 Dec logs).
static class WorldGateTests
{
    public static void Run(Action<bool, string> check)
    {
        var g = new WorldGate();
        check(g.Open && g.Update(0, false) == 0, "open from the start: a normal session spawns at once");
        check(g.Update(100, true) == -1 && !g.Open, "a story swap or loading screen closes it");
        check(g.Update(5000, true) == 0 && !g.Open, "stays closed the whole restore (20 s in the crash log)");
        check(g.Update(5100, false) == 0 && !g.Open, "the restore just ended: the rebuilt world settles first");
        check(g.Update(5100 + WorldGate.SettleMs - 1, false) == 0 && !g.Open, "still settling just before SettleMs");
        check(g.Update(6000, true) == 0 && !g.Open, "busy again while settling (a second swap: the host's story after ours)");
        check(g.Update(6100, false) == 0 && !g.Open, "settling starts over after the second swap");
        check(g.Update(6100 + WorldGate.SettleMs, false) == 1 && g.Open, "opens after SettleMs free");
        check(g.Update(9000, false) == 0 && g.Open && g.Closings == 1, "one closing for one busy stretch");
        g.Update(9100, true); g.Update(9200, false); g.Update(9200 + WorldGate.SettleMs, false);
        check(g.Open && g.Closings == 2, "every new busy stretch counts");
    }
}
