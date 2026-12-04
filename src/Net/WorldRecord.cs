// The free world's record and referee (docs/free-world-design.md; RedM/OneSync's entity ownership, done in story mode).
// The server keeps one entry per shared entity: its server-wide id, the game that owns (simulates) it, what it is and
// where. Once a second it decides who should own what (Handover: the owner keeps it while near, else the nearest player
// with a copy takes it, with gaps and a cooldown so it never flips back and forth), which game may spawn ambient life
// where players overlap (SpawnRank), what's kept when nobody is near (Lasting: bodies, loose horses, wagons) and when a
// kept one is put back (a restore to the nearest player). Ids come from blocks the server leases each game (IdBlocks).
// Pure: no sockets, no clock of its own (`now` in seconds from the caller). Relay.cs runs it for the built-in server;
// server/relay.py has its Python twin, with the same tests: keep them the same.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RDR2Coop.Net
{
    public static class Handover
    {
        public const float KeepWithin = 150f;   // the owner keeps an entity while its player is this close to it
        public const float TakeWithin = 120f;   // a new owner must be this close to it ...
        public const float Margin = 40f;        // ... and this much nearer than the owner
        public const float LinkRange = Bubbles.LinkAt;   // ... and linked to the owner (its game has a copy to promote)
        public const double CooldownS = 15;     // after a hand-over the entity stays put this long (the owner gone: no wait)
        public const double OfferTtlS = 4;      // an offer not answered in this long lapses
        public const int MaxOffersPerPlayer = 8;   // a second: a town's worth of people mustn't arrive in one frame

        public struct Seat { public byte Id; public Vec3 Position; public bool Away; }

        public enum Verdict { Stay, Offer, Orphan }

        /// <summary>Who should own an entity at `at` now. ownerHere: its owner is in the room and not away; ownerPos:
        /// the owner's (last known) position. Offer: to `to`. Orphan: nobody can take it (the owner is gone).</summary>
        public static Verdict Decide(Vec3 at, bool ownerHere, Vec3 ownerPos, IEnumerable<Seat> others, double handedAt, double now, out byte to)
        {
            to = 0;
            float ownerD = Vec3.Distance(ownerPos, at);
            if (ownerHere && (ownerD <= KeepWithin || now - handedAt < CooldownS)) return Verdict.Stay;
            float bestD = float.MaxValue;
            foreach (var s in others)
            {
                if (s.Away) continue;
                float d = Vec3.Distance(s.Position, at);
                if (d > TakeWithin || Vec3.Distance(s.Position, ownerPos) > LinkRange) continue;
                if (ownerHere && d + Margin >= ownerD) continue;
                if (d < bestD || (d == bestD && s.Id < to)) { bestD = d; to = s.Id; }
            }
            if (to != 0) return Verdict.Offer;
            return ownerHere ? Verdict.Stay : Verdict.Orphan;
        }
    }

    // What the server keeps when nobody is near (RedM's orphan mode "keep"), and for how long (real seconds).
    public static class Lasting
    {
        public const double BodyS = 20 * 60, HorseS = 60 * 60, VehicleS = 6 * 3600;

        public static bool Of(FwEntityKind kind, FwEntityFlags flags)
        {
            if ((flags & FwEntityFlags.Mission) != 0) return false;
            if (kind == FwEntityKind.Vehicle) return true;
            if ((flags & FwEntityFlags.Dead) != 0) return true;                                   // a body or a carcass
            return kind == FwEntityKind.Horse && (flags & FwEntityFlags.Ridden) == 0;            // a loose horse
        }

        public static double KeepS(FwEntityKind kind, FwEntityFlags flags) =>
            kind == FwEntityKind.Vehicle ? VehicleS : (flags & FwEntityFlags.Dead) != 0 ? BodyS : HorseS;
    }

    // Who may spawn ambient life where players overlap: a player in a story mission first, then the one settled longest
    // (their anchor: the spot they've stayed within AnchorMove of), then the lowest id; away players last.
    public static class SpawnRank
    {
        public const float AnchorMove = 150f;

        public struct Seat { public byte Id; public bool Away, InMission; public double AnchorSince; }

        public static List<byte> Order(IEnumerable<Seat> seats) =>
            seats.OrderBy(s => s.Away).ThenByDescending(s => s.InMission).ThenBy(s => s.AnchorSince).ThenBy(s => s.Id).Select(s => s.Id).ToList();

        /// <summary>Does `a` outrank `b` in this order (ids missing from it come last, by id)?</summary>
        public static bool Outranks(IList<byte> order, byte a, byte b)
        {
            int ia = order?.IndexOf(a) ?? -1, ib = order?.IndexOf(b) ?? -1;
            if (ia < 0) ia = int.MaxValue;
            if (ib < 0) ib = int.MaxValue;
            return ia != ib ? ia < ib : a < b;
        }
    }

    // The server's id blocks: 256 ids each (blocks 1-255 of the u16 space; block 0 would hold id 0, "none").
    public sealed class IdBlocks
    {
        public const int Size = 256;
        public const int MaxCurrent = 3;       // a game's newest blocks; older ones retire
        public const double QuietS = 300;      // a retired block is leased again only after this long unused

        sealed class Block { public byte Holder; public bool Current; public double LastUse = double.MinValue; public double LeasedAt; }

        readonly Block[] _blocks = new Block[256];

        public IdBlocks() { for (int i = 1; i < 256; i++) _blocks[i] = new Block(); }

        public static int BlockOf(ushort id) => id / Size;
        public static ushort First(int block) => (ushort)(block * Size);

        /// <summary>A block for `player`, or -1 (none free). inUse: is any record's id in this block?</summary>
        public int Lease(byte player, double now, Func<int, bool> inUse)
        {
            int pick = -1;
            for (int i = 1; i < 256; i++)
            {
                var b = _blocks[i];
                if (b.Current || (b.LastUse != double.MinValue && now - b.LastUse < QuietS) || inUse(i)) continue;
                if (pick < 0 || Older(b, _blocks[pick])) pick = i;
            }
            if (pick < 0) return -1;
            var got = _blocks[pick];
            got.Holder = player; got.Current = true; got.LastUse = now; got.LeasedAt = now;
            var mine = Enumerable.Range(1, 255).Where(i => _blocks[i].Current && _blocks[i].Holder == player).OrderBy(i => _blocks[i].LeasedAt).ThenBy(i => i).ToList();
            for (int k = 0; k < mine.Count - MaxCurrent; k++) Retire(mine[k], now);
            return pick;
        }

        // Never used first (lowest index), then the longest unused.
        static bool Older(Block a, Block b) => a.LastUse == double.MinValue ? b.LastUse != double.MinValue : b.LastUse != double.MinValue && a.LastUse < b.LastUse;

        void Retire(int i, double now) { _blocks[i].Current = false; _blocks[i].LastUse = Math.Max(_blocks[i].LastUse, now); }

        /// <summary>A player left: its blocks retire (leased again once quiet and no record uses them).</summary>
        public void RetireAll(byte player, double now)
        {
            for (int i = 1; i < 256; i++) if (_blocks[i].Current && _blocks[i].Holder == player) Retire(i, now);
        }

        public void Touch(ushort id, double now)
        {
            var b = _blocks[BlockOf(id)];
            if (b != null && now > b.LastUse) b.LastUse = now;
        }

        /// <summary>Is this id in a block another game holds now (so a report of it from `from` isn't to be believed)?</summary>
        public bool HeldByOther(ushort id, byte from)
        {
            var b = _blocks[BlockOf(id)];
            return b != null && b.Current && b.Holder != from;
        }

        public bool HeldBy(ushort id, byte player)
        {
            var b = _blocks[BlockOf(id)];
            return b != null && b.Current && b.Holder == player;
        }

        public void Clear() { for (int i = 1; i < 256; i++) _blocks[i] = new Block(); }
    }

    public sealed class WorldRecord
    {
        public const double AwayS = 20, QuietAwayS = 180;   // no position this long: away (a cutscene or fade: longer), as Authority
        public const double StaleS = 5;              // an entry its owner stopped reporting this long (while it reports others): culled
        public const double RestoreWaitS = 30;       // dormant at least this long before it's put back (its old owner may still have it)
        public const double RestoreRetryS = 30;      // a restore nobody answered: tried again after this
        public const double RestoreTtlS = 5;
        public const float RestoreWithin = 100f;
        public const int MaxRestoresPerPlayer = 6;   // a second
        public const int MaxDormant = 400;
        public const int StartBlocks = 2;
        public const double RankEveryS = 5;
        public const string FileHeader = "rdr2coop-world 1";

        public sealed class Rec
        {
            public ushort Id;
            public byte Owner;              // 0: dormant (nobody has it; kept to be put back)
            public FwEntityKind Kind;
            public FwEntityFlags Flags;
            public uint Model;
            public Vec3 Position;
            public float Heading;
            public double SeenAt;           // its owner's last report of it
            public double HandedAt = double.MinValue / 2;
            public byte OfferTo;            // an offer waits for this player's answer
            public double OfferUntil;
            public bool Restoring;          // ... and it's a restore, not a hand-over
            public double DormantSince, ExpiresAt, RetryAt;

            public FwEntry Entry => new FwEntry { Id = Id, Kind = Kind, Flags = Flags, Model = Model, Position = Position, Heading = Heading };
        }

        sealed class Player
        {
            public byte Id;
            public Vec3 Position;
            public bool HasPosition, InMission, Quiet;
            public double HeardAt, LastReportAt = double.MinValue / 2, AnchorSince;
            public Vec3 Anchor;
        }

        readonly Dictionary<ushort, Rec> _recs = new Dictionary<ushort, Rec>();
        readonly Dictionary<byte, Player> _players = new Dictionary<byte, Player>();
        readonly IdBlocks _blocks = new IdBlocks();
        List<byte> _rankSent = new List<byte>();
        double _rankSentAt = double.MinValue / 2;
        readonly Action<string> _log;

        public WorldRecord(Action<string> log = null) { _log = log ?? (_ => { }); }

        public int Count => _recs.Count;
        public int DormantCount => _recs.Values.Count(r => r.Owner == 0);
        public Rec Get(ushort id) => _recs.TryGetValue(id, out var r) ? r : null;
        public IEnumerable<Rec> All => _recs.Values;

        // Every output is (to, body): to = Protocol.Broadcast for everyone.
        public sealed class Sends : List<KeyValuePair<byte, byte[]>>
        {
            public void To(byte player, byte[] body) => Add(new KeyValuePair<byte, byte[]>(player, body));
        }

        // ---- players -------------------------------------------------------------------------------------------

        public Sends Join(byte id, double now)
        {
            var output = new Sends();
            // The same game back from a new address keeps what the record knew (its place, its entities); fresh blocks either way.
            if (_players.TryGetValue(id, out var known)) known.HeardAt = now;
            else _players[id] = new Player { Id = id, HeardAt = now, AnchorSince = now };
            for (int i = 0; i < StartBlocks; i++) Lease(id, now, output);
            return output;
        }

        void Lease(byte id, double now, Sends output)
        {
            int block = _blocks.Lease(id, now, b => _recs.Keys.Any(k => IdBlocks.BlockOf(k) == b));
            if (block < 0) { _log($"free world: no id block free for player {id}"); return; }
            output.To(id, FreeWorldWire.Ids(IdBlocks.First(block), IdBlocks.Size));
        }

        /// <summary>A player left: its entities go to whoever can take them now (or dormant / forgotten).</summary>
        public Sends Leave(byte id, double now)
        {
            var output = new Sends();
            if (!_players.TryGetValue(id, out var gone)) return output;
            _players.Remove(id);
            _blocks.RetireAll(id, now);
            var offers = new Dictionary<byte, int>();
            foreach (var r in _recs.Values.Where(r => r.Owner == id).ToList()) Referee(r, gone, false, now, offers, output);
            foreach (var r in _recs.Values.Where(r => r.OfferTo == id).ToList()) LapseOffer(r, now);   // offers waiting on it
            return output;
        }

        public void OnState(byte id, Vec3 pos, StateFlags flags, double now)
        {
            if (!_players.TryGetValue(id, out var p)) return;
            p.Position = pos;
            p.HeardAt = now;
            p.InMission = (flags & StateFlags.InMission) != 0;
            p.Quiet = (flags & (StateFlags.InCutscene | StateFlags.ScreenFaded)) != 0;
            if (!p.HasPosition || Vec3.Distance(p.Anchor, pos) > SpawnRank.AnchorMove) { p.Anchor = pos; p.AnchorSince = now; }
            p.HasPosition = true;
        }

        bool Away(Player p, double now) => !p.HasPosition || now - p.HeardAt > (p.Quiet ? QuietAwayS : AwayS);

        // ---- messages from a game ------------------------------------------------------------------------------

        public Sends OnMessage(byte from, byte[] body, double now)
        {
            var output = new Sends();
            if (!_players.TryGetValue(from, out var player)) return output;
            switch (FreeWorldWire.KindOf(body))
            {
                case FwKind.Report:
                    if (FreeWorldWire.ReadEntries(body, FwKind.Report, out var entries)) OnReport(player, entries, now, output);
                    break;
                case FwKind.Gone:
                    if (FreeWorldWire.ReadGone(body, out var gone))
                        foreach (var g in gone)
                            if (_recs.TryGetValue(g.Key, out var r) && r.Owner == from)
                            {
                                if (g.Value == GoneReason.Destroyed) Forget(r);
                                else Orphan(r, now);
                            }
                    break;
                case FwKind.Took:
                    if (FreeWorldWire.ReadIdList(body, FwKind.Took, out var took))
                    {
                        var commits = new List<FreeWorldWire.OwnerChange>();
                        foreach (var id in took)
                            if (_recs.TryGetValue(id, out var r) && (r.OfferTo == from || (r.Owner == 0 && r.OfferTo == 0))) Commit(r, from, now, commits);
                        SendOwners(commits, output);
                    }
                    break;
                case FwKind.Refuse:
                    if (FreeWorldWire.ReadIdList(body, FwKind.Refuse, out var refused))
                        foreach (var id in refused)
                            if (_recs.TryGetValue(id, out var r) && r.OfferTo == from)
                            {
                                bool ownerHere = r.Owner != 0 && _players.TryGetValue(r.Owner, out var o) && !Away(o, now);
                                LapseOffer(r, now);
                                if (r.Owner != 0 && !ownerHere) Orphan(r, now);   // nobody else had a copy of it
                                else if (r.Owner != 0) r.HandedAt = now;          // not offered again for a while
                            }
                    break;
                case FwKind.Claim:
                    if (FreeWorldWire.ReadIdList(body, FwKind.Claim, out var claims))
                    {
                        var commits = new List<FreeWorldWire.OwnerChange>();
                        foreach (var id in claims)
                            if (_recs.TryGetValue(id, out var r) && r.Owner != 0 && r.Owner != from && (r.Flags & FwEntityFlags.Mission) == 0) Commit(r, from, now, commits);
                        SendOwners(commits, output);
                    }
                    break;
                case FwKind.NeedIds:
                    Lease(from, now, output);
                    break;
            }
            return output;
        }

        void OnReport(Player from, List<FwEntry> entries, double now, Sends output)
        {
            from.LastReportAt = now;
            var commits = new List<FreeWorldWire.OwnerChange>();
            foreach (var e in entries)
            {
                if (!_recs.TryGetValue(e.Id, out var r))
                {
                    if (_blocks.HeldByOther(e.Id, from.Id)) continue;   // another game's id: not this game's to name
                    _recs[e.Id] = r = new Rec { Id = e.Id, Owner = from.Id };
                }
                else if (r.Owner != from.Id)
                {
                    if (r.OfferTo == from.Id) Commit(r, from.Id, now, commits);            // it promoted our offer: its Took is on the way
                    else if (r.Owner == 0 && r.OfferTo == 0) { r.Owner = from.Id; r.HandedAt = now; }   // dormant, and its old owner still had it
                    else if (r.Owner == 0 && r.Restoring) { LapseOffer(r, now); r.Owner = from.Id; r.HandedAt = now; }   // ... a restore was on its way: called off
                    else continue;                                                             // someone else's
                }
                r.Kind = e.Kind; r.Flags = e.Flags; r.Model = e.Model; r.Position = e.Position; r.Heading = e.Heading;
                r.SeenAt = now;
                _blocks.Touch(e.Id, now);
            }
            SendOwners(commits, output);
        }

        void Commit(Rec r, byte to, double now, List<FreeWorldWire.OwnerChange> commits)
        {
            byte from = r.Owner;
            r.Owner = to;
            r.OfferTo = 0;
            r.Restoring = false;
            r.HandedAt = now;
            r.SeenAt = now;
            commits.Add(new FreeWorldWire.OwnerChange { Id = r.Id, Owner = to, From = from });
            _blocks.Touch(r.Id, now);
        }

        static void SendOwners(List<FreeWorldWire.OwnerChange> commits, Sends output)
        {
            foreach (var batch in FreeWorldWire.Batches(commits, FreeWorldWire.MaxIds)) output.To(Protocol.Broadcast, FreeWorldWire.Owner(batch));
        }

        void LapseOffer(Rec r, double now)
        {
            if (r.Restoring) r.RetryAt = now + RestoreRetryS;
            r.OfferTo = 0;
            r.Restoring = false;
        }

        void Forget(Rec r) => _recs.Remove(r.Id);

        /// <summary>Nobody has it any more: kept (dormant) if it lasts, else forgotten.</summary>
        void Orphan(Rec r, double now)
        {
            if (!Lasting.Of(r.Kind, r.Flags)) { Forget(r); return; }
            r.Owner = 0;
            r.OfferTo = 0;
            r.Restoring = false;
            r.DormantSince = now;
            r.ExpiresAt = now + Lasting.KeepS(r.Kind, r.Flags);
            r.RetryAt = now;
        }

        // ---- once a second -------------------------------------------------------------------------------------

        public Sends Tick(double now)
        {
            var output = new Sends();
            // Offers nobody answered.
            foreach (var r in _recs.Values.Where(r => r.OfferTo != 0 && now >= r.OfferUntil).ToList())
            {
                bool ownerGone = r.Owner != 0 && !_players.ContainsKey(r.Owner);
                LapseOffer(r, now);
                if (ownerGone) Orphan(r, now);
            }
            // The referee.
            var offers = new Dictionary<byte, int>();
            foreach (var r in _recs.Values.Where(r => r.Owner != 0 && r.OfferTo == 0).ToList())
            {
                if (!_players.TryGetValue(r.Owner, out var owner)) { Orphan(r, now); continue; }   // left without Leave (shouldn't happen)
                if (owner.LastReportAt - r.SeenAt > StaleS) { Orphan(r, now); continue; }         // its owner stopped reporting it: culled
                if ((r.Flags & FwEntityFlags.Mission) != 0) continue;
                Referee(r, owner, !Away(owner, now), now, offers, output);
            }
            // Dormant: expired, or put back near a player.
            var restores = new Dictionary<byte, List<FwEntry>>();
            foreach (var r in _recs.Values.Where(r => r.Owner == 0).ToList())
            {
                if (now >= r.ExpiresAt) { Forget(r); continue; }
                if (r.OfferTo != 0 || now - r.DormantSince < RestoreWaitS || now < r.RetryAt) continue;
                byte best = 0;
                float bestD = RestoreWithin;
                foreach (var p in _players.Values)
                {
                    if (Away(p, now)) continue;
                    float d = Vec3.Distance(p.Position, r.Position);
                    if (d <= bestD && (best == 0 || d < bestD || p.Id < best)) { bestD = d; best = p.Id; }
                }
                if (best == 0) continue;
                if (!restores.TryGetValue(best, out var list)) restores[best] = list = new List<FwEntry>();
                if (list.Count >= MaxRestoresPerPlayer) continue;
                list.Add(r.Entry);
                r.OfferTo = best; r.OfferUntil = now + RestoreTtlS; r.Restoring = true;
            }
            foreach (var kv in restores) output.To(kv.Key, FreeWorldWire.Entries(FwKind.Restore, kv.Value));
            // Too many kept: the soonest to go, first.
            int over = DormantCount - MaxDormant;
            if (over > 0) foreach (var r in _recs.Values.Where(r => r.Owner == 0 && r.OfferTo == 0).OrderBy(r => r.ExpiresAt).ThenBy(r => r.Id).Take(over).ToList()) Forget(r);
            // The spawn order.
            var order = SpawnRank.Order(_players.Values.Select(p => new SpawnRank.Seat { Id = p.Id, Away = Away(p, now), InMission = p.InMission, AnchorSince = p.AnchorSince }));
            if (!order.SequenceEqual(_rankSent) || now - _rankSentAt >= RankEveryS)
            {
                _rankSent = order;
                _rankSentAt = now;
                if (order.Count > 0) output.To(Protocol.Broadcast, FreeWorldWire.Rank(order));
            }
            return output;
        }

        void Referee(Rec r, Player owner, bool ownerHere, double now, Dictionary<byte, int> offers, Sends output)
        {
            var seats = _players.Values.Where(p => p.Id != r.Owner && p.HasPosition).Select(p => new Handover.Seat { Id = p.Id, Position = p.Position, Away = Away(p, now) });
            var verdict = Handover.Decide(r.Position, ownerHere, owner.Position, seats, r.HandedAt, now, out byte to);
            if (verdict == Handover.Verdict.Orphan) { Orphan(r, now); return; }
            if (verdict != Handover.Verdict.Offer) return;
            offers.TryGetValue(to, out int n);
            if (n >= Handover.MaxOffersPerPlayer) return;   // next second
            offers[to] = n + 1;
            r.OfferTo = to;
            r.OfferUntil = now + Handover.OfferTtlS;
            r.Restoring = false;
            output.To(to, FreeWorldWire.Offer(new[] { new KeyValuePair<ushort, byte>(r.Id, r.Owner) }));
        }

        // ---- the world file ------------------------------------------------------------------------------------

        /// <summary>What lasts, as text: the clock and every lasting entry (as dormant, with the time it has left).</summary>
        public string Save(int clockSeconds, double now)
        {
            var sb = new StringBuilder();
            sb.Append(FileHeader).Append('\n');
            sb.Append("clock ").Append(clockSeconds).Append('\n');
            foreach (var r in _recs.Values.OrderBy(r => r.Id))
            {
                if (!Lasting.Of(r.Kind, r.Flags)) continue;
                double left = r.Owner == 0 ? r.ExpiresAt - now : Lasting.KeepS(r.Kind, r.Flags);
                if (left <= 0) continue;
                sb.Append(string.Format(CultureInfo.InvariantCulture, "e {0} {1} {2} {3} {4:0.00} {5:0.00} {6:0.00} {7:0.0} {8:0}\n",
                    r.Id, (int)r.Kind, (int)r.Flags, r.Model, r.Position.X, r.Position.Y, r.Position.Z, r.Heading, left));
            }
            return sb.ToString();
        }

        /// <summary>Reads a world file: its entries come back dormant. Returns the clock it held, -1 if none (or not one).</summary>
        public int Load(string text, double now)
        {
            int clock = -1;
            var lines = (text ?? "").Replace("\r", "").Split('\n');
            if (lines.Length == 0 || lines[0].Trim() != FileHeader) return -1;
            foreach (var line in lines.Skip(1))
            {
                var f = line.Trim().Split(' ');
                if (f.Length == 2 && f[0] == "clock" && int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int c) && c >= 0 && c < WorldClock.DaySeconds) { clock = c; continue; }
                if (f.Length != 10 || f[0] != "e") continue;
                if (!ushort.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort id) || id == 0
                    || !byte.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out byte kind) || kind < 1 || kind > 4
                    || !byte.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out byte flags)
                    || !uint.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint model)
                    || !Num(f[5], out float x) || !Num(f[6], out float y) || !Num(f[7], out float z) || !Num(f[8], out float h)
                    || !double.TryParse(f[9], NumberStyles.Float, CultureInfo.InvariantCulture, out double left) || left <= 0) continue;
                var k = (FwEntityKind)kind; var fl = (FwEntityFlags)flags;
                if (!Lasting.Of(k, fl) || _recs.ContainsKey(id)) continue;
                _recs[id] = new Rec { Id = id, Kind = k, Flags = fl, Model = model, Position = new Vec3(x, y, z), Heading = h,
                                      DormantSince = now, RetryAt = now, ExpiresAt = now + Math.Min(left, Lasting.KeepS(k, fl)) };
            }
            return clock;
        }

        static bool Num(string s, out float v) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !float.IsNaN(v) && !float.IsInfinity(v) && Math.Abs(v) <= 1e5f;
    }
}
