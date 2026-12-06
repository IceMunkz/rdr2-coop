using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using RDR2Coop.Net;

// The server's per-player range (WorldScope.cs; server/relay.py has the same rules and tests).
static class WorldScopeTests
{
    static EntityState Npc(ushort id, float x, EntityFlags flags = EntityFlags.None, ushort mount = 0, ushort vehicle = 0) =>
        new EntityState { Id = id, Model = 0x1234, Position = new Vec3(x, 0, 10), Flags = flags, MountId = mount, VehicleId = vehicle, HealthPct = 100 };

    static byte[] State(float x, StateFlags flags = StateFlags.None) =>
        Protocol.State(new PlayerState { Seq = 1, Position = new Vec3(x, 0, 10), Flags = flags });

    static List<byte[]> World(uint seq, List<EntityState> ents, List<VehicleState> vehs = null, List<TrainState> trains = null) =>
        Protocol.World(new WorldSnapshot { Seq = seq, Entities = ents, Vehicles = vehs ?? new List<VehicleState>(), Trains = trains ?? new List<TrainState>() });

    static WorldSnapshot Read(byte[] data) => Protocol.Read(data, data.Length).World;

    static HashSet<ushort> Ids(byte[] data)
    {
        var w = Read(data);
        return new HashSet<ushort>(w.Entities.Select(e => e.Id).Concat(w.Vehicles.Select(v => v.Id)));
    }

