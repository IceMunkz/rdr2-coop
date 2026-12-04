// The co-op UI's side of the script (the in-game UI overhaul, Dec 2026): what the party list, the co-op menu's Players
// tab and its Help tab, the welcome card and the status line are told about the session. Kept apart from
// CoopScript.cs so the session code and the UI change separately; the words and rules are in src/Net (PlayerCard, KeyBook, HelpBook).
using System.Collections.Generic;
using System.Linq;
using RDR2;
using RDR2Coop.Net;
using LinkState = RDR2Coop.Net.LinkState;

namespace RDR2Coop.Mod
{
    public partial class CoopScript
    {
        const int MaxPlayers = 4;   // the server's seats
        const int HelpSlots = 16;   // rows in the Help tab under "Guides and fixes" (HelpBook has fewer topics)

        // The Help tab's topics, taken when the menu opens (its first row's label takes them): what fits now, the rest.
        readonly List<HelpTopic> _helpNow = new List<HelpTopic>(), _helpRest = new List<HelpTopic>();

        // The UI's menu rows and hooks: one call from Start.
        void RegisterHud()
        {
            ServerBrowser.Extras.Add(MenuExtra.Heading(() => { TakeHelp(); return _helpNow.Count > 0 ? "Right now" : null; }, CoopMenu.Help));
            for (int i = 0; i < 5; i++) { int k = i; HelpRow(() => k < _helpNow.Count ? _helpNow[k] : null, true); }
            ServerBrowser.Extras.Add(MenuExtra.Heading(() => "Guides and fixes", CoopMenu.Help));
            for (int i = 0; i < HelpSlots; i++) { int k = i; HelpRow(() => k < _helpRest.Count ? _helpRest[k] : null, false); }
        }

        static void HelpRow(System.Func<HelpTopic> topic, bool urgent) =>
            ServerBrowser.Extras.Add(new MenuExtra(() => topic()?.Title, null, CoopMenu.Help, () => topic()?.Body) { Urgent = () => urgent });

        void TakeHelp()
        {
            _helpNow.Clear(); _helpRest.Clear();
            try
            {
                foreach (var t in HelpBook.Topics(KeyBookNow(), HelpNow(_clock.ElapsedMilliseconds))) (t.Now ? _helpNow : _helpRest).Add(t);
            }
            catch (System.Exception e) { Log("help: " + e.Message); }
        }

        // The keys as set under [Keys] (switched-off ones are None, and KeyBook leaves them out).
        KeyBook KeyBookNow() => new KeyBook
        {
            Status = _statusKey.ToString(),
            Menu = _browserKey.ToString(),
            Chat = Extras.Chat ? _chat.Key.ToString() : null,
            Revive = _revive.Key.ToString(),
            Teleport = _teleportKey.ToString(),
            Reload = "Insert",   // ScriptHookRDR2DotNet's reload key
            Nemeses = null,      // only with the host's enRage: its own line says so
            Ping = _pings.Key.ToString(),
            Emote = _emotes.Key.ToString(),
            Scoreboard = _scoreboard.Key.ToString(),
            PartyList = _partyList.Key.ToString(),
            RideDouble = _ride.Key.ToString(),
        };

        // What's going on, for the Help tab's order.
        HelpContext HelpNow(long now)
        {
            var c = new HelpContext { Leash = GuestTogether.FarM };
            if (_link == null) return c;
            c.Connected = _link.State == LinkState.Connected;
            c.LinkTrouble = _link.State != LinkState.Connected && _link.State != LinkState.Closed;   // connecting or reconnecting
            c.Host = _link.IAmHost;
            c.Players = _link.Roster.Count;
            c.MeDown = _down.IsDown;
            c.Blacked = _party.Blacked;
            if (!c.Connected) return c;
            if (!c.Host && _link.HostId != 0) c.HostName = _link.NameOf(_link.HostId);
            var me = Game.Player.Character;
            var at = me != null && me.Exists() ? ToNet(me.Position) : (Vec3?)null;
            foreach (var e in _link.Roster)
            {
                if (e.Id == _link.MyId || !_remotes.TryGetValue(e.Id, out var r) || !r.HasLast) continue;
                if (c.DownPartner == null && (r.Last.Flags & StateFlags.Downed) != 0) c.DownPartner = e.Name;
                if (now - r.HeardMs > PlayerCard.LostMs && (c.Host || e.Id == _link.HostId)) c.LinkTrouble = true;
                if (e.Id == _link.HostId && at.HasValue) c.HostDistance = Vec3.Distance(at.Value, r.Last.Position);
            }
            return c;
        }

        // Everyone's card for the party list and the co-op menu (us first, then the host, then by name).
        IList<PlayerCard> PlayerCards(Ped me, long now)
        {
            if (_link == null || _link.State != LinkState.Connected || me == null || !me.Exists()) return new List<PlayerCard>();
            var at = ToNet(me.Position);
            var cards = new List<(PlayerCard, bool, bool)>();
            foreach (var e in _link.Roster)
            {
                bool you = e.Id == _link.MyId, host = e.Role == PlayerRole.Host;
                var f = new PlayerFacts { Name = e.Name, Host = host, You = you, Me = at, ReviveKey = _revive.Key.ToString() };
                if (you)
                {
                    f.State = MyCardState(me, now, out f.OnTrain);
                    f.Doing = Activities.Mine;
                    f.RidingWith = RideDouble.With != 0 ? _link.NameOf(RideDouble.With) : null;
                }
                else if (_remotes.TryGetValue(e.Id, out var r) && r.HasLast)
                {
                    f.State = r.Last;
                    f.HeardAgoMs = now - r.HeardMs;
                    f.JitterMs = r.Interp.JitterMs;
                    f.Paused = _groupPause.Holds(e.Id);
                    f.Doing = Activities.Of(e.Id);
                    f.RidingWith = r.Last.RidingWith != 0 ? _link.NameOf(r.Last.RidingWith) : null;
                    if (r.Last.VehicleId != 0 && r.Puppet != null && r.Puppet.Exists)
                    {
                        int v = Peds.VehicleOf(r.Puppet.Handle);
                        f.OnTrain = v != 0 && TrainDrive.IsTrain(v);
                    }
                }
                cards.Add((PlayerCard.Make(f), you, host));
            }
            return PlayerCard.Order(cards);
        }

        // Our own state as our card reads it (what we'd send, without the parts a card doesn't use).
        PlayerState MyCardState(Ped me, long now, out bool onTrain)
        {
            onTrain = false;
            var s = new PlayerState { Position = ToNet(me.Position), Health = _partyList.Health(me.Handle, now), RidingWith = RideDouble.With };
            if (me.IsDead) s.Flags |= StateFlags.Dead;
            else if (_down.IsDown) s.Flags |= StateFlags.Downed;
            if (me.IsOnMount) s.Flags |= StateFlags.Mounted;
            if (MissionProbe.StoryMission) s.Flags |= StateFlags.InMission;
            int veh = Peds.VehicleOf(me.Handle);
            if (veh != 0)
            {
                s.VehicleId = 1;   // "in one": the card doesn't need whose
                s.Seat = Peds.SeatOf(veh, me.Handle);
                onTrain = TrainDrive.IsTrain(veh);
            }
            return s;
        }
    }
}
