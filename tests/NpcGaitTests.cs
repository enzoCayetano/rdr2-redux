// An NPC copy's gait from the owner's speed (sync step 5.3). Blend 1 walk, 2 run, 3 sprint; horses use wider bands.
// A fleeing person runs on the copy too once it moves at all: scared people jog at walking-band speeds (the NPC
// echo counted copies of fleeing people walking while their owner's NPC ran, 11 Dec).
using RDR2Coop.Net;

static class NpcGaitTests
{
    public static void Run(System.Action<bool, string> check)
    {
        check(NpcGait.Blend(1.5f, false, false, false) == 1f, "gait: a person at 1.5 m/s walks");
        check(NpcGait.Blend(2.3f, false, false, false) == 2f, "gait: over 2.2 m/s runs");
        check(NpcGait.Blend(5.6f, false, false, false) == 3f, "gait: over 5.5 m/s sprints");
        check(NpcGait.Blend(0.5f, false, false, true) == 3f, "gait: far behind, it sprints to catch up");
        check(NpcGait.Blend(3f, true, false, false) == 1f, "gait: a horse at 3 m/s walks");
        check(NpcGait.Blend(4f, true, false, false) == 2f, "gait: a horse over 3.5 m/s canters");
        check(NpcGait.Blend(9.5f, true, false, false) == 3f, "gait: a horse over 9 m/s gallops");

        check(NpcGait.Blend(1.5f, false, true, false) == 2f, "gait: fleeing at 1.5 m/s runs");
        check(NpcGait.Blend(1.01f, false, true, false) == 2f, "gait: fleeing just over 1 m/s runs");
        check(NpcGait.Blend(0.9f, false, true, false) == 1f, "gait: fleeing but barely moving walks");
        check(NpcGait.Blend(6f, false, true, false) == 3f, "gait: fleeing fast still sprints");
        check(NpcGait.Blend(3f, true, true, false) == 2f, "gait: a fleeing horse canters");
    }
}
