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
        public const float HoldGap = 0.3f, FarGap = 3f, SnapGap = 8f, StillSpeed = 0.3f, MoveSpeed = 0.5f;

        /// <summary>
        /// gap: how far the copy is from where they are; targetSpeed: how fast the partner moves; copySpeed:
        /// how fast the copy itself moves; onScreen: whether the copy is in view; hasMoveTask: whether a move
        /// of theirs is still running this frame.
        /// </summary>
        public static SteerAct Decide(float gap, float targetSpeed, float copySpeed, bool onScreen, bool hasMoveTask)
        {
            if (gap >= FarGap) return !onScreen || gap > SnapGap ? SteerAct.Snap : SteerAct.Retask;
            if (gap < HoldGap && targetSpeed < StillSpeed && copySpeed < StillSpeed) return SteerAct.Hold;
            // Nudging only helps a copy that is actually moving; one held up by a fence falls to Retask,
            // where the stuck check lives.
            if (hasMoveTask && copySpeed > MoveSpeed) return SteerAct.Nudge;
            return SteerAct.Retask;
        }

        /// <summary>
        /// How far ahead to aim. The old fixed 0.5 s at a jog was a 1.5 m point the copy walked to after
        /// the partner had already stopped, which is most of the measured drift.
        /// </summary>
        public static float LeadSeconds(float targetSpeed)
        {
            if (targetSpeed < StillSpeed) return 0f;
            float lead = 0.25f + 0.05f * targetSpeed;
            return lead > 0.5f ? 0.5f : lead;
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
