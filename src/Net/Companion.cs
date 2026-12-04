// Companion play in the host's story missions (0.9.0-beta.8.6, Mod/MissionCompanion.cs).
// Story missions are scripted for the player plus companions (Dutch, Bill...): while the host
// runs a mission and party members are near, each guest takes one companion over — the host's
// game drives that mission ped after the guest's own player state, so the mission still sees
// exactly its cast and the guest rides, shoots and brawls as the companion. The companion leaves
// the host's world stream meanwhile (the guest's own stand-in carries the picture for everyone
// else), so the assignment only has to be the same on every game: this pure pairing is all the
// wire needs beyond a NoticeKind.Companion "you play <name>" line.
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public static class Companion
    {
        // Guests by rising id take companions by rising handle; every game computes the same
        // pairs from the same inputs, so nothing about the pairing crosses the wire.
        public static List<KeyValuePair<byte, int>> Assign(IReadOnlyList<byte> guests, IReadOnlyList<int> companions) =>
            Assign(guests, companions, null);

        // The same, keeping who already plays whom (the host's MissionCompanion passes its pairs): a guest keeps their
        // companion while it's still one of the mission's fighters, and only guests without one take the free ones,
        // by rising id and handle. Before, pairs went by position in the sorted lists: one more ally joining the fight
        // with a lower handle, or one dropping out, moved every guest to another companion mid-fight, and each move
        // cleared both peds' tasks (two companions standing idle while the mission waited for them).
        public static List<KeyValuePair<byte, int>> Assign(IReadOnlyList<byte> guests, IReadOnlyList<int> companions, IReadOnlyDictionary<byte, int> current)
        {
            var g = new List<byte>(guests); g.Sort();
            var c = new List<int>(companions); c.Sort();
            var pairs = new List<KeyValuePair<byte, int>>(System.Math.Min(g.Count, c.Count));
            var used = new HashSet<int>();
            var placed = new HashSet<byte>();
            if (current != null)
                foreach (byte id in g)
                    if (current.TryGetValue(id, out int ped) && c.Contains(ped) && used.Add(ped)) { pairs.Add(new KeyValuePair<byte, int>(id, ped)); placed.Add(id); }
            int next = 0;
            foreach (byte id in g)
            {
                if (placed.Contains(id)) continue;
                while (next < c.Count && used.Contains(c[next])) next++;
                if (next >= c.Count) break;
                used.Add(c[next]);
                pairs.Add(new KeyValuePair<byte, int>(id, c[next]));
            }
            pairs.Sort((a, b) => a.Key.CompareTo(b.Key));
            return pairs;
        }
    }
}
