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

        // Walking with a move of their own running: keep it while the point it aims at is still theirs.
        check(SteerRule.Decide(0.5f, 1.4f, 1.4f, true, true) == SteerAct.Nudge, "steer: a moving copy keeps its task");
        check(SteerRule.Decide(0.79f, 1.4f, 1.4f, true, true) == SteerAct.Nudge, "steer: inside a metre it keeps it");
        check(SteerRule.Decide(0.81f, 1.4f, 1.4f, true, true) == SteerAct.Retask,
            "steer: further back the ordered point is stale, so order again");
        check(SteerRule.Decide(2.99f, 1.4f, 1.4f, true, true) == SteerAct.Retask, "steer: a two-metre gap gets a new order");
        check(SteerRule.Decide(2.99f, 1.4f, 0.1f, true, true) == SteerAct.Retask, "steer: a copy that stopped moving gets a new order");
        check(SteerRule.Decide(2.99f, 1.4f, 1.4f, true, false) == SteerAct.Retask, "steer: no move running means order one");

        // Three metres and out: catch up, and put it there if it is off screen or hopelessly far.
        check(SteerRule.Decide(3.01f, 1.4f, 1.4f, true, true) == SteerAct.Retask, "steer: a visible three metres catches up");
        check(SteerRule.Decide(3.01f, 1.4f, 1.4f, false, true) == SteerAct.Snap, "steer: out of view it is put there");
        check(SteerRule.Decide(8f, 1.4f, 1.4f, true, true) == SteerAct.Retask, "steer: eight metres in view still runs");
        check(SteerRule.Decide(8.01f, 1.4f, 1.4f, true, true) == SteerAct.Snap, "steer: past eight metres it is put there");

        // The lead: nothing on a stop; while they move, the point stays at least half a metre in front of
        // the copy, so the ordered task never lands on it and stops it dead.
        check(SteerRule.LeadSeconds(0f, 0.5f) == 0f, "lead: standing still aims at them, not past them");
        check(System.Math.Abs(SteerRule.LeadSeconds(1.4f, 0.4f) - 0.9f / 1.4f) < 0.001f,
            "lead: the gap plus half a metre, in seconds at their speed");
        check(SteerRule.LeadSeconds(10f, 0.4f) == 0.3f, "lead: never less than a third of a second");
        bool room = true;
        foreach (float g in new[] { 0f, 0.2f, 0.4f, 1f, 2.9f })
            foreach (float v in new[] { 0.4f, 1.4f, 3f, 9f })
                if (v * SteerRule.LeadSeconds(v, g) - g < 0.5f - 0.001f) room = false;
        check(room, "lead: half a metre of walking room in front of the copy, at every gap and speed");

        // A stop is not overshot: at the stop sample the lead is nothing, whatever the gap.
        check(SteerRule.LeadSeconds(0f, 2f) == 0f, "lead: the stop sample aims exactly at them");

        // Gaits.
        check(SteerRule.Blend(1.4f, 0.3f) == 1f, "blend: on their heels it walks");
        check(SteerRule.Blend(1.4f, 0.5f) == 2f, "blend: half a metre behind it runs, or it never closes");
        check(SteerRule.Blend(3f, 0.3f) == 2f, "blend: a jog on their heels is a run");
        check(SteerRule.Blend(3f, 0.5f) == 3f, "blend: a jog half a metre behind strides out");
        check(SteerRule.Blend(10f, 0.5f) == 3f, "blend: a sprint is a sprint");
        check(SteerRule.Blend(1.4f, 3f) == 3f, "blend: a far gap sprints whatever their speed");
        check(SteerRule.Blend(10f, 0.5f) == 3f, "blend: nothing goes past a sprint");

        // How often a move is ordered again: slow enough for the copy to reach a walking pace.
        check(SteerRule.RetaskMs == 300, "steer: a move is re-ordered every 300 ms, not every frame");
    }
}
