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
//  - travelling together: a host who sits in a wagon, a stagecoach, a boat or a train gets the guest put in a free
//    passenger seat of that vehicle's copy here (never the driver's: the host's game steers it, StoryMoves), waiting up
//    to RideWaitMs under the black screen for the copy to turn up; before, the guest was landed on the road, the track
//    or in the water beside it, and the vehicle went on without them till the next 300 m countdown. A host on foot
//    moving like a train (standing in a carriage, on a boat's deck) gets the guest landed by their stand-in here, which
//    stands on our copy of that train or boat, with no step down off its side.
//  - the host jumped: their game moved them far in one go with no fade we saw (the game's respawn after their death, a
//    mission's own move of the player, a fast travel or a skip whose fade went by between two of their states, a
//    teleport): the guests go with them at once behind the black screen, as for a fade. Before, a jump inside 300 m
//    left the guest where they were, and a longer one waited for the 10 s countdown;
//  - our own respawn: the game's own death (everyone down, or bled out) respawned the guest away from where they fell:
//    straight back to the host behind the black screen once the game's own fade-in is over, no countdown. Before,
//    DownState moved them beside the area's owner 10 s later with no fade and no wait for the ground there (or, far
//    away, never: and then out of the blue once they were back near someone), and the 300 m countdown did it again.
//    While our own player is dead nothing moves us (the arrival moved a dead player, and the game's respawn then
//    moved them again);
//  - the host's time skips (sleeping, waiting, a mission or cutscene setting the hour): the host's clock goes to the
//    guests at once (ClockSkip), so it's set behind their black screen, not up to 5 s after it lifts.
using System;

namespace RDR2Coop.Net
{
    public enum ArriveStep { Wait, Seat, Land }
    public enum RespawnStep { Wait, Go, Drop }

    public static class StoryTravel
    {
        /// <summary>The longest a guest waits for the ground (and the host's interior) after a move before landing.</summary>
        public const int GroundWaitMs = 3000;

        /// <summary>The longest a guest waits for the copy of the host's vehicle (or their stand-in on a moving train)
        /// to turn up here after a move: the area's copies come in nearest first, a coach's model has to load.</summary>
        public const int RideWaitMs = 5000;
        /// <summary>On foot (not riding, not in a seat) and this fast: the host stands on something moving, a train or a
        /// boat (a sprint is about 7 m/s).</summary>
        public const float MovingFloorMs = 9f;
        /// <summary>The host's stand-in here counts as where the host is when it's this close to their reported spot.</summary>
        public const float StandInNearM = 10f;
        /// <summary>On a moving train or boat, a landing spot may be at most this far below the host's floor: never off its side.</summary>
        public const float OnBoardDrop = 0.3f;

        /// <summary>The host sits in a vehicle (a wagon, coach, boat or train seat; not behind someone on a horse).</summary>
        public static bool HostSeated(PlayerState host) => host.VehicleId != 0 && host.RidingWith == 0;

        /// <summary>The host is on foot but going as fast as a train: standing on one, or on a boat.</summary>
        public static bool HostOnMovingFloor(PlayerState host) =>
            !HostSeated(host) && !host.Mounted && host.RidingWith == 0 && !host.Dead
            && Math.Sqrt(host.Velocity.X * host.Velocity.X + host.Velocity.Y * host.Velocity.Y) > MovingFloorMs;

        /// <summary>Whether the host's stand-in here (distance from their reported spot, negative: none) shows where they are.</summary>
        public static bool StandInHere(float standInToHostM) => standInToHostM >= 0f && standInToHostM <= StandInNearM;

        /// <summary>After the guest was put at the host's spot (sinceMs ago): wait under the black screen, take a seat in
        /// the host's vehicle, or land. interiorReady: true when the host isn't in an interior, or its interior has loaded
        /// here. hostSeated/vehicleHere/freeSeat: the host sits in a vehicle, its copy is here, its first free passenger
        /// seat (-1: none). onMovingFloor/standInHere: the host stands on a moving train or boat, their stand-in is here.</summary>
        public static ArriveStep AfterPlaced(long sinceMs, bool groundLoaded, bool interiorReady,
                                             bool hostSeated = false, bool vehicleHere = false, int freeSeat = -1,
                                             bool onMovingFloor = false, bool standInHere = false)
        {
            if (hostSeated && vehicleHere && freeSeat >= 0) return ArriveStep.Seat;   // the seat takes us there: no ground needed
            if ((!groundLoaded || !interiorReady) && sinceMs < GroundWaitMs) return ArriveStep.Wait;
            bool copyComing = (hostSeated && !vehicleHere) || (onMovingFloor && !standInHere);
            if (copyComing && sinceMs < RideWaitMs) return ArriveStep.Wait;
            return ArriveStep.Land;   // (a full vehicle, or its copy never came: beside the host as before)
        }

