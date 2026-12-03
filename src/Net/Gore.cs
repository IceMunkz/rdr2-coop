// Wounds on both screens ([Gameplay] SharedGore; game side: src/Mod/Gore.cs). A shot is a real bullet only in the game
// of the player who fired it: there the game (and a gore mod like Head Bleed V2) paints the hole and the blood. The
// other game gets the hit as numbers (a Hit packet: damage, bone, weapon) and its body stayed clean. Now:
//   - a guest shoots a copy: the owner's game applies the damage as before and paints the wound on its real NPC;
//   - the owner shoots its own NPC: it sends a wound (a Hit with Damage = Hit.Wound, no damage) to each partner,
//     whose game paints it on its copy, remembers it for a copy made again, and coats the corpse when it dies.
// Painting is the game's own damage packs (APPLY_PED_DAMAGE_PACK, names from femga's rdr3_discoveries
// ped_decals list); with Head Bleed V2 installed a 0-damage round with no owner also goes into the same bone, as
// Head Bleed builds its gore from bullet impacts it sees. Taken from zzyrrup's fork (branch
// cursor/gore-both-screens: Blood.Spray, WoundMark, the corpse coated twice) and fitted to our hit flow.
// Older builds drop a Wound hit: Hit.Sane refuses its damage (-1), and that check comes first since 0.7.6.
namespace RDR2Coop.Net
{
    public static class WoundRules
    {
        public const int ChestBone = 14413;   // SKEL_Spine3
        public const int GapMs = 150;         // one wound per body this often at most (a repeater's burst is one wound)
        public const int CorpseCoats = 2;     // a body's death wipes the first coat (zzyrrup's finding)
        public const int CorpseCoatGapMs = 700;
        public const int RememberMs = 10000;  // a copy that died here this soon after a wound: the owner's death is likely on its way

        /// <summary>The game's own damage packs (ped_decals): 0 front spray, 1 throat and chest, 2 face splatter,
        /// 3 face left, 4 face right, 5 dead chest, 6 dead back.</summary>
        public static readonly string[] Packs =
        {
            "PD_Blood_Spray_FRONT_V1", "PD_Blood_throat_chest", "PD_Face_Splatter", "PD_Blood_face_left", "PD_Blood_face_right",
            "PD_Dead_John_bloody_chest_vic", "PD_Dead_John_bloody_back_vic",
        };

        /// <summary>Which packs a wound gets: a live head the face, a live body the chest, a corpse all of them (what the
        /// killing screen already shows).</summary>
        public static bool Pack(int index, bool head, bool dead)
        {
            if (index < 0 || index >= Packs.Length) return false;
            if (dead) return true;
            return head ? index == 2 || index == 3 || index == 4 : index == 0 || index == 1;
        }

        /// <summary>Where the 0-damage round for Head Bleed goes: the bone hit, else the head or the chest.</summary>
        public static int AimBone(bool head, int bone) => bone != 0 ? bone : head ? Hit.HeadBone : ChestBone;

        /// <summary>Owner side: our own shot on one of our NPCs is sent to partners as a wound. Only a person (animals
        /// have no such packs), only one partners have a copy of (an id), never a mission ally's (they're guarded and
        /// not hurt), never a melee blow (no wound to paint), and not twice within GapMs.</summary>
        public static bool Send(bool byUs, bool human, bool shared, bool ally, bool melee, long sinceLastMs) =>
            byUs && human && shared && !ally && !melee && sinceLastMs >= GapMs;

        /// <summary>A copy died here but not (yet) in the owner's game. It was wounded a moment ago: a gore mod here may
        /// have finished it, and the owner's death is likely on its way, so it isn't stood up again at once.</summary>
        public static bool HoldDeath(bool wounded, long sinceWoundMs) => wounded && sinceWoundMs >= 0 && sinceWoundMs < RememberMs;
    }
}
