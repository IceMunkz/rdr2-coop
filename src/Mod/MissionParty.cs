// Story co-op, locked to the host (4 Dec): a guest roams at most 300 m from the host; past that a 10 s countdown ("going
// back to <host> - Y: go now") puts them beside the host. The host's fades (fast travel, sleeping, a shop), cutscenes and
// missions take everyone close by along. There's no way to play apart in a host's session any more (that's the free-world
// server mode's job); [Gameplay] KeepTogether=No on the host is the one off switch.
// Moving through the story and travelling together (rules: src/Net/StoryTravel.cs): the host's jumps with no fade (a
// respawn, a mission's own move) take guests along too, a guest respawned by their own game goes straight back, and the
// arrival lands on clear floor at the host's current spot once the ground and their interior are in, or takes a free
// seat in the wagon, coach, boat or train the host sits in.
// Playing the host's story together (the rules: src/Net/Together.cs). Players don't manage anything: a guest in the
// session is with the host. Their screen goes black while the host is in a cutscene or a faded transition (drawn by
// the mod with a line saying why, bug #23: the game's own fade hid any text), and they're put next to the host when it
// ends. Far from the host (hunting, say) a guest goes where they like in free roam; when the host is in a story mission
// they get a short countdown ("going to <host>'s mission in 10 s - press N to stay here") and are put next to the host.
// (Until 4 Dec one co-op menu row let a guest play apart, "Go off on my own" / "Rejoin <host>", and N on the countdown
// did the same; now the row only lifts a black screen that won't go.)
// On their own they're reminded when the host starts a mission, and riding back to the host makes them with the host
// again. The host has no switch to forget: [Gameplay] KeepTogether=No in the ini is the only off switch.
// (Before: a "mission party" the host started and could switch off, a 30 s "going to the host" question whenever a
// member was 300 m off even in free roam, and N holding it off for 5 minutes, then asking again.)
// The mission itself only runs in the host's game; guests take part through the copied NPCs and vehicles.
// Transitions (community build): the black screen fades in and out with the host's (CoverInMs, CoverOutMs) instead of
// snapping, says what the host's mission is doing (the host's Transition notice: src/Net/Transition.cs), and a guest is
// put next to the host while it's still black, without stalling the tick. When the host dies in their mission, a
// guest is covered until the restart and put back with them; a guest who was down with the host gets up then
// (DownState) instead of dying in their own game.
// Older builds: the host still sends the old Invite (again every 30 s: UDP loses some) so their guests follow
// as before, and a guest still answers an older host's Invite and End.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using RDR2;
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    sealed class MissionParty
    {
        const float FarDistance = GuestTogether.FarM;   // past this we're out of the host's world anyway
        const int MaxRewardCents = 2500000;   // one payment: late-game story heists pay thousands (was $500; from Erekle2909's fork)
        const int RepeatMs = 10000;         // a guest's choice goes again this often (UDP loses some)
        const int AnnounceMs = 30000;       // and the host's Invite/End (an older guest logs each one)

        /// <summary>How the co-op menu opens, for the lines that point to it.</summary>
        public static string MenuKeys = "F10 twice";

        // host
        bool _hosting;
        uint _partyId;
        readonly HashSet<byte> _solo = new HashSet<byte>();   // guests who said they're on their own
        List<byte> _guests = new List<byte>();
        long _lastAnnounce = -AnnounceMs;
        int _lastCash = -1;
        // A share of mission money goes out twice, RewardResendMs apart (UDP loses some); a guest takes the same amount
        // again within RewardDedupMs as the repeat it is. From Erekle2909's fork.
        const int RewardResendMs = 250, RewardDedupMs = 1500;
        int _rewardResend;
        long _rewardResendAt;
        int _lastReward;
        long _lastRewardMs = -RewardDedupMs;
        readonly Random _rng = new Random();

        // guest
        readonly GuestTogether _together = new GuestTogether();
        byte _host;
        uint _hostParty;       // the host's party id from its Invite: older hosts check it on Accept/Decline
        readonly ComeAlong _countdown = new ComeAlong();
        bool _goNow, _rejoinNow, _hostWasInMission, _goneSaid;
        long _lastSay, _lastChoiceSent = -RepeatMs, _nowMs;
        byte _myId;            // our player id: our own spot beside the host
        bool _hidden;          // our screen is faded and we are frozen for the host's cutscene
        public bool Blacked => _hidden;   // our black "in a cutscene" screen is up (no name tags over it)

        // Our black screen (drawn by the mod: the game's fade covered any text, bug #23), faded in step with the host's.
        const int CoverInMs = 400, CoverOutMs = 700;
        const float JoinDistance = 20f;     // further than this from the host when a transition ends: put next to them
        const int HostDeadMs = 6000;        // dead this long in their mission: failing (DownState may bring a host back before)
        float _alpha;
        long _alphaMs;
        bool _coverWanted;
        string _line1, _line2;
        enum Arrive { None, Waiting, Placed }
        Arrive _arrive;
        long _arriveMs;
        Vector3 _arriveAt;
        int _mover;            // what the arrival moved: our horse with us on it, else us
        int _hostStandIn, _hostVehicle;   // this tick: the host's stand-in here, our copy of the vehicle they sit in (0: none)
        string _arriveSay;
        bool _down;            // we're down (DownState): a move or the end of a cutscene doesn't hand our controls back
        long _hostMissionMs = -1, _hostDeadSince = -1, _transitionMs;
        bool _upAfter;         // the host's mission failed while we were held: DownState gets us up once we're with them
        TransitionMsg _transition;
        readonly TransitionTracker _transitions = new TransitionTracker();
        readonly HostJump _jump = new HostJump();   // the host moved far in one go with no fade we saw (StoryTravel)
        readonly MissedRide _missed = new MissedRide();   // left on the platform by the host's train or coach (StoryTravel)
        bool _missedSaid, _quietSaid;
        Vector3? _diedAt;      // where our own player died (a respawn is alive again far from it)
        long _respawnedMs = -1;

        /// <summary>Guest: kept with the host (the default): covered for their cutscenes, brought to their missions.</summary>
        public bool WithHost => _together.With;
        public bool Near { get; private set; }   // with the host and within reach of them
        /// <summary>Guest, this tick: the host is down or dead in their story mission, so our own death waits (DownState).</summary>
        public bool HoldOwnDeath { get; private set; }
        /// <summary>Guest, one tick: we're back with the host after their mission failed and restarted (DownState gets us up).</summary>
        public bool UpWithHost { get; private set; }
        /// <summary>Guest: the host's state said they were in a story mission within ms.</summary>
        public bool HostMissionWithin(long now, int ms) => _host != 0 && _hostMissionMs >= 0 && now - _hostMissionMs < ms;
        /// <summary>Host: guests come along with us (someone else is here and KeepTogether isn't No).</summary>
        public bool IsHosting => _hosting;
        /// <summary>Host: the guests with us (companion play assigns each of them a mission ped).</summary>
        public IReadOnlyCollection<byte> Members => _guests;

        public string Status(ServerLink link)
        {
            if (link == null) return "";
            if (link.IAmHost)
                return !Sync.KeepTogether ? "guests aren't brought to you (KeepTogether=No)"
                     : !_hosting ? "nobody else here yet" : _solo.Count == 0 ? $"{_guests.Count} with you" : $"{_guests.Count} with you, {_solo.Count} on their own";
            if (_host == 0) return "no host here";
            return _countdown.Asking ? $"going back to {link.NameOf(_host)}" : _together.Status(link.NameOf(_host));
        }

        // ---- the co-op menu row (guests) ---------------------------------------------------------------------------

        // Story co-op is locked: the row is only there to lift a black screen that won't go (the way out "Go off on my own"
        // used to be), or for a guest still on their own from an older build's choice.
        public string MenuLabel(ServerLink link) => link == null || link.IAmHost || _host == 0 ? null
            : _together.Solo ? _together.MenuLabel(link.NameOf(_host)) : _hidden || _arrive != Arrive.None ? LiftLabel : null;
        public string MenuHelp(ServerLink link) => link == null || _host == 0 ? null
            : _together.Solo ? _together.MenuHelp(link.NameOf(_host))
            : $"Your screen back now, if it's stuck black. You stay with {link.NameOf(_host)}: their next cutscene or loading covers you again.";
        const string LiftLabel = "Lift the black screen";
        bool _lifted;   // the guest lifted the black screen: not again till the host's cutscene or loading is over

        public void MenuAct(ServerLink link)
        {
            if (link == null) return;
            if (link.IAmHost) { Say("Co-op: you're the host - your guests come along with you"); return; }
            if (_host == 0 || _together.HostAlone) return;
            string name = link.NameOf(_host);
            if (_together.Solo)
            {
                _together.Rejoin();
                _rejoinNow = true;   // the move waits for the tick (and for a mini-game to end)
                SendChoice(link, _nowMs, true);
                Say($"Co-op: going back to {name}");
                CoopScript.Log("together: rejoining the host");
            }
            else if (_hidden || _arrive != Arrive.None)
            {
                _lifted = true;
                CancelArrive(); Show();
                Say($"Co-op: screen back - you're still with {name}");
                CoopScript.Log("together: the guest lifted the black screen");
            }
            else Say($"Co-op: story co-op keeps everyone with {name} - stray past 300 m and you're brought back");
        }

        // Our choice to the host: the notice (repeated: the host counts us with them unless it says otherwise), and on a
        // change the old Accept/Decline for an older host (Amount 1: newer hosts know the notice says it already).
        void SendChoice(ServerLink link, long now, bool changed)
        {
            if (_host == 0) return;
            _lastChoiceSent = now;
            string word = _together.Solo ? Together.Own : Together.With;
            link.SendNotice(_host, NoticeKind.Together, word);
            if (!changed) return;
            link.SendNotice(_host, NoticeKind.Together, word);
            if (_hostParty != 0) link.SendParty(new PartyMsg { Kind = _together.Solo ? PartyKind.Decline : PartyKind.Accept, PartyId = _hostParty, Amount = 1 });
        }

        // Y/N while the countdown is on screen. True when the key was ours.
        public bool OnKey(System.Windows.Forms.Keys key, ServerLink link)
        {
            if (_host == 0 || !_countdown.Asking) return false;
            if (key == System.Windows.Forms.Keys.Y && _countdown.GoNow()) { _goNow = true; return true; }
            return false;
        }

        // Host: someone joined or left: tell them at once what our game does, and forget who left.
        public void OnRoster(ServerLink link)
        {
            if (!link.IAmHost) return;
            _solo.RemoveWhere(id => !link.Roster.Exists(e => e.Id == id));
            _lastAnnounce = -AnnounceMs;
        }

        // Host: a guest went off on their own or is with us again.
        public void OnTogether(byte from, string text, ServerLink link)
        {
            if (!link.IAmHost) return;
            bool? solo = Together.ReadSolo(text);
            if (solo == null) return;
            if (solo.Value ? !_solo.Add(from) : !_solo.Remove(from)) return;   // a repeat
            Say(solo.Value ? $"Co-op: {link.NameOf(from)} went off on their own" : $"Co-op: {link.NameOf(from)} is with you again");
            CoopScript.Log($"together: {link.NameOf(from)} {(solo.Value ? "went off on their own" : "is with us again")}");
        }

        public void OnMessage(byte from, PartyMsg m, ServerLink link)
        {
            switch (m.Kind)
            {
                // The host's game brings guests along (an older host's party, or ours repeated): nothing to answer
                // but an older host's Accept, once per party.
                case PartyKind.Invite when from == link.HostId && !link.IAmHost:
                    SyncHost(link);   // before our first tick with this host: its party id must survive that tick
                    if (_together.SetHostAlone(false) && _host == from) Say($"Co-op: {link.NameOf(from)} brings everyone along again");
                    if (m.PartyId == _hostParty) break;
                    _hostParty = m.PartyId;
                    CoopScript.Log($"together: {link.NameOf(from)}'s game brings guests along (party {m.PartyId})");
                    if (!_together.Solo) link.SendParty(new PartyMsg { Kind = PartyKind.Accept, PartyId = _hostParty });
                    break;
                case PartyKind.End when from == link.HostId && !link.IAmHost:
                    SyncHost(link);
                    if (!_together.SetHostAlone(true)) break;
                    CancelArrive(); Show(); _countdown.Reset();
                    Say($"Co-op: {link.NameOf(from)} plays without bringing guests along - you go where you like");
                    CoopScript.Log($"together: {link.NameOf(from)}'s game doesn't bring guests along");
                    break;
                // An older guest's N (it holds its own move off for 5 minutes and stays with us).
                case PartyKind.Decline when link.IAmHost && m.Amount == 0:
                    Say($"Co-op: {link.NameOf(from)} stays where they are for now");
                    break;
                case PartyKind.Reward when !link.IAmHost && from == link.HostId && _together.With && m.Amount > 0:
                    if (m.Amount == _lastReward && _nowMs - _lastRewardMs < RewardDedupMs) break;   // the host's repeat of it
                    _lastReward = m.Amount; _lastRewardMs = _nowMs;
                    int amount = Math.Min(m.Amount, MaxRewardCents);
                    if ((long)MONEY._MONEY_GET_CASH_BALANCE() + amount > int.MaxValue / 2) break;   // never near an overflow
                    MONEY._MONEY_INCREMENT_CASH_BALANCE(amount, MISC.GET_HASH_KEY("ADD_REASON_DEFAULT"));
                    Say($"Co-op: mission money shared: +${amount / 100.0:0.00}");
                    CoopScript.Log($"together: received ${amount / 100.0:0.00}");
                    break;
            }
        }

        // Guest: the host's story mission started, reached a checkpoint, failed, restarted or ended (Transition notice,
        // sent twice: a repeat within a few seconds is the same one).
        public void OnTransition(byte from, string text, ServerLink link, long now)
        {
            if (_host == 0 || from != _host) return;
            var t = TransitionMsg.Read(text);
            if (t == null) return;
            if (_transition != null && t.Write() == _transition.Write() && now - _transitionMs < 5000) return;
            _transition = t; _transitionMs = now;
            CoopScript.Log($"together: the host's mission: {t.Write()}");
            if (_together.With && !Activities.Busy) Say(t.Line(link.NameOf(from)));
        }

        // The transition the cover talks about: recent ones only.
        TransitionKind? Recent(long now, int withinMs) => _transition != null && now - _transitionMs < withinMs ? _transition.Kind : (TransitionKind?)null;

        // hostState: the host's latest state (null if we have none yet); hostSilentMs: how long since we heard from the
        // host. mission: the story mission running in our own game (the host's transitions). down: we're down (DownState).
        // menuOpen: the co-op menu is up: our black screen isn't drawn over it ("Lift the black screen" is the way out of one).
        // hostStandIn: the host's stand-in here (0: none); hostVehicle: our copy of the vehicle the host sits in (0: none).
        public void Tick(ServerLink link, PlayerState? hostState, long hostSilentMs, string mission, bool down, bool menuOpen, long now,
                         int hostStandIn = 0, int hostVehicle = 0)
        {
            UpWithHost = false;
            _hostStandIn = hostStandIn; _hostVehicle = hostVehicle;
            _down = down;
            _nowMs = now;
            _myId = link.MyId;
            if (HostWorld.Swapping) { _alpha = 0; return; }   // the host's story is being swapped in: the screen and the player are the restore's
            if (link.IAmHost)
            {
                if (_host != 0) Leave();   // we were a guest a moment ago
                HostTick(link, mission, now);
                return;
            }
            if (_hosting) { _hosting = false; _guests.Clear(); _solo.Clear(); CoopScript.Log("together: we're no longer the host"); }
            _coverWanted = false;
            GuestTick(link, hostState, hostSilentMs, now);
            DrawCover(now, menuOpen);
        }

        void HostTick(ServerLink link, string mission, long now)
        {
            bool others = link.Roster.Count > 1, want = others && Sync.KeepTogether;
            if (want && !_hosting)
            {
                _hosting = true;
                _lastCash = MONEY._MONEY_GET_CASH_BALANCE();
                Money.Given = 0;   // what the mod paid before is in _lastCash already
                _partyId = (uint)_rng.Next(1, int.MaxValue);
                _lastAnnounce = -AnnounceMs;
                CoopScript.Log($"together: guests come along with us (party {_partyId} for older builds)");
            }
            else if (!want && _hosting) { _hosting = false; _guests.Clear(); }
            // Again and again: an Invite lost on the way left an older guest out of the party for good. End: our game
            // doesn't bring guests along (KeepTogether=No).
            if (others && now - _lastAnnounce >= AnnounceMs)
            {
                _lastAnnounce = now;
                link.SendParty(new PartyMsg { Kind = _hosting ? PartyKind.Invite : PartyKind.End, PartyId = _partyId });
            }
            if (!_hosting) return;
            _guests = Together.Guests(link.Roster.Select(e => e.Id), link.MyId, _solo);
            // What our story mission just did, for the guests' screens (twice: UDP).
            var t = _transitions.Tick(mission, MissionProbe.Checkpoint, Game.Player.Character.IsDead || CAM.IS_DEATH_FAIL_CAMERA_RUNNING(), now);
            if (t != null)
            {
                CoopScript.Log($"together: mission transition: {t.Write()}");
                if (_guests.Count > 0) { string s = t.Write(); link.SendNotice(Protocol.Broadcast, NoticeKind.Transition, s); link.SendNotice(Protocol.Broadcast, NoticeKind.Transition, s); }
            }
            // Money the host makes in a story mission goes to every guest too (not free-roam cash).
            // Not what the mod paid us (gifts, a gift back, the mod's tables): a Give the balance doesn't show yet counts next tick
            // (shortcut: cash spent in the same tick as a Give stays counted as mod money, so that much mission money isn't shared).
            int cash = MONEY._MONEY_GET_CASH_BALANCE(), rise = cash - _lastCash, share = rise - Money.Given;
            Money.Given = Math.Max(0, Money.Given - Math.Max(0, rise));
            if (_rewardResend > 0 && now >= _rewardResendAt)
            {
                link.SendParty(new PartyMsg { Kind = PartyKind.Reward, PartyId = _partyId, Amount = _rewardResend });
                _rewardResend = 0;
            }
            if (_lastCash >= 0 && share > 0 && _guests.Count > 0 && !Activities.Busy && MissionProbe.StoryMission)   // card winnings (the game's tables or the mod's) aren't mission money
            {
                link.SendParty(new PartyMsg { Kind = PartyKind.Reward, PartyId = _partyId, Amount = share });
                _rewardResend = share; _rewardResendAt = now + RewardResendMs;
                CoopScript.Log($"together: shared ${share / 100.0:0.00}");
            }
            _lastCash = cash;
        }

        // Guest: who the host is now. A new host (or none) starts us with them again, from a clean screen.
        void SyncHost(ServerLink link)
        {
            byte host = link.HostId != 0 && link.Roster.Count > 1 && link.Roster.Exists(e => e.Id == link.HostId) ? link.HostId : (byte)0;
            if (!_together.SetHost(host, host != 0 ? link.NameOf(host) : null)) return;
            Clear();
            _host = host; _hostParty = 0; _hostWasInMission = false; _goneSaid = false;
            if (host != 0) CoopScript.Log($"together: with {link.NameOf(host)} (the host)");
        }

        void GuestTick(ServerLink link, PlayerState? hostState, long hostSilentMs, long now)
        {
            SyncHost(link);
            if (_host == 0) { HoldOwnDeath = false; Near = false; return; }
            if (now - _lastChoiceSent >= RepeatMs) SendChoice(link, now, false);
            if (hostState == null) return;   // (HoldOwnDeath as last known: a tick at a table doesn't let our death through)
            var host = hostState.Value;
            string name = link.NameOf(_host);
            bool inMission = (host.Flags & StateFlags.InMission) != 0;
            if (inMission) _hostMissionMs = now;
            bool missionStarted = inMission && !_hostWasInMission;
            _hostWasInMission = inMission;
            var me = Game.Player.Character;
            float dist = me.Position.DistanceTo(CoopScript.ToGame(host.Position));
            bool meDead = me.IsDead;
            if (meDead) { if (!_diedAt.HasValue) _diedAt = me.Position; }
            else if (_diedAt.HasValue)
            {
                if (StoryTravel.Respawned(CoopScript.ToNet(_diedAt.Value), CoopScript.ToNet(me.Position)))
                {
                    _respawnedMs = now;
                    CoopScript.Log($"together: our game respawned us {me.Position.DistanceTo(_diedAt.Value):0} m from where we died, {dist:0} m from {name}");
                }
                _diedAt = null;
            }
            bool hostDead = (host.Flags & StateFlags.Dead) != 0, hostDown = hostDead || (host.Flags & StateFlags.Downed) != 0;
            // A host who's down or dead isn't in a cutscene, whatever their screen shows: we stay free to revive them.
            bool hostHidden = (host.Flags & (StateFlags.InCutscene | StateFlags.ScreenFaded)) != 0 && !hostDown;
            if (_jump.Seen(host.Position, host.TimeMs, now))
                CoopScript.Log($"together: {name} jumped {_jump.LastM:0} m in one go ({(hostHidden ? "under their fade" : hostDown ? "down or dead" : "no fade seen")}; we're {dist:0} m from them now)");
            if (hostHidden) _jump.Done();   // their fade takes us along by itself

            if (!_together.With)
            {
                // On our own, or the host's game doesn't bring guests along: nothing covers or moves us.
                HoldOwnDeath = false; Near = false; _countdown.Reset(); CancelArrive(); Show();
                if (_together.CameBack(dist, hostHidden))
                {
                    SendChoice(link, now, true);
                    Say($"Co-op: you're back with {name}");
                    CoopScript.Log("together: rode back to the host: with them again");
                }
                else if (_together.Solo && missionStarted && !Activities.Busy)
                    Say($"Co-op: {name} started a mission - {MenuKeys} / Rejoin {name} to go with them");
                return;
            }

            // The host's world is on its way (HostWorld): it puts us next to the host behind a fade once it's in. No
            // countdown or move of ours meanwhile: a move now would land us in our own story's world (the snow, for a
            // save in Chapter 1) at the host's spot.
            // (Show: an arrival dropped here left us frozen, and a black screen for the host's cutscene left us frozen
            // without control or any black, till the host's world was in.)
            if (HostWorld.HoldsParty) { CancelArrive(); Show(); _countdown.Reset(); return; }
            if (Activities.Busy) { CancelArrive(); Show(); _countdown.Reset(); return; }   // in a mini-game or activity: no fades or moves till it's over
            // The host's game went quiet (froze, closed, a very long load): never leave us black and frozen meanwhile.
            if (Together.HostGone(hostSilentMs))
            {
                if ((_hidden || _arrive != Arrive.None) && !_goneSaid) { _goneSaid = true; Say($"Co-op: {name} hasn't answered for a while - you can move again"); }
                CancelArrive(); Show(); _countdown.Reset();
                return;
            }
            _goneSaid = false;
            if (_together.Greet()) Say($"Co-op: story co-op with {name} - their fast travel, cutscenes and missions take you along, and past 300 m you're brought back");

            long sinceMission = _hostMissionMs < 0 ? -1 : now - _hostMissionMs;
            bool missionNow = sinceMission >= 0 && sinceMission < GuestTogether.MissionWindowMs;
            HoldOwnDeath = PartyHold.WaitForHost(true, hostDown, sinceMission);
            if (!hostDead) _hostDeadSince = -1; else if (_hostDeadSince < 0) _hostDeadSince = now;
            // The host's mission is failing: dead (not down: that we could revive) in it, past the seconds DownState
            // takes to bring a host back, or the host's game said so. Nothing to do here but wait for the restart.
            bool hostFailing = hostDead && PartyHold.WaitForHost(true, true, sinceMission)
                               && (Recent(now, 60000) == TransitionKind.Fail || now - _hostDeadSince > HostDeadMs);
            bool far = dist > FarDistance;
            Near = !far;
            // Black till the host's cutscene, loading or failed mission is over, unless the guest lifted it from the menu.
            bool stayCovered = StoryTravel.StayCovered(hostHidden, hostFailing, _lifted);

            // Our own death plays out first (DownState brings us back down where we fell, or the game respawns us): a move
            // now moved a dead player, and the respawn then moved them again.
            if (meDead) { CancelArrive(); _countdown.Reset(); return; }
            // Just into the host's story (HostWorld's restore or catch-up, or back after a dropped link): next to them our
            // way, a free seat in their wagon or train included, black through their cutscene.
            if (HostWorld.PlaceWanted) { HostWorld.TakePlace(); if (JoinPlace(name, host, dist, stayCovered, now)) return; }
            if (_arrive != Arrive.None) { ArriveTick(name, host, stayCovered, now); return; }   // being put next to the host, under the black

            // Respawned by our own game away from the host: straight back to them behind the black screen once the game's
            // fade-in is over, no countdown (StoryTravel.AfterRespawn).
            if (_respawnedMs >= 0)
            {
                var step = StoryTravel.AfterRespawn(now - _respawnedMs, CAM.IS_SCREEN_FADED_OUT() || CAM.IS_SCREEN_FADING_OUT(), dist, _hidden || stayCovered);
                if (step != RespawnStep.Wait) _respawnedMs = -1;
                if (step == RespawnStep.Go)
                {
                    _countdown.Reset();
                    CoopScript.Log($"together: back to {name} after our respawn ({dist:0} m away)");
                    Hide();
                    BeginArrive(host, $"Co-op: back with {name}");
                    ArriveTick(name, host, stayCovered, now);
                    return;
                }
            }

            // Rejoin from the menu: next to the host now, behind the black screen.
            if (_rejoinNow)
            {
                _rejoinNow = false;
                if (dist > JoinDistance && !hostFailing) { Hide(); BeginArrive(host, $"Co-op: you're with {name} again"); ArriveTick(name, host, stayCovered, now); return; }
                Say($"Co-op: you're with {name} again");
            }

            // The host jumped with no fade we saw (the game's respawn, a mission's own move of the player, a fade that went
            // by between two of their states): with them now, as for a fade, not after the countdown (or never, inside 300 m).
            if (_jump.Pending(now) && !hostHidden && !hostDown)
            {
                _jump.Done();
                if (StoryTravel.FollowJump(true, hostHidden, hostDown, dist) && !_hidden && !hostFailing)
                {
                    _countdown.Reset();
                    CoopScript.Log($"together: going with {name} after their jump ({dist:0} m away)");
                    Hide();
                    BeginArrive(host, $"Co-op: with {name} again");
                    ArriveTick(name, host, stayCovered, now);
                    return;
                }
            }

            // Left on the platform (MissedRide): the host rides off as a passenger (a stagecoach, a train seat) or stands on a
            // moving train or boat while we're on foot: a shorter countdown, then into a free seat of it, or on board by
            // their stand-in. Not on a horse or in a vehicle of our own (riding alongside on purpose).
            bool missed = false;
            if (!far && !_hidden && !hostHidden && !hostFailing && !_down && MissedRide.HostRidesOff(host) && dist > MissedRide.LeftM)
            {
                bool onFoot = !me.IsOnMount && !PED.IS_PED_IN_ANY_VEHICLE(me.Handle, false);
                bool roomHere = onFoot && (MissedRide.HostPassenger(host)
                    ? Peds.Exists(_hostVehicle) && Riding.FreePassengerSeat(VEHICLE.GET_VEHICLE_MAX_NUMBER_OF_PASSENGERS(_hostVehicle), s => VEHICLE.GET_PED_IN_VEHICLE_SEAT(_hostVehicle, s) != 0) >= 0
                    : Peds.Exists(_hostStandIn) && StoryTravel.StandInHere(Peds.Position(_hostStandIn).DistanceTo(CoopScript.ToGame(host.Position))));
                missed = _missed.Tick(true, MissedRide.Speed(host), roomHere, onFoot, dist, now);
            }
            else _missed.Reset();
            // Far (past 300 m), in their mission or in free roam: a short countdown, then over to them (Y: now).
            bool wanted = Together.AskToComeAlong(true, far || missed, _hidden);
            bool go = _countdown.Tick(wanted, now, far ? ComeAlong.AskMs : MissedRide.AskMs) || (_goNow && wanted);
            _goNow = false;
            if (wanted && !go)
            {
                if (_countdown.Asking && now - _lastSay > 1000)   // a kept line (Notify) while the countdown lasts: it ticks each second
                {
                    _lastSay = now;
                    if (!far && !_missedSaid) { _missedSaid = true; CoopScript.Log($"together: {name} rides off as a passenger ({MissedRide.Speed(host):0} m/s, {dist:0} m from us on foot): boarding us in {MissedRide.AskMs / 1000} s"); }
                    string ride = Peds.Exists(_hostVehicle) && TrainDrive.IsTrain(_hostVehicle) ? "train" : "ride";
                    Notify.Keep("follow", !far ? $"Co-op: {name}'s {ride} is leaving without you - aboard in {_countdown.SecondsLeft(now)} s.   Y: go now"
                                         : missionNow ? $"Co-op: going to {name}'s mission in {_countdown.SecondsLeft(now)} s.   Y: go now"
                                         : $"Co-op: too far from {name} - back with them in {_countdown.SecondsLeft(now)} s.   Y: go now", ttlMs: 1600);
                }
                return;
            }
            _missedSaid = false;

            if (!hostHidden && !hostFailing) _lifted = false;
            if ((hostHidden || hostFailing) && _lifted) return;   // lifted from the menu: this cutscene or loading leaves us be
            if (hostHidden || hostFailing)
            {
                Hide();
                if (hostFailing && !_upAfter) { _upAfter = true; CoopScript.Log($"together: {name} died in their mission: us held till they're back"); }
                // Far (the countdown ran out, or the host was moved far off under their fade): over to them now, still
                // black, so their cutscene can play here too. Not to a dead host: they come back at the checkpoint.
                if (far && !hostFailing) { BeginArrive(host, null); ArriveTick(name, host, stayCovered, now); return; }
                bool cutscene = (host.Flags & StateFlags.InCutscene) != 0;
                if (cutscene && !hostFailing && Cutscenes.Watching) return;   // the host's cutscene plays here too (Cutscenes.cs): no black screen
                _coverWanted = true;
                var recent = Recent(now, 30000);
                if (hostFailing || recent == TransitionKind.Fail) { _line1 = $"{name}'s mission failed"; _line2 = "you'll be with them at the checkpoint"; }
                else if (cutscene) { _line1 = $"{name} is in a cutscene"; _line2 = Cutscenes.Doing != null ? Cutscenes.Doing + "..." : "you'll join them when it ends (it plays in their game)"; }
                else if (recent == TransitionKind.Restart) { _line1 = $"{name} is restarting the mission"; _line2 = "you'll be with them at the checkpoint"; }
                else if (recent == TransitionKind.Start) { _line1 = $"{name} is starting a mission"; _line2 = "you'll join them when it's loaded"; }
                else { _line1 = $"{name} is loading"; _line2 = "you'll join them when it's done"; }
                // No word from them for a while (quit to the menu, a frozen game): say so, and the way out.
                string quiet = Together.QuietLine(hostSilentMs, name, MenuKeys);
                if (quiet != null) { _line2 = quiet; if (!_quietSaid) { _quietSaid = true; CoopScript.Log($"together: black for {name}, no word from them for {hostSilentMs / 1000} s"); } }
                else _quietSaid = false;
                return;
            }
            if (_hidden)
            {
                // The cutscene or transition is over: join the host while it's still black, then show. Next to them but
                // they sit in a wagon or train we're not in: into its free seat (StoryTravel.MoveAfterCover).
                bool seated = StoryTravel.HostSeated(host) && !_down && Peds.Exists(_hostVehicle);
                bool inIt = seated && PED.IS_PED_IN_VEHICLE(me.Handle, _hostVehicle, false);
                bool onFoot = !me.IsOnMount && !PED.IS_PED_IN_ANY_VEHICLE(me.Handle, false);
                bool seatHere = seated && !inIt && onFoot
                                && Riding.FreePassengerSeat(VEHICLE.GET_VEHICLE_MAX_NUMBER_OF_PASSENGERS(_hostVehicle), s => VEHICLE.GET_PED_IN_VEHICLE_SEAT(_hostVehicle, s) != 0) >= 0;
                if (StoryTravel.MoveAfterCover(dist, seated, inIt, seatHere, onFoot))
                {
                    if (dist <= JoinDistance) CoopScript.Log($"together: {name}'s cutscene or loading is over and they sit in a vehicle {dist:0} m away: into its free seat");
                    BeginArrive(host, null); ArriveTick(name, host, stayCovered, now); return;
                }
                Show();
                return;
            }
            if (far || missed)   // the countdown ran out (or Y)
            {
                Hide();
                if (!far) CoopScript.Log($"together: boarding {name}'s ride ({dist:0} m off)");
                BeginArrive(host, !far ? $"Co-op: aboard with {name}" : missionNow ? $"Co-op: you're with {name} for their mission" : $"Co-op: back with {name}");
                ArriveTick(name, host, stayCovered, now);
            }
        }

        // Just into the host's story (StoryTravel.PlaceOnJoin): behind our black screen to the host, or into the seat of the
        // vehicle they sit in, when we're not there already. The restore's fade (still out) gives way to our black screen
        // with its line at once. True when the arrival started.
        bool JoinPlace(string name, PlayerState host, float dist, bool stayCovered, long now)
        {
            var me = Game.Player.Character;
            bool seated = StoryTravel.HostSeated(host) && !_down;
            bool inIt = seated && Peds.Exists(_hostVehicle) && PED.IS_PED_IN_VEHICLE(me.Handle, _hostVehicle, false);
            // Right by them: moved only for a free seat in our copy of their vehicle (no copy, or full: nothing to gain).
            bool seatHere = seated && !inIt && Peds.Exists(_hostVehicle)
                            && Riding.FreePassengerSeat(VEHICLE.GET_VEHICLE_MAX_NUMBER_OF_PASSENGERS(_hostVehicle), s => VEHICLE.GET_PED_IN_VEHICLE_SEAT(_hostVehicle, s) != 0) >= 0;
            bool faded = CAM.IS_SCREEN_FADED_OUT() || CAM.IS_SCREEN_FADING_OUT();
            if (_arrive != Arrive.None || !StoryTravel.PlaceOnJoin(dist, seatHere, inIt))
            {
                CoopScript.Log($"together: in {name}'s story, {dist:0} m from them: " + (_arrive != Arrive.None ? "already on our way to them" : inIt ? "in their vehicle already" : "next to them already"));
                if (faded) { if (_hidden) _alpha = 255f; CAM.DO_SCREEN_FADE_IN(800); }   // hidden for their cutscene: our black screen, with its line, stays
                return false;
            }
            _countdown.Reset();
            CoopScript.Log($"together: in {name}'s story: putting us next to them ({dist:0} m away{(seated ? ", they sit in a vehicle: a free seat in it" : "")})");
            Hide();
            if (faded) { _alpha = 255f; CAM.DO_SCREEN_FADE_IN(500); }   // no flash of the world between the two black screens
            BeginArrive(host, $"Co-op: you're in {name}'s story, next to them");
            ArriveTick(name, host, stayCovered, now);
            return true;
        }

        // Next to the host, once our screen is black: placed at the host's spot as it is then, held still till the ground
        // and the host's interior are there (never more than StoryTravel.GroundWaitMs), landed on clear floor round the
        // host, then shown (or kept black while the host's cutscene or loading goes on). A tick at a time: the old move
        // waited inside one tick, and nothing was drawn meanwhile. The rules: src/Net/StoryTravel.cs.
        void BeginArrive(PlayerState host, string say)
        {
            _arrive = Arrive.Waiting;
            _arriveAt = Beside(host, _myId);   // for now: placed where the host is once the screen is black
            _arriveSay = say;
        }

        // host: the host's latest state; stayCovered: their cutscene, loading or failed mission goes on (StoryTravel.StayCovered).
        void ArriveTick(string name, PlayerState host, bool stayCovered, long now)
        {
            _coverWanted = true;
            _line1 = $"joining {name}"; _line2 = null;
            var me = Game.Player.Character;
            var hostAt = CoopScript.ToGame(host.Position);
            if (_arrive == Arrive.Waiting)
            {
                if (_alpha < 255f) return;   // not till the screen is black
                // Out of a wagon or boat of our own first: the move is ours, not the vehicle's (a ped moved from a seat
                // can take it along or be left half in it).
                if (PED.IS_PED_IN_ANY_VEHICLE(me.Handle, false)) TASK.CLEAR_PED_TASKS_IMMEDIATELY(me.Handle, false, true);
                _mover = RideDouble.Mover(me);
                _arriveAt = Beside(host, _myId);   // where the host is now: on a horse or a train they're metres on since the fade began
                EnsureWorldZone(_arriveAt);
                STREAMING.REQUEST_COLLISION_AT_COORD(_arriveAt);
                ENTITY.SET_ENTITY_COORDS(_mover, _arriveAt, false, false, false, false);
                ENTITY.FREEZE_ENTITY_POSITION(_mover, true);   // our horse too, till the ground loads
                _arrive = Arrive.Placed; _arriveMs = now;
                CoopScript.Log($"together: moved next to the host at {_arriveAt}" + (_mover != me.Handle ? " (on our horse)" : ""));
                return;
            }
            if (!Peds.Exists(_mover)) _mover = me.Handle;
            STREAMING.REQUEST_COLLISION_AT_COORD(hostAt);
            // The host inside (a saloon, a shop, a house): its floor loads after the map's, and a guest landed before it
            // fell through. GET_INTERIOR_AT_COORDS is 0 outdoors.
            int interior = INTERIOR.GET_INTERIOR_AT_COORDS(hostAt.X, hostAt.Y, hostAt.Z);
            bool inside = interior != 0 && INTERIOR.IS_VALID_INTERIOR(interior);
            bool groundLoaded = ENTITY.HAS_COLLISION_LOADED_AROUND_ENTITY(_mover), interiorReady = !inside || INTERIOR.IS_INTERIOR_READY(interior);
            long since = now - _arriveMs;
            // Travelling together: the host in a wagon, coach, boat or train seat: a free passenger seat in our copy of it;
            // the host standing on a moving train or boat: by their stand-in here, on our copy of it.
            bool seated = StoryTravel.HostSeated(host) && !_down, vehicleHere = seated && Peds.Exists(_hostVehicle);
            int seat = vehicleHere ? Riding.FreePassengerSeat(VEHICLE.GET_VEHICLE_MAX_NUMBER_OF_PASSENGERS(_hostVehicle), s => VEHICLE.GET_PED_IN_VEHICLE_SEAT(_hostVehicle, s) != 0) : -1;
            bool moving = StoryTravel.HostOnMovingFloor(host);
            bool standIn = Peds.Exists(_hostStandIn) && StoryTravel.StandInHere(Peds.Position(_hostStandIn).DistanceTo(hostAt));
            var step = StoryTravel.AfterPlaced(since, groundLoaded, interiorReady, seated, vehicleHere, seat, moving, standIn);
            if (step == ArriveStep.Wait) return;
            string how;
            if (step == ArriveStep.Seat)
            {
                if (_mover != me.Handle) { ENTITY.FREEZE_ENTITY_POSITION(_mover, false); PED._REMOVE_PED_FROM_MOUNT(me.Handle, true, false); }   // our horse stays here
                ENTITY.FREEZE_ENTITY_POSITION(me.Handle, false);   // not frozen in a moving seat
                TASK.CLEAR_PED_TASKS_IMMEDIATELY(me.Handle, false, true);
                PED.SET_PED_INTO_VEHICLE(me.Handle, _hostVehicle, seat);
                how = $"in seat {seat} of the host's vehicle {_hostVehicle:X} (model {ENTITY.GET_ENTITY_MODEL(_hostVehicle):X8}), in it now {PED.IS_PED_IN_VEHICLE(me.Handle, _hostVehicle, false)}";
            }
            else
            {
                // Clear floor round the host at their level (Mod/Landing.cs: not on a table, wagon, horse, roof or the host),
                // else the ground under the spot (Erekle2909's fork lands its party moves the same way). On a moving train
                // or boat round their stand-in here, which stands on our copy of it, and never a step down off its side.
                var anchor = standIn ? Peds.Position(_hostStandIn) : hostAt;
                bool landed = LandingSpot.Land(_mover, anchor, host.Heading, _myId, "together", moving && standIn);
                if (!landed) SnapToGround(_mover, _arriveAt);
                if (_mover != me.Handle) ENTITY.FREEZE_ENTITY_POSITION(_mover, false);
                how = (landed ? "clear floor" : "ground under the spot") + (standIn ? " by the host's stand-in" : "")
                    + (moving ? $", the host on a moving floor ({(standIn ? "a train or boat here" : "not seen here")})" : "")
                    + (seated ? (vehicleHere ? ", the host's vehicle full" : ", the host's vehicle not here") : "");
            }
            _arrive = Arrive.None;
            CoopScript.Log($"together: arrived after {since} ms (ground {(groundLoaded ? "loaded" : "not loaded")}"
                           + (inside ? $", interior {(interiorReady ? "ready" : "not ready")}" : "") + $"): {how}"
                           + (stayCovered ? "; the host's cutscene or loading goes on: still black" : ""));
            if (step != ArriveStep.Seat) HorseAlong.Follow("moved to the host");   // (in their wagon: not beside it)
            if (stayCovered) return;   // the hidden branch keeps us black till the host's is over
            Show();
            if (step == ArriveStep.Seat) Say($"Co-op: riding along with {name}");
            else if (_arriveSay != null) Say(_arriveSay);
        }

        void Hide()
        {
            if (_hidden) return;
            _hidden = true;
            var me = Game.Player.Character;
            ENTITY.FREEZE_ENTITY_POSITION(me.Handle, true);   // the black screen is drawn each tick (DrawCover), not the game's fade
            CoopScript.Log("together: host in a cutscene or loading: screen black with a message, us frozen");
            ENTITY.SET_ENTITY_INVINCIBLE(me.Handle, true);
            PLAYER.SET_PLAYER_CONTROL(Game.Player.Handle, false, 0, false);
        }

        void Show()
        {
            if (!_hidden) return;
            _hidden = false;
            var me = Game.Player.Character;
            ENTITY.FREEZE_ENTITY_POSITION(me.Handle, false);
            if (!_down)   // down, we stay unable to act and unhurt (DownState) until a revive or the get-up below
            {
                ENTITY.SET_ENTITY_INVINCIBLE(me.Handle, false);
                PLAYER.SET_PLAYER_CONTROL(Game.Player.Handle, true, 0, false);
            }
            CAM.DO_SCREEN_FADE_IN(800);   // only does anything if the game itself faded us meanwhile
            CoopScript.Log("together: the host's cutscene or loading is over (or we're on our own): screen back, us free");
            if (_upAfter) { _upAfter = false; UpWithHost = true; }   // the restart's done and we're with them
        }

        // Our own black screen with a line on top: the game's screen fade covers script text, so players saw plain
        // black and thought the game had hung. Faded in over CoverInMs as the host's screen fades, out over CoverOutMs.
        /// <summary>What our black screen is up for now (null: it isn't), for the wait times in the log (src/Net/WaitLog.cs).</summary>
        public string CoverReason => !_coverWanted || _alpha < 200f ? null
                                   : _arrive != Arrive.None ? "moving to the host" : _hidden ? "the host's cutscene or loading" : "black screen";

        void DrawCover(long now, bool menuOpen)
        {
            long dt = _alphaMs == 0 ? 0 : Math.Min(100, now - _alphaMs);   // a long tick gap doesn't jump it
            _alphaMs = now;
            _alpha = _coverWanted ? Math.Min(255f, _alpha + dt * 255f / CoverInMs) : Math.Max(0f, _alpha - dt * 255f / CoverOutMs);
            if (_coverWanted && _alpha == 0f) _alpha = 1f;   // the first tick draws something: ArriveTick waits for 255
            if (_alpha <= 0f || menuOpen) return;
            GRAPHICS.DRAW_RECT(0.5f, 0.5f, 1f, 1f, 0, 0, 0, (int)_alpha, true, false);
            if (!_coverWanted || _alpha < 200f) return;
            int a = (int)_alpha;
            if (_line1 != null) Ui.Text(_line1, 0.5f - _line1.Length * 0.00875f * 0.55f, 0.45f, 0.55f, Color.FromArgb(a, 235, 225, 200));
            if (_line2 != null) Ui.Text(_line2, 0.5f - _line2.Length * 0.00875f * 0.4f, 0.5f, 0.4f, Color.FromArgb(Math.Min(a, 220), 200, 190, 170));
        }

        void CancelArrive()
        {
            if (_arrive == Arrive.Placed && Peds.Exists(_mover) && _mover != Game.Player.Character.Handle) ENTITY.FREEZE_ENTITY_POSITION(_mover, false);   // us: Show() unfreezes
            _arrive = Arrive.None;
        }

        // The session is over or the mod stops: never leave us faded, frozen or without control, and the next
        // session starts with the host.
        public void Leave()
        {
            Clear();
            _together.SetHost(0);
            _host = 0; _hostParty = 0;
        }

        void Clear()
        {
            CancelArrive();
            _upAfter = false;
            HoldOwnDeath = false;
            Near = false;
            _hostMissionMs = -1;
            Show();
            _alpha = 0;
            _countdown.Reset();
            _goNow = false; _rejoinNow = false; _lifted = false;
            _transition = null;
            _jump.Reset(); _missed.Reset();
            _diedAt = null; _respawnedMs = -1;
            _guests.Clear();
            _solo.Clear();
            _hosting = false;
            _rewardResend = 0;
        }

        // Next to the host (a couple of metres behind them), on the ground, horse and all if we ride. Each guest has its
        // own spot by player id (Net/StoryMoves.cs): three guests landed on one point before.
        static Vector3 Beside(PlayerState host, byte myId)
        {
            var (dx, dy) = StoryMoves.Beside(host.Heading, myId);
            return CoopScript.ToGame(host.Position) + new Vector3(dx, dy, 0f);
        }

        // The same, at once (HostWorld after its restore, under its own black screen).
        internal static void MoveTo(PlayerState host, byte myId)
        {
            var me = Game.Player.Character;
            var at = Beside(host, myId);
            EnsureWorldZone(at);
            STREAMING.REQUEST_COLLISION_AT_COORD(at);
            int mover = RideDouble.Mover(me);
            ENTITY.SET_ENTITY_COORDS(mover, at, false, false, false, false);
            for (int i = 0; i < 60 && !ENTITY.HAS_COLLISION_LOADED_AROUND_ENTITY(mover); i++) Script.Yield();
            // Clear floor round the host at their level (Mod/Landing.cs, Erekle2909): not on a table, wagon, horse, roof or the host.
            if (!LandingSpot.Land(mover, CoopScript.ToGame(host.Position), host.Heading, myId, "party")) SnapToGround(mover, at);
            CoopScript.Log($"party: moved next to the host at {at}");
            HorseAlong.Follow("put next to the host");
        }

        // Guarma is its own world zone: its horizon and sea on when we're put there, off again on the mainland (a guest
        // moved to a host in Guarma fell into an empty ocean). From Erekle2909's fork.
        static bool _inGuarma;

        internal static void EnsureWorldZone(Vector3 target)
        {
            bool guarma = StoryMoves.IsGuarma(target.Y);
            int water = guarma ? 1 : 0;
            if (guarma == _inGuarma && WATER._GET_WORLD_WATER_TYPE() == water) return;
            _inGuarma = guarma;
            STREAMING._SET_GUARMA_WORLDHORIZON_ACTIVE(guarma);
            WATER._SET_WORLD_WATER_TYPE(water);
            CoopScript.Log($"party: world zone set to {(guarma ? "Guarma" : "the mainland")}");
        }

        // On the ground found at the spot: a move can leave us under it or high above it (from Erekle2909's fork).
        static unsafe void SnapToGround(int mover, Vector3 target)
        {
            if (!Peds.Exists(mover)) return;
            float gz = 0f;
            // From just above the host's height, not 20 m up: that found the highest surface (a roof, a tree, a shelf). Erekle2909.
            if (MISC.GET_GROUND_Z_FOR_3D_COORD(target.X, target.Y, target.Z + 1f, &gz, false)
                && StoryMoves.NeedsGroundSnap(Peds.Position(mover).Z, gz))
                ENTITY.SET_ENTITY_COORDS(mover, new Vector3(target.X, target.Y, gz + 0.5f), false, false, false, false);
        }

        static void Say(string text) => Notify.Say(text);
    }
}