        /// <summary>Just into the host's story (HostWorld's restore, a live catch-up, back after a dropped link): the party
        /// moves us behind the black screen when we're not next to the host, or when they sit in a wagon, coach, boat or
        /// train we're not in (the seat; the caller passes hostSeated only when our copy of it has a free seat: right by
        /// them, a move for no seat gains nothing). Else the screen just comes back. Before, HostWorld put us beside the host once,
        /// in one blocking tick, on the ground by their vehicle, and lifted its fade over the host's cutscene.</summary>
        public static bool PlaceOnJoin(float distance, bool hostSeated, bool inHostVehicle) =>
            StoryPull.NeedsPlacing(distance) || (hostSeated && !inHostVehicle);

        /// <summary>The host's cutscene or loading is over and we're still black: moved (behind the black) when we're not next
        /// to them, or when they sit in a wagon, coach or train we're not in and our copy of it has a free seat (a cutscene
        /// that ends with the host on the wagon left a guest standing beside it as it drove off). Only on foot: a guest on
        /// a horse or in a vehicle of their own keeps it. Else the screen just lifts.</summary>
        public static bool MoveAfterCover(float distance, bool hostSeated, bool inHostVehicle, bool seatHere, bool meOnFoot) =>
            StoryPull.NeedsPlacing(distance) || (hostSeated && !inHostVehicle && seatHere && meOnFoot);

        /// <summary>The party has this long to take the placing after a join; then HostWorld does it itself, the old way
        /// (a guest on their own, or whose party can't run: never left behind or black).</summary>
        public const int JoinPlaceMs = 6000;
        public static bool PlaceByHostWorld(long sinceMs) => sinceMs >= JoinPlaceMs;

        /// <summary>After the host jumped (HostJump): to them now, behind the black screen, once they're up and not in a
        /// cutscene or loading of their own (that one takes us along anyway), unless we're next to them already.</summary>
        public static bool FollowJump(bool jumped, bool hostHidden, bool hostDown, float distance) =>
            jumped && !hostHidden && !hostDown && StoryPull.NeedsPlacing(distance);

        /// <summary>Respawned: our own player alive again this far or more from where they died (DownState's bring-back
        /// revives us where we fell: not a respawn).</summary>
        public const float RespawnMovedM = 30f;
        /// <summary>After a respawn, the game's own fade-in is waited for this long at most before we're moved.</summary>
        public const int RespawnFadeMs = 4000;
        /// <summary>A respawn not acted on within this is left to the 300 m countdown.</summary>
        public const int RespawnKeepMs = 20000;

        public static bool Respawned(Vec3 diedAt, Vec3 aliveAt) => Vec3.Distance(diedAt, aliveAt) > RespawnMovedM;

        /// <summary>sinceMs after our own respawn: wait (the game's fade-in), go to the host now, or drop it (next to them
        /// already, too long ago, or their cutscene, loading or failed mission covers us and takes us along anyway).</summary>
        public static RespawnStep AfterRespawn(long sinceMs, bool gameFaded, float distance, bool covered)
        {
            if (sinceMs > RespawnKeepMs || covered || !StoryPull.NeedsPlacing(distance)) return RespawnStep.Drop;
            if (gameFaded && sinceMs < RespawnFadeMs) return RespawnStep.Wait;
            return RespawnStep.Go;
        }

        /// <summary>DownState's own move beside the area's owner after the game respawned us (no fade, no ground wait):
        /// only for a player the party doesn't bring back itself (not a guest with the host in story co-op).</summary>
        public static bool DownStateReturns(bool following, bool partyBringsBack) => following && !partyBringsBack;

        /// <summary>Once landed: the black screen stays while the host's cutscene, loading or failed mission still
        /// covers us (the guest didn't lift it from the menu); else it lifts.</summary>
        public static bool StayCovered(bool hostHidden, bool hostFailing, bool lifted) => (hostHidden || hostFailing) && !lifted;
    }

    /// <summary>A guest left on the platform: the host rides as a passenger (a stagecoach, a wagon someone else drives, a
    /// train seat) or stands on a moving train or boat, and it's pulling away while the guest is on foot. A short
    /// countdown (AskMs, Y: now) puts them in a free seat of it, or on board by the host's stand-in (the arrival's Seat
    /// and on-board steps), instead of the 10 s countdown once it's 300 m off. Never for a guest on a horse or in a
    /// vehicle of their own (riding alongside on purpose), nor for a host who drives (they can stop).</summary>
    public sealed class MissedRide
    {
        /// <summary>This far from the host...</summary>
        public const float LeftM = 40f;
        /// <summary>...while their vehicle goes faster than a walk (m/s)...</summary>
        public const float MovingMs = 4f;
        /// <summary>...for this long (not a moment's gap while boarding): missed it.</summary>
        public const int SeenMs = 2500;
        /// <summary>The countdown before boarding: shorter than the 300 m one, the vehicle is getting away.</summary>
        public const int AskMs = 5000;