    public static void Run(Action<bool, string> check)
    {
        const byte host = 1, guest = 2;
        var s = new WorldScope();
        var packet = World(1, new List<EntityState> { Npc(10, 600) })[0];
        check(ReferenceEquals(s.For(guest, host, packet, 0), packet), "no positions yet: the packet goes whole");

        s.OnState(host, State(0), 0);
        s.OnState(guest, State(0), 0);
        var ents = new List<EntityState>
        {
            Npc(10, 100), Npc(11, 600), Npc(12, 450),
            Npc(13, 600, EntityFlags.Hostile), Npc(14, 600, EntityFlags.Blipped), Npc(15, 600, EntityFlags.Protected), Npc(16, 600, EntityFlags.PlayerHorse),
            Npc(20, 430), Npc(21, 100, mount: 20),        // a kept rider brings its horse
            Npc(22, 100, vehicle: 30),                    // a kept passenger brings its wagon
        };
        var vehs = new List<VehicleState>
        {
            new VehicleState { Id = 30, Model = 1, Position = new Vec3(600, 0, 10), HealthPct = 100 },
            new VehicleState { Id = 31, Model = 1, Position = new Vec3(600, 0, 10), HealthPct = 100 },
            new VehicleState { Id = 32, Model = 1, Position = new Vec3(50, 0, 10), HealthPct = 100 },
        };
        var trains = new List<TrainState> { new TrainState { Id = 40, Config = 7, Position = new Vec3(0, -600, 10) } };
        var parts = World(2, ents, vehs, trains);
        check(parts.Count == 1, "the test snapshot fits one packet");
        var cut = s.For(guest, host, parts[0], 0);
        var ids = Ids(cut);
        check(ids.SetEquals(new ushort[] { 10, 13, 14, 15, 16, 20, 21, 22, 30, 32 }), "far bystanders and wagons cut; hostile, blipped, protected, the owner's horse, a rider's horse and a passenger's wagon kept: " + string.Join(",", ids));
        var w = Read(cut);
        check(w.Seq == 2 && w.Part == 0 && w.PartCount == 1 && w.Trains.Count == 1 && w.Trains[0].Id == 40, "same snapshot number and part, trains whole");
        var e10 = w.Entities.First(e => e.Id == 10);
        check(Math.Abs(e10.Position.X - 100) < 0.05f && e10.HealthPct == 100 && e10.Model == 0x1234, "kept records unchanged (same origin)");

        // The edge: something shown stays until LeaveRadius, something new comes in at Radius.
        var a = new WorldScope();
        a.OnState(host, State(0), 0); a.OnState(guest, State(0), 0);
        bool Sent(WorldScope sc, uint seq, float x) => Ids(sc.For(guest, host, World(seq, new List<EntityState> { Npc(50, x), Npc(51, 0) })[0], 0)).Contains(50);
        check(Sent(a, 1, 400), "inside Radius: sent");
        check(Sent(a, 2, 470), "walked out past Radius: still sent (no flicker at the edge)");
        check(!Sent(a, 3, WorldScope.LeaveRadius + 10), "past LeaveRadius: cut");
        check(!Sent(a, 4, 470), "back to 470: still cut, it isn't shown");
        check(Sent(a, 5, 420), "back inside Radius: sent again");

        // When nothing is cut.
        foreach (var (flags, why) in new[] { (StateFlags.InMission, "in a story mission"), (StateFlags.InCutscene, "in a cutscene"), (StateFlags.ScreenFaded, "in a fade"),
                                             (StateFlags.Downed, "down (may be watching a partner)"), (StateFlags.Dead, "dead") })
        {
            var b = new WorldScope();
            b.OnState(host, State(0), 0); b.OnState(guest, State(0, flags), 0);
            var p = World(1, new List<EntityState> { Npc(10, 600) })[0];
            check(ReferenceEquals(b.For(guest, host, p, 0), p), "the recipient " + why + ": whole");
        }
        var c = new WorldScope();
        c.OnState(host, State(0, StateFlags.InCutscene), 0); c.OnState(guest, State(0), 0);
        var pc = World(1, new List<EntityState> { Npc(10, 600) })[0];
        check(ReferenceEquals(c.For(guest, host, pc, 0), pc), "the sender in a cutscene: whole");
        c.OnState(host, State(0), 0);
        check(!ReferenceEquals(c.For(guest, host, pc, WorldScope.StaleS - 0.5), pc), "fresh states: cut");
        check(ReferenceEquals(c.For(guest, host, pc, WorldScope.StaleS + 0.5), pc), "the recipient's state is stale (paused, loading): whole");
        c.OnState(guest, State(0), 10); c.OnState(host, State(0), 10);
        c.Forget(guest);
        check(ReferenceEquals(c.For(guest, host, pc, 10), pc), "a player who left is forgotten");
        var junk = new byte[] { (byte)'R', (byte)'D', (byte)'C', (byte)'O', (byte)PacketType.World, 1, 255, 0, 0 };
        check(ReferenceEquals(c.For(guest, host, junk, 10), junk), "a malformed packet goes as it came (the game drops it)");

        // A snapshot in several parts: every part still arrives (the game waits for all of them), even one left empty.
        var d = new WorldScope();
        d.OnState(host, State(0), 0); d.OnState(guest, State(0), 0);
        var many = new List<EntityState>();
        for (ushort i = 0; i < 40; i++) many.Add(Npc((ushort)(100 + i), i < 20 ? 50 : 1300));   // the second half 1.3 km off: its own parts
        var split = World(3, many);
        check(split.Count >= 2, "the snapshot needs more than one packet");
        var asm = new WorldAssembler();
        WorldSnapshot whole = default(WorldSnapshot);
        bool done = false;
        foreach (var part in split) done = asm.Add(host, Read(d.For(guest, host, part, 0)), out whole);
        check(done && whole.Entities.Count == 20 && whole.Entities.All(e => e.Id < 120), "the game puts the cut parts together: the near 20 only");

        // Through the built-in server: the guest gets the near NPCs, the host (who sent it) nothing back.
        double t = 0;
        var r = new Relay("pw", () => t, null);
        var ha = new IPEndPoint(IPAddress.Loopback, 41001);
        var ga = new IPEndPoint(IPAddress.Loopback, 41002);
        Join(r, ha, "Host"); Join(r, ga, "Guest");
        r.Handle(State(0), ha);
        r.Handle(State(30), ga);
        var output = r.Handle(World(1, new List<EntityState> { Npc(10, 100), Npc(11, 600) })[0], ha);
        check(output.Count == 1 && output[0].to.Equals(ga) && Ids(output[0].data).SetEquals(new ushort[] { 10 }), "the server sends the guest only the NPCs near them");
        Relay.WorldRange = false;
        try
        {
            output = r.Handle(World(2, new List<EntityState> { Npc(10, 100), Npc(11, 600) })[0], ha);
            check(output.Count == 1 && Ids(output[0].data).Count == 2, "WorldRange=No: whole, as before");
        }
        finally { Relay.WorldRange = true; }
    }

    static void Join(Relay r, IPEndPoint from, string name)
    {
        var ch = r.Handle(Protocol.Hello(name, false), from);
        var nonce = ch.Select(o => Protocol.Read(o.data, o.data.Length)).First(p => p != null && p.Type == PacketType.Challenge).Nonce;
        r.Handle(Protocol.Auth(nonce, "pw"), from);
    }
}
