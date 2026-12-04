// Where a player lands when the mod moves them to a partner (3 Dec: guests brought to the host turned up on tables,
// wagons, horses, chairs, roofs, shelves, in trees and on the host's head). The old spot was 2.5 m behind the host,
// dropped onto whatever GET_GROUND_Z_FOR_3D_COORD found from 20 m above it: the highest surface there. Now a few
// spots round the host are tried in turn and the first one with clear floor at the host's own level wins.
// Pure: the game side (Mod/Landing.cs) probes the world and asks these rules.
using System;
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public static class Landing
    {
        /// <summary>Highest the floor of a spot may be above the host's floor: a step or a gentle slope, never a chair
        /// seat (about 0.45 m), a table (0.8), a wagon bed (1.0) or a horse (1.5).</summary>
        public const float MaxRise = 0.4f;
        /// <summary>Lowest it may be below: down a few steps or a slope, not off a balcony or a roof edge.</summary>
        public const float MaxDrop = 1.5f;
        /// <summary>The probes start this high above the host's floor: head room, and nothing above it counts (roofs,
        /// branches, shelves overhead).</summary>
        public const float ProbeTop = 1.9f;
        /// <summary>A body's width: the floor must be clear this far round the spot too (a tree trunk, a table edge).</summary>
        public const float BodyRadius = 0.3f;

        /// <summary>Offsets from the host (x right, y ahead of them) in the order tried: behind first (out of the
        /// host's way, as before), then beside, ahead, and a wider ring. Each guest slot starts on its own side so
        /// two guests don't take the same spot.</summary>
        public static IEnumerable<(float right, float ahead)> Offsets(byte slot)
        {
            float side = slot == 0 ? 0f : ((slot % 3) - 1) * 2f;
            yield return (side, -2.5f);
            yield return (side - 1.5f, -2.2f);
            yield return (side + 1.5f, -2.2f);
            yield return (-2.2f, 0f);
            yield return (2.2f, 0f);
            yield return (0f, 2.5f);
            yield return (0f, -4f);
            yield return (-3.5f, -2f);
            yield return (3.5f, -2f);
            yield return (-3.5f, 2f);
            yield return (3.5f, 2f);
        }

        /// <summary>World position of an offset for a host at `at` facing `heading` degrees (the game's: 0 = north,
        /// counter-clockwise).</summary>
        public static Vec3 At(Vec3 at, float heading, (float right, float ahead) o)
        {
            double r = heading * Math.PI / 180.0;
            float fx = (float)-Math.Sin(r), fy = (float)Math.Cos(r);   // facing
            float rx = fy, ry = -fx;                                    // to their right
            return new Vec3(at.X + fx * o.ahead + rx * o.right, at.Y + fy * o.ahead + ry * o.right, at.Z);
        }

        /// <summary>Whether a floor found at `floor` (the first thing hit going down from ProbeTop) is somewhere to
        /// stand for a host whose floor is `hostFloor`.</summary>
        public static bool Standable(float hostFloor, float? floor) => Standable(hostFloor, floor, MaxDrop);

        /// <summary>The same with a drop of at most maxDrop (on a moving train or boat: StoryTravel.OnBoardDrop).</summary>
        public static bool Standable(float hostFloor, float? floor, float maxDrop) =>
            floor.HasValue && floor.Value <= hostFloor + MaxRise && floor.Value >= hostFloor - maxDrop;
    }
}
