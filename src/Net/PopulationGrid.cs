// Population grid ([Gameplay] PopulationGrid, needs Bubbles; RedM's idea, docs/REDM-COMPARISON.md section 4 item 4:
// OneSync splits the map into cells and one client per cell is its "population owner", so ambient people are
// spawned once). Instead of BubbleCrowd's circles (a lower-priority game stops spawning within 200 m of a
// higher-priority player), the map is cut into fixed 160 m squares, and each square near a player gets one owner,
// worked out the same way on every game from what every game has: the linked players' positions (State) and the
// priority order (Authority.Better: the host, then the lowest id). A game spawns ambient life in the squares it
// owns and blocks spawning in the ones it doesn't.
//
// Owner of a square: the player nearest it (0 m for anyone standing in it); a tie (two players in the same square)
// goes to the higher priority. The current owner counts Margin metres nearer than it is, so ownership doesn't flip
// back and forth at a square's edge. When the set of players changes (someone links, unlinks, goes away or comes
// back), every square is decided afresh, without the margin: two games that kept their own history would otherwise
// both keep a square they each had before they met.
//
// Why 160 m: a square's blocking volume is the sphere round it (radius 160 * 0.707 = 113 m), about the 120 m spawn
// block BubbleCrowd's volumes used; squares within 200 m (Bubbles.SpawnBlock, the circles' range) are blocked, so at
// most a handful of volumes are needed (8 at most), and a square is small enough that two players 150 m apart each
// keep the ground on their own side.
//
// Everyone has to have it on: games whose setting is on say so every few seconds (NoticeKind.PopulationGrid,
// "grid 160 40": size and margin, so builds with other numbers don't mix); the grid runs only while every other
// player in the session has said so lately. Official 0.9.1 games ignore the notice and never send it, so with one
// of them in the session the circles run, as before. Pure.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RDR2Coop.Net
{
    public struct GridCell : IEquatable<GridCell>
    {
        public int X, Y;
        public GridCell(int x, int y) { X = x; Y = y; }
        public bool Equals(GridCell o) => X == o.X && Y == o.Y;
        public override bool Equals(object o) => o is GridCell c && Equals(c);
        public override int GetHashCode() => unchecked(X * 73856093 ^ Y * 19349663);
        public override string ToString() => X.ToString(CultureInfo.InvariantCulture) + "," + Y.ToString(CultureInfo.InvariantCulture);
    }

    public struct GridChange { public GridCell Cell; public byte From, To; }

    public sealed class PopulationGrid
    {
        public const float CellSize = 160f;
        public const float Margin = 40f;                     // the current owner counts this much nearer
        public const float BlockRange = Bubbles.SpawnBlock;  // squares we block: within this of our player (200 m)
        public const float TrackRange = 400f;                // squares we keep an owner for (about the unlink range)
        public const int MaxBlocked = 8;                     // volumes at most (the game's volume pool is small)
        public static readonly float VolumeRadius = CellSize * 0.7072f;   // the sphere round a square

        readonly Dictionary<GridCell, byte> _owners = new Dictionary<GridCell, byte>();
        string _players = "";

        public static GridCell CellOf(Vec3 p) => new GridCell((int)Math.Floor(p.X / CellSize), (int)Math.Floor(p.Y / CellSize));

        /// <summary>The middle of a square, at height z.</summary>
        public static Vec3 Centre(GridCell c, float z) => new Vec3((c.X + 0.5f) * CellSize, (c.Y + 0.5f) * CellSize, z);

        /// <summary>Flat distance from p to the square: 0 inside it.</summary>
        public static float Distance(GridCell c, Vec3 p)
        {
            float x0 = c.X * CellSize, y0 = c.Y * CellSize;
            float dx = Math.Max(Math.Max(x0 - p.X, p.X - (x0 + CellSize)), 0f);
            float dy = Math.Max(Math.Max(y0 - p.Y, p.Y - (y0 + CellSize)), 0f);
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>The squares within range of p (flat distance to the square).</summary>
        public static IEnumerable<GridCell> Near(Vec3 p, float range)
        {
            var c = CellOf(p);
            int n = (int)Math.Ceiling(range / CellSize);
            for (int x = c.X - n; x <= c.X + n; x++)
                for (int y = c.Y - n; y <= c.Y + n; y++)
                {
                    var cell = new GridCell(x, y);
                    if (Distance(cell, p) <= range) yield return cell;
                }
        }

        /// <summary>Who owns the square: the nearest player, the current owner counting Margin nearer; a tie to the
        /// higher priority (the host, then the lowest id). current 0: none yet. 0 when there are no players.</summary>
        public static byte Owner(GridCell cell, IDictionary<byte, Vec3> players, byte host, byte current)
        {
            byte best = 0;
            float bestD = float.MaxValue;
            foreach (var kv in players)
            {
                float d = Distance(cell, kv.Value);
                if (kv.Key == current) d = Math.Max(0f, d - Margin);
                if (best == 0 || d < bestD || (d == bestD && Authority.Better(kv.Key, best, host))) { best = kv.Key; bestD = d; }
            }
            return best;
        }

        /// <summary>Works out the owners round our player and returns the squares we block, nearest first, at most
        /// MaxBlocked. players: us and the linked players to count (not away, their world arriving), by id. changes:
        /// squares we already had whose owner changed.</summary>
        public List<GridCell> Update(byte me, IDictionary<byte, Vec3> players, byte host, List<GridChange> changes)
        {
            if (!players.TryGetValue(me, out var myPos)) { _owners.Clear(); _players = ""; return new List<GridCell>(); }
            string who = string.Join(",", players.Keys.OrderBy(k => k));
            bool fresh = who != _players;   // someone came or went: decided afresh on every game alike
            _players = who;
            var was = new Dictionary<GridCell, byte>(_owners);
            _owners.Clear();
            foreach (var cell in Near(myPos, TrackRange))
            {
                byte cur = !fresh && was.TryGetValue(cell, out var c) ? c : (byte)0;
                byte owner = Owner(cell, players, host, cur);
                _owners[cell] = owner;
                if (changes != null && was.TryGetValue(cell, out var before) && before != owner) changes.Add(new GridChange { Cell = cell, From = before, To = owner });
            }
            return Blocked(me, myPos);
        }

        /// <summary>The squares near us (BlockRange) that another player owns, nearest first, at most MaxBlocked.</summary>
        public List<GridCell> Blocked(byte me, Vec3 myPos) =>
            _owners.Where(kv => kv.Value != 0 && kv.Value != me && Distance(kv.Key, myPos) <= BlockRange)
                   .Select(kv => kv.Key).OrderBy(c => Distance(c, myPos)).ThenBy(c => c.X).ThenBy(c => c.Y).Take(MaxBlocked).ToList();

        /// <summary>The owner we have for a square, 0 if we don't track it.</summary>
        public byte OwnerOf(GridCell cell) => _owners.TryGetValue(cell, out var o) ? o : (byte)0;

        public void Clear() { _owners.Clear(); _players = ""; }
    }

    /// <summary>Who has the population grid on: the "grid 160 40" notices, every AnnounceEveryMs from each game with
    /// the setting on, good for FreshMs.</summary>
    public sealed class GridAnnounce
    {
        public const long AnnounceEveryMs = 3000, FreshMs = 10000;
        public static readonly string Text = string.Format(CultureInfo.InvariantCulture, "grid {0:0} {1:0}", PopulationGrid.CellSize, PopulationGrid.Margin);
        readonly Dictionary<byte, long> _heard = new Dictionary<byte, long>();

        /// <summary>A notice from a player: only our own numbers count (another size or margin would split the map
        /// differently).</summary>
        public void OnNotice(byte from, string text, long now)
        {
            if ((text ?? "").Trim() == Text) _heard[from] = now;
            else _heard.Remove(from);
        }

        /// <summary>Has every one of these players said so within FreshMs? Players not among them are forgotten (an id
        /// given to someone new starts unheard).</summary>
        public bool Everyone(ICollection<byte> others, long now)
        {
            foreach (var id in _heard.Keys.Where(id => !others.Contains(id)).ToList()) _heard.Remove(id);
            foreach (var id in others)
                if (!_heard.TryGetValue(id, out var at) || now - at > FreshMs) return false;
            return true;
        }

        /// <summary>The first of these players we haven't heard it from lately (for the log), 0 for none.</summary>
        public byte Missing(IEnumerable<byte> others, long now)
        {
            foreach (var id in others)
                if (!_heard.TryGetValue(id, out var at) || now - at > FreshMs) return id;
            return 0;
        }
    }
}
