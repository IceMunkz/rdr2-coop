// Per-player range for world packets, in the server (RedM's idea, OneSync's "focus zone": each player is sent only
// the entities near them). The game that runs an area sends one world snapshot to everyone, picked around all the
// players in it; this cuts, per recipient, the NPCs and wagons more than Radius from that recipient's own player, so
// a game makes and steers fewer copies it would never see (busy towns, 3-4 players spread out).
//
// It works on the packet bytes and keeps the wire format: every part of a snapshot still goes out (the game waits
// for all of them, WorldAssembler), with the same sequence, part numbers and origin, only with fewer records. The
// official 0.9.1 reads the result like any world packet. Trains always go whole.
//
// Nothing is cut when it could matter or the server can't be sure: the recipient's or the sender's game is in a
// story mission, a cutscene or a fade, the recipient is down or dead (they may be watching a partner), or either
// one's last state is older than StaleS. Hostile, blipped (mission) and protected NPCs and the owner's own horse are
// never cut, a rider's horse and an occupant's wagon go with them, and something already shown stays until
// LeaveRadius so copies don't flicker at the edge. Pure (no sockets), so the tests drive it; server/relay.py has
// the same rules (WorldScope there).
using System;
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public sealed class WorldScope
    {
        public const float Radius = 424f;        // EntitySelector.Radius: what the area's game picks around a player
        public const float LeaveRadius = 500f;   // shown already: kept until this far
        public const double StaleS = 3.0;
        public const double ReportS = 60.0;

        const StateFlags SendAll = StateFlags.Dead | StateFlags.Downed | StateFlags.InCutscene | StateFlags.ScreenFaded | StateFlags.InMission;
        const EntityFlags Always = EntityFlags.Hostile | EntityFlags.PlayerHorse | EntityFlags.Blipped | EntityFlags.Protected;

        // Wire layout (Protocol.cs): 7-byte header; seq 4, part 1, part count 1, origin 3 floats; then the entity
        // count and EntityState.WireSize records, the vehicle count and VehicleState records, the train count and
        // TrainState records. Positions are 3 int16 steps from the origin.
        const int OriginAt = 13, EntitiesAt = 26;
        const int EntFlags = 2, EntPos = 7, EntMount = 19, EntVehicle = 27, VehPos = 6;
        // State: header, seq 4, time 4, flags 1, model 4, position 3 floats.
        const int StateFlagsAt = 15, StatePosAt = 20, StateMinLength = 32;

        struct Seen { public Vec3 Pos; public StateFlags Flags; public double At; }

        readonly Dictionary<byte, Seen> _players = new Dictionary<byte, Seen>();
        readonly Dictionary<int, HashSet<ushort>> _shown = new Dictionary<int, HashSet<ushort>>();   // (to, from) -> ids sent last
        readonly Dictionary<int, (long sent, long of)> _counts = new Dictionary<int, (long, long)>();
        double _reportAt = double.NaN;

        static int Pair(byte to, byte from) => to << 8 | from;

        /// <summary>A State packet from player <paramref name="from"/> (the whole datagram).</summary>
        public void OnState(byte from, byte[] packet, double now)
        {
            if (packet == null || packet.Length < StateMinLength) return;
            var pos = new Vec3(BitConverter.ToSingle(packet, StatePosAt), BitConverter.ToSingle(packet, StatePosAt + 4), BitConverter.ToSingle(packet, StatePosAt + 8));
            if (float.IsNaN(pos.X) || float.IsNaN(pos.Y) || float.IsNaN(pos.Z)) return;
            _players[from] = new Seen { Pos = pos, Flags = (StateFlags)packet[StateFlagsAt], At = now };
        }

        /// <summary>A player left: nothing of theirs is kept.</summary>
        public void Forget(byte id)
        {
            _players.Remove(id);
            var gone = new List<int>();
            foreach (var k in _shown.Keys) if (k >> 8 == id || (k & 0xFF) == id) gone.Add(k);
            foreach (var k in gone) { _shown.Remove(k); _counts.Remove(k); }
        }

        bool Sure(byte id, double now, out Vec3 pos)
        {
            pos = default(Vec3);
            if (!_players.TryGetValue(id, out var s) || now - s.At > StaleS || (s.Flags & SendAll) != 0) return false;
            pos = s.Pos;
            return true;
        }

        /// <summary>The world packet from <paramref name="from"/> as player <paramref name="to"/> gets it: the same
        /// array when nothing is cut (or it isn't a well-formed world packet), else a copy with fewer records.</summary>
        public byte[] For(byte to, byte from, byte[] packet, double now)
        {
            int n, nv, nt, vehAt, trainAt;
            if (!Layout(packet, out n, out nv, out nt, out vehAt, out trainAt)) return packet;
            int key = Pair(to, from);
            if (!_shown.TryGetValue(key, out var shown)) _shown[key] = shown = new HashSet<ushort>();

            bool cut = Sure(to, now, out var me) && Sure(from, now, out _);
            var origin = new Vec3(BitConverter.ToSingle(packet, OriginAt), BitConverter.ToSingle(packet, OriginAt + 4), BitConverter.ToSingle(packet, OriginAt + 8));

            var keepEnt = new bool[n];
            var keepVeh = new bool[nv];
            var mounts = new HashSet<ushort>();
            var vehicles = new HashSet<ushort>();
            for (int i = 0; i < n; i++)
            {
                int at = EntitiesAt + i * EntityState.WireSize;
                ushort id = BitConverter.ToUInt16(packet, at);
                keepEnt[i] = !cut || ((EntityFlags)packet[at + EntFlags] & Always) != 0 || Near(packet, at + EntPos, origin, me, shown.Contains(id));
                if (!keepEnt[i]) continue;
                ushort mount = BitConverter.ToUInt16(packet, at + EntMount), veh = BitConverter.ToUInt16(packet, at + EntVehicle);
                if (mount != 0) mounts.Add(mount);
                if (veh != 0) vehicles.Add(veh);
            }
            for (int i = 0; i < n; i++)   // a kept rider's horse comes along
                if (!keepEnt[i] && mounts.Contains(BitConverter.ToUInt16(packet, EntitiesAt + i * EntityState.WireSize))) keepEnt[i] = true;
            for (int i = 0; i < nv; i++)
            {
                int at = vehAt + 1 + i * VehicleState.WireSize;
                ushort id = BitConverter.ToUInt16(packet, at);
                keepVeh[i] = !cut || vehicles.Contains(id) || Near(packet, at + VehPos, origin, me, shown.Contains(id));
            }

            int keptEnt = 0, keptVeh = 0;
            for (int i = 0; i < n; i++)
            {
                ushort id = BitConverter.ToUInt16(packet, EntitiesAt + i * EntityState.WireSize);
                if (keepEnt[i]) { keptEnt++; shown.Add(id); } else shown.Remove(id);
            }
            for (int i = 0; i < nv; i++)
            {
                ushort id = BitConverter.ToUInt16(packet, vehAt + 1 + i * VehicleState.WireSize);
                if (keepVeh[i]) { keptVeh++; shown.Add(id); } else shown.Remove(id);
            }
            _counts.TryGetValue(key, out var c);
            _counts[key] = (c.sent + keptEnt + keptVeh, c.of + n + nv);
            if (keptEnt == n && keptVeh == nv) return packet;

            var output = new byte[packet.Length - (n - keptEnt) * EntityState.WireSize - (nv - keptVeh) * VehicleState.WireSize];
            Buffer.BlockCopy(packet, 0, output, 0, EntitiesAt - 1);
            int o = EntitiesAt - 1;
            output[o++] = (byte)keptEnt;
            for (int i = 0; i < n; i++)
                if (keepEnt[i]) { Buffer.BlockCopy(packet, EntitiesAt + i * EntityState.WireSize, output, o, EntityState.WireSize); o += EntityState.WireSize; }
            output[o++] = (byte)keptVeh;
            for (int i = 0; i < nv; i++)
                if (keepVeh[i]) { Buffer.BlockCopy(packet, vehAt + 1 + i * VehicleState.WireSize, output, o, VehicleState.WireSize); o += VehicleState.WireSize; }
            Buffer.BlockCopy(packet, trainAt, output, o, packet.Length - trainAt);   // trains: count and records, whole
            return output;
        }

        /// <summary>Once a minute, a line per sender and recipient: how much of the world went out (for the log).</summary>
        public List<string> Report(double now, Func<byte, string> name)
        {
            var lines = new List<string>();
            if (double.IsNaN(_reportAt)) _reportAt = now + ReportS;
            if (now < _reportAt) return lines;
            _reportAt = now + ReportS;
            foreach (var kv in _counts)
                if (kv.Value.of > 0 && kv.Value.sent < kv.Value.of)
                    lines.Add($"world range: {name((byte)(kv.Key & 0xFF))}'s NPCs and wagons to {name((byte)(kv.Key >> 8))}: {kv.Value.sent} of {kv.Value.of} sent in the last minute (the rest over {Radius:F0} m from them)");
            _counts.Clear();
            return lines;
        }

        static bool Near(byte[] p, int at, Vec3 origin, Vec3 me, bool shownAlready)
        {
            var pos = new Vec3(origin.X + BitConverter.ToInt16(p, at) * Compact.PositionStep,
                               origin.Y + BitConverter.ToInt16(p, at + 2) * Compact.PositionStep,
                               origin.Z + BitConverter.ToInt16(p, at + 4) * Compact.PositionStep);
            return Vec3.Distance(pos, me) <= (shownAlready ? LeaveRadius : Radius);
        }

        static bool Layout(byte[] p, out int n, out int nv, out int nt, out int vehAt, out int trainAt)
        {
            n = nv = nt = vehAt = trainAt = 0;
            if (p == null || p.Length < EntitiesAt + 2 || p[4] != (byte)PacketType.World) return false;
            n = p[EntitiesAt - 1];
            vehAt = EntitiesAt + n * EntityState.WireSize;
            if (vehAt >= p.Length) return false;
            nv = p[vehAt];
            trainAt = vehAt + 1 + nv * VehicleState.WireSize;
            if (trainAt >= p.Length) return false;
            nt = p[trainAt];
            return trainAt + 1 + nt * TrainState.WireSize == p.Length;
        }
    }
}
