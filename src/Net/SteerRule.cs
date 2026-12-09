// How a stand-in on the new playback is moved (plan step 3.3, the position rule from section E): under
// 0.3 m and both still, nothing; further or off screen, put it where it should be; otherwise order a move
// again, throttled, to a point that always keeps room in front of the copy.
//
// What the in-game log taught (2026-12-09, echo at 150/30/2):
// - re-ordering every 150 ms restarted the copy's acceleration before it reached a walking pace, so it
//   trailed a metre for good; 300 ms is enough for it to walk;
// - a point that lands on or behind the copy completes the task and the ped stops dead, so the point is
//   always the gap plus half a metre ahead;
// - at the partner's own gait the copy travels exactly as fast as the point it walks to, so a gap never
//   closes: the gait has to rise with the gap, and it rises smoothly or it chatters.
//
// Pure, so the tests run without the game; Peds.Steer acts on it when [Testing] NewPlayback is on.
namespace RDR2Coop.Net
{
    public enum SteerAct { Hold, Retask, Snap }

    public static class SteerRule
    {
        public const float HoldGap = 0.3f, FarGap = 3f, SnapGap = 8f, StillSpeed = 0.3f;

        /// <summary>
        /// How often a move is ordered again on the new playback. The old 150 ms restarted the copy's
        /// acceleration before it reached a walking pace (measured: speed swinging 0.4-2.4 m/s every cycle).
        /// </summary>
        public const int RetaskMs = 300;

        /// <summary>
        /// gap: how far the copy is from where they are; targetSpeed: how fast the partner moves; copySpeed:
        /// how fast the copy itself moves; onScreen: whether the copy is in view.
        /// </summary>
        public static SteerAct Decide(float gap, float targetSpeed, float copySpeed, bool onScreen)
        {
            if (gap >= FarGap) return !onScreen || gap > SnapGap ? SteerAct.Snap : SteerAct.Retask;
            if (gap < HoldGap && targetSpeed < StillSpeed && copySpeed < StillSpeed) return SteerAct.Hold;
            return SteerAct.Retask;
        }

        /// <summary>
        /// How far ahead to aim, in seconds. The copy loses ground every time its move is ordered again, and
        /// a point that lands on or behind it makes the task complete and the ped stop (measured: a stalled
        /// copy at 0.1 m/s with a 25 ms old order). So the point always keeps at least half a metre in front
        /// of the copy, whatever the gap. Zero on a stop, so it walks to them and not past them.
        /// </summary>
        public static float LeadSeconds(float targetSpeed, float gap)
        {
            if (targetSpeed < StillSpeed) return 0f;
            float metres = gap + 0.5f;                 // room to walk before the point is reached
            float seconds = metres / targetSpeed;
            return seconds < 0.3f ? 0.3f : seconds;
        }

        /// <summary>
        /// Gait: 1 walk, 2 run, 3 sprint, and the values between them. Above the partner's own gait by the
        /// share of the gap, capped: a smooth rise, because a step between two gaits flip-flops every time
        /// the gap crosses it (measured: 0.7 -> 2.3 -> 0.5 m/s on the copy while the partner walked at 1.4).
        /// </summary>
        public static float Blend(float targetSpeed, float gap)
        {
            if (gap >= FarGap) return 3f;   // catching up on a real gap: do not dawdle at a walk
            float band = targetSpeed > 5.5f ? 3f : targetSpeed > 2.2f ? 2f : 1f;
            float blend = band + gap / 1.5f;
            return blend > 3f ? 3f : blend;
        }
    }
}
