// Pulling a guest into the host's story and next to the host, whatever stage each of them is at (the user, 2 Dec:
// "if we are at different stages in the game he gets pulled into my bubble", "we should both start in the same
// place"). The game side is Mod/HostWorld.cs; these are its rules, pure so they're tested:
//  - when a guest may take the host's story: calm (no cutscene, fade, death or save running), and either no mission
//    of its own running, or one of its own story missions it can end for the join (a save in Chapter 1 is always in
//    one, so before this a Chapter 1 guest never joined and stayed in the snow);
//  - when the host's game is settled enough to send its story (not mid checkpoint restart, loading or faded out: a
//    world read then is half restored, and the guest wrote it into its live globals);
//  - a guest back after a link blip in the same camp catches up live instead of a second restore;
//  - the "going to <host>'s mission" countdown and moves (src/Net/Together.cs) wait while the host's world is on its way, so the
//    world is in before the guest is placed, and the guest is placed by HostWorld, behind a fade, with no prompt.
using System;

namespace RDR2Coop.Net
{
    public static class StoryPull
    {
        // How long the party waits for the host's world before its own prompt takes over (a guest whose game can't
        // join, e.g. one in a stranger mission): longer than the 2-minute checkpoint question a join waits for.
        public const int HoldPartyMs = 150000;
        // A guest closer than this to the host is next to them already: no fade, no move.
        public const float NextToM = 20f;

        /// <summary>Whether a guest may take the host's story now. ownStoryMission (asked only when needed) names a
        /// story mission of its own that the join can end, or null. keepOwnMissions (OwnMissionsAsGuest=Yes, or a
        /// build that can't end them): the guest waits for its mission to end, as before.</summary>
        public static bool CanJoin(bool calm, bool missionFlagClear, bool keepOwnMissions, Func<string> ownStoryMission)
        {
            if (!calm) return false;
            if (missionFlagClear) return true;
            return !keepOwnMissions && ownStoryMission() != null;
        }

        /// <summary>A world asked for again while in the host's story: written live (no restore) when the camp is
        /// the same and nothing asked for a restore (the camp moving does).</summary>
        public static bool CatchUpLive(bool live, ulong[] mine, ulong[] host) =>
            live && mine != null && host != null && WorldLayout.CampOf(mine) == WorldLayout.CampOf(host);

        /// <summary>Whether the mission party holds its prompt and moves: the host's story is being swapped in, the
        /// guest is about to be placed, or the host's world is on its way (for HoldPartyMs from when it was wanted).</summary>
        public static bool HoldParty(bool swapping, bool placing, bool waiting, long waitingSinceMs, long now) =>
            swapping || placing || (waiting && waitingSinceMs >= 0 && now - waitingSinceMs < HoldPartyMs);

        public static bool NeedsPlacing(float distanceToHost) => distanceToHost > NextToM;

        /// <summary>The host back under another player id (their game or link started again, the server gave them a new
        /// one): the same player by name, not a new host. Before, any id change took the guest's own story back, then the
        /// host's again: two restores for one restart.</summary>
        public static bool SameHost(string wasName, string nowName) => !string.IsNullOrEmpty(wasName) && wasName == nowName;

        /// <summary>The host's mod clock (PlayerState.TimeMs) went back this much or more: their mod started again (a save
        /// loaded, quit to the menu and back, a restart). A late packet is milliseconds old, never seconds.</summary>
        public const int ClockBackMs = 5000;
        public static bool HostRestarted(int lastMs, int nowMs) => nowMs < lastMs - ClockBackMs;

        /// <summary>How a guest already in the host's story takes it again when the host is back: after the host's game
        /// started again (perhaps another save) a full restore, the world's scripts started afresh; after a link blip,
        /// live when the camp is the same (CatchUpLive).</summary>
        public static bool LiveCatchUp(bool hostRestarted) => !hostRestarted;

