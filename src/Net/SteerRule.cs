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
        /// How far ahead to aim. Not the old half second: that was to hide a fixed 70 ms buffer, and it left
        /// the copy walking to a point 1.5 m past a partner who had already stopped (1.51 m of measured
        /// drift). A tenth of a second keeps the walk continuous between orders and trails by speed / 10.
        /// </summary>
        public static float LeadSeconds(float targetSpeed)
        {
            return targetSpeed < StillSpeed ? 0f : 0.1f;
        }

        /// <summary>Gait: 1 walk, 2 run, 3 sprint. Falls to the old bands, one step up while it is behind.</summary>
        public static float Blend(float targetSpeed, float gap)
        {
            if (gap >= FarGap) return 3f;   // catching up on a real gap: do not dawdle at a walk
            float band = targetSpeed > 5.5f ? 3f : targetSpeed > 2.2f ? 2f : 1f;
            if (gap > 1f && band < 3f) band += 1f;
            return band;
        }
    }
}
