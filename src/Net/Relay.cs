// The co-op server built into the mod (RunServer=Yes in RDR2Coop.ini): the same
// routing as server/relay.py, so a group can play without a separate server.
// Relay is the logic (no sockets, tests drive it); RelayHost runs it on a UDP
// port on its own thread.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace RDR2Coop.Net
{
    public sealed class Relay
    {
        const int MaxPlayers = 4, MaxPending = 256, MaxPacket = 1400, MaxName = 32;
        const double TimeoutS = 15.0, ChallengeTtlS = 10.0, StaleRebindS = 2.0;   // longer than a guest waits for us (ServerLink.TimeoutMs): the guest's own view decides
        // A player whose address changed (a NAT rebind: CGNAT, mobile data) joins again from a new port while its old seat
        // was heard under StaleRebindS ago: held off this long (it retries every second) so the old seat goes stale and is
        // replaced, instead of a ghost copy of the player sitting in the room for 10 s. Two different players with the same
        // name on one network (a Playit tunnel: everyone comes from 127.0.0.1) still get in, after this wait.
        const double RebindWaitS = 3.5;
        const double LostHostS = 120.0;   // a dropped host who prefers hosting gets the role back if it rejoins within this
        const byte Broadcast = 255, Guest = 0, Host = 1;

        sealed class Player
        {
            public byte Id, Role;
            public IPEndPoint Addr;
            public string Name, Build;
            public bool PreferHost;
            public double LastHeard, Joined;
            public int Packets;
        }

        // Server browser, home network: a game broadcasts a query ("RDCQ", padded
        // so the answer is never bigger than the question: no use for
        // amplification attacks) and servers answer "RDCA" + protocol version,
        // players, max players and the room name.
        public const int QuerySize = 160;
        public static readonly byte[] QueryMagic = { (byte)'R', (byte)'D', (byte)'C', (byte)'Q' };

        readonly string _roomName;
        readonly byte[] _key;
        readonly Func<double> _clock;
        readonly Action<string> _log;
        readonly Dictionary<IPEndPoint, Player> _players = new Dictionary<IPEndPoint, Player>();
        readonly Dictionary<IPEndPoint, (byte[] nonce, bool preferHost, string name, string build, double expires)> _pending =
            new Dictionary<IPEndPoint, (byte[], bool, string, string, double)>();
        readonly Dictionary<IPAddress, List<double>> _helloTimes = new Dictionary<IPAddress, List<double>>();
        readonly Dictionary<IPEndPoint, double> _heldSince = new Dictionary<IPEndPoint, double>();   // RebindWaitS: first held-off login per address
        readonly RandomNumberGenerator _rng = RandomNumberGenerator.Create();
        double _lastSweep;
        (IPAddress ip, string name, double until) _lostHost;   // the last host dropped while preferring the role
        // Free world (src/Net/FreeWorld.cs): no host role, older builds refused, the server's clock.
        readonly bool _freeWorld;
        readonly WorldRecord _world;   // free world: the record and referee (src/Net/WorldRecord.cs); null in story co-op
        int _clockStart = WorldClock.DefaultStart;
        double _clockZero, _lastClockSent;

        public Relay(string password, Func<double> clock, Action<string> log, string roomName = null, bool freeWorld = false)
        {
            _roomName = string.IsNullOrWhiteSpace(roomName) ? "RDR2 Co-op server" : roomName;
            _key = Encoding.UTF8.GetBytes(password ?? "");
            _clock = clock;
            _log = log ?? (_ => { });
            _freeWorld = freeWorld;
            _clockZero = _lastClockSent = clock();
            if (freeWorld) _world = new WorldRecord(_log);
        }

        public int PlayerCount => _players.Count;
        public bool FreeWorldRoom => _freeWorld;

        /// <summary>Free world: the time of day now (game seconds), and setting it (the world file's).</summary>
        public int ClockSeconds => WorldClock.At(_clockStart, _clock() - _clockZero);
        public void SetClock(int seconds) { _clockStart = Math.Max(0, Math.Min(WorldClock.DaySeconds - 1, seconds)); _clockZero = _clock(); }

        byte[] ClockPacket(byte to) => Cat(Header(PacketType.FreeWorld, 0, to), FreeWorldWire.Clock(ClockSeconds));

        /// <summary>Free world: the record (tests look into it), and the world file's text (what lasts, the clock).</summary>
        public WorldRecord World => _world;
        public string SaveWorld() => _world?.Save(ClockSeconds, _clock());
        public void LoadWorld(string text)
        {
            if (_world == null) return;
            int clock = _world.Load(text, _clock());
            if (clock >= 0) SetClock(clock);
            _log($"free world: {_world.Count} kept things read back" + (clock >= 0 ? $", the time {WorldClock.Format(clock)}" : ""));
        }

        // The record's messages as packets: to one player, or to everyone (Broadcast).
        List<(byte[], IPEndPoint)> Out(WorldRecord.Sends sends)
        {
            var output = new List<(byte[], IPEndPoint)>();
            foreach (var kv in sends)
            {
                var packet = Cat(Header(PacketType.FreeWorld, 0, kv.Key), kv.Value);
                if (kv.Key == Broadcast) output.AddRange(ToAll(packet));
                else { var p = _players.Values.FirstOrDefault(x => x.Id == kv.Key); if (p != null) output.Add((packet, p.Addr)); }
            }
            return output;
        }

        static byte[] Header(PacketType t, byte sender, byte to) =>
            new byte[] { (byte)'R', (byte)'D', (byte)'C', (byte)'O', (byte)t, sender, to };

        static byte[] ShortString(string s)
        {
            var b = Encoding.UTF8.GetBytes(s ?? "");
            if (b.Length > MaxName) Array.Resize(ref b, MaxName);
            return new[] { (byte)b.Length }.Concat(b).ToArray();
        }

        static byte[] Cat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

        Player HostPlayer() => _players.Values.FirstOrDefault(p => p.Role == Host);

        byte FreeId()
        {
            var used = new HashSet<byte>(_players.Values.Select(p => p.Id));
            for (byte i = 1; i < 255; i++) if (!used.Contains(i)) return i;
            return 0;
        }

        byte[] RosterPacket()
        {
            var body = new List<byte> { (byte)_players.Count };
            foreach (var p in _players.Values.OrderBy(p => p.Id))
            {
                body.Add(p.Id);
                body.Add(p.Role);
                body.AddRange(ShortString(p.Name));
            }
            return Cat(Header(PacketType.Roster, 0, Broadcast), body.ToArray());
        }

        List<(byte[], IPEndPoint)> ToAll(byte[] data, IPEndPoint except = null) =>
            _players.Values.Where(p => !p.Addr.Equals(except)).Select(p => (data, p.Addr)).ToList();

        static List<(byte[], IPEndPoint)> Reject(IPEndPoint addr, string reason) =>
            new List<(byte[], IPEndPoint)> { (Cat(Header(PacketType.Reject, 0, 0), ShortString(reason)), addr) };

        static readonly List<(byte[], IPEndPoint)> None = new List<(byte[], IPEndPoint)>();

        bool RateLimited(IPAddress ip, double now)
        {
            if (!_helloTimes.TryGetValue(ip, out var times)) _helloTimes[ip] = times = new List<double>();
            times.RemoveAll(t => now - t >= 10);
            times.Add(now);
            int limit = IPAddress.IsLoopback(ip) ? 20 * MaxPlayers : 20;   // Playit / local tunnels share loopback across all players
            return times.Count > limit;
        }

        // One packet in, the packets to send back out.
        public List<(byte[] data, IPEndPoint to)> Handle(byte[] data, IPEndPoint addr)
        {
            double now = _clock();
            if (data.Length >= QuerySize && data[0] == 'R' && data[1] == 'D' && data[2] == 'C' && data[3] == 'Q')
                return new List<(byte[], IPEndPoint)> { (QueryAnswer(), addr) };
            if (data.Length < 7 || data.Length > MaxPacket || data[0] != 'R' || data[1] != 'D' || data[2] != 'C' || data[3] != 'O')
                return None;
            var type = (PacketType)data[4];
            byte to = data[6];

            if (!_players.TryGetValue(addr, out var player))
            {
                try
                {
                    if (type == PacketType.Hello) return OnHello(data, addr, now);
                    if (type == PacketType.Auth) return OnAuth(data, addr, now);
                }
                catch (Exception e) when (e is IndexOutOfRangeException || e is ArgumentException) { }
                return None;   // strangers get nothing else
            }

            player.LastHeard = now;
            player.Packets++;
            if (type == PacketType.Hello) return new List<(byte[], IPEndPoint)> { (Welcome(player), addr), (RosterPacket(), addr) };   // resend Welcome + Roster so dropped UDP Roster self-heals
            if (type == PacketType.Bye) return Drop(player, "left");
            if (type == PacketType.FreeWorld) return _world == null ? None : Out(_world.OnMessage(player.Id, data.Skip(7).ToArray(), now));   // the record's, never forwarded
            if (type == PacketType.State && _world != null)
            {
                var sp = Protocol.Read(data, data.Length);   // free world: the referee needs everyone's position
                if (sp != null) _world.OnState(player.Id, sp.State.Position, sp.State.Flags, now);
            }
            switch (type)
            {
                case PacketType.State: case PacketType.World: case PacketType.Party: case PacketType.Appearance:
                case PacketType.Objectives: case PacketType.EntityLook: case PacketType.Hit: case PacketType.Action:
                case PacketType.Notice:
                    break;
                default:
                    return None;
            }
            var output = (byte[])data.Clone();
            output[5] = player.Id;   // the server stamps the sender
            if (type != PacketType.Hit && type != PacketType.Action && !(type == PacketType.Notice && to != Broadcast))
                return ToAll(output, addr);
            var target = _players.Values.FirstOrDefault(p => p.Id == to && p != player);
            return target == null ? None : new List<(byte[], IPEndPoint)> { (output, target.Addr) };
        }

        List<(byte[], IPEndPoint)> OnHello(byte[] data, IPEndPoint addr, double now)
        {
            // Spoofed-address floods: per-address limit, and a cap on half-open logins.
            if (RateLimited(addr.Address, now) || (!_pending.ContainsKey(addr) && _pending.Count >= MaxPending)) return None;
            int version = BitConverter.ToInt32(data, 7);
            byte role = data[11];
            int n = data[12];
            if (13 + n > data.Length) return None;
            string name = new string(Encoding.UTF8.GetString(data, 13, n).Where(c => !char.IsControl(c)).ToArray());
            if (name.Length > 32) name = name.Substring(0, 32);
            string build = "";   // the mod version and build, from 0.9.0-beta.7 on; the join log shows who runs what
            byte features = 0;   // after the build: what the game can play (free world)
            int b = 13 + n;
            if (b < data.Length && b + 1 + data[b] <= data.Length)
            {
                build = new string(Encoding.UTF8.GetString(data, b + 1, data[b]).Where(c => !char.IsControl(c)).Take(32).ToArray());
                if (b + 1 + data[b] < data.Length) features = data[b + 1 + data[b]];
            }
            if (version != Protocol.Version) return Reject(addr, $"version mismatch: server {Protocol.Version}, you {version}");
            if (_freeWorld && !FreeWorld.Admits(features)) return Reject(addr, FreeWorld.Refusal);   // only free-world rooms keep older builds out
            // A repeated Hello (its Challenge lost or late) gets the same challenge, so whichever Auth arrives is right.
            byte[] nonce;
            if (_pending.TryGetValue(addr, out var had) && now <= had.expires) nonce = had.nonce;
            else { nonce = new byte[16]; _rng.GetBytes(nonce); }
            _pending[addr] = (nonce, role == 1, name.Length > 0 ? name : "player", build, now + ChallengeTtlS);
            return new List<(byte[], IPEndPoint)> { (Cat(Header(PacketType.Challenge, 0, 0), nonce), addr) };
        }

        List<(byte[], IPEndPoint)> OnAuth(byte[] data, IPEndPoint addr, double now)
        {
            if (!_pending.TryGetValue(addr, out var pend)) return None;
            _pending.Remove(addr);
            if (now > pend.expires || data.Length != 7 + 32) return None;
            byte[] want;
            using (var h = new HMACSHA256(_key)) want = h.ComputeHash(pend.nonce);
            int diff = 0;   // constant time
            for (int i = 0; i < 32; i++) diff |= want[i] ^ data[7 + i];
            if (diff != 0)
            {
                _log("wrong password from " + addr.Address);
                return Reject(addr, "wrong password");
            }
            // Reconnect / NAT rebind: if the same IP and name has a silent slot from an old port, evict it before the full check.
            var same = _players.Values.FirstOrDefault(o => o.Addr.Address.Equals(addr.Address) && o.Name == pend.name);
            var stale = same != null && now - same.LastHeard > StaleRebindS ? same : null;
            if (same != null && stale == null)
            {
                if (!_heldSince.TryGetValue(addr, out double since)) _heldSince[addr] = since = now;
                if (now - since < RebindWaitS) return None;   // its old seat may be about to go quiet: wait for the next try
            }
            _heldSince.Remove(addr);
            bool wasHost = stale != null && stale.Role == Host;
            byte oldId = stale?.Id ?? 0;
            if (stale != null)
            {
                if (wasHost) stale.Role = Guest;   // no hand-over to someone else for the moment it takes to come back
                Drop(stale, "replaced (it came back from a new address)", keepWorld: true);   // the same game: its entities stay its own
            }
            if (_players.Count >= MaxPlayers) return Reject(addr, "server full (4 players)");
            // The player set up as the host (PreferHost=Yes) gets the role back when it rejoins soon after
            // being dropped (a dead link, a suspended machine); the stand-in host hands it over. Not on a
            // first join: a PreferHost player joining someone else's room stays a guest. A replaced seat keeps its role.
            var host = HostPlayer();
            bool takeHost = !_freeWorld && (host == null || wasHost || (pend.preferHost && !host.PreferHost && addr.Address.Equals(_lostHost.ip) && pend.name == _lostHost.name && now <= _lostHost.until));   // free world: nobody hosts
            if (takeHost && host != null) { host.Role = Guest; _log($"{host.Name} (id {host.Id}) hands the host role back to {pend.name}"); }
            byte id = oldId != 0 && !_players.Values.Any(o => o.Id == oldId) ? oldId : FreeId();   // a replaced seat keeps its id
            var p = new Player { Id = id, Addr = addr, Name = pend.name, Role = takeHost ? Host : Guest,
                                 PreferHost = pend.preferHost, Build = pend.build, LastHeard = now, Joined = now };
            _players[addr] = p;
            _log($"{p.Name} joined as {(_freeWorld ? "a player in the free world" : p.Role == Host ? "host" : "guest")} (id {p.Id}) from {addr.Address}" + (p.Build.Length > 0 ? $", mod {p.Build}" : ", mod older than 0.9.0-beta.7"));
            var output = new List<(byte[], IPEndPoint)> { (Welcome(p), addr) };
            output.AddRange(ToAll(RosterPacket()));
            if (_freeWorld)
            {
                output.Add((ClockPacket(p.Id), addr));
                if (oldId != 0 && oldId != p.Id) output.AddRange(Out(_world.Leave(oldId, now)));   // came back under another id
                output.AddRange(Out(_world.Join(p.Id, now)));   // its id blocks
            }
            return output;
        }

        byte[] QueryAnswer() =>
            Cat(new[] { (byte)'R', (byte)'D', (byte)'C', (byte)'A' }, BitConverter.GetBytes(Protocol.Version),
                new[] { (byte)_players.Count, (byte)MaxPlayers }, ShortString(_roomName));

        byte[] Welcome(Player p)
        {
            var h = HostPlayer();
            var welcome = Cat(Header(PacketType.Welcome, 0, p.Id), BitConverter.GetBytes(Protocol.Version), new[] { p.Id, h?.Id ?? (byte)0 });
            return _freeWorld ? Cat(welcome, new[] { FreeWorld.ModeFreeWorld }) : welcome;
        }

        List<(byte[], IPEndPoint)> Drop(Player player, string why, bool keepWorld = false)
        {
            _players.Remove(player.Addr);
            _log($"{player.Name} (id {player.Id}) {why}");
            // Free world: its entities go to whoever is near them, before the roster says it's gone (their copies are still there).
            var handed = _world != null && !keepWorld ? Out(_world.Leave(player.Id, _clock())) : new List<(byte[], IPEndPoint)>();
            if (player.Role == Host && player.PreferHost) _lostHost = (player.Addr.Address, player.Name, _clock() + LostHostS);
            if (player.Role == Host && _players.Count > 0)
            {
                // Hand the world to whoever prefers hosting, else the longest-joined guest.
                var next = _players.Values.OrderBy(p => p.PreferHost ? 0 : 1).ThenBy(p => p.Id).First();
                next.Role = Host;
                _log($"{next.Name} (id {next.Id}) is now the host");
            }
            handed.AddRange(ToAll(RosterPacket()));
            return handed;
        }

        public List<(byte[] data, IPEndPoint to)> Expire()
        {
            double now = _clock();
            if (now - _lastSweep < 1.0) return None;   // a flood mustn't make every packet scan everything
            _lastSweep = now;
            foreach (var ip in _helloTimes.Where(kv => kv.Value.Count == 0 || now - kv.Value[kv.Value.Count - 1] >= 10).Select(kv => kv.Key).ToList())
                _helloTimes.Remove(ip);
            var output = new List<(byte[], IPEndPoint)>();
            foreach (var p in _players.Values.Where(p => now - p.LastHeard > TimeoutS).ToList())
                output.AddRange(Drop(p, $"timed out (nothing for {now - p.LastHeard:0} s; {p.Packets} packets in {p.LastHeard - p.Joined:0} s since joining)"));
            foreach (var a in _pending.Where(kv => now > kv.Value.expires).Select(kv => kv.Key).ToList())
                _pending.Remove(a);
            foreach (var a in _heldSince.Where(kv => now - kv.Value > 30).Select(kv => kv.Key).ToList())
                _heldSince.Remove(a);
            if (_freeWorld && now - _lastClockSent >= WorldClock.SendEveryS)
            {
                _lastClockSent = now;
                output.AddRange(ToAll(ClockPacket(Broadcast)));
            }
            if (_world != null) output.AddRange(Out(_world.Tick(now)));   // the referee, once a second
            return output;
        }
    }

    public sealed class RelayHost : IDisposable
    {
        readonly UdpClient _udp;
        readonly Relay _relay;
        readonly Thread _thread;
        volatile bool _running = true;

        public int Port { get; }
        public int PlayerCount { get { lock (_relay) return _relay.PlayerCount; } }
        public Func<byte[], int, IPEndPoint, bool> Intercept;   // takes datagrams that aren't the game's (the rendezvous' STUN answers)

        public void SendRaw(byte[] data, IPEndPoint to)
        {
            try { _udp.Send(data, data.Length, to); }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        // Throws SocketException when the port is taken.
        readonly string _worldFile;   // free world: what lasts and the clock, read at start, written every minute and at the end
        readonly Action<string> _log;
        long _savedAtMs;
        readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        public const int SaveEveryMs = 60000;

        public RelayHost(int port, string password, Action<string> log, string roomName = null, bool freeWorld = false, string worldFile = null)
        {
            var clock = _clock;
            _log = log ?? (_ => { });
            _relay = new Relay(password, () => clock.Elapsed.TotalSeconds, log, roomName, freeWorld);
            if (freeWorld && !string.IsNullOrEmpty(worldFile))
            {
                _worldFile = worldFile;
                try { if (System.IO.File.Exists(worldFile)) _relay.LoadWorld(System.IO.File.ReadAllText(worldFile)); }
                catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException) { _log("free world: couldn't read the world file: " + e.Message); }
            }
            _udp = new UdpClient(new IPEndPoint(IPAddress.Any, port)) { Client = { ReceiveTimeout = 1000 } };
            ServerLink.IgnoreConnectionResets(_udp);
            Port = ((IPEndPoint)_udp.Client.LocalEndPoint).Port;
            _thread = new Thread(Loop) { IsBackground = true, Name = "RDR2Coop.Server" };
            _thread.Start();
        }

        void Loop()
        {
            var any = new IPEndPoint(IPAddress.Any, 0);
            while (_running)
            {
                var output = new List<(byte[] data, IPEndPoint to)>();
                try
                {
                    var from = any;
                    var data = _udp.Receive(ref from);
                    if (Intercept == null || !Intercept(data, data.Length, from))
                        lock (_relay) output.AddRange(_relay.Handle(data, from));
                }
                catch (SocketException) { }      // timeout, or a reset we couldn't switch off
                catch (ObjectDisposedException) { return; }
                lock (_relay) output.AddRange(_relay.Expire());
                if (_worldFile != null && _clock.ElapsedMilliseconds - _savedAtMs >= SaveEveryMs) { _savedAtMs = _clock.ElapsedMilliseconds; SaveWorld(); }
                foreach (var (data, to) in output)
                {
                    try { _udp.Send(data, data.Length, to); }
                    catch (SocketException) { }
                    catch (ObjectDisposedException) { return; }
                }
            }
        }

        void SaveWorld()
        {
            string text;
            lock (_relay) text = _relay.SaveWorld();
            if (text == null) return;
            try
            {
                System.IO.File.WriteAllText(_worldFile + ".tmp", text);
                if (System.IO.File.Exists(_worldFile)) System.IO.File.Delete(_worldFile);
                System.IO.File.Move(_worldFile + ".tmp", _worldFile);
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException) { _log("free world: couldn't write the world file: " + e.Message); }
        }

        public void Dispose()
        {
            _running = false;
            _udp.Close();
            if (_worldFile != null) SaveWorld();
        }
    }
}
