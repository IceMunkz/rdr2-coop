// Finds the people and vehicles near some points. ScriptHookRDR2's pool
// lists (World.GetAllPeds/GetAllVehicles) fail at random and then return
// nothing for long stretches, so this asks the game itself: a sphere volume
// around each point and the entities inside it, merged with the pool list
// whenever that does work.
using System.Collections.Generic;
using RDR2;
using RDR2.Math;
using RDR2.Native;

namespace RDR2Coop.Mod
{
    static class EntityScan
    {
        // _GET_ENTITIES_IN_VOLUME entity types.
        public const int PedType = 1, VehicleType = 2, ObjectType = 3;

        public static List<int> Peds(IEnumerable<Vector3> points, float radius) => Scan(points, radius, PedType);
        public static List<int> Vehicles(IEnumerable<Vector3> points, float radius) => Scan(points, radius, VehicleType);
        public static List<int> Objects(Vector3 centre, float radius)
        {
            var found = new HashSet<int>();
            InVolume(centre, radius, ObjectType, found);
            found.Remove(0);
            return new List<int>(found);
        }

        static List<int> Scan(IEnumerable<Vector3> points, float radius, int type)
        {
            var found = new HashSet<int>();
            foreach (var p in points) InVolume(p, radius, type, found);
            // Whatever the pool list adds (when it works) is welcome too.
            if (type == PedType) foreach (var x in World.GetAllPeds()) found.Add(x.Handle);
            else foreach (var x in World.GetAllVehicles()) found.Add(x.Handle);
            found.Remove(0);
            return new List<int>(found);
        }

        // One sphere for every scan, moved and resized each time. Creating and deleting a volume per scan (hundreds a
        // second across the mod) ran the game's volume pool dry in busy mission cutscenes: CREATE_VOLUME_SPHERE then
        // threw inside the game and ScriptHook stopped the mod (hunting1, RCHNT1_MCS1B), or the game closed.
        // (Erekle2909's fork, 0.9.0-beta.26.)
        static int _volume;
        static long _volumeOffUntilMs;
        static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

        static int Volume(Vector3 centre, float d)
        {
            if (Clock.ElapsedMilliseconds < _volumeOffUntilMs) return 0;
            try
            {
                if (_volume != 0 && VOLUME.DOES_VOLUME_EXIST(_volume))
                {
                    VOLUME.SET_VOLUME_COORDS(_volume, centre);
                    VOLUME.SET_VOLUME_SCALE(_volume, new Vector3(d, d, d));
                    return _volume;
                }
                _volume = VOLUME.CREATE_VOLUME_SPHERE(centre, new Vector3(0f, 0f, 0f), new Vector3(d, d, d));
                if (_volume == 0) VolumeOff("the game gave no volume");
                return _volume;
            }
            catch (System.Runtime.InteropServices.SEHException)
            {
                _volume = 0;
                VolumeOff("the game refused a volume");
                return 0;
            }
        }

        static void VolumeOff(string why)
        {
            _volumeOffUntilMs = Clock.ElapsedMilliseconds + 5000;   // the pool lists alone for a while
            CoopScript.Log($"entity scan: {why}; using the pool lists for 5 s");
        }

        /// <summary>Drop the shared volume (script stop / reload).</summary>
        public static void Release()
        {
            try { if (_volume != 0 && VOLUME.DOES_VOLUME_EXIST(_volume)) VOLUME.DELETE_VOLUME(_volume); }
            catch (System.Runtime.InteropServices.SEHException) { }
            _volume = 0;
        }

        static void InVolume(Vector3 centre, float radius, int type, HashSet<int> into)
        {
            float d = radius * 2f;   // volume scale is the full size, not the radius
            int volume = Volume(centre, d);
            if (volume == 0) return;
            int set = ItemSets.Get(ItemSets.Scan);
            try
            {
                ENTITY._GET_ENTITIES_IN_VOLUME(volume, set, type);
                int n = ITEMSET.GET_ITEMSET_SIZE(set);
                for (int i = 0; i < n; i++) into.Add(ITEMSET.GET_INDEXED_ITEM_IN_ITEMSET(i, set));
            }
            finally
            {
                ItemSets.Done(set);
            }
        }
    }
}
