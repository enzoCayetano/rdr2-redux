// The copy's horse catches up by pace (plan step 3.7): ridden at the partner's own speed it never closed a
// 7.15 m p95 gap at a gallop, and moving it by coordinates cancels the task steering it. The gap along their
// direction of travel becomes a move-rate multiplier instead.
//
// Pure, so the tests run without the game.
using System;

namespace RDR2Coop.Net
{
    public sealed class HorsePace
    {
        public const float MinSpeed = 1f;   // under this, idle and turn animations should look normal

        // The game's horse gaits, in m/s, and how near counts as standing on its spot.
        public const float WalkSpeed = 1.8f, TrotSpeed = 4f, GallopSpeed = 10f, StandGap = 1.5f;

        // Tunable in game (`horsepace` on the dev bridge).
        public float Gain = 0.08f, MaxRate = 1.35f, MinRate = 0.8f;
        public float GaitGain = 0.25f, LeadSeconds = 0.15f, AimMetres = 6f;
        public float Pull = 6f, MaxPull = 10f;

        /// <summary>
        /// The blend the game wants for a horse moving at their speed: 1 walk, 2 trot, 3 gallop, straight from
        /// the speed so a trot is never walked. The gap along their travel corrects it, so the horse closes in
        /// or eases off rather than holding the gap.
        /// </summary>
        public float Gait(float theirSpeed, float signedGap)
        {
            if (theirSpeed < MinSpeed)
            {
                if (Math.Abs(signedGap) < StandGap) return 0f;
                return Clamp(GaitGain * signedGap);
            }
            float baseGait;
            if (theirSpeed >= GallopSpeed) baseGait = 3f;
            else if (theirSpeed >= TrotSpeed) baseGait = 2f + (theirSpeed - TrotSpeed) / (GallopSpeed - TrotSpeed);
            else if (theirSpeed >= WalkSpeed) baseGait = 1f + (theirSpeed - WalkSpeed) / (TrotSpeed - WalkSpeed);
            else baseGait = theirSpeed / WalkSpeed;
            return Clamp(baseGait + GaitGain * signedGap);
        }

        static float Clamp(float g) { return g < 0f ? 0f : g > 3f ? 3f : g; }

        /// <summary>
        /// Where the copy's horse should head: AimMetres along their horizontal direction of travel, at their
        /// height, so the order never nears its point. Their own spot when they are barely moving.
        /// </summary>
        public Vec3 Aim(Vec3 target, Vec3 velocity)
        {
            float vx = velocity.X, vy = velocity.Y;
            float speed = (float)Math.Sqrt(vx * vx + vy * vy);
            if (speed < MinSpeed) return target;
            return new Vec3(target.X + AimMetres * vx / speed, target.Y + AimMetres * vy / speed, target.Z);
        }

        /// <summary>
        /// How far the target is ahead of the copy along their horizontal direction of travel: positive means
        /// behind and needing to catch up, negative ahead. 0 when they are barely moving, so no direction.
        /// </summary>
        public static float SignedGap(Vec3 copy, Vec3 target, Vec3 velocity)
        {
            float vx = velocity.X, vy = velocity.Y;
            float speed = (float)Math.Sqrt(vx * vx + vy * vy);
            if (speed < 0.01f) return 0f;
            float dx = target.X - copy.X, dy = target.Y - copy.Y;
            return (dx * vx + dy * vy) / speed;
        }

        /// <summary>
        /// The copy's horse velocity: theirs plus a pull onto their position, horizontal only (the caller
        /// keeps the horse's own vertical speed), capped so a big gap is no launch. Off when Pull is 0 or
        /// they stand still.
        /// </summary>
        public bool Nudge(Vec3 copy, Vec3 target, Vec3 velocity, out Vec3 want)
        {
            want = default;
            float vx = velocity.X, vy = velocity.Y;
            if (Pull <= 0f || (float)Math.Sqrt(vx * vx + vy * vy) < MinSpeed) return false;
            float px = Pull * (target.X - copy.X), py = Pull * (target.Y - copy.Y);
            float len = (float)Math.Sqrt(px * px + py * py);
            if (len > MaxPull)
            {
                px *= MaxPull / len;
                py *= MaxPull / len;
            }
            want = new Vec3(vx + px, vy + py, 0f);
            return true;
        }

        /// <summary>The move-rate multiplier: 1 when they are not moving or the copy is right there.</summary>
        public float Rate(float signedGap, float theirSpeed)
        {
            if (theirSpeed < MinSpeed) return 1f;
            float r = 1f + Gain * signedGap;
            if (r > MaxRate) r = MaxRate;
            if (r < MinRate) r = MinRate;
            return r;
        }
    }
}
