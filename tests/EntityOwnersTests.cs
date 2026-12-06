using System;
using System.Collections.Generic;
using System.Linq;
using RDR2Coop.Net;

// Area loans' decisions (EntityOwners.cs, [Gameplay] LendFightingNpcs): who simulates which NPC of the shared area.
static class EntityOwnersTests
{
    const byte G = 2, H = 3;

    static LoanCandidate Npc(ushort id, float x, byte with = G, LoanReason why = LoanReason.Fight, bool eligible = true) =>
        new LoanCandidate { Id = id, Position = new Vec3(x, 0, 0), With = with, Why = with == 0 ? LoanReason.None : why, Eligible = eligible };

    static LoanGuest Guest(byte id, float x, bool ready = true) => new LoanGuest { Id = id, Position = new Vec3(x, 0, 0), Ready = ready };

    static readonly Vec3 Owner = new Vec3(100, 0, 0);

    static List<LoanStep> Round(EntityOwners t, long now, IEnumerable<LoanCandidate> c, IEnumerable<LoanGuest> g, bool quiet = false, Vec3? owner = null) =>
        t.Decide(c.ToList(), g.ToList(), owner ?? Owner, quiet, now);

    static int Count(List<LoanStep> s, LoanStepKind k) => s.Count(x => x.Kind == k);

    // Lends NPC `id` at x to guest G at 0, owner at 100: two rounds ClaimAfterMs apart, then the Taken. Returns the time after.
    static long LendOut(EntityOwners t, ushort id, float x, long now)
    {
        Round(t, now, new[] { Npc(id, x) }, new[] { Guest(G, 0) });
        now += EntityOwners.ClaimAfterMs;
        var s = Round(t, now, new[] { Npc(id, x) }, new[] { Guest(G, 0) });
        if (Count(s, LoanStepKind.Grant) != 1 || !t.Taken(id, G, now)) throw new Exception($"setup: {id} not lent");
        return now;
    }

