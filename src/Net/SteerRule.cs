// How a stand-in on the new playback is moved (plan step 3.3, the position rule from section E): under
// 0.3 m nothing, under 3 m keep the move and nudge it, further or off screen put it where it should be.
// Where the old rule walked to a point half a second ahead of the partner and then came back, the lead
// shrinks with the partner's speed and is nothing once they stop, so a stop is not overshot.
//
// Pure, so the tests run without the game; Peds.Steer acts on it when [Testing] NewPlayback is on.
namespace RDR2Coop.Net
{
    public enum SteerAct { Hold, Nudge, Retask, Snap }

    public static class SteerRule
    {
        public const float HoldGap = 0.3f, NudgeGap = 0.8f, FarGap = 3f, SnapGap = 8f, StillSpeed = 0.3f, MoveSpeed = 0.5f;

        /// <summary>
        /// How often a move is ordered again on the new playback. The old 150 ms restarted the copy's
        /// acceleration before it reached a walking pace (measured: speed swinging 0.4-2.4 m/s every
        /// cycle), which left it a metre behind for good.
        /// </summary>
        public const int RetaskMs = 300;

        /// <summary>
        /// gap: how far the copy is from where they are; targetSpeed: how fast the partner moves; copySpeed:
        /// how fast the copy itself moves; onScreen: whether the copy is in view; hasMoveTask: whether a move
        /// of theirs is still running this frame.
        /// </summary>
        public static SteerAct Decide(float gap, float targetSpeed, float copySpeed, bool onScreen, bool hasMoveTask)
        {
            if (gap >= FarGap) return !onScreen || gap > SnapGap ? SteerAct.Snap : SteerAct.Retask;
            if (gap < HoldGap && targetSpeed < StillSpeed && copySpeed < StillSpeed) return SteerAct.Hold;
            // Nudging cannot re-aim a move: it only changes the gait of the one already ordered, so the copy
            // walks to the point it was given and stops there. Fine while that point is still theirs (under
            // a metre); further back the point is stale and only a new order helps.
            if (gap < NudgeGap && hasMoveTask && copySpeed > MoveSpeed) return SteerAct.Nudge;
            return SteerAct.Retask;
        }

        /// <summary>
        /// How far ahead to aim, in seconds. The copy loses ground every time its move is ordered again, and
        /// a point that lands on or behind it makes the task complete and the ped stop (measured: a stalled
        /// copy at 0.1 m/s with a 25 ms old order). So the point always keeps at least <see cref="Room"/>
        /// metres of room in front of the copy, whatever the gap: half a metre plus the gap itself.
        /// Zero on a stop, so it walks to them and not past them.
        /// </summary>
        public static float LeadSeconds(float targetSpeed, float gap)
        {
            if (targetSpeed < StillSpeed) return 0f;
            float metres = gap + 0.5f;                 // room to walk before the point is reached
            float seconds = metres / targetSpeed;
            return seconds < 0.3f ? 0.3f : seconds;
        }

        /// <summary>Gait: 1 walk, 2 run, 3 sprint. Falls to the old bands, one step up while it is behind.</summary>
        public static float Blend(float targetSpeed, float gap)
        {
            if (gap >= FarGap) return 3f;   // catching up on a real gap: do not dawdle at a walk
            float band = targetSpeed > 5.5f ? 3f : targetSpeed > 2.2f ? 2f : 1f;
            // Any real deficit has to be run off: at the partner's own gait the copy travels exactly as fast
            // as the point it is walking to, so a gap that exists stays for good (measured: pinned at 1.03 m
            // with the copy at 1.4 m/s and the partner at 1.4).
            if (gap > 0.4f && band < 3f) band += 1f;
            return band;
        }
    }
}
