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

        // Tunable in game (`horsepace` on the dev bridge).
        public float Gain = 0.08f, MaxRate = 1.35f, MinRate = 0.8f;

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
