// Free world (test mode, docs/free-world-design.md): a server-run room with no host. Every player plays their own
// save; the server keeps the world's clock and its record of who owns what (src/Net/WorldRecord.cs). A free-world
// server refuses builds without the free-world feature bit in their Hello, so only free-world rooms keep older builds
// out; story co-op rooms see the same packets as before. Pure: the wire for packet type 17, the clock, and the game's
// side of the id blocks. The server's side runs in Relay.cs and, as its Python twin, in server/relay.py.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RDR2Coop.Net
{
    public static class FreeWorld
    {
        public const byte FeatureFreeWorld = 1;          // Hello: this build can play a free world
        public const byte Features = FeatureFreeWorld;   // what this build sends
        public const byte ModeFreeWorld = 1;             // Welcome: the room is a free world

        // A Reject's reason is cut at 32 bytes (Relay.ShortString): older builds show it as "disconnected (refused: ...)".
        public const string Refusal = "open world: needs a newer mod";

        /// <summary>Does a free-world server let this Hello in? Its features byte must say it can play one.</summary>
        public static bool Admits(byte features) => (features & FeatureFreeWorld) != 0;
    }

    // FreeWorld packet kinds (the body's first byte). Server -> game below 20, game -> server from 20.
    public enum FwKind : byte
    {
        Clock = 1,      // server -> all: u32 game seconds of the day
        Ids = 2,        // server -> one: u16 first id, u16 count (a block of entity ids to use)
        Rank = 3,       // server -> all: u8 n, n x u8 player id (spawn order, best first)
        Offer = 4,      // server -> the new owner: u8 n, n x (u16 id, u8 from): promote your copy and answer Took
        Owner = 5,      // server -> all: u8 n, n x (u16 id, u8 owner, u8 from): committed hand-overs
        Restore = 6,    // server -> one: u8 n, n x entry: spawn these (dormant, nobody near) and answer Took
        Report = 20,    // game -> server: u8 n, n x entry (the entities it owns and simulates)
        Gone = 21,      // game -> server: u8 n, n x (u16 id, u8 GoneReason)
        Took = 22,      // game -> server: u8 n, n x u16 id
        Refuse = 23,    // game -> server: u8 n, n x u16 id (an offer it had no copy for)
        Claim = 24,     // game -> server: u8 n, n x u16 id (it took a copy for its own: got on a copy horse)
        NeedIds = 25,   // game -> server: its id pool runs low
    }

    public enum FwEntityKind : byte { Human = 1, Animal = 2, Horse = 3, Vehicle = 4 }

    [Flags]
    public enum FwEntityFlags : byte
    {
        None = 0,
        Dead = 1,
        Mission = 2,    // a story mission's own: never handed over or kept
        Ridden = 4,     // a horse an NPC rides (it goes with its rider: not kept on its own)
    }

    public enum GoneReason : byte { Culled = 1, Destroyed = 2 }

    // One entity in a Report or a Restore: 24 bytes on the wire.
    public struct FwEntry
    {
        public ushort Id;
        public FwEntityKind Kind;
        public FwEntityFlags Flags;
        public uint Model;
        public Vec3 Position;
        public float Heading;

        public const int WireSize = 24;
        public bool Dead => (Flags & FwEntityFlags.Dead) != 0;
        public bool Mission => (Flags & FwEntityFlags.Mission) != 0;
    }

    // The time of day the server keeps: from a start (the world file, else 09:00) at the game's own rate,
    // 2 real seconds a game minute (30 game seconds a real second).
    public static class WorldClock
    {
        public const int DaySeconds = 86400;
        public const int GameSecondsPerRealSecond = 30;
        public const int DefaultStart = 9 * 3600;
        public const int SendEveryS = 10;

        /// <summary>The game time of day, in seconds, `elapsed` real seconds after `start`.</summary>
        public static int At(int start, double elapsed)
        {
            long s = (long)start + (long)Math.Floor(Math.Max(0, elapsed) * GameSecondsPerRealSecond);
            return (int)(((s % DaySeconds) + DaySeconds) % DaySeconds);
        }

        /// <summary>"HH:MM" (or "HH:MM:SS") to seconds of the day; -1 when it isn't a time.</summary>
        public static int Parse(string text)
        {
            var f = (text ?? "").Trim().Split(':');
            if (f.Length < 2 || f.Length > 3) return -1;
            if (!int.TryParse(f[0], out int h) || !int.TryParse(f[1], out int m) || h < 0 || h > 23 || m < 0 || m > 59) return -1;
            int sec = 0;
            if (f.Length == 3 && (!int.TryParse(f[2], out sec) || sec < 0 || sec > 59)) return -1;
            return h * 3600 + m * 60 + sec;
        }

        public static string Format(int seconds) => $"{seconds / 3600:00}:{seconds / 60 % 60:00}";
    }

    // The FreeWorld packet's body, both ways. Every Read returns false (and leaves the outputs empty) for a body
    // that isn't well formed.
    public static class FreeWorldWire
    {
        public const int MaxEntries = 50;   // per Report / Restore packet (50 x 24 bytes: well under the 1400-byte packet)
        public const int MaxIds = 200;      // per Gone / Took / Refuse / Claim / Offer / Owner packet

        public static FwKind KindOf(byte[] body) => body != null && body.Length > 0 ? (FwKind)body[0] : 0;

        public static byte[] Ids(ushort first, ushort count)
        {
            var b = new byte[5];
            b[0] = (byte)FwKind.Ids;
            BitConverter.GetBytes(first).CopyTo(b, 1);
            BitConverter.GetBytes(count).CopyTo(b, 3);
            return b;
        }

        public static bool ReadIds(byte[] body, out ushort first, out ushort count)
        {
            first = count = 0;
            if (body == null || body.Length != 5 || body[0] != (byte)FwKind.Ids) return false;
            first = BitConverter.ToUInt16(body, 1);
            count = BitConverter.ToUInt16(body, 3);
            return first != 0 && count != 0 && first + count - 1 <= ushort.MaxValue;
        }

        public static byte[] Rank(IList<byte> order)
        {
            var ids = (order ?? new List<byte>()).Take(255).ToList();
            var b = new byte[2 + ids.Count];
            b[0] = (byte)FwKind.Rank;
            b[1] = (byte)ids.Count;
            for (int i = 0; i < ids.Count; i++) b[2 + i] = ids[i];
            return b;
        }

        public static bool ReadRank(byte[] body, out List<byte> order)
        {
            order = new List<byte>();
            if (body == null || body.Length < 2 || body[0] != (byte)FwKind.Rank || body.Length != 2 + body[1]) return false;
            for (int i = 0; i < body[1]; i++) order.Add(body[2 + i]);
            return true;
        }

        // Gone / Took / Refuse / Claim: a list of ids (Gone with a reason each).
        public static byte[] IdList(FwKind kind, IList<ushort> ids)
        {
            var list = ids.Take(MaxIds).ToList();
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)kind);
                w.Write((byte)list.Count);
                foreach (var id in list) w.Write(id);
                return ms.ToArray();
            }
        }

        public static bool ReadIdList(byte[] body, FwKind kind, out List<ushort> ids)
        {
            ids = new List<ushort>();
            if (body == null || body.Length < 2 || body[0] != (byte)kind || body.Length != 2 + 2 * body[1]) return false;
            for (int i = 0; i < body[1]; i++) ids.Add(BitConverter.ToUInt16(body, 2 + 2 * i));
            return true;
        }

        public static byte[] Gone(IList<KeyValuePair<ushort, GoneReason>> gone)
        {
            var list = gone.Take(MaxIds).ToList();
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)FwKind.Gone);
                w.Write((byte)list.Count);
                foreach (var g in list) { w.Write(g.Key); w.Write((byte)g.Value); }
                return ms.ToArray();
            }
        }

        public static bool ReadGone(byte[] body, out List<KeyValuePair<ushort, GoneReason>> gone)
        {
            gone = new List<KeyValuePair<ushort, GoneReason>>();
            if (body == null || body.Length < 2 || body[0] != (byte)FwKind.Gone || body.Length != 2 + 3 * body[1]) return false;
            for (int i = 0; i < body[1]; i++)
            {
                var why = (GoneReason)body[4 + 3 * i];
                if (why != GoneReason.Culled && why != GoneReason.Destroyed) continue;   // a later build's reason: not ours to guess
                gone.Add(new KeyValuePair<ushort, GoneReason>(BitConverter.ToUInt16(body, 2 + 3 * i), why));
            }
            return true;
        }

        public static byte[] Offer(IList<KeyValuePair<ushort, byte>> offers)
        {
            var list = offers.Take(MaxIds).ToList();
            var b = new byte[2 + 3 * list.Count];
            b[0] = (byte)FwKind.Offer;
            b[1] = (byte)list.Count;
            for (int i = 0; i < list.Count; i++) { BitConverter.GetBytes(list[i].Key).CopyTo(b, 2 + 3 * i); b[4 + 3 * i] = list[i].Value; }
            return b;
        }

        public static bool ReadOffer(byte[] body, out List<KeyValuePair<ushort, byte>> offers)
        {
            offers = new List<KeyValuePair<ushort, byte>>();
            if (body == null || body.Length < 2 || body[0] != (byte)FwKind.Offer || body.Length != 2 + 3 * body[1]) return false;
            for (int i = 0; i < body[1]; i++) offers.Add(new KeyValuePair<ushort, byte>(BitConverter.ToUInt16(body, 2 + 3 * i), body[4 + 3 * i]));
            return true;
        }

        public struct OwnerChange { public ushort Id; public byte Owner, From; }

        public static byte[] Owner(IList<OwnerChange> changes)
        {
            var list = changes.Take(MaxIds).ToList();
            var b = new byte[2 + 4 * list.Count];
            b[0] = (byte)FwKind.Owner;
            b[1] = (byte)list.Count;
            for (int i = 0; i < list.Count; i++) { BitConverter.GetBytes(list[i].Id).CopyTo(b, 2 + 4 * i); b[4 + 4 * i] = list[i].Owner; b[5 + 4 * i] = list[i].From; }
            return b;
        }

        public static bool ReadOwner(byte[] body, out List<OwnerChange> changes)
        {
            changes = new List<OwnerChange>();
            if (body == null || body.Length < 2 || body[0] != (byte)FwKind.Owner || body.Length != 2 + 4 * body[1]) return false;
            for (int i = 0; i < body[1]; i++)
                changes.Add(new OwnerChange { Id = BitConverter.ToUInt16(body, 2 + 4 * i), Owner = body[4 + 4 * i], From = body[5 + 4 * i] });
            return true;
        }

        // Report (game -> server) and Restore (server -> game): entries.
        public static byte[] Entries(FwKind kind, IList<FwEntry> entries)
        {
            var list = entries.Take(MaxEntries).ToList();
            using (var ms = new MemoryStream(2 + FwEntry.WireSize * list.Count))
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)kind);
                w.Write((byte)list.Count);
                foreach (var e in list)
                {
                    w.Write(e.Id); w.Write((byte)e.Kind); w.Write((byte)e.Flags); w.Write(e.Model);
                    w.Write(e.Position.X); w.Write(e.Position.Y); w.Write(e.Position.Z); w.Write(e.Heading);
                }
                return ms.ToArray();
            }
        }

        /// <summary>A Report or Restore's entries; ones of a kind this build doesn't know, or with a position that isn't a
        /// number, are left out (the rest still count).</summary>
        public static bool ReadEntries(byte[] body, FwKind kind, out List<FwEntry> entries)
        {
            entries = new List<FwEntry>();
            if (body == null || body.Length < 2 || body[0] != (byte)kind || body.Length != 2 + FwEntry.WireSize * body[1] || body[1] > MaxEntries) return false;
            for (int i = 0; i < body[1]; i++)
            {
                int o = 2 + FwEntry.WireSize * i;
                var e = new FwEntry
                {
                    Id = BitConverter.ToUInt16(body, o), Kind = (FwEntityKind)body[o + 2], Flags = (FwEntityFlags)body[o + 3],
                    Model = BitConverter.ToUInt32(body, o + 4),
                    Position = new Vec3(BitConverter.ToSingle(body, o + 8), BitConverter.ToSingle(body, o + 12), BitConverter.ToSingle(body, o + 16)),
                    Heading = BitConverter.ToSingle(body, o + 20),
                };
                if (e.Id == 0 || e.Kind < FwEntityKind.Human || e.Kind > FwEntityKind.Vehicle) continue;
                if (!Finite(e.Position.X) || !Finite(e.Position.Y) || !Finite(e.Position.Z) || Math.Abs(e.Position.X) > 1e5f || Math.Abs(e.Position.Y) > 1e5f || Math.Abs(e.Position.Z) > 1e5f) continue;
                if (!Finite(e.Heading)) e.Heading = 0;
                entries.Add(e);
            }
            return true;
        }

        static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);

        /// <summary>A long list as packets of at most `per` (none for an empty list).</summary>
        public static List<List<T>> Batches<T>(IList<T> all, int per)
        {
            var batches = new List<List<T>>();
            for (int i = 0; i < all.Count; i += per) batches.Add(all.Skip(i).Take(per).ToList());
            return batches;
        }

        public static byte[] NeedIds() => new[] { (byte)FwKind.NeedIds };

        public static byte[] Clock(int seconds)
        {
            var b = new byte[5];
            b[0] = (byte)FwKind.Clock;
            BitConverter.GetBytes((uint)seconds).CopyTo(b, 1);
            return b;
        }

        public static bool ReadClock(byte[] body, out int seconds)
        {
            seconds = 0;
            if (body == null || body.Length != 5 || body[0] != (byte)FwKind.Clock) return false;
            uint s = BitConverter.ToUInt32(body, 1);
            if (s >= WorldClock.DaySeconds) return false;
            seconds = (int)s;
            return true;
        }
    }
}

