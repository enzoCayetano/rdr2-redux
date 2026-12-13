// Pure rules for optional player-to-player friendly fire ([Gameplay] FriendlyFire=Yes, #2).
// Friendly-fire hits travel as standard Hit packets with EntityId == 0 and a weapon hash in Weapon
// (NPC hits on a player send 0 or Hit.RagdollFlag there), so older clients/relays need no wire changes.
// Each game advertises its setting with PoseFlags.FriendlyFire; it only applies between two
// players who both have it on, so neither side sees a hostile stand-in the other can't hurt.
// A partner's horse is hurt only when both players have friendly fire on.
using System;

namespace RDR2Coop.Net
{
    public static class FriendlyFireRules
    {
        public const float MaxRange = 150f;
        public const int HeadshotMinDamage = 250;
        public const uint Unarmed = 0xA2719263;   // weapon_unarmed: fists still mark the hit as a partner's

        public static bool IsPartnerHit(Hit hit) => hit.EntityId == 0 && hit.Weapon > Hit.RagdollFlag;

        public static bool Mutual(bool mine, PoseFlags theirs) => mine && (theirs & PoseFlags.FriendlyFire) != 0;

        public static bool CanAccept(bool enabled, bool targetDownOrDead, bool busyOrCutscene, Vec3 shooterPos, Vec3 targetPos)
        {
            if (!enabled || targetDownOrDead || busyOrCutscene) return false;
            return Vec3.Distance(shooterPos, targetPos) <= MaxRange;
        }

        public static int EffectiveDamage(int damage, int bone)
        {
            if (damage <= 0) return 0;
            int d = bone == Hit.HeadBone ? Math.Max(damage, HeadshotMinDamage) : damage;
            return Math.Min(d, Hit.MaxDamage);
        }

        /// <summary>A mount hit older than this on the sender's clock is not played.</summary>
        public const long StaleMountHitMs = 1500;

        /// <summary>Whether a copy of the owner's horse is shown invincible with its hits never sent.</summary>
        public static bool MountGuarded(bool protectedFlag, bool playerHorse, bool mutual) => protectedFlag || (playerHorse && !mutual);

        /// <summary>Whether a partner's hit on our own horse is taken: mutual, alive here, in range and fresh.</summary>
        public static bool CanAcceptMountHit(bool mutual, bool mountAliveHere, bool busyOrCutscene, Vec3 shooterPos, Vec3 mountPos, long ageMs)
        {
            if (!mutual || !mountAliveHere || busyOrCutscene || ageMs > StaleMountHitMs) return false;
            return Vec3.Distance(shooterPos, mountPos) <= MaxRange;
        }

        /// <summary>The raw health loss, capped at what no gun exceeds; no headshot minimum.</summary>
        public static int MountDamage(int raw) => raw <= 0 ? 0 : Math.Min(raw, Hit.MaxDamage);
    }
}
