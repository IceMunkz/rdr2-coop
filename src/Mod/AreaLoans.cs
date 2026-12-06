// Area loans ([Gameplay] LendFightingNpcs=Yes in both games; off by default, not played in game yet). In the shared
// area one game, the area owner, runs every NPC and its followers see copies steered after it; an NPC a follower
// fights up close or has on its rope is lent to that follower's game for the length of it, as OneSync gives an
// entity to the client closest to it (docs/REDM-COMPARISON.md section 4, idea 3). Who gets which NPC and when it
// comes back: Net/EntityOwners.cs. The wire is the bubbles brawl loan's (Net/Migration.cs), nothing new:
// - owner -> follower: Action Grant (our id). The NPC never leaves our stream.
// - follower -> owner: Action Taken (our id, Extra = its own id), then a world packet of its own every round with only
//   the people it holds. Our real ped is bound to that stream (a MirrorWorld with LoansOnly) and driven after it, so
//   the other followers keep seeing it through our stream as before. Hits and tie-ups on it go to the holder.
// - either way: Action Return (our id). The follower's ped becomes its copy again; ours is ours again.
// The official 0.9.1 handles Grant and Taken only in the bubbles mode, so it never answers here and a grant lapses
// (EntityOwners leaves such a game alone after two); it ignores other games' world packets outside bubbles, so the
// holder's loan stream is never drawn there. Nothing runs in the bubbles mode (its own migration does) or when any
// player has bubbles on.
using System;
using System.Collections.Generic;
using System.Linq;
using RDR2;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    sealed class AreaLoans
    {
        const int StaleMs = 2000;          // a holder's loan stream this old: what it holds comes back
        const int SilentStateMs = 3000;    // a follower silent this long isn't ready for a loan
        const int HitWindowMs = 3000;      // a follower's hit this recent counts as fighting

        readonly int _smoothingMs;
        readonly EntityOwners _owners = new EntityOwners();
        readonly Dictionary<byte, MirrorWorld> _holders = new Dictionary<byte, MirrorWorld>();   // owner side: per holder, our lent peds bound to its stream
        readonly Dictionary<ushort, ushort> _gidOf = new Dictionary<ushort, ushort>();           // our id -> the holder's id for it
        readonly List<(byte guest, ushort id)> _unbindLater = new List<(byte, ushort)>();         // recalled while the world gate was closed
        readonly Dictionary<byte, long> _streamAt = new Dictionary<byte, long>();                // a holder's last loan packet (or its Taken)
        int _lastRound = -1;
        long _lapseLogMs;

        public AreaLoans(int smoothingMs) { _smoothingMs = smoothingMs; }

        MirrorWorld Holder(byte id)
        {
            if (!_holders.TryGetValue(id, out var m)) _holders[id] = m = new MirrorWorld(_smoothingMs) { LoansOnly = true };
            return m;
        }

        // ---- owner side ----

        // A world packet from a game that isn't our area's owner: a holder's loan stream, if it holds or is about to hold one of ours.
        public void Push(byte from, WorldSnapshot w, long at)
        {
            if (!_holders.ContainsKey(from) && _owners.CountFor(from) == 0) return;
            Holder(from).Push(w, at);
            _streamAt[from] = at;
        }

        // ---- holder side ----

        // Our area's owner offers us one of its people (its copy here becomes the real one). Not answered when lending is
        // off here, as the official build does: the grant lapses. Declined (Return) when we're full or between scenes.
        public void OnGrant(byte from, GuestAction a, ServerLink link, OwnedWorld owned, MirrorWorld mirror, byte areaOwner, bool usable, long now)
        {
            if (!usable || from != areaOwner || areaOwner == link.MyId) return;
            bool quiet = MissionProbe.InMissionScene || SceneQuiet.Now || Activities.Busy;
            int ped = EntityOwners.HolderTakes(mirror.AreaLoanCount, quiet) ? mirror.OnGrantArea(a.EntityId, now) : 0;
            if (ped == 0)
            {
                link.SendAction(from, ActionKind.Return, a.EntityId);
                CoopScript.Log($"area loan: declined {a.EntityId} from {link.NameOf(from)} ({(quiet ? "our game is between scenes" : mirror.AreaLoanCount >= EntityOwners.MaxPerGuest ? "we hold enough" : "no live copy of it here")})");
                return;
            }
            link.SendAction(from, ActionKind.Taken, a.EntityId, owned.IdForPed(ped, now));
            CoopScript.Log($"area loan: {link.NameOf(from)} lent us {a.EntityId}: our game simulates it now");
        }

        // ---- owner side ----

        // The follower took our grant: bind our real ped to its id in its stream.
        public void OnTaken(byte from, GuestAction a, ServerLink link, OwnedWorld owned, long now)
        {
            if (!_owners.Taken(a.EntityId, from, now))
            {
                link.SendAction(from, ActionKind.Return, a.EntityId);   // a late answer to a grant that lapsed: theirs goes back to being a copy
                CoopScript.Log($"area loan: {link.NameOf(from)} took {a.EntityId} after the grant lapsed: handed straight back");
                return;
            }
            int ped = owned.PedOf(a.EntityId);
            if (!Peds.Exists(ped) || ENTITY.IS_ENTITY_DEAD(ped) || a.Extra == 0)
            {
                _owners.Returned(a.EntityId, from, now);
                link.SendAction(from, ActionKind.Return, a.EntityId);
                CoopScript.Log($"area loan: {a.EntityId} is gone here: {link.NameOf(from)}'s game gives it back");
                return;
            }
            ENTITY.SET_ENTITY_AS_MISSION_ENTITY(ped, true, true);   // the ambient manager mustn't reclaim it while it's out (HandBack undoes it)
            _streamAt[from] = Math.Max(_streamAt.TryGetValue(from, out var heard) ? heard : 0, now);   // its loan stream starts now
            owned.Lend(a.EntityId, from, a.Extra);
            _gidOf[a.EntityId] = a.Extra;
            Holder(from).Bind(a.Extra, ped, ENTITY.GET_ENTITY_MAX_HEALTH(ped, false));
            CoopScript.Log($"area loan: {a.EntityId} ({ENTITY.GET_ENTITY_MODEL(ped):X8}) taken by {link.NameOf(from)} (their id {a.Extra}): their game simulates it");
        }

        // A Return about an area loan, either side. False: not one of ours (the bubbles migration's, as before).
        public bool OnReturn(byte from, GuestAction a, OwnedWorld owned, MirrorWorld mirror, byte areaOwner, ServerLink link, long now)
        {
            if (from == areaOwner && areaOwner != link.MyId && mirror.HoldsArea(a.EntityId))
            {
                mirror.ReturnArea(a.EntityId, "the owner took it back", false);
                return true;
            }
            if (!_owners.Knows(a.EntityId) || _owners.HolderOf(a.EntityId) != from) return false;
            bool wasOut = _owners.IsOut(a.EntityId);
            _owners.Returned(a.EntityId, from, now);
            if (wasOut) Unbind(owned, from, a.EntityId);
            CoopScript.Log(wasOut ? $"area loan: {a.EntityId} handed back by {link.NameOf(from)}" : $"area loan: {link.NameOf(from)} declined {a.EntityId}");
            return true;
        }

        void Unbind(OwnedWorld owned, byte guest, ushort id)
        {
            owned.Unlend(id);
            if (_gidOf.TryGetValue(id, out var gid)) { _gidOf.Remove(id); if (_holders.TryGetValue(guest, out var m)) m.Unbind(gid); }
        }

        void Recall(ServerLink link, OwnedWorld owned, byte guest, ushort id, string why, bool natives)
        {
            link.SendAction(guest, ActionKind.Return, id);
            if (natives) Unbind(owned, guest, id);
            else _unbindLater.Add((guest, id));
            CoopScript.Log($"area loan: took {id} back from {link.NameOf(guest)} ({why})");
        }

        void RecallAll(ServerLink link, OwnedWorld owned, string why, long now, bool natives)
        {
            foreach (var o in _owners.RecallAll(now)) Recall(link, owned, o.guest, o.id, why, natives);
        }

        // The world gate closed (a story swap, a loading screen): everything out comes back, no natives until it opens.
        public void GateClosed(ServerLink link, OwnedWorld owned, MirrorWorld mirror, long now)
        {
            if (_owners.Busy > 0) RecallAll(link, owned, "our world gate closed", now, false);
            if (mirror.AreaLoanCount > 0) mirror.ReturnAllArea("our world gate closed", true);
        }

        // Every tick with the world gate open, whatever our role. owner: who runs our area; usable: the switch is on and
        // nobody plays in bubbles; puppets: every player's stand-in here; stateOf: their last state and how long ago.
        public void Tick(ServerLink link, OwnedWorld owned, MirrorWorld mirror, byte owner, bool usable,
                         IDictionary<byte, Puppet> puppets, Func<byte, (bool has, PlayerState st, long silentMs)> stateOf, long now)
        {
            foreach (var u in _unbindLater) Unbind(owned, u.guest, u.id);
            _unbindLater.Clear();
            byte myId = link.MyId;

            // Holder side: our area's owner lent us people: stream them back, or hand them back when our game goes quiet.
            if (mirror.AreaLoanCount > 0)
            {
                if (!usable || owner == myId) mirror.ReturnAllArea(!usable ? "lending is off here now" : "our game runs its own area now", true);
                else if (MissionProbe.InMissionScene || SceneQuiet.Now || Activities.Busy) mirror.ReturnAllArea("our game is in a scene, a fade or an activity", true);
                else owned.SendLoans(link, mirror.AreaLoanPeds(), puppets, now);
            }

            // Owner side.
            if (owner != myId || !usable)
            {
                if (_owners.Busy > 0) RecallAll(link, owned, owner != myId ? "we no longer run the area" : "lending is off now", now, true);
                DropIdleHolders();
                return;
            }
            foreach (var kv in _holders.ToList())
            {
                var m = kv.Value;
                if (_owners.OutTo(kv.Key).Any() && now - (_streamAt.TryGetValue(kv.Key, out var heard) ? heard : 0) > StaleMs)
                    foreach (var id in _owners.OutTo(kv.Key).ToList()) { _owners.Returned(id, kv.Key, now); Recall(link, owned, kv.Key, id, "its loan stream stopped", true); }
                if (m.AnyBound) m.Tick(link, kv.Key, puppets, now);   // our lent peds, driven after the holder's stream
            }
            DropIdleHolders();
            if (owned.ScanRound == _lastRound) return;   // decide once per send round, on that round's scan
            _lastRound = owned.ScanRound;

            var followers = new Dictionary<byte, Puppet>();
            var guests = new List<LoanGuest>();
            foreach (var kv in puppets)
            {
                var s = stateOf(kv.Key);
                if (!s.has || s.st.Following != myId || !kv.Value.Exists) continue;
                const StateFlags busy = StateFlags.InCutscene | StateFlags.ScreenFaded | StateFlags.Dead | StateFlags.Downed | StateFlags.InMission | StateFlags.Bubbles;
                followers[kv.Key] = kv.Value;
                guests.Add(new LoanGuest { Id = kv.Key, Position = CoopScript.ToNet(kv.Value.Position), Ready = (s.st.Flags & busy) == 0 && s.silentMs < SilentStateMs });
            }
            if (guests.Count == 0 && _owners.Busy == 0) return;
            var me = Game.Player.Character;
            bool quiet = MissionProbe.StoryMission || MissionProbe.InMissionScene || SceneQuiet.Now || Cutscenes.Active || Activities.Busy;
            var candidates = quiet ? new List<LoanCandidate>() : Candidates(owned, followers, guests, me);
            foreach (var step in _owners.Decide(candidates, guests, CoopScript.ToNet(me.Position), quiet, now))
            {
                if (step.Kind == LoanStepKind.Grant)
                {
                    link.SendAction(step.Guest, ActionKind.Grant, step.Id);
                    CoopScript.Log($"area loan: offered {step.Id} ({ENTITY.GET_ENTITY_MODEL(owned.PedOf(step.Id)):X8}) to {link.NameOf(step.Guest)}, {step.Why}");
                }
                else if (step.Kind == LoanStepKind.Recall) Recall(link, owned, step.Guest, step.Id, step.Why, true);
                else if (now - _lapseLogMs > 5000) { _lapseLogMs = now; CoopScript.Log($"area loan: {link.NameOf(step.Guest)} never answered the offer of {step.Id} ({step.Why}): stays ours"); }
            }
        }

        void DropIdleHolders()
        {
            foreach (var id in _holders.Keys.ToList())
                if (_owners.CountFor(id) == 0 && !_holders[id].AnyBound) { _holders[id].Clear(); _holders.Remove(id); _streamAt.Remove(id); }
        }

        // Our people as the decision sees them: those out on loan by their holder's word, and the rest of the last scan
        // that a ready follower stands near (natives only for those).
        List<LoanCandidate> Candidates(OwnedWorld owned, Dictionary<byte, Puppet> followers, List<LoanGuest> guests, Ped me)
        {
            var list = new List<LoanCandidate>();
            foreach (var id in _owners.OutIds.ToList())
            {
                byte holder = _owners.HolderOf(id);
                if (!_gidOf.TryGetValue(id, out var gid) || !_holders.TryGetValue(holder, out var m) || !m.TryState(gid, out var e)) continue;   // no word yet: EntityOwners waits
                int h = owned.PedOf(id);
                var c = new LoanCandidate
                {
                    Id = id,
                    Position = e.Position,
                    Eligible = !e.Dead && e.MountId == 0 && e.VehicleId == 0 && (e.Flags & EntityFlags.Protected) == 0 && !MissionRoles.Known(h),
                };
                if ((e.Action == EntityAction.Lassoed && e.Lassoer == holder) || e.Action == EntityAction.Hogtied) { c.With = holder; c.Why = LoanReason.Rope; }
                else if (e.Aim == holder) { c.With = holder; c.Why = LoanReason.Fight; }
                list.Add(c);
            }
            int myHorse = Game.Player.ActiveHorse?.Handle ?? 0, lastMount = PED._GET_LAST_MOUNT(me.Handle);
            foreach (var cand in owned.LastCandidates)
            {
                if (cand.Dead || cand.MountHandle != 0) continue;
                int h = cand.Handle;
                ushort id = owned.IdOf(h);
                if (id == 0 || _owners.Knows(id)) continue;
                var near = guests.Where(g => g.Ready && Vec3.Distance(g.Position, cand.Position) <= EntityOwners.RopeRange)
                                 .OrderBy(g => Vec3.Distance(g.Position, cand.Position)).ToList();
                if (near.Count == 0 || !Peds.Exists(h)) continue;
                // Never a mission's person or ally, the host's horse, a cutscene part, a card player or someone in a wagon.
                bool eligible = PED.IS_PED_HUMAN(h) && h != myHorse && h != lastMount && Peds.VehicleOf(h) == 0
                    && !ENTITY.IS_ENTITY_A_MISSION_ENTITY(h) && !MissionRoles.Known(h) && !Cutscenes.HostParts.Contains(h) && !TableGames.CardPlayer(h)
                    && !MirrorWorld.IsCopyGroup(h);
                if (!eligible) continue;
                var c = new LoanCandidate { Id = id, Position = cand.Position, Eligible = true };
                foreach (var g in near)
                {
                    if (!followers.TryGetValue(g.Id, out var p) || !p.Exists) continue;
                    if ((PED.IS_PED_LASSOED(h) && PED._GET_LASSOER_OF_PED(h) == p.Handle) || (PED.IS_PED_HOGTIED(h) && owned.RopedBy(h) == g.Id))
                    { c.With = g.Id; c.Why = LoanReason.Rope; break; }
                    if (PED.IS_PED_IN_COMBAT(h, p.Handle) || owned.HitBy(h, HitWindowMs) == g.Id)
                    { c.With = g.Id; c.Why = LoanReason.Fight; break; }
                }
                if (c.With != 0) list.Add(c);
            }
            return list;
        }

        // A follower left the session: what it held is ours again (its game is gone: nothing to tell it).
        public void DropGuest(byte guest, OwnedWorld owned, long now)
        {
            foreach (var id in _owners.DropGuest(guest, now)) { Unbind(owned, guest, id); CoopScript.Log($"area loan: {id} is ours again, its holder left"); }
            if (_holders.TryGetValue(guest, out var m)) { m.Clear(); _holders.Remove(guest); }
            _streamAt.Remove(guest);
        }

        // Session over (the owned world and our area mirror clear themselves).
        public void Clear()
        {
            foreach (var m in _holders.Values) m.Clear();   // hands our bound peds back (MirrorWorld.Remove: bound, never deleted)
            _holders.Clear();
            _owners.Clear();
            _gidOf.Clear();
            _unbindLater.Clear();
            _streamAt.Clear();
            _lastRound = -1;
        }
    }
}
