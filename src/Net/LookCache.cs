// A server that remembers looks (RedM's idea: OneSync keeps every entity's latest state on the server, so a newcomer
// gets it all at once). The server keeps the latest Appearance packet of each player (their own clothes) and the
// latest EntityLook per player and look id (the NPCs and horses of the area they run; id 0 is their own horse's
// tack), byte for byte as it forwarded them, and sends them again:
//  - to a player who just joined: everyone's own look and horse tack, right after their Welcome and the Roster;
//  - to a player whose State starts naming another player as their area owner (PlayerState.Following): that
//    owner's NPC and horse looks. A game takes an NPC look only from its area owner and empties its copies when
//    the owner changes (CoopScript's EntityLook handler, MirrorWorld.Clear), so this is the moment they are wanted.
// The games resend these themselves too (the look every 15 s and on roster changes, the owner every NPC's look one
// per snapshot when its followers change): a replayed look is the same bytes again, and the games keep looks by id
// and apply one only when its model matches, so a second copy changes nothing. The replay is faster than the
// owner's one-a-snapshot resend, and covers games that don't resend (the official 0.9.1 owner counts its followers,
// so a follower who left and came back got nothing) and looks lost on the way.
//
// Wire-compatible: only packets the games already sent and understand. Paced (PerSecond per player) so a replay
// can't flood a link. Pure (no sockets), so the tests drive it; server/relay.py has the same rules (LookCache there).
using System;
using System.Collections.Generic;
using System.Linq;

namespace RDR2Coop.Net
{
    public sealed class LookCache
    {
        public const int MaxPerSender = 256;   // NPC and horse looks kept per player: the one stored longest ago goes first
        public const int PerSecond = 24;       // replayed packets per player per second at most
        public const double LogEveryS = 10.0;  // one "server looks" line per player in this time at most
        // State: 7-byte header; seq 4, time 4, flags 1, model 4, position 12, heading 4, velocity 12, mount model 4,
        // mount position 12, mount heading 4, then Following (Protocol.WriteState).
        public const int StateFollowingAt = 68;
        const int LookIdAt = 7;                // EntityLook: header, then the look id (ushort)
        const int OwnLook = 0x10000;           // a queued item: the sender's Appearance (0..0xFFFF: an EntityLook id)
        const ushort HorseLook = 0;            // EntityLook id 0: the sender's own horse (CoopScript MountLookId)

        sealed class Kept { public byte[] Data; public long Stamp; }

        sealed class Replay
        {
            public readonly List<int> Items = new List<int>();   // (sender << 17) | look, sent in this order
            public readonly HashSet<int> Queued = new HashSet<int>();
            public double Tokens = PerSecond, FilledAt = double.NaN;
            public int Sent;
            public byte Owner;   // 0: joined, else the player whose area they now show
        }

        readonly Dictionary<byte, byte[]> _own = new Dictionary<byte, byte[]>();
        readonly Dictionary<byte, Dictionary<ushort, Kept>> _looks = new Dictionary<byte, Dictionary<ushort, Kept>>();
        readonly Dictionary<byte, byte> _following = new Dictionary<byte, byte>();
        readonly Dictionary<byte, Replay> _replays = new Dictionary<byte, Replay>();
        readonly Dictionary<byte, (int sent, byte owner)> _done = new Dictionary<byte, (int, byte)>();
        readonly Dictionary<byte, double> _loggedAt = new Dictionary<byte, double>();
        long _stamp;

        static int Item(byte sender, int look) => sender << 17 | look;

        public int CountOf(byte sender) => _looks.TryGetValue(sender, out var d) ? d.Count : 0;

        /// <summary>An Appearance or EntityLook packet from <paramref name="from"/>, as forwarded (sender stamped).</summary>
        public void OnLook(byte from, byte[] packet)
        {
            if (packet == null || packet.Length < 7) return;
            if (packet[4] == (byte)PacketType.Appearance) { _own[from] = packet; return; }
            if (packet[4] != (byte)PacketType.EntityLook || packet.Length < LookIdAt + 2) return;
            ushort id = BitConverter.ToUInt16(packet, LookIdAt);
            if (!_looks.TryGetValue(from, out var d)) _looks[from] = d = new Dictionary<ushort, Kept>();
            if (!d.ContainsKey(id) && d.Count >= MaxPerSender)
                d.Remove(d.Aggregate((a, b) => a.Value.Stamp <= b.Value.Stamp ? a : b).Key);
            d[id] = new Kept { Data = packet, Stamp = ++_stamp };
        }

