// Moving through the host's story and travelling with them (story co-op; the user, 4 Dec: "a linear story-coop that
// moves players through areas in the story and lets them travel around together"). The rules for MissionParty's move
// of a guest next to the host (src/Mod/MissionParty.cs), pure so they're tested:
//  - the arrival, under the black screen: put at the host's spot as it is when the screen is black (not where they were
//    when it started to fade: a host on a horse or a train is metres on by then), then wait there, frozen, for the
//    ground and the host's interior (a saloon, a shop, a house: its floor loads after the map's) to load, at most
//    GroundWaitMs, then onto clear floor round the host (Net/Landing.cs: never a table, wagon, roof or the host).
//    Before, the move after a cutscene, a fade or the 300 m countdown dropped the guest straight down at the spot
//    found when the screen started to fade, onto whatever was highest there; only HostWorld's move used the clear-floor
//    landing (Erekle2909's fork lands every party move that way: its Settle);
//  - a guest moved while the host's cutscene or loading is still going stays behind the black screen till it's over
//    (before, the arrival lifted it and gave the controls back for a frame, then the next tick put both back).
using System;

namespace RDR2Coop.Net
{
    public enum ArriveStep { Wait, Land }

    public static class StoryTravel
    {
        /// <summary>The longest a guest waits for the ground (and the host's interior) after a move before landing.</summary>
        public const int GroundWaitMs = 3000;

        /// <summary>After the guest was put at the host's spot (sinceMs ago): wait under the black screen, or land now.
        /// interiorReady: true when the host isn't in an interior, or its interior has loaded here.</summary>
        public static ArriveStep AfterPlaced(long sinceMs, bool groundLoaded, bool interiorReady)
        {
            if ((!groundLoaded || !interiorReady) && sinceMs < GroundWaitMs) return ArriveStep.Wait;
            return ArriveStep.Land;
        }

        /// <summary>Once landed: the black screen stays while the host's cutscene, loading or failed mission still
        /// covers us (the guest didn't lift it from the menu); else it lifts.</summary>
        public static bool StayCovered(bool hostHidden, bool hostFailing, bool lifted) => (hostHidden || hostFailing) && !lifted;
    }
}