    public static void Run(Action<bool, string> check)
    {
        // Who may claim an NPC.
        var g0 = Guest(G, 0);
        check(EntityOwners.Claims(Npc(1, 5), g0, Owner), "a fight 5 m from the guest, the owner 95 m off: claimed");
        check(!EntityOwners.Claims(Npc(1, 5), g0, new Vec3(14, 0, 0)), "the owner 9 m off (under twice the guest's 5 m + the gap): not claimed");
        check(!EntityOwners.Claims(Npc(1, 5), g0, new Vec3(19, 0, 0)) && EntityOwners.Claims(Npc(1, 5), g0, new Vec3(21, 0, 0)), "the owner needs the gap (5 + 10 m): 14 m no, 16 m yes");
        check(!EntityOwners.Claims(Npc(1, 20), g0, Owner), "a fight 20 m from the guest: too far");
        check(EntityOwners.Claims(Npc(1, 20, why: LoanReason.Rope), g0, Owner), "a rope reaches 20 m");
        check(!EntityOwners.Claims(Npc(1, 5, eligible: false), g0, Owner), "a mission's person, a rider, the host's horse: never");
        check(!EntityOwners.Claims(Npc(1, 5), Guest(G, 0, ready: false), Owner), "a guest in a cutscene or a fade: never");
        check(!EntityOwners.Claims(Npc(1, 5, with: H), g0, Owner) && !EntityOwners.Claims(Npc(1, 5, with: 0), g0, Owner), "only the guest it's busy with");

        // The claim waits ClaimAfterMs, then one grant a round.
        var t = new EntityOwners();
        var guests = new[] { Guest(G, 0) };
        check(Count(Round(t, 1000, new[] { Npc(1, 5), Npc(2, 6) }, guests), LoanStepKind.Grant) == 0, "one swing lends nothing");
        check(Count(Round(t, 1500, new[] { Npc(1, 5), Npc(2, 6) }, guests), LoanStepKind.Grant) == 0, "still within the wait");
        var s = Round(t, 2000, new[] { Npc(1, 5), Npc(2, 6) }, guests);
        check(Count(s, LoanStepKind.Grant) == 1 && s[0].Id == 1 && s[0].Guest == G && t.IsPending(1), "a fight that lasts: granted, one a round");
        s = Round(t, 2050, new[] { Npc(1, 5), Npc(2, 6) }, guests);
        check(Count(s, LoanStepKind.Grant) == 1 && s[0].Id == 2, "the next round the next one");
        check(Count(Round(t, 2100, new[] { Npc(1, 5), Npc(2, 6) }, guests), LoanStepKind.Grant) == 0, "a pending grant isn't offered twice");
        check(t.Taken(1, G, 2100) && t.IsOut(1) && t.HolderOf(1) == G, "taken: out to the guest");
        check(!t.Taken(2, H, 2100) && t.IsPending(2), "a Taken from someone else changes nothing");
        check(!t.Taken(9, G, 2100), "a Taken for something never offered: false (handed straight back)");

        // A fight that stops before the wait is over starts again.
        var w = new EntityOwners();
        Round(w, 0, new[] { Npc(1, 5) }, guests);
        Round(w, 500, new[] { Npc(1, 5, with: 0) }, guests);
        check(Count(Round(w, 1000, new[] { Npc(1, 5) }, guests), LoanStepKind.Grant) == 0, "a break in the fight restarts the wait");
        check(Count(Round(w, 2000, new[] { Npc(1, 5) }, guests), LoanStepKind.Grant) == 1, "... and then it goes");

        // Per guest and overall caps.
        var cap = new EntityOwners();
        var many = Enumerable.Range(1, 6).Select(i => Npc((ushort)i, 5)).ToList();
        long now = 0;
        for (int i = 0; i < 10; i++, now += EntityOwners.ClaimAfterMs)
            foreach (var st in Round(cap, now, many, guests).Where(x => x.Kind == LoanStepKind.Grant)) cap.Taken(st.Id, G, now);
        check(cap.CountFor(G) == EntityOwners.MaxPerGuest && cap.OutCount == EntityOwners.MaxPerGuest, "at most MaxPerGuest out to one guest");
        var two = new EntityOwners();
        var both = Enumerable.Range(1, 12).Select(i => Npc((ushort)i, i % 2 == 0 ? 5 : 205, with: i % 2 == 0 ? G : H)).ToList();
        var twoGuests = new[] { Guest(G, 0), Guest(H, 200) };
        now = 0;
        for (int i = 0; i < 20; i++, now += EntityOwners.ClaimAfterMs)
            foreach (var st in Round(two, now, both, twoGuests, owner: new Vec3(100, 100, 0)).Where(x => x.Kind == LoanStepKind.Grant)) two.Taken(st.Id, st.Guest, now);
        check(two.OutCount == EntityOwners.MaxOut && two.CountFor(G) == 4 && two.CountFor(H) == 4, "two guests: four each, eight in all");

        // Grants nobody answers: lapse, cooldown, and a game that never answers is left alone a while.
        var silent = new EntityOwners();
        Round(silent, 0, new[] { Npc(1, 5) }, guests);
        Round(silent, 1000, new[] { Npc(1, 5) }, guests);
        s = Round(silent, 1000 + EntityOwners.GrantTtlMs, new[] { Npc(1, 5), Npc(2, 5) }, guests);
        check(Count(s, LoanStepKind.Lapsed) == 1 && !silent.Knows(1) && !silent.BackedOff(G, 4000), "an unanswered grant lapses (the NPC stays ours)");
        s = Round(silent, 5000, new[] { Npc(1, 5), Npc(2, 5) }, guests);   // 2's claim started at 4000
        check(Count(s, LoanStepKind.Grant) == 1 && s[0].Id == 2 && silent.IsPending(2), "a lapsed NPC waits its cooldown; another goes");
        s = Round(silent, 5000 + EntityOwners.GrantTtlMs, new[] { Npc(1, 5), Npc(2, 5) }, guests);
        check(Count(s, LoanStepKind.Lapsed) == 1 && silent.BackedOff(G, 9000), "two unanswered grants: that game takes no loans (official 0.9.1, or the switch off)");
        long later = 5000 + EntityOwners.GrantTtlMs + EntityOwners.CooldownMs;
        Round(silent, later, new[] { Npc(3, 5) }, guests);
        check(Count(Round(silent, later + 1000, new[] { Npc(3, 5) }, guests), LoanStepKind.Grant) == 0, "nothing offered to it during the backoff");
        long after = 5000 + EntityOwners.GrantTtlMs + EntityOwners.SilentBackoffMs;
        Round(silent, after, new[] { Npc(3, 5) }, guests);
        check(Count(Round(silent, after + 1000, new[] { Npc(3, 5) }, guests), LoanStepKind.Grant) == 1, "after the backoff it's asked again");
        var answers = new EntityOwners();
        LendOut(answers, 1, 5, 0);
        check(answers.Returned(1, G, 2000) && !answers.Knows(1), "a guest that answered once ...");
        Round(answers, 3000, new[] { Npc(2, 5) }, guests); Round(answers, 4000, new[] { Npc(2, 5) }, guests);
        Round(answers, 4000 + EntityOwners.GrantTtlMs, new[] { Npc(4, 5) }, guests);
        Round(answers, 8000, new[] { Npc(3, 5) }, guests); Round(answers, 9000, new[] { Npc(3, 5) }, guests);
        Round(answers, 9000 + EntityOwners.GrantTtlMs, new[] { Npc(5, 5) }, guests);
        check(!answers.BackedOff(G, 13000), "... is never taken for an official game over lapsed grants");
        check(!answers.Returned(7, G, 13000) && !answers.Returned(3, H, 13000), "a Return for something not out to that guest: not ours to handle");

        // Out on loan: when it comes back.
        var o = new EntityOwners();
        long t0 = LendOut(o, 1, 5, 0);
        check(Count(Round(o, t0 + 100, new[] { Npc(1, 5) }, guests), LoanStepKind.Recall) == 0, "fighting on: kept");
        check(Count(Round(o, t0 + 200, new[] { Npc(1, 5) }, guests, owner: new Vec3(13, 0, 0)), LoanStepKind.Recall) == 0,
              "hysteresis: the owner 8 m off (too near to claim) doesn't take it back while it's still further than the guest");
        s = Round(o, t0 + 300, new[] { Npc(1, 5) }, guests, owner: new Vec3(8, 0, 0));
        check(Count(s, LoanStepKind.Recall) == 1 && !o.Knows(1) && s[0].Why.Contains("nearer"), "the owner's player nearer it than the guest: back");
        check(Count(Round(o, t0 + 400, new[] { Npc(1, 5) }, guests), LoanStepKind.Grant) == 0, "no bounce: a cooldown after it came back");
        Round(o, t0 + 300 + EntityOwners.CooldownMs, new[] { Npc(1, 5) }, guests);
        check(Count(Round(o, t0 + 1300 + EntityOwners.CooldownMs, new[] { Npc(1, 5) }, guests), LoanStepKind.Grant) == 1, "after the cooldown (and the claim wait) it can go again");

        var end = new EntityOwners();
        t0 = LendOut(end, 1, 5, 0);
        Round(end, t0 + 100, new[] { Npc(1, 5, with: 0) }, guests);
        Round(end, t0 + 2000, new[] { Npc(1, 5) }, guests);   // a punch again: the wait starts over
        check(Count(Round(end, t0 + 100 + EntityOwners.EndAfterMs, new[] { Npc(1, 5, with: 0) }, guests), LoanStepKind.Recall) == 0, "short breaks in the fight keep it out");
        Round(end, t0 + 6000, new[] { Npc(1, 5, with: 0) }, guests);
        s = Round(end, t0 + 6000 + EntityOwners.EndAfterMs, new[] { Npc(1, 5, with: 0) }, guests);
        check(Count(s, LoanStepKind.Recall) == 1 && s[0].Why.Contains("over"), "the fight over for EndAfterMs: back");

        var far = new EntityOwners();
        t0 = LendOut(far, 1, 5, 0);
        check(Count(Round(far, t0 + 100, new[] { Npc(1, 20) }, guests, owner: new Vec3(200, 0, 0)), LoanStepKind.Recall) == 0, "20 m from the holder: kept (claim needs 15, hold allows 25)");
        check(Count(Round(far, t0 + 200, new[] { Npc(1, 30) }, guests, owner: new Vec3(200, 0, 0)), LoanStepKind.Recall) == 1, "past HoldRange: back");

        var dead = new EntityOwners();
        t0 = LendOut(dead, 1, 5, 0);
        check(Count(Round(dead, t0 + 100, new[] { Npc(1, 5, eligible: false) }, guests), LoanStepKind.Recall) == 1, "died, mounted or a mission's now: back");

        var gone = new EntityOwners();
        t0 = LendOut(gone, 1, 5, 0);
        check(Count(Round(gone, t0 + 100, new LoanCandidate[0], guests), LoanStepKind.Recall) == 0, "no word of it for a moment: kept");
        check(Count(Round(gone, t0 + 100 + EntityOwners.MissingMs, new LoanCandidate[0], guests), LoanStepKind.Recall) == 1, "no word for MissingMs: back");

        var notReady = new EntityOwners();
        t0 = LendOut(notReady, 1, 5, 0);
        check(Count(Round(notReady, t0 + 100, new[] { Npc(1, 5) }, new[] { Guest(G, 0, ready: false) }), LoanStepKind.Recall) == 1, "the holder in a cutscene, a fade or down: back");
        var left = new EntityOwners();
        t0 = LendOut(left, 1, 5, 0);
        check(Count(Round(left, t0 + 100, new[] { Npc(1, 5) }, new LoanGuest[0]), LoanStepKind.Recall) == 1, "the holder no longer follows us: back");

        var quiet = new EntityOwners();
        t0 = LendOut(quiet, 1, 5, 0);
        Round(quiet, t0, new[] { Npc(2, 5) }, guests);
        Round(quiet, t0 + 1000, new[] { Npc(2, 5) }, guests);   // 2 pending now
        s = Round(quiet, t0 + 1100, new[] { Npc(1, 5), Npc(3, 5) }, guests, quiet: true);
        check(Count(s, LoanStepKind.Recall) == 1 && Count(s, LoanStepKind.Grant) == 0 && quiet.Busy == 0, "our game in a mission, scene or fade: all back, the pending grant dropped, nothing new");
        check(!quiet.Taken(2, G, t0 + 1200), "a Taken for the dropped grant: handed straight back");

        // The holder leaves; everything at once.
        var drop = new EntityOwners();
        t0 = LendOut(drop, 1, 5, 0);
        Round(drop, t0, new[] { Npc(2, 6) }, guests);
        Round(drop, t0 + 1000, new[] { Npc(2, 6) }, guests);
        var back = drop.DropGuest(G, t0 + 1100);
        check(back.Count == 2 && back.Contains(1) && back.Contains(2) && drop.Busy == 0, "a holder that leaves: its loans and grants are ours again");
        var all = new EntityOwners();
        t0 = LendOut(all, 1, 5, 0);
        var rec = all.RecallAll(t0 + 100);
        check(rec.Count == 1 && rec[0].id == 1 && rec[0].guest == G && all.Busy == 0, "recall all: each out loan once, with its holder");

        // The holder's side.
        check(EntityOwners.HolderTakes(0, false) && !EntityOwners.HolderTakes(EntityOwners.MaxPerGuest, false) && !EntityOwners.HolderTakes(0, true),
              "a holder takes while it has room and isn't between scenes");
        check(EntityOwners.HolderLetsGo(true, -1, 10f, false) == null, "alive, near, nothing going on: kept");
        check(EntityOwners.HolderLetsGo(true, -1, 30f, false) != null, "walked off: back");
        check(EntityOwners.HolderLetsGo(true, -1, 10f, true) != null, "a scene or a fade: back");
        check(EntityOwners.HolderLetsGo(false, -1, 0f, false) != null, "gone: back");
        check(EntityOwners.HolderLetsGo(true, 100, 10f, true) == null && EntityOwners.HolderLetsGo(true, EntityOwners.HolderDeadMs, 10f, false) != null,
              "dead: kept a moment so its stream says dead first, then back");
    }
}
