// How a stand-in (or an NPC copy) is moved after a network position, the parts that need no game:
// the gait for a speed, how hard to catch up, when to jump instead of walk, how often to re-order a
// horse, the playback clock that slows with our own slow motion, and whether the weapon in a
// stand-in's hand is the one they hold. Peds.Steer and CoopScript do the game side.
using System;

namespace RDR2Coop.Net
{
    public static class Gait
    {
        // The game's own speeds for move blend 1 (walk), 2 (run, canter) and 3 (sprint, gallop), in m/s, measured
        // roughly from Arthur and an average horse. In between, the blend is in between: a jogging partner gets a
        // jog, not a run that overshoots and stops (the old 3 bands: feet skating, stop-start).
        static readonly float[] Human = { 1.5f, 3.8f, 6.2f };
        static readonly float[] Horse = { 2.0f, 7.0f, 11.5f };

        public const float StillSpeed = 0.3f;   // slower than this: standing

        public static float MoveBlend(float speed, bool horse)
        {
            var s = horse ? Horse : Human;
            if (speed <= s[0]) return 1f;
            if (speed <= s[1]) return 1f + (speed - s[0]) / (s[1] - s[0]);
            if (speed <= s[2]) return 2f + (speed - s[1]) / (s[2] - s[1]);
            return 3f;
        }
    }

    public static class Steering
    {
        public const float TeleportDistance = 8f;   // further than this (twice on a horse): jump, don't walk
        const float Gain = 1.2f;                     // per second: a metre behind asks 1.2 m/s more

        // Seconds ahead of their position the stand-in is sent to, so it doesn't stop and start between orders.
        // Horses get more: they are re-ordered less often (HorseRetask), and a reached target makes them pull up.
        public static float Lead(bool horse) => horse ? 0.8f : 0.5f;

        // The speed to ask for: theirs, plus a little to close the gap (behind > 0) or minus a little when
        // ahead, so the stand-in drifts back into place instead of running past and turning round.
        // gap: straight-line distance to where they are.
        public static float DesiredSpeed(float speed, float behind, float gap, bool horse)
        {
            if (speed < Gait.StillSpeed) return Clamp(gap * 1.5f, 1f, horse ? 6f : 4f);   // they stopped: walk or jog the last bit
            float boost = Clamp(behind * Gain, -0.4f * speed, horse ? 4f : 2.5f);
            return speed + boost;
        }

        // Whether to put it where they are at once: far behind out of sight, hopelessly far in sight, or
        // straight after our own slow motion (catchingUp), when the gap is the clock's, not their running.
        public const int CatchUpMs = 2000;   // in view and still further than that behind after this long: snap (Erekle2909)
        public static bool ShouldSnap(float gap, bool horse, bool onScreen, bool catchingUp, long behindMs = 0)
        {
            float at = TeleportDistance * (horse ? 2f : 1f);
            return gap > at && (gap > at * 4f || !onScreen || catchingUp || behindMs > CatchUpMs);
        }

        // A stand-in that stood still is told to stand once and then left be (its idle animations play).
        public static bool Arrived(float speed, float gap, bool horse) => speed < Gait.StillSpeed && gap < (horse ? 1f : 0.6f);

        // A horse given the same order again changes its gait each time (the jitter on horseback): only when the
        // way or the pace has really changed, or every two and a half retask periods to stay on course.
        public static bool HorseRetask(long sinceMs, int retaskMs, float turnDegrees, float blendChange) =>
            sinceMs >= retaskMs && (Math.Abs(turnDegrees) > 12f || Math.Abs(blendChange) > 0.35f || sinceMs >= retaskMs * 5 / 2);

        // Degrees from heading a to heading b, -180..180.
        public static float Turn(float a, float b) => ((b - a) % 360f + 540f) % 360f - 180f;

