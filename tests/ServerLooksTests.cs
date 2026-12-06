using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using RDR2Coop.Net;

// The server's kept looks (LookCache.cs; server/relay.py has the same rules and tests).
static class ServerLooksTests
{
    static Appearance Look(uint model, int pieces = 1)
    {
        var tags = new List<MetaTag>();
        for (int i = 0; i < pieces; i++) tags.Add(new MetaTag { Drawable = (uint)(100 + i), Albedo = 2, Normal = 3, Material = 4, Palette = 5, Tint0 = 1 });
        return new Appearance { Model = model, Tags = tags };
    }

    static byte[] State(byte following) => Protocol.State(new PlayerState { Seq = 1, Position = new Vec3(0, 0, 10), Following = following, Weapon = 7, Health = 200 });

    static List<byte[]> To(List<(byte[] data, IPEndPoint to)> output, IPEndPoint who) => output.Where(o => o.to.Equals(who)).Select(o => o.data).ToList();

    static bool IsLook(byte[] d) => d[4] == (byte)PacketType.Appearance || d[4] == (byte)PacketType.EntityLook;

    static List<byte[]> Looks(List<(byte[] data, IPEndPoint to)> output, IPEndPoint who) => To(output, who).Where(IsLook).ToList();

    static ushort LookId(byte[] d) => Protocol.Read(d, d.Length).LookId;

