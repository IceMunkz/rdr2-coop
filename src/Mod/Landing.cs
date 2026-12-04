// The game side of Net/Landing.cs: probes round the host for clear floor at their level (straight-down lines through
// the spot and a body's width round it, and a line from the host to the spot so nobody lands behind a wall), then
// puts the mover there. Needs the collision there loaded: callers far away move first and land after it loads.
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class LandingSpot
    {
        const int Solid = 1 | 2 | 4 | 8 | 16 | 256;   // map, vehicles, peds and horses, objects, trees and bushes
        const int Walls = 1 | 2 | 16;                 // map, vehicles, objects: not people (the host stands at one end)
        const int ProbeOptions = 7;
        const int Ready = 2;

        /// <summary>The first clear spot round the host (feet height), or null when none (collision not loaded yet,
        /// or a cramped place: the caller falls back). onBoard: the host stands on a moving train or boat
        /// (StoryTravel.HostOnMovingFloor): their floor is that vehicle's, and no spot may be a step down from it (off its
        /// side onto the track or into the water).</summary>
        public static Vector3? Near(Vector3 host, float heading, byte slot, int ignore, bool onBoard = false)
        {
            float maxDrop = onBoard ? StoryTravel.OnBoardDrop : Landing.MaxDrop;
            float hostFloor = Down(host.X, host.Y, host.Z + 0.5f, host.Z - 3f, onBoard ? 1 | 2 : 1, ignore) ?? host.Z - 1f;
            var anchor = new Vec3(host.X, host.Y, host.Z);
            foreach (var o in Landing.Offsets(slot))
            {
                var p = Landing.At(anchor, heading, o);
                float top = hostFloor + Landing.ProbeTop, bottom = hostFloor - maxDrop - 0.5f;
                float? floor = Down(p.X, p.Y, top, bottom, Solid, ignore);
                if (!Landing.Standable(hostFloor, floor, maxDrop)) continue;
                bool clear = true;
                float r = Landing.BodyRadius;
                foreach (var (dx, dy) in new[] { (r, 0f), (-r, 0f), (0f, r), (0f, -r) })
                    if (Down(p.X + dx, p.Y + dy, top, floor.Value - 0.3f, Solid, ignore) is float f && f > floor.Value + Landing.MaxRise) { clear = false; break; }
                if (!clear) continue;
                float mid = hostFloor + 1f;
                if (Hits(host.X, host.Y, mid, p.X, p.Y, mid, Walls, ignore)) continue;   // a wall, a wagon or a tree between
                return new Vector3(p.X, p.Y, floor.Value);
            }
            return null;
        }

        /// <summary>Moves `mover` to a clear spot round the host: true if one was found (else the mover stays put).
        /// onBoard: on a moving train or boat (see Near).</summary>
        public static bool Land(int mover, Vector3 host, float heading, byte slot, string why, bool onBoard = false)
        {
            var at = Near(host, heading, slot, mover, onBoard);
            if (!at.HasValue) return false;
            ENTITY.SET_ENTITY_COORDS(mover, at.Value + new Vector3(0f, 0f, 0.5f), false, false, false, false);
            CoopScript.Log($"{why}: landed at {at.Value} ({at.Value.DistanceTo(host):0.0} m from the host)");
            return true;
        }

        // (0.5 m over the floor, like the old ground snap: the game settles a ped or horse onto it.)
        // The first thing a straight-down line meets, or null.
        static unsafe float? Down(float x, float y, float top, float bottom, int flags, int ignore)
        {
            var hit = Probe(x, y, top, x, y, bottom, flags, ignore);
            return hit.HasValue ? hit.Value.Z : (float?)null;
        }

        static bool Hits(float x1, float y1, float z1, float x2, float y2, float z2, int flags, int ignore) =>
            Probe(x1, y1, z1, x2, y2, z2, flags, ignore).HasValue;

        static unsafe Vector3? Probe(float x1, float y1, float z1, float x2, float y2, float z2, int flags, int ignore)
        {
            int probe = SHAPETEST.START_EXPENSIVE_SYNCHRONOUS_SHAPE_TEST_LOS_PROBE(x1, y1, z1, x2, y2, z2, flags, ignore, ProbeOptions);
            ulong* hit = stackalloc ulong[1];    // a script BOOL is 4 bytes, not C#'s one
            float* end = stackalloc float[6];    // script vectors: x, y and z in 8-byte slots
            float* normal = stackalloc float[6];
            int* entity = stackalloc int[2];
            hit[0] = 0;
            if (probe == 0 || SHAPETEST.GET_SHAPE_TEST_RESULT(probe, (bool*)hit, (Vector3*)end, (Vector3*)normal, entity) != Ready || hit[0] == 0) return null;
            return new Vector3(end[0], end[2], end[4]);
        }
    }
}
