using System;
using RDR2Coop.Net;

static class HuntPressureTests
{
    public static void Run(Action<bool, string> check)
    {
        var p = new HuntPressure();
        p.Observe(0, 0); p.Observe(40_00, 1000);          // $40 rise
        check(p.Value == 20 && p.WantsHunt(600001), "+1 pressure per $2, and a hunt is wanted at 20");
        p.Observe(40_00, 2000);
        check(p.Value == 20, "an unchanged bounty adds nothing");

        p.BeginHunt(3000);
        check(!p.WantsHunt(3010), "no second hunt while one is running");
        p.OnKill(3100); p.OnKill(3110);
        check(p.Value == 0, "two kills take 15 each, floored at zero");
        p.EndHunt(2, 2, 3200);
        check(p.QuietUntilMs == 3200 + HuntRules.QuietBaseMs + HuntRules.KillHalfBonusMs, "killing the whole group adds ten minutes");

        var e = new HuntPressure();
        e.Observe(200_00, 0); e.Observe(300_00, 1000);    // $100 rise
        e.BeginHunt(2000); e.EndHunt(0, 3, 3000);          // escaped
        check(e.QuietUntilMs == 3000 + HuntRules.QuietMs(e.Value, false, false), "escaping fits the plain quiet timer");
        double before = e.Value; e.Decay(3000 + 60000);
        check(e.Value == before - HuntRules.PerMinute, "time alone cools it a little");

        var c = new HuntPressure();
        c.Observe(100_00, 0); c.Clear(0, 5000);
        check(c.Value == 0 && !c.Active, "paying off clears it");
        check(!c.WantsHunt(999999), "no hunt without a bounty");
    }
}
