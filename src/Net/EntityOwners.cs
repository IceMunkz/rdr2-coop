// Per-entity owners in the shared area ([Gameplay] LendFightingNpcs, off by default; docs/REDM-COMPARISON.md
// section 4, idea 3). OneSync gives every entity one owner, the client closest to it or involved with it. Here one
// game (the area owner, Authority.cs) runs every NPC of the shared area and its followers see copies steered after
// it, which looks worst where a follower touches an NPC: a fist fight, a gunfight at close range, a lasso. So the
// owner lends such an NPC to that follower for the length of the fight: the follower's game simulates it, streams
// it back in a world packet of its own, and the owner's real ped is driven after that stream (so everyone else still
// sees it through the owner, as before). It is the brawl loan of the bubbles mode (Migration.cs) for the shared area,
// on the same messages: Grant (owner -> follower), Taken with the follower's id (Extra), Return either way.
//
// Who gets which NPC, conservatively:
// - only an alive, human, on-foot ambient NPC (never a mission entity, a story mission's ally or the host's horse);
// - only one in a fight with that follower (in combat with them, or hit by them a moment ago) or on their rope
//   (lassoed by them, or hogtied by them), within reach of them, and much nearer them than the owner's own player;
// - the fight has to last ClaimAfterMs first; at most MaxPerGuest out per follower and MaxOut in all;
// - back when the fight has been over for EndAfterMs, the follower is out of HoldRange or the owner's player is now
//   nearer, the NPC died, mounted or became a mission's, the follower isn't ready (left, a cutscene, a fade, down)
//   or our own game goes quiet (a story mission, a scene, a fade); a CooldownMs after any handback.
// A follower that never answers a grant (the official 0.9.1 ignores grants outside the bubbles mode, as does a game
// with the switch off) is left alone after SilentGrants of them, for SilentBackoffMs. Pure; the game is in
// Mod/AreaLoans.cs.
using System.Collections.Generic;
using System.Linq;

namespace RDR2Coop.Net
{
    public enum LoanReason : byte { None = 0, Fight = 1, Rope = 2 }

    // One NPC of ours, as the decision sees it: where it is, whether it may go out at all, and who it's busy with.
    public struct LoanCandidate
    {
        public ushort Id;          // our stream id
        public Vec3 Position;
        public bool Eligible;      // alive, human, on foot, ambient, not protected, not the host's horse
        public byte With;          // the follower it fights or that has it on a rope; 0 nobody
        public LoanReason Why;     // with With
    }

    // A follower of our area, as the decision sees it.
    public struct LoanGuest
    {
        public byte Id;
        public Vec3 Position;
        public bool Ready;         // follows us now and isn't in a cutscene, a fade, a mission, down or silent
    }

    public enum LoanStepKind : byte { Grant = 1, Recall = 2, Lapsed = 3 }

    public struct LoanStep
    {
        public LoanStepKind Kind;
        public ushort Id;
        public byte Guest;
        public string Why;
    }

    public sealed class EntityOwners
    {
        public const float FightRange = 15f;     // a follower at most this far from the NPC it fights
        public const float RopeRange = 25f;      // a lasso reaches further
        public const float HoldRange = 25f;      // out on loan: back once the holder is further (its own rule too)
        public const float OwnerFactor = 2f;     // our player at least twice as far from the NPC as the follower ...
        public const float OwnerGap = 10f;       // ... and at least this much further
        public const int ClaimAfterMs = 1000;    // the fight lasts this long before the NPC moves (no lend for one swing)
        public const int EndAfterMs = 5000;      // over this long (no fight, no rope): back
        public const int MissingMs = 3000;       // out, and no word of it from the holder this long: back
        public const int HolderDeadMs = 1500;    // the holder keeps a dead one this long, so its stream says dead first
        public const int MaxPerGuest = 4;
        public const int MaxOut = 8;
        public const int GrantTtlMs = 3000;      // a grant nobody answered: lapsed (the NPC never left our stream)
        public const int CooldownMs = 15000;     // per NPC after it came back or a grant lapsed
        public const int SilentGrants = 2;       // unanswered grants in a row ...
        public const int SilentBackoffMs = 120000;   // ... and that follower gets none for this long

        readonly Dictionary<ushort, byte> _out = new Dictionary<ushort, byte>();
        readonly Dictionary<ushort, (byte guest, long until)> _pending = new Dictionary<ushort, (byte, long)>();
        readonly Dictionary<ushort, long> _cooldown = new Dictionary<ushort, long>();
        readonly Dictionary<ushort, (byte guest, long since)> _want = new Dictionary<ushort, (byte, long)>();
        readonly Dictionary<ushort, long> _idleSince = new Dictionary<ushort, long>();
        readonly Dictionary<ushort, long> _missingSince = new Dictionary<ushort, long>();
        readonly Dictionary<byte, (bool answered, int silent, long backoffUntil)> _guests = new Dictionary<byte, (bool, int, long)>();