    public static void Run(Action<bool, string> check)
    {
        // Following's place in a State packet, from a real one (everything after it filled in too).
        var st = State(3);
        check(st[LookCache.StateFollowingAt] == 3 && Protocol.Read(st, st.Length).State.Following == 3, "PlayerState.Following is byte " + LookCache.StateFollowingAt + " of a State packet");
        check(State(0)[LookCache.StateFollowingAt] == 0, "Following 0: our own area");
        check(st.Length == 105, "a full State is 105 bytes (server/test_relay.py builds the same one field by field): " + st.Length);

        double t = 100;
        var log = new List<string>();
        var r = new Relay("pw", () => t, log.Add);
        var ha = new IPEndPoint(IPAddress.Loopback, 42001);
        var ga = new IPEndPoint(IPAddress.Loopback, 42002);
        var ca = new IPEndPoint(IPAddress.Loopback, 42003);
        Join(r, ha, "Host");
        byte host = 1, guest = 2;

        // The host's look, horse tack and two NPC looks, before anyone else is there (nothing to forward to).
        r.Handle(Protocol.AppearancePacket(Look(0xAAAA, 3)), ha);
        r.Handle(Protocol.EntityLookPacket(0, Look(0xBBBB)), ha);
        r.Handle(Protocol.EntityLookPacket(5, Look(0x5555)), ha);
        r.Handle(Protocol.EntityLookPacket(6, Look(0x6666)), ha);
        r.Handle(Protocol.EntityLookPacket(5, Look(0x5556)), ha);   // NPC 5 changed clothes: the latest is kept

        // A newcomer: Welcome, Roster, then the host's look and horse tack, byte for byte, sender stamped.
        var output = Join(r, ga, "Guest");
        var mine = To(output, ga);
        check(mine.Count == 4 && mine[0][4] == (byte)PacketType.Welcome && mine[1][4] == (byte)PacketType.Roster, "joined: Welcome and Roster first, then the kept looks");
        var app = Protocol.AppearancePacket(Look(0xAAAA, 3)); app[5] = host;
        var horse = Protocol.EntityLookPacket(0, Look(0xBBBB)); horse[5] = host;
        check(mine[2].SequenceEqual(app) && mine[3].SequenceEqual(horse), "the host's look and horse tack replayed exactly as forwarded (sender stamped)");
        check(Protocol.Read(mine[2], mine[2].Length).From == host && Protocol.Read(mine[2], mine[2].Length).Appearance.Tags.Count == 3, "the guest's game reads the replay like any look");
        check(Looks(output, ha).Count == 0, "the host gets nothing of its own back");

        // The guest starts showing the host's area: the host's NPC and horse looks, newest first, latest copy.
        output = r.Handle(State(host), ga);
        check(To(output, ha).Count == 1 && To(output, ha)[0][4] == (byte)PacketType.State, "the state itself still goes to the host");
        var replay = Looks(output, ga);
        check(replay.Select(LookId).SequenceEqual(new ushort[] { 5, 6, 0 }), "following the host: its NPC and horse looks, newest first: " + string.Join(",", replay.Select(LookId)));
        var npc5 = Protocol.Read(replay[0], replay[0].Length);
        check(npc5.From == host && npc5.Appearance.Model == 0x5556, "NPC 5's latest look, not the first");
        check(Looks(r.Handle(State(host), ga), ga).Count == 0, "the same owner again: no replay");
        check(Looks(r.Handle(State(0), ga), ga).Count == 0, "back in their own area: nothing");
        check(Looks(r.Handle(State(host), ga), ga).Count == 3, "following the host again (a pause, an owner switch): the looks again");
        check(Looks(r.Handle(State(guest), ga), ga).Count == 0 && Looks(r.Handle(State(9), ga), ga).Count == 0, "their own id or a player with no looks: nothing");

        // The log, rate-limited: one line per player in LogEveryS.
        t += 1; r.Expire();
        check(log.Contains("server looks: sent 8 cached looks to Guest (now in Host's area)"),
              "a log line says what was sent (2 joining, 3 and 3 following): " + string.Join(" | ", log.Where(l => l.StartsWith("server looks"))));
        int lines = log.Count(l => l.StartsWith("server looks"));
        check(lines == 1, "one line for the replays so far, not one each");
        r.Handle(State(0), ga); r.Handle(State(host), ga);
        t += 1; r.Expire();
        check(log.Count(l => l.StartsWith("server looks")) == 1, "another replay within " + LookCache.LogEveryS + " s: no new line yet");
        t += LookCache.LogEveryS - 1; KeepAlive(r, ha, ga); r.Expire();
        check(log.Count(l => l.StartsWith("server looks")) == 2 && log.Last(l => l.StartsWith("server looks")) == "server looks: sent 3 cached looks to Guest (now in Host's area)",
              "then one line for what was held back: " + log.Last());

        // Capped per sender: the oldest goes first.
        for (int i = 0; i < LookCache.MaxPerSender + 50; i++) r.Handle(Protocol.EntityLookPacket((ushort)(1000 + i), Look(0x7777)), ha);
        var c = new LookCache();
        for (int i = 0; i < LookCache.MaxPerSender + 50; i++) c.OnLook(host, Stamp(Protocol.EntityLookPacket((ushort)(1000 + i), Look(0x7777)), host));
        check(c.CountOf(host) == LookCache.MaxPerSender, "at most " + LookCache.MaxPerSender + " looks kept per player");
        c.OnState(guest, State(host));
        var first = c.Drain(guest, 0);
        check(first.Count == LookCache.PerSecond && LookId(first[0]) == 1000 + LookCache.MaxPerSender + 49, "paced: " + LookCache.PerSecond + " at once, newest first");
        check(c.Drain(guest, 0.5).Count == LookCache.PerSecond / 2, "half a second later: half as many");
        int total = first.Count + LookCache.PerSecond / 2, seconds = 0;
        while (c.Waiting().Contains(guest) && seconds < 100) { seconds++; total += c.Drain(guest, 0.5 + seconds).Count; }
        check(total == LookCache.MaxPerSender && seconds == (LookCache.MaxPerSender - LookCache.PerSecond * 3 / 2 + LookCache.PerSecond - 1) / LookCache.PerSecond,
              $"all {LookCache.MaxPerSender} in about {LookCache.MaxPerSender / LookCache.PerSecond} s ({total} in {seconds} more drains)");

        // Through the server: the rest of a big replay goes out with the once-a-second sweep.
        r.Handle(State(0), ga);
        output = r.Handle(State(host), ga);
        check(Looks(output, ga).Count == LookCache.PerSecond, "a big replay: " + LookCache.PerSecond + " with the state");
        int got = LookCache.PerSecond;
        for (int i = 0; i < 20; i++) { t += 1; KeepAlive(r, ha, ga); got += Looks(r.Expire(), ga).Count; }
        check(got == LookCache.MaxPerSender, "the rest with the sweeps: " + got);

        // A player who leaves is forgotten: a newcomer gets nothing of theirs, a queued replay skips them.
        r.Handle(State(0), ga);
        r.Handle(State(host), ga);   // queued: 256 - 24
        r.Handle(Protocol.Bye(), ha);
        t += 1;
        check(Looks(r.Expire(), ga).Count == 0, "the owner left: the rest of its replay is dropped");
        output = Join(r, ca, "Third");
        check(Looks(output, ca).Count == 0, "a newcomer gets nothing of a player who left");
        var d = new LookCache();
        d.OnLook(guest, Stamp(Protocol.AppearancePacket(Look(0xCCCC)), guest));
        d.Forget(guest);
        d.OnJoin(3, new byte[] { guest, 3 });
        check(d.Drain(3, 0).Count == 0, "forgotten: nothing kept");

        // ServerLooks=No: nothing kept, nothing sent again.
        Relay.ServerLooks = false;
        try
        {
            var off = new Relay("pw", () => t, null);
            var oa = new IPEndPoint(IPAddress.Loopback, 42011);
            var ob = new IPEndPoint(IPAddress.Loopback, 42012);
            Join(off, oa, "Host");
            off.Handle(Protocol.AppearancePacket(Look(0xAAAA)), oa);
            off.Handle(Protocol.EntityLookPacket(5, Look(0x5555)), oa);
            output = Join(off, ob, "Guest");
            check(To(output, ob).Count == 2, "ServerLooks=No: Welcome and Roster only, as before");
            check(Looks(off.Handle(State(1), ob), ob).Count == 0, "ServerLooks=No: no replay on following");
        }
        finally { Relay.ServerLooks = true; }
    }

    static void KeepAlive(Relay r, IPEndPoint ha, IPEndPoint ga) { r.Handle(State(0), ha); r.Handle(State(1), ga); }   // the guest stays in the host's area

    static byte[] Stamp(byte[] p, byte from) { p[5] = from; return p; }

    static List<(byte[] data, IPEndPoint to)> Join(Relay r, IPEndPoint from, string name)
    {
        var ch = r.Handle(Protocol.Hello(name, false), from);
        var nonce = ch.Select(o => Protocol.Read(o.data, o.data.Length)).First(p => p != null && p.Type == PacketType.Challenge).Nonce;
        return r.Handle(Protocol.Auth(nonce, "pw"), from);
    }
}