        /// <summary>A player joined: queue everyone else's own look and horse tack for them.</summary>
        public void OnJoin(byte id, IEnumerable<byte> others)
        {
            _following[id] = 0;
            var list = others.Where(o => o != id).OrderBy(o => o).ToList();
            var items = new List<int>();
            foreach (var o in list) if (_own.ContainsKey(o)) items.Add(Item(o, OwnLook));
            foreach (var o in list) if (_looks.TryGetValue(o, out var d) && d.ContainsKey(HorseLook)) items.Add(Item(o, HorseLook));
            Queue(id, items, 0);
        }

        /// <summary>A State packet from <paramref name="from"/>: true when they now show another player's area and
        /// that player's NPC and horse looks were queued for them.</summary>
        public bool OnState(byte from, byte[] packet)
        {
            if (packet == null || packet.Length <= StateFollowingAt) return false;
            byte owner = packet[StateFollowingAt];
            _following.TryGetValue(from, out var was);
            _following[from] = owner;
            if (owner == was || owner == 0 || owner == from || !_looks.TryGetValue(owner, out var d) || d.Count == 0) return false;
            // Newest first: the NPCs around now are the ones stored last.
            return Queue(from, d.OrderByDescending(kv => kv.Value.Stamp).Select(kv => Item(owner, kv.Key)).ToList(), owner);
        }

        bool Queue(byte to, List<int> items, byte owner)
        {
            if (items.Count == 0) return false;
            if (!_replays.TryGetValue(to, out var r)) _replays[to] = r = new Replay();
            r.Owner = owner;
            foreach (var i in items) if (r.Queued.Add(i)) r.Items.Add(i);
            return true;
        }

        byte[] Find(int item)
        {
            byte sender = (byte)(item >> 17);
            int look = item & 0x1FFFF;
            if (look == OwnLook) return _own.TryGetValue(sender, out var a) ? a : null;
            return _looks.TryGetValue(sender, out var d) && d.TryGetValue((ushort)look, out var k) ? k.Data : null;
        }

        /// <summary>The replayed packets player <paramref name="to"/> gets now: what's queued for them, at most
        /// PerSecond a second. Each is the latest kept copy (one gone since it was queued is skipped).</summary>
        public List<byte[]> Drain(byte to, double now)
        {
            var output = new List<byte[]>();
            if (!_replays.TryGetValue(to, out var r)) return output;
            if (!double.IsNaN(r.FilledAt)) r.Tokens = Math.Min(PerSecond, r.Tokens + (now - r.FilledAt) * PerSecond);
            r.FilledAt = now;
            int taken = 0;
            while (taken < r.Items.Count && r.Tokens >= 1)
            {
                int item = r.Items[taken++];
                r.Queued.Remove(item);
                var data = Find(item);
                if (data == null) continue;
                output.Add(data);
                r.Tokens -= 1;
                r.Sent++;
            }
            r.Items.RemoveRange(0, taken);
            if (r.Items.Count == 0)
            {
                _replays.Remove(to);
                if (r.Sent > 0)
                {
                    _done.TryGetValue(to, out var had);
                    _done[to] = (had.sent + r.Sent, r.Owner);
                }
            }
            return output;
        }

        /// <summary>Players with a replay under way.</summary>
        public List<byte> Waiting() => _replays.Keys.ToList();

        /// <summary>The log lines for finished replays: one per player in LogEveryS at most (later ones add up).</summary>
        public List<string> Lines(double now, Func<byte, string> name)
        {
            var lines = new List<string>();
            foreach (var to in _done.Keys.ToList())
            {
                if (_loggedAt.TryGetValue(to, out var at) && now - at < LogEveryS) continue;
                var d = _done[to];
                _done.Remove(to);
                _loggedAt[to] = now;
                lines.Add($"server looks: sent {d.sent} cached look{(d.sent == 1 ? "" : "s")} to {name(to)} " +
                          (d.owner == 0 ? "(joined)" : $"(now in {name(d.owner)}'s area)"));
            }
            return lines;
        }

        /// <summary>A player left or timed out: nothing of theirs is kept.</summary>
        public void Forget(byte id)
        {
            _own.Remove(id);
            _looks.Remove(id);
            _following.Remove(id);
            _replays.Remove(id);
            _done.Remove(id);
            _loggedAt.Remove(id);
        }
    }
}
