// The copy's horse gait (plan step 3.7, second approach): the move rate had no effect on a ridden horse, and the
// old bands walked it at a trot (3.5 m/s) while the fixed 0.6 s lead parked it 4-5 m ahead at a gallop. The gait
// is the partner's speed in the game's blend scale, corrected by the gap along their travel, set every frame.
using System;
using RDR2Coop.Net;

static class HorseGaitTests
{
    public static void Run(Action<bool, string> check)
    {
        var p = new HorsePace();

        // The base gait from speed alone: the game's horse gaits.
        check(Near(p.Gait(0f, 0f), 0f), "gait: standing still is 0");
        check(Near(p.Gait(HorsePace.WalkSpeed, 0f), 1f), "gait: walking speed is blend 1");
        check(Near(p.Gait(HorsePace.TrotSpeed, 0f), 2f), "gait: trotting speed is blend 2");
        check(Near(p.Gait(HorsePace.GallopSpeed, 0f), 3f), "gait: galloping speed is blend 3");
        check(p.Gait(3.5f, 0f) > 1.5f, "gait: 3.5 m/s is a trot, not a walk (the old bands walked it)");
        float mid = p.Gait((HorsePace.WalkSpeed + HorsePace.TrotSpeed) / 2f, 0f);
        check(mid > 1.4f && mid < 1.6f, "gait: between walk and trot is between 1 and 2");
        check(Near(p.Gait(20f, 0f), 3f), "gait: never past 3");

        // The gap corrects it: behind is faster, ahead is slower, within 0..3.
        check(p.Gait(4f, 2f) > p.Gait(4f, 0f), "gait: behind is faster");
        check(p.Gait(4f, -2f) < p.Gait(4f, 0f), "gait: ahead is slower");
        check(Near(p.Gait(HorsePace.TrotSpeed, 1f), 2f + p.GaitGain), "gait: one metre behind is GaitGain more");
        check(Near(p.Gait(HorsePace.GallopSpeed, 50f), 3f), "gait: the correction never passes 3");
        check(Near(p.Gait(HorsePace.WalkSpeed, -50f), 0f), "gait: nor goes under 0");

        // Standing: a horse a little off its spot is not ridden in circles.
        check(Near(p.Gait(0.2f, 0.5f), 0f), "gait: standing and close is 0");
        check(p.Gait(0.2f, 4f) > 0f, "gait: standing but well behind still walks up");

        // The lead: how far ahead along their velocity the order aims, short and tunable.
        check(p.LeadSeconds > 0f && p.LeadSeconds <= 0.3f, "gait: the default lead is short");
        p.LeadSeconds = 0.4f; p.GaitGain = 0.5f;
        check(p.LeadSeconds == 0.4f && Near(p.Gait(HorsePace.TrotSpeed, 1f), 2.5f), "gait: lead and gain are tunable");
    }

    static bool Near(float a, float b) => Math.Abs(a - b) < 0.001f;
}