namespace RDR2Coop.Net
{
    // The game's side of the server's id blocks: entity ids handed out from the blocks the server leased us, each once
    // (EntityIds keeps a returning handle's old id itself). Asks for more before it runs dry.
    public sealed class IdPool
    {
        public const int AskBelow = 64;
        public const int AskAgainMs = 3000;

        readonly List<(int first, int next, int end)> _blocks = new List<(int, int, int)>();   // end exclusive
        long _askedMs = long.MinValue / 2;

        public int Remaining => _blocks.Sum(b => b.end - b.next);
        public int Blocks => _blocks.Count;

        public void Add(ushort first, ushort count)
        {
            if (first == 0 || count == 0 || first + count - 1 > ushort.MaxValue) return;
            if (_blocks.Any(b => b.first == first)) return;   // the same block twice (a repeat on the wire)
            _blocks.Add((first, first, first + count));
            _askedMs = long.MinValue / 2;   // an answer came: the next ask may go at once
        }

        /// <summary>The next id, or 0 when none is left (the entity waits for the next block).</summary>
        public ushort Next()
        {
            while (_blocks.Count > 0)
            {
                var b = _blocks[0];
                if (b.next < b.end) { _blocks[0] = (b.first, b.next + 1, b.end); return (ushort)b.next; }
                _blocks.RemoveAt(0);
            }
            return 0;
        }