        public bool IsOut(ushort id) => _out.ContainsKey(id);
        public bool IsPending(ushort id) => _pending.ContainsKey(id);
        public bool Knows(ushort id) => _out.ContainsKey(id) || _pending.ContainsKey(id);
        public byte HolderOf(ushort id) => _out.TryGetValue(id, out var g) ? g : _pending.TryGetValue(id, out var p) ? p.guest : (byte)0;
        public int OutCount => _out.Count;
        public int Busy => _out.Count + _pending.Count;
        public IEnumerable<ushort> OutIds => _out.Keys;
        public IEnumerable<ushort> OutTo(byte guest) => _out.Where(kv => kv.Value == guest).Select(kv => kv.Key);
        public int CountFor(byte guest) => _out.Count(kv => kv.Value == guest) + _pending.Count(kv => kv.Value.guest == guest);
        public bool BackedOff(byte guest, long now) => _guests.TryGetValue(guest, out var g) && g.backoffUntil > now;

        // Whether an NPC in this state may go out to this follower now (before the ClaimAfterMs wait).
        public static bool Claims(LoanCandidate c, LoanGuest g, Vec3 ownerPos)
        {
            if (!c.Eligible || c.With == 0 || c.With != g.Id || c.Why == LoanReason.None || !g.Ready) return false;
            float dg = Vec3.Distance(c.Position, g.Position);
            if (dg > (c.Why == LoanReason.Rope ? RopeRange : FightRange)) return false;
            float dOwner = Vec3.Distance(c.Position, ownerPos);
            return dOwner >= dg * OwnerFactor && dOwner >= dg + OwnerGap;
        }

        // One round: what to grant, what to take back, which grants lapsed. `quiet`: our own game is in a story
        // mission, a scene, a fade or loading: everything comes back and nothing goes out.
        public List<LoanStep> Decide(IReadOnlyList<LoanCandidate> candidates, IReadOnlyList<LoanGuest> guests, Vec3 ownerPos, bool quiet, long now)
        {
            var steps = new List<LoanStep>();
            foreach (var kv in _pending.Where(kv => kv.Value.until <= now).ToList())
            {
                _pending.Remove(kv.Key);
                _cooldown[kv.Key] = now + CooldownMs;
                _guests.TryGetValue(kv.Value.guest, out var g);   // (false, 0, 0) for one we never heard from
                if (!g.answered && ++g.silent >= SilentGrants) g.backoffUntil = now + SilentBackoffMs;
                _guests[kv.Value.guest] = g;
                steps.Add(new LoanStep { Kind = LoanStepKind.Lapsed, Id = kv.Key, Guest = kv.Value.guest,
                    Why = g.backoffUntil > now ? "never answered: that game takes no loans (official build, or switched off there)" : "never answered" });
            }
            if (quiet) foreach (var id in _pending.Keys.ToList()) Back(id, now);   // a late Taken is answered with a Return
            var byId = new Dictionary<ushort, LoanCandidate>();
            foreach (var c in candidates) byId[c.Id] = c;
            var guestById = new Dictionary<byte, LoanGuest>();
            foreach (var g in guests) guestById[g.Id] = g;

            // Out: should it come back?
            foreach (var kv in _out.ToList())
            {
                string why = quiet ? "our game is in a mission, a scene, a fade or an activity" : KeepWhy(kv.Key, kv.Value, byId, guestById, ownerPos, now);
                if (why == null) continue;
                Back(kv.Key, now);
                steps.Add(new LoanStep { Kind = LoanStepKind.Recall, Id = kv.Key, Guest = kv.Value, Why = why });
            }
            foreach (var id in _missingSince.Keys.Where(id => !_out.ContainsKey(id)).ToList()) _missingSince.Remove(id);
            foreach (var id in _idleSince.Keys.Where(id => !_out.ContainsKey(id)).ToList()) _idleSince.Remove(id);

            // Grants: at most one a round.
            if (quiet) { _want.Clear(); return steps; }
            var wanted = new HashSet<ushort>();
            bool granted = false;
            foreach (var c in candidates)
            {
                if (Knows(c.Id) || (_cooldown.TryGetValue(c.Id, out var until) && until > now)) continue;
                if (!guestById.TryGetValue(c.With, out var g) || BackedOff(g.Id, now) || !Claims(c, g, ownerPos)) continue;
                wanted.Add(c.Id);
                if (!_want.TryGetValue(c.Id, out var w) || w.guest != g.Id) { _want[c.Id] = (g.Id, now); continue; }
                if (granted || now - w.since < ClaimAfterMs || Busy >= MaxOut || CountFor(g.Id) >= MaxPerGuest) continue;
                _pending[c.Id] = (g.Id, now + GrantTtlMs);
                _want.Remove(c.Id);
                wanted.Remove(c.Id);
                granted = true;
                steps.Add(new LoanStep { Kind = LoanStepKind.Grant, Id = c.Id, Guest = g.Id, Why = c.Why == LoanReason.Rope ? "on their rope" : "in a fight with them" });
            }
            foreach (var id in _want.Keys.Where(id => !wanted.Contains(id)).ToList()) _want.Remove(id);
            foreach (var id in _cooldown.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList()) _cooldown.Remove(id);
            return steps;
        }

