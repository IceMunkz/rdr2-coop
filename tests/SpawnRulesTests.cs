using System;
using RDR2Coop.Net;

// Every row of the table at the top of src/Net/SpawnRules.cs: who may create what, and when (RedM's lockdown modes).
static class SpawnRulesTests
{
    static Action<bool, string> _check;

    static void Yes(SpawnKind k, SpawnSituation s, string what)
    {
        var v = SpawnRules.May(k, s);
        _check(v.Allowed && v.Reason == null, k + ": " + what + " (got " + v + ")");
    }

    static void No(SpawnKind k, SpawnSituation s, string reason, string what)
    {
        var v = SpawnRules.May(k, s);
        _check(!v.Allowed && v.Reason == reason, k + ": " + what + " (got " + v + ")");
    }

    public static void Run(Action<bool, string> check)
    {
        _check = check;
        var none = default(SpawnSituation);
        var gate = new SpawnSituation { GateClosed = true };
        var owner = new SpawnSituation { Role = SpawnRole.Owner };
        var follower = new SpawnSituation { Role = SpawnRole.Follower };
        var bubble = new SpawnSituation { Role = SpawnRole.Bubble };

        // Everything the mod makes waits for the world gate (a story swap, a loading screen), except the poker cards.
        foreach (SpawnKind k in new[] { SpawnKind.NpcCopy, SpawnKind.VehicleCopy, SpawnKind.TrainCopy, SpawnKind.StandIn, SpawnKind.CarriedCopy,
                                        SpawnKind.Encounter, SpawnKind.Campfire, SpawnKind.Bottles, SpawnKind.TestSpawn })
        {
            Yes(k, none, "made in a plain situation");
            No(k, gate, SpawnRules.GateClosed, "not while the world gate is closed");
            No(k, new SpawnSituation { GateClosed = true, Role = SpawnRole.Follower, ActivityBusy = true, StoryScene = true, StoryMission = true, BudgetSpent = true },
               SpawnRules.GateClosed, "the gate is the first reason given");
        }

        // NpcCopy: a follower's or a bubble's, never the area owner's; a few a frame (SpawnBudget).
        Yes(SpawnKind.NpcCopy, follower, "a follower copies the owner's people");
        Yes(SpawnKind.NpcCopy, bubble, "a bubble copies a linked game's people");
        No(SpawnKind.NpcCopy, owner, SpawnRules.AreaOwner, "the area owner's own people are the real ones");
        No(SpawnKind.NpcCopy, new SpawnSituation { Role = SpawnRole.Follower, BudgetSpent = true }, SpawnRules.BudgetSpent, "this frame's budget is used: next frame");
        Yes(SpawnKind.NpcCopy, new SpawnSituation { Role = SpawnRole.Follower, StoryScene = true, CutscenePlaying = true, StoryMission = true, ActivityBusy = true },
            "scenes, missions and activities don't stop copies (the cutscene's own actors are skipped locally)");

        // VehicleCopy, TrainCopy: the same, without the frame budget.
        foreach (SpawnKind k in new[] { SpawnKind.VehicleCopy, SpawnKind.TrainCopy })
        {
            Yes(k, follower, "a follower copies the owner's");
            Yes(k, bubble, "a bubble copies a linked game's");
            No(k, owner, SpawnRules.AreaOwner, "never the area owner");
            Yes(k, new SpawnSituation { Role = SpawnRole.Follower, BudgetSpent = true }, "not paced by the people's frame budget");
        }

        // StandIn, CarriedCopy, TestSpawn: the gate only.
        foreach (SpawnKind k in new[] { SpawnKind.StandIn, SpawnKind.CarriedCopy, SpawnKind.TestSpawn })
            foreach (SpawnRole r in new[] { SpawnRole.Owner, SpawnRole.Follower, SpawnRole.Bubble })
                Yes(k, new SpawnSituation { Role = r, StoryScene = true, CutscenePlaying = true, StoryMission = true, ActivityBusy = true, BudgetSpent = true },
                    "in any role, scene, mission or activity: " + r);

        // Encounter: not in an activity.
        No(SpawnKind.Encounter, new SpawnSituation { ActivityBusy = true }, SpawnRules.Activity, "no ambush in a mini-game or activity");
        Yes(SpawnKind.Encounter, new SpawnSituation { StoryScene = true, StoryMission = true, CutscenePlaying = true }, "the host chose it: scenes don't stop it");

        // Campfire: no story scene, no cutscene playing.
        No(SpawnKind.Campfire, new SpawnSituation { StoryScene = true }, SpawnRules.StoryScene, "not in a story scene");
        No(SpawnKind.Campfire, new SpawnSituation { CutscenePlaying = true }, SpawnRules.Cutscene, "not while a cutscene plays");
        No(SpawnKind.Campfire, new SpawnSituation { StoryScene = true, CutscenePlaying = true }, SpawnRules.StoryScene, "the story scene is named first");
        Yes(SpawnKind.Campfire, new SpawnSituation { StoryMission = true, ActivityBusy = true }, "a mission or an activity alone doesn't stop it");

        // Bottles: no story mission, no story scene, not in an activity.
        No(SpawnKind.Bottles, new SpawnSituation { StoryMission = true }, SpawnRules.StoryMission, "not in a story mission");
        No(SpawnKind.Bottles, new SpawnSituation { StoryScene = true }, SpawnRules.StoryScene, "not in a story scene");
        No(SpawnKind.Bottles, new SpawnSituation { ActivityBusy = true }, SpawnRules.Activity, "not at a table or in an activity");
        No(SpawnKind.Bottles, new SpawnSituation { StoryMission = true, StoryScene = true, ActivityBusy = true }, SpawnRules.StoryMission, "the mission is named first");
        Yes(SpawnKind.Bottles, new SpawnSituation { CutscenePlaying = true }, "the co-op cutscene flag alone doesn't stop them");

        // PokerCards: no rule today.
        Yes(SpawnKind.PokerCards, new SpawnSituation { GateClosed = true, Role = SpawnRole.Follower, StoryScene = true, StoryMission = true, ActivityBusy = true, CutscenePlaying = true },
            "always (not even the gate: see the report)");

        // OwnAmbient: none while following; in bubbles not near a higher-priority player.
        Yes(SpawnKind.OwnAmbient, none, "our game spawns when nobody says otherwise");
        Yes(SpawnKind.OwnAmbient, owner, "the area owner spawns");
        No(SpawnKind.OwnAmbient, follower, SpawnRules.Following, "a follower shows the owner's people instead");
        No(SpawnKind.OwnAmbient, new SpawnSituation { Role = SpawnRole.Follower, OwnMissionsAsGuest = true }, SpawnRules.Following, "OwnMissionsAsGuest doesn't bring ambient life back");
        Yes(SpawnKind.OwnAmbient, bubble, "a bubble spawns when nobody outranks it nearby");
        No(SpawnKind.OwnAmbient, new SpawnSituation { Role = SpawnRole.Bubble, OutrankedNear = true }, SpawnRules.OutrankedNear, "a higher-priority player within 200 m spawns for both");
        Yes(SpawnKind.OwnAmbient, new SpawnSituation { Role = SpawnRole.Bubble, OutrankedLinked = true }, "linked but further than 200 m: ours spawn");
        Yes(SpawnKind.OwnAmbient, new SpawnSituation { Role = SpawnRole.Owner, OutrankedNear = true }, "outranked only counts in bubbles");

        // OwnTrains: none while following; in bubbles not while any linked game outranks us.
        Yes(SpawnKind.OwnTrains, owner, "the area owner runs trains");
        No(SpawnKind.OwnTrains, follower, SpawnRules.Following, "a follower shows the owner's trains");
        Yes(SpawnKind.OwnTrains, bubble, "a bubble that outranks everyone linked runs trains");
        No(SpawnKind.OwnTrains, new SpawnSituation { Role = SpawnRole.Bubble, OutrankedLinked = true }, SpawnRules.OutrankedLinked, "one set of trains: the highest linked game's");
        Yes(SpawnKind.OwnTrains, new SpawnSituation { Role = SpawnRole.Bubble, OutrankedNear = true }, "trains read the linked fact, not the 200 m one");

        // OwnScriptPeople: hidden while following, unless OwnMissionsAsGuest.
        No(SpawnKind.OwnScriptPeople, follower, SpawnRules.Following, "a follower hides its camp and side-quest people (bug #4: doubles)");
        Yes(SpawnKind.OwnScriptPeople, new SpawnSituation { Role = SpawnRole.Follower, OwnMissionsAsGuest = true }, "OwnMissionsAsGuest=Yes keeps them");
        Yes(SpawnKind.OwnScriptPeople, bubble, "bubbles keep them");
        Yes(SpawnKind.OwnScriptPeople, owner, "the area owner keeps them");
        Yes(SpawnKind.OwnScriptPeople, new SpawnSituation { Role = SpawnRole.Owner, Guest = true }, "a guest running its own area keeps them");

        // MissionIntro: a guest's own story missions don't start, unless OwnMissionsAsGuest.
        No(SpawnKind.MissionIntro, new SpawnSituation { Guest = true }, SpawnRules.GuestOfStory, "only the host's story runs for a guest");
        No(SpawnKind.MissionIntro, new SpawnSituation { Guest = true, Role = SpawnRole.Owner }, SpawnRules.GuestOfStory, "even a guest running its own area");
        Yes(SpawnKind.MissionIntro, new SpawnSituation { Guest = true, OwnMissionsAsGuest = true }, "OwnMissionsAsGuest=Yes keeps them");
        Yes(SpawnKind.MissionIntro, none, "the host, or not connected: own missions as normal");
        Yes(SpawnKind.MissionIntro, follower, "following alone doesn't block them (only being a guest does)");

        // The refusal log: once per kind per 10 s; a standing rule once per spell.
        var log = new SpawnRefusals();
        check(log.Note(SpawnKind.NpcCopy, SpawnRules.GateClosed, 0) == "spawn rules: no NpcCopy (world gate closed)", "a refusal is logged with its kind and reason");
        check(log.Note(SpawnKind.NpcCopy, SpawnRules.GateClosed, 5000) == null, "not again within 10 s");
        check(log.Note(SpawnKind.NpcCopy, SpawnRules.BudgetSpent, 9999) == null, "not even with another reason within 10 s");
        check(log.Note(SpawnKind.VehicleCopy, SpawnRules.GateClosed, 9999) != null, "each kind has its own 10 s");
        check(log.Note(SpawnKind.NpcCopy, SpawnRules.BudgetSpent, SpawnRefusals.EveryMs) == "spawn rules: no NpcCopy (" + SpawnRules.BudgetSpent + ")", "after 10 s, logged again");
        check(log.Note(SpawnKind.NpcCopy, SpawnRules.BudgetSpent, 2 * SpawnRefusals.EveryMs) != null, "a refusal that goes on is logged every 10 s");
        check(log.Note(SpawnKind.OwnAmbient, SpawnRules.Following, 0) != null, "a standing refusal: logged when it starts");
        bool quiet = true;
        for (long t = 16; t < 60000; t += 16) quiet &= log.Note(SpawnKind.OwnAmbient, SpawnRules.Following, t) == null;
        check(quiet, "... and not again while it lasts (every frame for a minute)");
        check(log.Note(SpawnKind.OwnAmbient, SpawnRules.OutrankedNear, 60016) != null, "another reason: a new spell, logged");
        check(log.Note(SpawnKind.OwnAmbient, SpawnRules.OutrankedNear, 60032 + SpawnRefusals.EveryMs) != null, "a gap of 10 s without refusals ends a spell");
        check(log.Note(SpawnKind.OwnTrains, SpawnRules.Following, 0) != null && log.Note(SpawnKind.OwnTrains, SpawnRules.OutrankedLinked, 100) == null,
              "a new spell within 10 s of the last line waits");
        check(log.Note(SpawnKind.OwnTrains, SpawnRules.OutrankedLinked, SpawnRefusals.EveryMs) != null, "... and is logged once 10 s have passed");
        check(SpawnRules.Standing(SpawnKind.MissionIntro) && SpawnRules.Standing(SpawnKind.OwnScriptPeople) && !SpawnRules.Standing(SpawnKind.NpcCopy) && !SpawnRules.Standing(SpawnKind.PokerCards),
              "standing kinds: our own game held back; one-off kinds: things the mod makes");
    }
}
