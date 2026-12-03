// Wounds on both screens ([Gameplay] SharedGore; the rules and why: src/Net/Gore.cs). Paints a wound the other game
// counted onto the same body here, with the game's own damage packs, plus (Head Bleed V2 installed) a 0-damage round
// into that bone so Head Bleed builds its own gore here too. Owner side, also sends our own shots on our NPCs to the
// partners who have copies of them. From zzyrrup's fork (cursor/gore-both-screens: Blood.Spray and its Cue).
// Not yet tried in game; Head Bleed's reaction to the round is zzyrrup's finding, not checked against its code.
using System.Collections.Generic;
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class Gore
    {
        /// <summary>Head Bleed V2 is installed here (OtherMods.Known, at start).</summary>
        public static bool HeadBleed;

        const uint EntityDamaged = 0x18010D37;   // EVENT_ENTITY_DAMAGED: 0 damaged, 1 by whom, 2 weapon (femga's rdr3_discoveries, AI/EVENTS)
        const int EventSize = 9;
        static readonly Dictionary<int, long> _sentMs = new Dictionary<int, long>();
        static readonly Dictionary<int, long> _cueMs = new Dictionary<int, long>();
        static bool _saidSend, _saidCue;

        static bool Quiet() => Cutscenes.Playing || MissionProbe.InMissionScene;

        /// <summary>A gun's or a bow's wound (a punch or a knife leaves none of these packs; 0: not known).</summary>
        public static bool Shot(uint weapon) => weapon != 0 && (WEAPON.IS_WEAPON_A_GUN(weapon) || WEAPON.IS_WEAPON_BOW(weapon));

        /// <summary>Paints a wound on this body. cue: the round for Head Bleed too (a fresh hit, not a coat again).</summary>
        public static bool Paint(int ped, int bone, uint weapon, bool dead, bool cue)
        {
            if (!Sync.SharedGore || ped == 0 || !Peds.Exists(ped) || !PED.IS_PED_HUMAN(ped) || Quiet() || !Shot(weapon)) return false;
            bool head = bone == Hit.HeadBone;
            float scale = dead ? 1.6f : head ? 1.35f : 1.15f;
            for (int i = 0; i < WoundRules.Packs.Length; i++)
                if (WoundRules.Pack(i, head, dead)) PED.APPLY_PED_DAMAGE_PACK(ped, WoundRules.Packs[i], 0f, scale);
            if (cue && HeadBleed) Cue(ped, weapon, WoundRules.AimBone(head, bone));
            return true;
        }

        // A 0-damage round with no owner (nobody is blamed or credited) into the bone, from just outside the body, quiet.
        // It hurts nothing (Gunfire's bullets work the same way: the damage traps see no health lost).
        static void Cue(int ped, uint weapon, int bone)
        {
            long now = System.Environment.TickCount;
            if (_cueMs.TryGetValue(ped, out long last) && unchecked(now - last) < WoundRules.GapMs) return;
            if (_cueMs.Count > 64) _cueMs.Clear();
            _cueMs[ped] = now;
            Vector3 at = PED.GET_PED_BONE_COORDS(ped, bone, 0f, 0f, 0f);
            if (at.X * at.X + at.Y * at.Y + at.Z * at.Z < 1f) return;
            Vector3 from = at + ENTITY.GET_ENTITY_FORWARD_VECTOR(ped) * 0.65f + new Vector3(0f, 0f, 0.25f);
            MISC.SHOOT_SINGLE_BULLET_BETWEEN_COORDS(from, at, 0, true, weapon, 0, false, false, Gunfire.BulletSpeed, false);
            if (!_saidCue) { _saidCue = true; CoopScript.Log("gore: a partner's shot played on this body for Head Bleed (0 damage, no owner)"); }
        }

        /// <summary>A partner's hit was just applied to this NPC of ours (in our name, in a fight): the damage event it
        /// makes is theirs, not a shot of ours to send back.</summary>
        public static void Applied(int ped, long now)
        {
            if (_sentMs.Count > 128) _sentMs.Clear();
            _sentMs[ped] = now;
        }

        /// <summary>Owner side, every tick: our own shots on our NPCs go to the partners who have copies of them.</summary>
        public static unsafe void OwnerTick(ServerLink link, OwnedWorld owned, ICollection<byte> partners, long now)
        {
            if (!Sync.SharedGore || link == null || partners.Count == 0 || Quiet()) return;
            var events = AiEvents.Now(now);
            if (events.Count == 0) return;
            int me = PLAYER.PLAYER_PED_ID();
            ulong* data = stackalloc ulong[EventSize];
            for (int i = 0; i < events.Count; i++)
            {
                if (events[i] != EntityDamaged || !SCRIPTS.GET_EVENT_DATA(AiEvents.Queue, i, data, EventSize)) continue;
                int ped = unchecked((int)data[0]);
                if (unchecked((int)data[1]) != me || ped == 0 || !Peds.Exists(ped) || !ENTITY.IS_ENTITY_A_PED(ped)) continue;
                uint weapon = unchecked((uint)data[2]);
                ushort id = owned.IdOf(ped);
                bool ally = !ENTITY.IS_ENTITY_DEAD(ped) && PED.GET_RELATIONSHIP_BETWEEN_PEDS(ped, me) <= 2 && !PED.IS_PED_IN_COMBAT(ped, me);
                long since = _sentMs.TryGetValue(ped, out long t) ? now - t : long.MaxValue;
                if (!WoundRules.Send(true, PED.IS_PED_HUMAN(ped), id != 0, ally, !Shot(weapon), since)) continue;
                if (_sentMs.Count > 128) _sentMs.Clear();
                _sentMs[ped] = now;
                int bone = 0;
                PED.GET_PED_LAST_DAMAGE_BONE(ped, &bone);   // read, not cleared: the game and other mods may want it too
                foreach (byte to in partners) link.SendHit(to, id, Hit.Wound, bone, weapon);
                if (!_saidSend) { _saidSend = true; CoopScript.Log("gore: our shots' wounds go to partners' copies ([Gameplay] SharedGore)"); }
            }
        }
    }
}
