// The copy's horse catches up by pace, not by position (plan step 3.7): a horse ridden at the partner's own
// speed never closes the gap (baseline 7.15 m p95 at a gallop), and moving it by coordinates cancels its task.
// HorsePace turns the gap along their direction of travel into a move-rate multiplier.
using System;
using RDR2Coop.Net;

static class HorsePaceTests
{
    public static void Run(Action<bool, string> check)
    {
        var east = new Vec3(10f, 0f, 0f);   // galloping east at 10 m/s

        // The signed gap: along their direction of travel, horizontal only.
        check(Near(HorsePace.SignedGap(new Vec3(0f, 0f, 0f), new Vec3(7f, 0f, 0f), east), 7f), "pace: 7 m behind is +7");
        check(Near(HorsePace.SignedGap(new Vec3(9f, 0f, 0f), new Vec3(7f, 0f, 0f), east), -2f), "pace: 2 m ahead is -2");
        check(Near(HorsePace.SignedGap(new Vec3(0f, 3f, 0f), new Vec3(7f, 0f, 0f), east), 7f), "pace: a sideways offset does not count");
        check(Near(HorsePace.SignedGap(new Vec3(0f, 0f, 5f), new Vec3(7f, 0f, 0f), east), 7f), "pace: height does not count");
        check(HorsePace.SignedGap(new Vec3(0f, 0f, 0f), new Vec3(7f, 0f, 0f), new Vec3(0f, 0f, 0f)) == 0f, "pace: no direction of travel, no gap");

        var p = new HorsePace();
        // Standing or walking slowly: the plain pace, so idle and turning animations look right.
        check(p.Rate(5f, 0f) == 1f, "pace: standing is 1");
        check(p.Rate(5f, HorsePace.MinSpeed - 0.01f) == 1f, "pace: below MinSpeed is 1");
        // Right where it should be: 1.
        check(Near(p.Rate(0f, 10f), 1f), "pace: no gap is 1");
        // Behind: faster, in proportion, never past MaxRate.
        check(p.Rate(2f, 10f) > 1f && p.Rate(4f, 10f) > p.Rate(2f, 10f), "pace: further behind is faster");
        check(Near(p.Rate(100f, 10f), p.MaxRate), "pace: never faster than MaxRate");
        // Ahead: slower, never under MinRate.
        check(p.Rate(-1f, 10f) < 1f, "pace: ahead is slower");
        check(Near(p.Rate(-100f, 10f), p.MinRate), "pace: never slower than MinRate");
        // The gain is the slope: 1 + Gain x gap inside the limits.
        check(Near(p.Rate(1f, 10f), 1f + p.Gain), "pace: one metre behind is 1 + Gain");
        // Tunable in game: new limits take effect at once.
        p.Gain = 0.2f; p.MaxRate = 1.5f; p.MinRate = 0.7f;
        check(Near(p.Rate(1f, 10f), 1.2f) && Near(p.Rate(50f, 10f), 1.5f) && Near(p.Rate(-50f, 10f), 0.7f), "pace: tuning changes the slope and limits");
        // Defaults are sane: a few metres behind is noticeably faster, but not absurd.
        var d = new HorsePace();
        check(d.Gain > 0f && d.MaxRate > 1f && d.MaxRate <= 1.6f && d.MinRate < 1f && d.MinRate >= 0.6f, "pace: sane defaults");
    }

    static bool Near(float a, float b) => Math.Abs(a - b) < 0.001f;
}