        /// <summary>Time to ask the server for another block (low, and no ask in the last few seconds).</summary>
        public bool ShouldAsk(long nowMs)
        {
            if (Remaining >= AskBelow || nowMs - _askedMs < AskAgainMs) return false;
            _askedMs = nowMs;
            return true;
        }

        public void Clear() { _blocks.Clear(); _askedMs = long.MinValue / 2; }
    }

    public static class FreeWorldRules
    {
        public const float DestroyedWithin = 100f;   // an entity that vanished this close to our player was destroyed (looted, picked up)
        public const float LastingScan = 150f;       // lasting entities this close are reported even with nobody linked

        public static GoneReason WhyGone(float distanceToPlayer) => distanceToPlayer < DestroyedWithin ? GoneReason.Destroyed : GoneReason.Culled;

        /// <summary>A streamed NPC or animal as the record's entry. horse: a horse's model; ridden: someone rides it;
        /// scripted: a game script's own (a mission entity, a known mission role). A player's horse, a mission's ally or
        /// anyone blipped counts as the mission's too: never handed over, never kept.</summary>
        public static FwEntry FromState(EntityState e, bool horse, bool ridden, bool scripted)
        {
            var flags = FwEntityFlags.None;
            if (e.Dead) flags |= FwEntityFlags.Dead;
            if (scripted || (e.Flags & (EntityFlags.PlayerHorse | EntityFlags.Protected | EntityFlags.Blipped)) != 0) flags |= FwEntityFlags.Mission;
            if (ridden) flags |= FwEntityFlags.Ridden;
            var kind = (e.Flags & EntityFlags.Animal) == 0 ? FwEntityKind.Human : horse ? FwEntityKind.Horse : FwEntityKind.Animal;
            return new FwEntry { Id = e.Id, Kind = kind, Flags = flags, Model = e.Model, Position = e.Position, Heading = e.Heading };
        }

