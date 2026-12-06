using System;
using RDR2Coop.Net;

static class HuntRulesTests
{
    public static void Run(Action<bool, string> check)
    {
        check(HuntRules.Riders(49_99) == 2 && HuntRules.Riders(50_00) == 3, "riders: $49.99 two, $50 three");
        check(HuntRules.Riders(199_99) == 3 && HuntRules.Riders(200_00) == 4, "riders: $200 four");
        check(HuntRules.Riders(999_99) == 5 && HuntRules.Riders(1000_00) == 6, "riders: $1,000 six");
        check(HuntRules.QuietMs(0, false, false) == HuntRules.QuietBaseMs, "quiet at zero pressure is the base");
        check(HuntRules.QuietMs(100, false, false) == HuntRules.MinQuietMs, "quiet at full pressure is the floor");
        check(HuntRules.QuietMs(50, true, false) == HuntRules.QuietBaseMs / 2 + HuntRules.KillHalfBonusMs, "killing half adds ten minutes");
        check(HuntRules.QuietMs(100, false, true) == HuntRules.FirstQuietMs, "the first hunt waits five minutes");
    }
}
