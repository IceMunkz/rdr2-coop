// Item sets the mod fills with the game's entity lists (entities in a volume, things on a horse). Every
// fatal crash in players' beta.19 logs (4 installs, 3 Dec) was the game's CREATE_ITEMSET throwing in the
// middle of a session, host and guest of one party in the same second: the game's own item sets were
// running out. So each caller makes its set once and empties it for the next use, instead of making and
// destroying one every few seconds.
using RDR2.Native;

namespace RDR2Coop.Mod
{
    static class ItemSets
    {
        public const int Scan = 0, Carrying = 1, HorseStow = 2;
        static readonly int[] _sets = new int[3];

        // The caller's set, empty. A set the game dropped (a load, a reload of ours) is made again.
        public static int Get(int slot)
        {
            int set = _sets[slot];
            if (set != 0 && ITEMSET.IS_ITEMSET_VALID(set)) { ITEMSET._CLEAR_ITEMSET(set); return set; }
            set = _sets[slot] = ITEMSET.CREATE_ITEMSET(true);
            CoopScript.Log($"item set {slot}: made ({set})");
            return set;
        }

        // Emptied after use, so the entities it lists aren't held by it.
        public static void Done(int set)
        {
            if (set != 0 && ITEMSET.IS_ITEMSET_VALID(set)) ITEMSET._CLEAR_ITEMSET(set);
        }
    }
}
