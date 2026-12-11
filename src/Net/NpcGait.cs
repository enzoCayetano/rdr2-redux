// An NPC copy's gait from the owner's speed (Peds.Steer; sync step 5.3). Blend 1 walk, 2 run or canter, 3 sprint or
// gallop. A fleeing person runs once it moves at all: scared people jog at walking-band speeds, and their copies
// walked (NPC echo, 11 Dec). Pure.
namespace RDR2Coop.Net
{
    public static class NpcGait
    {
        public const float FleeRunFrom = 1f;   // m/s: a fleeing person moving faster than this runs

        public static float Blend(float speed, bool horse, bool fleeing, bool farBehind)
        {
            if (farBehind) return 3f;
            float blend = horse ? (speed > 9f ? 3f : speed > 3.5f ? 2f : 1f)
                                : (speed > 5.5f ? 3f : speed > 2.2f ? 2f : 1f);
            if (fleeing && speed > FleeRunFrom && blend < 2f) blend = 2f;
            return blend;
        }
    }
}
