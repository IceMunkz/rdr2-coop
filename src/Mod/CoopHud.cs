// The co-op UI's side of the script (the in-game UI overhaul, Dec 2026): what the party list, the co-op menu's Players
// tab and its Help tab, the welcome card and the status line are told about the session. Kept apart from
// CoopScript.cs so the session code and the UI change separately; the words and rules are in src/Net (PlayerCard).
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