        /// <summary>A streamed wagon, cart or boat (a player in it, or a mission's: the mission's own).</summary>
        public static FwEntry FromVehicle(VehicleState v, bool scripted)
        {
            var flags = FwEntityFlags.None;
            if ((v.Flags & VehicleFlags.Destroyed) != 0) flags |= FwEntityFlags.Dead;
            if (scripted || (v.Flags & VehicleFlags.Blipped) != 0) flags |= FwEntityFlags.Mission;
            return new FwEntry { Id = v.Id, Kind = FwEntityKind.Vehicle, Flags = flags, Model = v.Model, Position = v.Position, Heading = v.Rotation.Z };
        }
    }

    // The game's reports to the server, once a second: everything it owns and streams (Report), and what it streamed
    // last time and doesn't now (Gone: destroyed if it vanished near our player, else culled). An empty Report still
    // goes: it tells the server we're reporting, so what we stopped naming goes stale there.
    public sealed class FwReporter
    {
        public const int EveryMs = 1000;

        Dictionary<ushort, Vec3> _last = new Dictionary<ushort, Vec3>();
        long _sentMs = long.MinValue / 2;

        public bool Due(long nowMs) => nowMs - _sentMs >= EveryMs;

        /// <summary>This round's bodies to send. handedAway: ids we gave another game since (no Gone for those).</summary>
        public List<byte[]> Round(IList<FwEntry> current, Vec3 me, long nowMs, ICollection<ushort> handedAway = null)
        {
            _sentMs = nowMs;
            var bodies = new List<byte[]>();
            var batches = FreeWorldWire.Batches(current, FreeWorldWire.MaxEntries);
            if (batches.Count == 0) bodies.Add(FreeWorldWire.Entries(FwKind.Report, new FwEntry[0]));
            foreach (var b in batches) bodies.Add(FreeWorldWire.Entries(FwKind.Report, b));
            var now = new Dictionary<ushort, Vec3>();
            foreach (var e in current) now[e.Id] = e.Position;
            var gone = new List<KeyValuePair<ushort, GoneReason>>();
            foreach (var kv in _last)
                if (!now.ContainsKey(kv.Key) && (handedAway == null || !handedAway.Contains(kv.Key)))
                    gone.Add(new KeyValuePair<ushort, GoneReason>(kv.Key, FreeWorldRules.WhyGone(Vec3.Distance(kv.Value, me))));
            foreach (var b in FreeWorldWire.Batches(gone, FreeWorldWire.MaxIds)) bodies.Add(FreeWorldWire.Gone(b));
            _last = now;
            return bodies;
        }

        public void Clear() { _last.Clear(); _sentMs = long.MinValue / 2; }
    }
}