        // Heading of a flat direction, the game's way (0 north, 90 west).
        public static float HeadingOf(float dx, float dy) => (float)(Math.Atan2(-dx, dy) * 180.0 / Math.PI + 360.0) % 360f;

        // Two snapshots this far apart this quickly are a teleport (fast travel, a respawn, a script moving them),
        // never walked or blended through. 60 m/s is faster than any train or horse; under 12 m a quick blend does no harm.
        public const float JumpMetres = 12f;
        public static bool IsJump(float metres, float seconds) => metres > JumpMetres && metres > 60f * Math.Max(seconds, 0.001f);

        static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
    }

    // The clock partners' movement is played back by. It runs with our game: in our own slow motion (Dead Eye,
    // the weapon wheel, a kill cam) at our game's speed, so their stand-ins slow with the world round them
    // instead of sprinting ahead of it; afterwards at double speed until it has caught up, or in one jump when
    // it is too far behind (Jumped: the stand-ins may then be put in place even in view).
    public sealed class PlaybackClock
    {
        public const int MaxLagMs = 1500;    // further behind than this once normal again: jump
        public const int MaxHoldMs = 3000;   // never further behind than the interpolator keeps (128 states, ~4 s)
        const float CatchUp = 2f;
        double _virtual;
        long _lastReal;
        bool _started;

        public bool Jumped { get; private set; }
        public long LagMs => _started ? (long)(_lastReal - _virtual) : 0;

        // rate: our game's speed against real time (1 normal), from SlowMoRules.PlaybackRate.
        public long Advance(long realNow, float rate)
        {
            Jumped = false;
            if (!_started || realNow - _lastReal < 0 || realNow - _lastReal > 2000)
            {
                // First call, or a pause of ours (menu, loading): nothing to play back through.
                _started = true;
                _virtual = realNow;
                _lastReal = realNow;
                return realNow;
            }
            long dt = realNow - _lastReal;
            _lastReal = realNow;
            bool normal = rate >= 0.98f;
            if (rate < 0.05f) rate = 0.05f;
            _virtual += dt * (normal ? CatchUp : Math.Min(rate, 1f));
            if (_virtual > realNow) _virtual = realNow;
            double lag = realNow - _virtual;
            if (normal && lag > MaxLagMs) { _virtual = realNow; Jumped = true; }
            else if (lag > MaxHoldMs) _virtual = realNow - MaxHoldMs;
            return (long)_virtual;
        }

        public void Reset() => _started = false;
    }

    public static class WeaponShow
    {
        // Whether a stand-in shows what its player holds: that weapon, or empty hands for none.
        public static bool Shows(uint wanted, uint held, uint unarmed) =>
            wanted == 0 || wanted == unarmed ? held == 0 || held == unarmed : held == wanted;

        // After this many failed tries at a weapon the stand-in can't be made to hold (thrown ones: dynamite,
        // fire bottles, throwing knives), it is tried only every few seconds: each try put it in and out of
        // the stand-in's hand ("aiming with the stand-in's 00000000 / A2719263", 2 Dec).
        public const int QuickTries = 6;
        public static int RetryMs(int misses) => misses < QuickTries ? 300 : 4000;

        // Whether the stand-in's hands should hold their weapon now: not in a seat, a scenario or an emote, not
        // carrying, swimming, climbing, falling, diving or lying down, and not behind a rider (ride double).
        // Then a weapon missing from its hand is taken away by the game, not by what they do, and is given back.
        public static bool HandsFree(PlayerState s) =>
            s.VehicleId == 0 && s.Scenario == 0 && s.Carrying == 0 && s.RidingWith == 0
            && (s.Flags & (StateFlags.Downed | StateFlags.Dead | StateFlags.InCutscene)) == 0
            && (s.Pose & (PoseFlags.Swimming | PoseFlags.Climbing | PoseFlags.Falling | PoseFlags.Ragdoll | PoseFlags.Diving | PoseFlags.Evading)) == 0;
    }
}
