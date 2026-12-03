// Fighting as a posse, on the game that runs the area (0.9.0-beta.20; the rules are src/Net/Posse.cs).
// Shared fire ([Gameplay] SplitAggro): once a second, the enemies near us who fight us or a guest's stand-in are
// counted, and AggroSplit says which should go for someone else: that enemy fights the guest's stand-in (its shots
// reach the guest as hits on the stand-in already do) or comes back to us. Enemies not yet fighting are never
// touched (a quiet mission stays quiet), nor a wagon's driver (a chase needs him on the reins), nor a mission ally.
// Posse difficulty ([Gameplay] PosseDifficulty, off unless asked for): the game's damage scale for its AI's weapons
// and each fighting enemy's accuracy rise with the partners in our area; both go back when it ends.
using System;
using System.Collections.Generic;
using System.Linq;
using RDR2;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    sealed class PosseCombat
    {
        const int PlanMs = 1000;
        const float Range = 90f;
        readonly AggroSplit _split = new AggroSplit();
        readonly Dictionary<int, int> _baseAccuracy = new Dictionary<int, int>();   // enemies we made straighter: their own accuracy
        int _scaledFor = -1;   // partners the AI damage scale is set for (-1: the game's own)
        long _lastPlanMs, _lastLogMs, _lastBrawlLogMs = -60000;
        static uint _unarmed;

        /// <summary>Every tick while our game runs the area. followers: the partners in it (their stand-ins).</summary>
        public void Tick(IDictionary<byte, Puppet> followers, byte myId, bool meDown, Func<byte, PlayerState?> stateOf, Func<byte, string> nameOf, long now)
        {
            int partners = followers.Count(kv => kv.Value != null && kv.Value.Exists);
            Scale(Sync.PosseDifficulty ? partners : 0);
            if (now - _lastPlanMs < PlanMs) return;
            _lastPlanMs = now;
            if (partners == 0 || (!Sync.SplitAggro && !Sync.PosseDifficulty) || MissionProbe.InMissionScene || Cutscenes.Playing)
            {
                if (_baseAccuracy.Count > 0 && !Sync.PosseDifficulty) RestoreAccuracy();
                return;
            }

            var me = Game.Player.Character;
            int meH = me.Handle;
            var byHandle = new Dictionary<int, byte> { [meH] = myId };
            var players = new List<AggroPlayer> { new AggroPlayer { Id = myId, Position = CoopScript.ToNet(me.Position), CanFight = !meDown && !me.IsDead } };
            foreach (var kv in followers)
            {
                if (kv.Value == null || !kv.Value.Exists) continue;
                byHandle[kv.Value.Handle] = kv.Key;
                var s = stateOf(kv.Key);
                bool can = s.HasValue && !s.Value.Dead && (s.Value.Flags & (StateFlags.Downed | StateFlags.InCutscene)) == 0
                           && !MissionCompanion.Playing.Contains(kv.Key);   // a hidden stand-in: the companion takes the fire
                players.Add(new AggroPlayer { Id = kv.Key, Position = s.HasValue ? s.Value.Position : CoopScript.ToNet(kv.Value.Position), CanFight = can });
            }

            var enemies = new List<AggroEnemy>();
            int scanned = 0, fighting = 0, sharedCount = 0, brawlers = 0;
            foreach (int h in EntityScan.Peds(new[] { me.Position }, Range))
            {
                scanned++;
                if (!Peds.Exists(h) || h == meH || byHandle.ContainsKey(h) || ENTITY.IS_ENTITY_DEAD(h) || !PED.IS_PED_HUMAN(h)) continue;
                if (PED.IS_PED_HOGTIED(h) || PED.IS_PED_INCAPACITATED(h) || OwnedWorld.CompanionSkip.Contains(h)) continue;
                if (MissionRoles.Side(h) == MissionRole.Ally || PED.IS_PED_GROUP_MEMBER(h, PLAYER.GET_PLAYER_GROUP(PLAYER.PLAYER_ID()), false)) continue;
                // Whom it fights: its current target when the game names one of us, else whichever of us it is in
                // combat with (the game often names no target for a man who is shooting from cover).
                int target = PED.GET_CURRENT_TARGET_FOR_PED(h);
                byte who;
                if (target == 0 || !byHandle.TryGetValue(target, out who) || !PED.IS_PED_IN_COMBAT(h, target))
                {
                    target = 0; who = 0;
                    foreach (var kv in byHandle)
                        if (PED.IS_PED_IN_COMBAT(h, kv.Key)) { target = kv.Key; who = kv.Value; if (kv.Key == meH) break; }
                    if (target == 0) continue;   // fights nobody of ours
                }
                fighting++;
                int veh = Peds.VehicleOf(h);
                if (veh != 0 && VEHICLE.GET_PED_IN_VEHICLE_SEAT(veh, -1) == h) continue;   // a driver keeps driving
                // The posse's enemy: a story mission's, or one who hates us (a gang); never the law (crimes are each
                // player's own, LawSync) nor someone fighting one player over a quarrel of his.
                bool shared = !LawSync.IsLawman(h) && (MissionProbe.StoryMission || MissionRoles.Side(h) == MissionRole.Enemy
                                                   || PED.GET_RELATIONSHIP_BETWEEN_PEDS(h, meH) == 5);
                // A fist fight stays with whoever it's with: a scripted brawl (the Valentine saloon) given a combat task
                // on a guest's stand-in could pull a gun, and a fist fight has no fire to share anyway.
                if (shared && Brawling(h)) { shared = false; brawlers++; }
                if (shared) sharedCount++;
                enemies.Add(new AggroEnemy { Key = h, Position = CoopScript.ToNet(Peds.Position(h)), Target = who, Shared = shared });
                if (Sync.PosseDifficulty && !_baseAccuracy.ContainsKey(h) && _baseAccuracy.Count < 128)
                {
                    int own = PED.GET_PED_ACCURACY(h);
                    _baseAccuracy[h] = own;
                    PED.SET_PED_ACCURACY(h, PosseScale.Accuracy(own, partners));
                }
            }
            if (brawlers > 0 && now - _lastBrawlLogMs > 30000) { _lastBrawlLogMs = now; CoopScript.Log($"shared fire: {brawlers} fist fighter(s) stay on their target"); }
            foreach (var h in _baseAccuracy.Keys.Where(x => !Peds.Exists(x) || ENTITY.IS_ENTITY_DEAD(x)).ToList()) _baseAccuracy.Remove(h);

            if (!Sync.SplitAggro || enemies.Count == 0) return;
            var moves = _split.Plan(enemies, players, myId, now);
            if (moves.Count == 0 && now - _lastLogMs > 30000)
            {
                _lastLogMs = now;   // a fight where nobody changes target: say why once in a while (players' logs)
                CoopScript.Log($"shared fire: {fighting} of {scanned} people near fight us, {sharedCount} the posse's; " +
                               $"{players.Count(p => p.Id != myId && p.CanFight)} partner(s) can take fire; nobody changes target");
            }
            var handleOf = byHandle.ToDictionary(kv => kv.Value, kv => kv.Key);
            foreach (var mv in moves)
            {
                if (!handleOf.TryGetValue(mv.Value, out int to) || !Peds.Exists(mv.Key)) continue;
                TASK.TASK_COMBAT_PED(mv.Key, to, 0, 16);
            }
            if (moves.Count > 0 && now - _lastLogMs > 5000)
            {
                _lastLogMs = now;
                var counts = enemies.GroupBy(e => moves.Any(m => m.Key == e.Key) ? moves.First(m => m.Key == e.Key).Value : e.Target)
                                    .Select(g => $"{nameOf(g.Key)} {g.Count()}");
                CoopScript.Log($"shared fire: {moves.Count} of {enemies.Count} enemies change target; now {string.Join(", ", counts)}" +
                               (MissionProbe.StoryMission ? " (story mission)" : ""));
            }
        }

        // The AI damage scale for this many partners (0: the game's own), set only when it changes.
        void Scale(int partners)
        {
            int want = partners > 0 ? Math.Min(partners, PosseScale.MaxPartners) : -1;
            if (want == _scaledFor) return;
            _scaledFor = want;
            if (want < 0)
            {
                PED.RESET_AI_WEAPON_DAMAGE_MODIFIER();
                RestoreAccuracy();
                CoopScript.Log("posse difficulty: enemies back to the game's own damage and accuracy");
                return;
            }
            PED.SET_AI_WEAPON_DAMAGE_MODIFIER(PosseScale.Damage(want));
            foreach (var kv in _baseAccuracy.ToList())
                if (Peds.Exists(kv.Key)) PED.SET_PED_ACCURACY(kv.Key, PosseScale.Accuracy(kv.Value, want));
            CoopScript.Log($"posse difficulty: {want} partner(s) here: enemy damage x{PosseScale.Damage(want):0.00}, accuracy +{PosseScale.AccuracyAdd(want)}");
        }

        void RestoreAccuracy()
        {
            foreach (var kv in _baseAccuracy)
                if (Peds.Exists(kv.Key) && !ENTITY.IS_ENTITY_DEAD(kv.Key)) PED.SET_PED_ACCURACY(kv.Key, kv.Value);
            _baseAccuracy.Clear();
        }

        /// <summary>Not the owner any more, or the session ended: everything back to the game's own.</summary>
        public void Clear()
        {
            _split.Clear();
            if (_scaledFor >= 0) { PED.RESET_AI_WEAPON_DAMAGE_MODIFIER(); _scaledFor = -1; }
            RestoreAccuracy();
        }

        // In a fist fight (or one with a melee weapon), or holding no gun at all.
        static bool Brawling(int h)
        {
            if (_unarmed == 0) _unarmed = MISC.GET_HASH_KEY("WEAPON_UNARMED");
            if (PED.IS_PED_IN_MELEE_COMBAT(h)) return true;
            uint w = Peds.CurrentWeapon(h);
            return w == 0 || w == _unarmed || WEAPON.IS_WEAPON_MELEE_WEAPON(w) || WEAPON._IS_WEAPON_KNIFE(w);
        }
    }
}
