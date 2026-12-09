// The stand-in position rule on the new playback (plan step 3.3): when to hold, nudge, re-order a move
// or put the copy where it belongs, and how far ahead a move should aim.
using RDR2Coop.Net;

static class SteerRuleTests
{
    public static void Run(System.Action<bool, string> check)
    {
        // Standing next to them, both still: leave it alone.
        check(SteerRule.Decide(0.2f, 0f, 0f, true, false) == SteerAct.Hold, "steer: close and both still holds");
        check(SteerRule.Decide(0.31f, 0f, 0f, true, false) == SteerAct.Retask, "steer: just past 0.3 m is not a hold");
        check(SteerRule.Decide(0.2f, 1f, 0f, true, true) == SteerAct.Retask, "steer: a partner who set off needs a move");

        // Walking with a move of their own running: keep it and change the gait.
        check(SteerRule.Decide(0.5f, 1.4f, 1.4f, true, true) == SteerAct.Nudge, "steer: a moving copy keeps its task");
        check(SteerRule.Decide(2.99f, 1.4f, 1.4f, true, true) == SteerAct.Nudge, "steer: a two-metre gap still nudges");
        check(SteerRule.Decide(2.99f, 1.4f, 0.1f, true, true) == SteerAct.Retask, "steer: a copy that stopped moving gets a new order");
        check(SteerRule.Decide(2.99f, 1.4f, 1.4f, true, false) == SteerAct.Retask, "steer: no move running means order one");

        // Three metres and out: catch up, and put it there if it is off screen or hopelessly far.
        check(SteerRule.Decide(3.01f, 1.4f, 1.4f, true, true) == SteerAct.Retask, "steer: a visible three metres catches up");
        check(SteerRule.Decide(3.01f, 1.4f, 1.4f, false, true) == SteerAct.Snap, "steer: out of view it is put there");
        check(SteerRule.Decide(8f, 1.4f, 1.4f, true, true) == SteerAct.Retask, "steer: eight metres in view still runs");
        check(SteerRule.Decide(8.01f, 1.4f, 1.4f, true, true) == SteerAct.Snap, "steer: past eight metres it is put there");

        // The lead: nothing when they stop, and never more than half a second.
        check(SteerRule.LeadSeconds(0f) == 0f, "lead: standing still aims at them, not past them");
        check(System.Math.Abs(SteerRule.LeadSeconds(1.4f) - 0.32f) < 0.001f, "lead: a walk is a third of a second");
        check(System.Math.Abs(SteerRule.LeadSeconds(3f) - 0.4f) < 0.001f, "lead: a jog is two fifths");
        check(SteerRule.LeadSeconds(10f) == 0.5f, "lead: a sprint is capped at half a second");

        // A stop is not overshot: at the stop sample the lead point is their own position.
        check(SteerRule.LeadSeconds(0f) == 0f, "lead: the stop sample aims exactly at them");

        // Gaits.
        check(SteerRule.Blend(1.4f, 0.5f) == 1f, "blend: walking is a walk");
        check(SteerRule.Blend(1.4f, 1.5f) == 2f, "blend: a walker a metre behind runs");
        check(SteerRule.Blend(3f, 0.5f) == 2f, "blend: a jog is a run");
        check(SteerRule.Blend(10f, 0.5f) == 3f, "blend: a sprint is a sprint");
        check(SteerRule.Blend(1.4f, 3f) == 3f, "blend: a far gap sprints whatever their speed");
        check(SteerRule.Blend(10f, 1.5f) == 3f, "blend: nothing goes past a sprint");
    }
}
