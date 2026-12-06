// Who may create what, and when: the one place to read (RedM's entity lockdown modes, docs/REDM-COMPARISON.md
// section 4 idea 6). Before, these were conventions spread over a dozen files; every guard in front of something the
// mod makes, and every place we hold back our own game's spawning, now asks SpawnRules.May (through Peds.May, which
// logs a refusal: "spawn rules: no NpcCopy (world gate closed)", once per kind per 10 s; a standing refusal such as
// our ambient people while following once per spell). The rules are exactly what the scattered guards did before
// (no behaviour change): each call site passes the facts it checked before and keeps its own local detail (a model
// still loading, a copy the host's cutscene plays itself, a horse already waiting, ...).
//
// WHAT THE MOD MAKES (a refusal means: not made now, the caller tries again later as before)
//   kind          what                                          allowed when                                      asked in
//   NpcCopy       a copy of another game's person or animal    gate open; we follow or bubble (never as the      Peds.Spawn (gate),
//                                                               area owner); this frame's SpawnBudget left        MirrorWorld.Update
//   VehicleCopy   a copy of another game's wagon or boat       gate open; we follow or bubble                    MirrorWorld.UpdateVehicle
//   TrainCopy     a copy of another game's train               gate open; we follow or bubble                    TrainConfigs.Create (gate),
//                                                                                                                  MirrorWorld.UpdateTrain
//   StandIn       a player's stand-in, its horse, the hidden   gate open                                         Peds.Spawn (Puppet,
//                 driver of a copy wagon                                                                          MirrorWorld.DriverFor)
//   CarriedCopy   a body, carcass or small object a partner    gate open                                         Peds.Spawn (Carrying,
//                 carries or has on their horse                                                                   HorseStow); objects: tick
//   Encounter     enRage's far-encounter riders                gate open; not in an activity                     FarEncounter.OnPlan,
//                                                                                                                  Peds.Spawn (gate)
//   Campfire      a partner's campfire                         gate open; no story scene; no cutscene playing    Campfires (gate: tick)
//   Bottles       a shooting contest's bottles (taken away     gate open; no story mission; no story scene;      Shootings.View
//                 again when refused)                          not in an activity                                (gate: tick)
//   PokerCards    the card props on one of the story's tables  always (no rule today, not even the gate)         RealPoker.Place
//   TestSpawn     testing keys: the test train, the cutscene   gate open                                         TrainConfigs.Create,
//                 test's cast                                                                                     Peds.Spawn
// "gate" is the world gate (src/Net/WorldGate.cs, Peds.Gate): closed while a guest's story is swapped (HostWorld:
// the host's story wins, taken through the game's own restore) or a loading screen is up, and for 2 s after.
// "(gate: tick)": CoopScript's tick returns before ticking that part while the gate is closed, so it never runs then.
//
// WHAT OUR OWN GAME MAKES (we hold it back; "standing" rules, logged once per spell)
//   OwnAmbient    our game's ambient people, animals, traffic  not while we follow another game's area (strict   MirrorWorld.Tick (density
//                 (and its own ambient people near us cleared)  follow: theirs show as copies); in bubbles not     zero + guest clear),
//                                                               within 200 m of a linked higher-priority player   BubbleCrowd (whole-map
//                                                               (the host, then the lowest id)                    density; BubbleVolumes:
//                                                                                                                  a volume instead)
//   OwnTrains     our game's random trains                     not while we follow; in bubbles not while any      MirrorWorld.Tick,
//                                                               live linked game outranks us                      BubbleCrowd
//   OwnScriptPeople our own script-made people (camp, side     hidden while we follow another game's area,        MirrorWorld.ClearLocalPeds
//                 quests) shown                                 unless [Gameplay] OwnMissionsAsGuest=Yes
//   MissionIntro  our own story missions' starts and intros    not while we're a guest (connected, not the        CoopScript -> MissionBlock
//                                                               host), unless [Gameplay] OwnMissionsAsGuest=Yes
//
// Not creation rules (kept where they are): SceneQuiet (story scenes, fades, loading) guards the time scale and the
// re-showing of hidden stand-ins; the gate plus "no story scene" guard steering (VehicleSteer, DownState).
// Pure: the tests run every row (tests/SpawnRulesTests.cs).
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public enum SpawnKind
    {
        NpcCopy, VehicleCopy, TrainCopy, StandIn, CarriedCopy, Encounter, Campfire, Bottles, PokerCards, TestSpawn,
        OwnAmbient, OwnTrains, OwnScriptPeople, MissionIntro,
    }

    /// <summary>Our game's part in the area. Any: the caller doesn't check the role here (another place does).</summary>
    public enum SpawnRole { Any, Owner, Follower, Bubble }

    /// <summary>The facts a rule reads. Every field defaults to "no objection", so a caller sets only what it checks;
    /// the table at the top of this file says which facts each kind reads.</summary>
    public struct SpawnSituation
    {
        public bool GateClosed;          // the world gate (story swap, loading screen, settling)
        public SpawnRole Role;
        public bool OutrankedNear;       // bubbles: a linked higher-priority player within Bubbles.SpawnBlock
        public bool OutrankedLinked;     // bubbles: any live linked game outranks us
        public bool BudgetSpent;         // SpawnBudget: this frame's new copies are used up
        public bool StoryScene;          // MissionProbe.InMissionScene
        public bool CutscenePlaying;     // Cutscenes.Playing
        public bool StoryMission;        // MissionProbe.StoryMission
        public bool ActivityBusy;        // Activities.Busy
        public bool Guest;               // connected and not the host
        public bool OwnMissionsAsGuest;  // [Gameplay] OwnMissionsAsGuest=Yes
    }

    public struct SpawnVerdict
    {
        public bool Allowed;
        public string Reason;   // why not (null when allowed)

        public static readonly SpawnVerdict Yes = new SpawnVerdict { Allowed = true };
        public static SpawnVerdict No(string reason) => new SpawnVerdict { Allowed = false, Reason = reason };
        public override string ToString() => Allowed ? "yes" : "no (" + Reason + ")";
    }

    public static class SpawnRules
    {
        public const string GateClosed = "world gate closed";
        public const string AreaOwner = "our game runs this area";
        public const string BudgetSpent = "this frame's spawn budget is used";
        public const string Activity = "in an activity";
        public const string StoryScene = "story scene playing";
        public const string Cutscene = "cutscene playing";
        public const string StoryMission = "story mission";
        public const string Following = "following another game's area";
        public const string OutrankedNear = "a higher-priority linked player is near";
        public const string OutrankedLinked = "a higher-priority game is linked";
        public const string GuestOfStory = "a guest: only the host's story runs";

        /// <summary>The rule (see the table at the top of this file).</summary>
        public static SpawnVerdict May(SpawnKind kind, SpawnSituation s)
        {
            switch (kind)
            {
                case SpawnKind.NpcCopy:
                    if (s.GateClosed) return SpawnVerdict.No(GateClosed);
                    if (s.Role == SpawnRole.Owner) return SpawnVerdict.No(AreaOwner);
                    if (s.BudgetSpent) return SpawnVerdict.No(BudgetSpent);
                    return SpawnVerdict.Yes;
                case SpawnKind.VehicleCopy:
                case SpawnKind.TrainCopy:
                    if (s.GateClosed) return SpawnVerdict.No(GateClosed);
                    if (s.Role == SpawnRole.Owner) return SpawnVerdict.No(AreaOwner);
                    return SpawnVerdict.Yes;
                case SpawnKind.StandIn:
                case SpawnKind.CarriedCopy:
                case SpawnKind.TestSpawn:
                    return s.GateClosed ? SpawnVerdict.No(GateClosed) : SpawnVerdict.Yes;
                case SpawnKind.Encounter:
                    if (s.GateClosed) return SpawnVerdict.No(GateClosed);
                    if (s.ActivityBusy) return SpawnVerdict.No(Activity);
                    return SpawnVerdict.Yes;
                case SpawnKind.Campfire:
                    if (s.GateClosed) return SpawnVerdict.No(GateClosed);
                    if (s.StoryScene) return SpawnVerdict.No(StoryScene);
                    if (s.CutscenePlaying) return SpawnVerdict.No(Cutscene);
                    return SpawnVerdict.Yes;
                case SpawnKind.Bottles:
                    if (s.GateClosed) return SpawnVerdict.No(GateClosed);
                    if (s.StoryMission) return SpawnVerdict.No(StoryMission);
                    if (s.StoryScene) return SpawnVerdict.No(StoryScene);
                    if (s.ActivityBusy) return SpawnVerdict.No(Activity);
                    return SpawnVerdict.Yes;
                case SpawnKind.PokerCards:
                    return SpawnVerdict.Yes;
                case SpawnKind.OwnAmbient:
                    if (s.Role == SpawnRole.Follower) return SpawnVerdict.No(Following);
                    if (s.Role == SpawnRole.Bubble && s.OutrankedNear) return SpawnVerdict.No(OutrankedNear);
                    return SpawnVerdict.Yes;
                case SpawnKind.OwnTrains:
                    if (s.Role == SpawnRole.Follower) return SpawnVerdict.No(Following);
                    if (s.Role == SpawnRole.Bubble && s.OutrankedLinked) return SpawnVerdict.No(OutrankedLinked);
                    return SpawnVerdict.Yes;
                case SpawnKind.OwnScriptPeople:
                    return s.Role == SpawnRole.Follower && !s.OwnMissionsAsGuest ? SpawnVerdict.No(Following) : SpawnVerdict.Yes;
                case SpawnKind.MissionIntro:
                    return s.Guest && !s.OwnMissionsAsGuest ? SpawnVerdict.No(GuestOfStory) : SpawnVerdict.Yes;
                default:
                    return SpawnVerdict.Yes;
            }
        }

        /// <summary>A rule that holds back our own game for as long as a situation lasts (asked every frame): its
        /// refusal is logged once per spell, not every 10 s.</summary>
        public static bool Standing(SpawnKind kind) =>
            kind == SpawnKind.OwnAmbient || kind == SpawnKind.OwnTrains || kind == SpawnKind.OwnScriptPeople || kind == SpawnKind.MissionIntro;
    }

    /// <summary>When to log a refusal: at most once per kind per <see cref="EveryMs"/>; a standing kind once per spell
    /// (the same reason, refused again within EveryMs each time, is the same spell).</summary>
    public sealed class SpawnRefusals
    {
        public const int EveryMs = 10000;

        sealed class Last { public bool Logged; public long LogMs; public long RefusedMs; public string Reason; }
        readonly Dictionary<SpawnKind, Last> _last = new Dictionary<SpawnKind, Last>();

        /// <summary>A refusal of <paramref name="kind"/> now: the log line, or null when it isn't logged.</summary>
        public string Note(SpawnKind kind, string reason, long now)
        {
            if (!_last.TryGetValue(kind, out var l)) _last[kind] = l = new Last();
            bool sameSpell = SpawnRules.Standing(kind) && l.Logged && l.Reason == reason && now - l.RefusedMs < EveryMs;
            l.RefusedMs = now;
            if (sameSpell || (l.Logged && now - l.LogMs < EveryMs)) return null;
            l.Logged = true;
            l.LogMs = now;
            l.Reason = reason;
            return "spawn rules: no " + kind + " (" + reason + ")";
        }
    }
}
