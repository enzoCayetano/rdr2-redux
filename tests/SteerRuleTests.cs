// The stand-in position rule on the new playback (plan step 3.3): when to hold, order a move again or put
// the copy where it belongs, how far ahead to aim and how hard to walk.
using RDR2Coop.Net;

static class SteerRuleTests
{
    static bool Near(float a, float b) { return System.Math.Abs(a - b) < 0.001f; }

    public static void Run(System.Action<bool, string> check)
    {
        // Standing next to them, both still: leave it alone.
        check(SteerRule.Decide(0.2f, 0f, 0f, true) == SteerAct.Hold, "steer: close and both still holds");
        check(SteerRule.Decide(0.31f, 0f, 0f, true) == SteerAct.Retask, "steer: just past 0.3 m is not a hold");
        check(SteerRule.Decide(0.2f, 1f, 0f, true) == SteerAct.Retask, "steer: a partner who set off needs a move");
        check(SteerRule.Decide(0.2f, 0f, 1.4f, true) == SteerAct.Retask, "steer: a copy still moving is not held");

        // Any real gap is a new order: a move that is not re-aimed walks to a stale point and stops.
        check(SteerRule.Decide(0.5f, 1.4f, 1.4f, true) == SteerAct.Retask, "steer: half a metre gets a new order");
        check(SteerRule.Decide(2.99f, 1.4f, 1.4f, true) == SteerAct.Retask, "steer: a two-metre gap gets a new order");

        // Three metres and out: catch up, and put it there if it is off screen or hopelessly far.
        check(SteerRule.Decide(3.01f, 1.4f, 1.4f, true) == SteerAct.Retask, "steer: a visible three metres catches up");
        check(SteerRule.Decide(3.01f, 1.4f, 1.4f, false) == SteerAct.Snap, "steer: out of view it is put there");
        check(SteerRule.Decide(8f, 1.4f, 1.4f, true) == SteerAct.Retask, "steer: eight metres in view still runs");
        check(SteerRule.Decide(8.01f, 1.4f, 1.4f, true) == SteerAct.Snap, "steer: past eight metres it is put there");

        // The lead: nothing on a stop, and a small fixed one while they move. It must not grow with the gap:
        // that made the copy leapfrog past the target and back (measured, from a replay: gap 2.0-3.0 m with
        // the copy at 0.3-5.2 m/s and the partner at 1.4).
        check(SteerRule.LeadSeconds(0f) == 0f, "lead: standing still aims at them, not past them");
        check(SteerRule.LeadSeconds(1.4f) == 0.15f, "lead: a walk leads by a small fixed amount");
        check(SteerRule.LeadSeconds(10f) == 0.15f, "lead: and so does a sprint");

        // The gait rises with the gap instead of stepping, or it flip-flops every time the gap crosses a
        // step: measured on the copy as 0.7 -> 2.3 -> 0.5 m/s while the partner walked at a steady 1.4.
        check(Near(SteerRule.Blend(1.4f, 0f), 1f), "blend: on their heels a walk");
        check(Near(SteerRule.Blend(1.4f, 0.3f), 1.1f), "blend: a tenth up at 0.3 m");
        check(SteerRule.Blend(1.4f, 0.6f) > SteerRule.Blend(1.4f, 0.2f), "blend: more gap, more pace");
        check(Near(SteerRule.Blend(3f, 0.3f), 2.1f), "blend: a jog keeps its run");
        check(SteerRule.Blend(10f, 0.3f) == 3f, "blend: a sprint is a sprint");
        check(SteerRule.Blend(1.4f, 3f) == 3f, "blend: a far gap sprints whatever their speed");
        check(SteerRule.Blend(10f, 2.9f) == 3f, "blend: nothing goes past a sprint");

        // How often a move is ordered again: slow enough for the copy to reach a walking pace.
        check(SteerRule.RetaskMs == 300, "steer: a move is re-ordered every 300 ms, not every frame");
    }
}