        /// <summary>A guest already in the host's story takes it again (the camp moved, back after a blip) only once
        /// the host isn't in a mission, a cutscene or a fade: a chapter's end moves the camp mid-mission, and the restore
        /// blacked the guest out and restarted its scripts under the host's cutscene (from Erekle2909's fork).</summary>
        public static bool HostOccupied(StateFlags hostFlags) =>
            (hostFlags & (StateFlags.InMission | StateFlags.InCutscene | StateFlags.ScreenFaded)) != 0;
    }

    /// <summary>Who each player plays (Arthur, or John in the epilogue), and what a guest whose host plays the other man
    /// gets. A guest's game takes the host's story through the restore (Mod/HostWorld.cs), and the world's player
    /// character (Global_79) is the host's, not the guest's own (WorldLayout.Own keeps the guest's outfits, horse and
    /// items: Arthur's on John, or John's on Arthur). Neither mix has ever been tried in a game, and a world with the
    /// other man's scripts, camp and missions is where a crash or a stuck story would come from, so it's refused: the
    /// guest keeps their own story and world, and is still locked to the host (the 300 m leash, the host's fast travel,
    /// cutscenes and missions take them along). Refused for the host's character as it is: one who loads a save with
    /// the guest's character is tried again (StoryPull.Retry). The options weighed: docs/epilogue.md.</summary>
    public static class StoryCharacter
    {
        /// <summary>The save global with the player character's model (the "model" field of a world transfer).</summary>
        public const int ModelGlobal = 79;

        static readonly uint Arthur = GoodsCatalog.Joaat("player_zero"), John = GoodsCatalog.Joaat("player_three");

        /// <summary>"Arthur" or "John" for a player's ped model, else null (another model, or a host who appears as one).</summary>
        public static string Name(uint pedModel) => pedModel == 0 ? null : pedModel == Arthur ? "Arthur" : pedModel == John ? "John" : null;

        /// <summary>A world transfer's character (0: an older host that sent none) against ours: the two stories can't mix.</summary>
        public static bool Mismatch(uint worldModel, uint ours) => worldModel != 0 && worldModel != ours;

        /// <summary>A change from the host's stream that moves their world to another character than ours (their story
        /// reached the epilogue, or they loaded a save with the other man): not written into our game.</summary>
        public static bool Switched(System.Collections.Generic.ICollection<int> changed, ulong[] world, uint ours) =>
            changed != null && world != null && changed.Contains(ModelGlobal) && Mismatch((uint)world[ModelGlobal - WorldLayout.First], ours);

        /// <summary>The on-screen line when the host's story is refused for the characters. Names come from the ped models
        /// (null when not known: a plain line).</summary>
        public static string Refusal(string host, string hostChar, string myChar)
        {
            string who = hostChar != null && myChar != null && hostChar != myChar
                ? $"{host} plays {hostChar}{(hostChar == "John" ? " (the epilogue)" : "")} and you play {myChar}"
                : $"{host} plays a different character from you";
            return $"Co-op: {who}, so you keep your own story. You still play together: {host}'s fast travel, cutscenes and missions take you along. To share their story, load a save with the same character.";
        }

        /// <summary>Whether to ask for the host's story again after a refusal: the host's ped model changed since (they
        /// loaded another save). refusedAt 0: refused with no model known, never asked again this session.</summary>
        public static bool Retry(uint refusedAt, uint hostNow) => refusedAt != 0 && hostNow != 0 && hostNow != refusedAt;
    }

    /// <summary>The host's side: its story goes out only once its game has been settled (not busy: restarting a
    /// checkpoint, loading, faded out, dead) for SettleMs. Open from the start.</summary>
    public sealed class SettleGate
    {
        public const int SettleMs = 3000;
        long _calmSince;
        bool _everBusy;

        public bool IsOpen { get; private set; } = true;

        /// <summary>Every host tick. True when IsOpen changed.</summary>
        public bool Tick(bool busy, long now)
        {
            bool was = IsOpen;
            if (busy) { _everBusy = true; _calmSince = -1; IsOpen = false; }
            else
            {
                if (_everBusy && _calmSince < 0) _calmSince = now;
                IsOpen = !_everBusy || now - _calmSince >= SettleMs;
            }
            return IsOpen != was;
        }
    }
}
