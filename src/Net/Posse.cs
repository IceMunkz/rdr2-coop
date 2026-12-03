// Fighting as a posse (0.9.0-beta.20; game side: src/Mod/PosseCombat.cs, run by the game that owns the area).
//
// Shared fire ([Gameplay] SplitAggro): story scripts and the game's own combat AI aim at the one player they know,
// so every enemy in a fight shot at the host while the guests' stand-ins stood by untouched ("like a ghost").
// Once a fight is on, the owner's game hands some of its enemies a guest instead: an enemy that a guest is
// clearly nearer to fights that guest, and when the host still draws more than a fair share, the enemies nearest
// a guest go over until it's even. Nobody is taken from a fight he just got: a choice holds HoldMs. A guest who
// goes down (or plays a mission companion, which draws its own fire) is given nobody, and his enemies go back to
// the host.
//
// Posse difficulty ([Gameplay] PosseDifficulty, off unless asked for): story fights are made for one man; with
// partners who revive each other they are no contest. With it on, the owner's enemies shoot straighter and hit
// harder for each partner in the area, up to three partners.
using System;
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public struct AggroEnemy
    {
        public int Key;          // the owner's handle
        public Vec3 Position;
        public byte Target;      // who it fights now: a player id, or AggroSplit.Other (someone else, nobody we know)
        public bool Shared;      // an enemy of the whole posse (a mission's, a gang's). False: a quarrel of one player's
                                 // (a lawman after one outlaw, a man he taunted): never moved
    }

    public struct AggroPlayer
    {
        public byte Id;
        public Vec3 Position;
        public bool CanFight;    // not down, dead, in a cutscene, or playing a mission companion
    }

    public sealed class AggroSplit
    {
        public const byte Other = 255;
        public const int HoldMs = 8000;
        public const float NearerBy = 0.75f;   // a guest within 75% of the host's distance is "clearly nearer"
        public const float MaxGuestDistance = 60f;

        readonly Dictionary<int, long> _chosenAt = new Dictionary<int, long>();

        /// <summary>Which enemies should fight someone else now: (enemy, player id). host: the owner's own id.
        /// Only enemies fighting a player already are moved (stealth and calm people stay as they are).</summary>
        public List<KeyValuePair<int, byte>> Plan(IList<AggroEnemy> enemies, IList<AggroPlayer> players, byte host, long now)
        {
            var moves = new List<KeyValuePair<int, byte>>();
            var alive = new HashSet<int>();
            foreach (var e in enemies) alive.Add(e.Key);
            foreach (var k in new List<int>(_chosenAt.Keys)) if (!alive.Contains(k)) _chosenAt.Remove(k);

            AggroPlayer hostP = default(AggroPlayer);
            bool haveHost = false;
            var guests = new List<AggroPlayer>();
            foreach (var p in players)
            {
                if (p.Id == host) { hostP = p; haveHost = true; }
                else if (p.CanFight) guests.Add(p);
            }
            if (!haveHost) return moves;

            var target = new Dictionary<int, byte>();
            var all = enemies;
            enemies = new List<AggroEnemy>();
            foreach (var e in all) if (e.Shared) { enemies.Add(e); target[e.Key] = e.Target; }

            // Enemies on a guest who can't fight now go back to the host (or the nearest guest who can).
            foreach (var e in enemies)
            {
                if (e.Target == host || e.Target == Other) continue;
                bool ok = false;
                foreach (var g in guests) if (g.Id == e.Target) { ok = true; break; }
                if (ok) continue;
                byte to = hostP.CanFight || guests.Count == 0 ? host : Nearest(e.Position, guests).Id;
                Move(moves, target, e.Key, to, now);
            }
            if (guests.Count == 0) return moves;

            // A guest clearly nearer than the host takes that enemy.
            foreach (var e in enemies)
            {
                if (target[e.Key] != host || Holding(e.Key, now)) continue;
                var g = Nearest(e.Position, guests);
                float dg = Vec3.Distance(e.Position, g.Position), dh = Vec3.Distance(e.Position, hostP.Position);
                if (dg <= MaxGuestDistance && (!hostP.CanFight || dg < dh * NearerBy)) Move(moves, target, e.Key, g.Id, now);
            }

            // Still more than a fair share on the host: the enemies nearest a guest (relative to the host) go over.
            int fighting = 0, onHost = 0;
            foreach (var e in enemies) if (target[e.Key] != Other) { fighting++; if (target[e.Key] == host) onHost++; }
            int fair = (fighting + guests.Count) / (guests.Count + 1);   // ceil(fighting / players)
            if (onHost > fair)
            {
                var cands = new List<KeyValuePair<float, AggroEnemy>>();
                foreach (var e in enemies)
                {
                    if (target[e.Key] != host || Holding(e.Key, now)) continue;
                    var g = Nearest(e.Position, guests);
                    float dg = Vec3.Distance(e.Position, g.Position);
                    if (dg > MaxGuestDistance) continue;
                    cands.Add(new KeyValuePair<float, AggroEnemy>(dg - Vec3.Distance(e.Position, hostP.Position), e));
                }
                cands.Sort((a, b) => a.Key != b.Key ? a.Key.CompareTo(b.Key) : a.Value.Key.CompareTo(b.Value.Key));
                var load = new Dictionary<byte, int>();
                foreach (var g in guests) load[g.Id] = 0;
                foreach (var e in enemies) if (load.ContainsKey(target[e.Key])) load[target[e.Key]]++;
                foreach (var c in cands)
                {
                    if (onHost <= fair) break;
                    // The guest with the least on him among those near this enemy.
                    byte best = 0; int bestLoad = int.MaxValue; float bestD = float.MaxValue;
                    foreach (var g in guests)
                    {
                        float d = Vec3.Distance(c.Value.Position, g.Position);
                        if (d > MaxGuestDistance) continue;
                        if (load[g.Id] < bestLoad || (load[g.Id] == bestLoad && d < bestD)) { best = g.Id; bestLoad = load[g.Id]; bestD = d; }
                    }
                    if (bestLoad == int.MaxValue || bestLoad >= fair) continue;
                    Move(moves, target, c.Value.Key, best, now);
                    load[best]++; onHost--;
                }
            }
            return moves;
        }

        public void Clear() => _chosenAt.Clear();

        bool Holding(int key, long now) => _chosenAt.TryGetValue(key, out long at) && now - at < HoldMs;

        void Move(List<KeyValuePair<int, byte>> moves, Dictionary<int, byte> target, int key, byte to, long now)
        {
            if (target[key] == to) return;
            target[key] = to;
            _chosenAt[key] = now;
            moves.RemoveAll(m => m.Key == key);
            moves.Add(new KeyValuePair<int, byte>(key, to));
        }

        static AggroPlayer Nearest(Vec3 at, List<AggroPlayer> ps)
        {
            AggroPlayer best = ps[0]; float bd = float.MaxValue;
            foreach (var p in ps)
            {
                float d = Vec3.Distance(at, p.Position);
                if (d < bd || (d == bd && p.Id < best.Id)) { bd = d; best = p; }
            }
            return best;
        }
    }

    public static class PosseScale
    {
        public const int MaxPartners = 3;

        /// <summary>How much harder the owner's enemies hit with this many partners in the area (0: the game's own).</summary>
        public static float Damage(int partners) => 1f + 0.25f * Clamp(partners);

        /// <summary>How much straighter they shoot: added to each enemy's accuracy (0-100), with partners.</summary>
        public static int AccuracyAdd(int partners) => 8 * Clamp(partners);

        public static int Accuracy(int own, int partners) => Math.Max(0, Math.Min(100, own + AccuracyAdd(partners)));

        static int Clamp(int partners) => Math.Max(0, Math.Min(MaxPartners, partners));
    }
}
