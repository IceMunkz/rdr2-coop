// Optional friendly fire between partners ([Gameplay] FriendlyFire=Yes, off by default; from Erekle2909's fork).
// Each game advertises its setting with PoseFlags.FriendlyFire, and it only applies between two players who both
// have it on, so neither side sees a stand-in the other can't hurt. Our shot on a partner's stand-in goes to them
// as a plain Hit with EntityId 0 and Hit.FriendlyFireFlag set in Weapon (an NPC's hit on a player carries 0 or
// Hit.RagdollFlag there). An older build never advertises the flag, so it is never sent one: no protocol change.
using System;

namespace RDR2Coop.Net
{
    public static class FriendlyFireRules
    {
        public const float MaxRange = 150f;
        public const int HeadshotMinDamage = 250;

        /// <summary>Both of us have friendly fire on.</summary>
        public static bool Mutual(bool mine, PoseFlags theirs) => mine && (theirs & PoseFlags.FriendlyFire) != 0;

        /// <summary>A hit on our player that a partner's own shot made (not an NPC in their game).</summary>
        public static bool IsPartnerShot(Hit hit) => hit.EntityId == 0 && (hit.Weapon & Hit.FriendlyFireFlag) != 0;

        /// <summary>A partner's shot we take: both on, we're up and not busy (a table, a cutscene...), and they're near.</summary>
        public static bool CanAccept(bool mutual, bool targetDownOrDead, bool busyOrCutscene, Vec3 shooterPos, Vec3 targetPos)
        {
            if (!mutual || targetDownOrDead || busyOrCutscene) return false;
            return Vec3.Distance(shooterPos, targetPos) <= MaxRange;
        }

        /// <summary>The damage a partner's shot does: a head shot at least HeadshotMinDamage, never more than a gun can.</summary>
        public static int EffectiveDamage(int damage, int bone)
        {
            if (damage <= 0) return 0;
            int d = bone == Hit.HeadBone ? Math.Max(damage, HeadshotMinDamage) : damage;
            return Math.Min(d, Hit.MaxDamage);
        }
    }
}