        long _since = -1;

        /// <summary>The host sits in a vehicle someone else drives (a seat, not the reins).</summary>
        public static bool HostPassenger(PlayerState host) =>
            StoryTravel.HostSeated(host) && host.Seat >= 0 && (host.Flags & StateFlags.Driving) == 0 && !host.Dead;

        /// <summary>The host rides off: as a passenger, or on foot on a moving train or boat.</summary>
        public static bool HostRidesOff(PlayerState host) => HostPassenger(host) || StoryTravel.HostOnMovingFloor(host);

        public static float Speed(PlayerState host) => (float)Math.Sqrt(host.Velocity.X * host.Velocity.X + host.Velocity.Y * host.Velocity.Y);

        /// <summary>Every tick. hostRidesOff/hostSpeed: the host's ride (HostRidesOff); roomHere: our copy of their vehicle
        /// is here with a free seat, or their stand-in is here on our copy of the train (else boarding would only land us
        /// beside the track, and it'd go again); meOnFoot: not on a horse (ours or behind someone), not in any vehicle.
        /// True once missed for SeenMs.</summary>
        public bool Tick(bool hostRidesOff, float hostSpeed, bool roomHere, bool meOnFoot, float distance, long now)
        {
            if (!(hostRidesOff && hostSpeed > MovingMs && roomHere && meOnFoot && distance > LeftM)) { _since = -1; return false; }
            if (_since < 0) _since = now;
            return now - _since >= SeenMs;
        }

        public void Reset() => _since = -1;
    }

    /// <summary>Watches the host's states for a jump: further than JumpM between two states, faster than anything rides.</summary>
    public sealed class HostJump
    {
        /// <summary>Further than this in one go...</summary>
        public const float JumpM = 80f;
        /// <summary>...and faster than this (m/s): a train's top speed is 30, a galloping horse's about 15.</summary>
        public const float MaxSpeed = 60f;
        /// <summary>A jump not followed within this (the host stayed down or behind a fade of their own) is dropped.</summary>
        public const int KeepMs = 5000;

        bool _has;
        Vec3 _last;
        int _lastMs;
        long _jumpedAt = -1;

        /// <summary>How far the last jump went (for the log).</summary>
        public float LastM { get; private set; }

        /// <summary>Every tick with the host's latest state (one already seen is skipped). True on the state that jumped.</summary>
        public bool Seen(Vec3 at, int timeMs, long now)
        {
            if (_has && timeMs == _lastMs) return false;
            // Their mod started again (the clock went back: a save loaded, back from the menu) somewhere else: a jump too,
            // whatever the time between (a loading screen): we go to them. Before, a new start was never one.
            bool restarted = _has && StoryPull.HostRestarted(_lastMs, timeMs) && Vec3.Distance(_last, at) > JumpM;
            bool jumped = _has && (IsJump(_last, _lastMs, at, timeMs) || restarted);
            if (jumped) { _jumpedAt = now; LastM = Vec3.Distance(_last, at); }
            _has = true; _last = at; _lastMs = timeMs;
            return jumped;
        }

        /// <summary>A jump seen within KeepMs that hasn't been followed or dropped.</summary>
        public bool Pending(long now) => _jumpedAt >= 0 && now - _jumpedAt <= KeepMs;

        /// <summary>Followed, or covered by the host's fade (which takes us along by itself).</summary>
        public void Done() => _jumpedAt = -1;

        public void Reset() { _has = false; _jumpedAt = -1; }

        /// <summary>From one state (at fromMs, the host's clock) to the next: a jump. A clock that went back (their mod
        /// started again) is no jump here, just a new start (Seen counts one far away as a jump).</summary>
        public static bool IsJump(Vec3 from, int fromMs, Vec3 to, int toMs)
        {
            float d = Vec3.Distance(from, to);
            int dt = toMs - fromMs;
            return d > JumpM && dt > 0 && d > MaxSpeed * dt / 1000f;
        }
    }

    /// <summary>The host's game clock jumped (a sleep, a wait, a mission setting the hour), seen from two readings of it
    /// (seconds of the day) elapsedMs apart: the clock goes out at once instead of with the next 5 s send.</summary>
    public static class ClockSkip
    {
        /// <summary>The game's clock runs 30 times real time (a game minute every 2 s).</summary>
        public const int Rate = 30;
        /// <summary>More than this (game seconds) ahead of where it should be, or behind at all past it: a skip.</summary>
        public const int SlackS = 600;

        public static bool Jumped(int prevS, int nowS, long elapsedMs)
        {
            int delta = ((nowS - prevS) % 86400 + 86400) % 86400;   // forward round the day
            if (delta > 43200) delta -= 86400;                       // or back, the short way
            long expected = elapsedMs < 0 ? 0 : elapsedMs * Rate / 1000;
            return delta > expected + SlackS || delta < -SlackS;
        }
    }
}