        // Why a loan out to `holder` ends now, or null to keep it.
        string KeepWhy(ushort id, byte holder, Dictionary<ushort, LoanCandidate> byId, Dictionary<byte, LoanGuest> guests, Vec3 ownerPos, long now)
        {
            if (!guests.TryGetValue(holder, out var g)) return "the holder no longer shows our area";
            if (!g.Ready) return "the holder is in a cutscene, a fade, a mission or down";
            if (!byId.TryGetValue(id, out var c))
            {
                if (!_missingSince.TryGetValue(id, out var since)) { _missingSince[id] = now; return null; }
                return now - since >= MissingMs ? "no word of it from the holder" : null;
            }
            _missingSince.Remove(id);
            if (!c.Eligible) return "it died, mounted or became a mission's";
            float dg = Vec3.Distance(c.Position, g.Position);
            if (dg > HoldRange) return "the holder went far from it";
            if (Vec3.Distance(c.Position, ownerPos) < dg) return "our player is nearer it now";
            if (c.With == holder && c.Why != LoanReason.None) { _idleSince.Remove(id); return null; }
            if (!_idleSince.TryGetValue(id, out var idle)) { _idleSince[id] = now; return null; }
            return now - idle >= EndAfterMs ? "the fight is over" : null;
        }

        void Back(ushort id, long now)
        {
            _out.Remove(id);
            _pending.Remove(id);
            _idleSince.Remove(id);
            _missingSince.Remove(id);
            _cooldown[id] = now + CooldownMs;
        }

        // The follower answered our grant: out from now on. False when we didn't grant it to them (a late answer to
        // a lapsed grant, or a stranger's): the caller hands it straight back.
        public bool Taken(ushort id, byte guest, long now)
        {
            if (!_pending.TryGetValue(id, out var p) || p.guest != guest) return false;
            _pending.Remove(id);
            _out[id] = guest;
            _guests[guest] = (true, 0, 0);
            return true;
        }

        // The follower handed it back (or declined the grant: that answers too). False if it wasn't theirs.
        public bool Returned(ushort id, byte guest, long now)
        {
            if (HolderOf(id) != guest || !Knows(id)) return false;
            Back(id, now);
            _guests[guest] = (true, 0, 0);
            return true;
        }

        // A follower left the session: what it held comes back (its game is gone, nothing to tell it).
        public List<ushort> DropGuest(byte guest, long now)
        {
            var back = _out.Where(kv => kv.Value == guest).Select(kv => kv.Key)
                .Concat(_pending.Where(kv => kv.Value.guest == guest).Select(kv => kv.Key)).ToList();
            foreach (var id in back) Back(id, now);
            _guests.Remove(guest);
            foreach (var id in _want.Where(kv => kv.Value.guest == guest).Select(kv => kv.Key).ToList()) _want.Remove(id);
            return back;
        }

        // Everything out comes back at once (we stopped running the area, the world gate closed, the switch went off).
        public List<(ushort id, byte guest)> RecallAll(long now)
        {
            var all = _out.Select(kv => (kv.Key, kv.Value)).ToList();
            foreach (var p in _pending.Keys.ToList()) Back(p, now);
            foreach (var o in all) Back(o.Item1, now);
            _want.Clear();
            return all;
        }

        public void Clear()
        {
            _out.Clear(); _pending.Clear(); _cooldown.Clear(); _want.Clear();
            _idleSince.Clear(); _missingSince.Clear(); _guests.Clear();
        }

        // ---- the holder's side ----

        // A holder takes a loan only while it has room and its own game isn't between scenes.
        public static bool HolderTakes(int holding, bool quiet) => !quiet && holding < MaxPerGuest;

        // Why the holder hands one back now (null: keeps it). deadForMs: how long it has been dead here (-1 alive).
        public static string HolderLetsGo(bool exists, long deadForMs, float distance, bool quiet)
        {
            if (!exists) return "it's gone";
            if (deadForMs >= HolderDeadMs) return "it died";
            if (deadForMs >= 0) return null;   // dead a moment: our stream says so first
            if (quiet) return "our game is in a scene, a fade or loading";
            return distance > HoldRange ? "we walked off" : null;
        }
    }
}
