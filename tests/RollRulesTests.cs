using RDR2Coop.Net;

static class RollRulesTests
{
    public static void Run(System.Action<bool, string> check)
    {
        check(RollRules.CanRoll(10000, 0, false, false, false, false), "the first roll is allowed");
        check(!RollRules.CanRoll(10000, 9500, false, false, false, false), "a roll inside the cooldown is refused");
        check(RollRules.CanRoll(10700, 9500, false, false, false, false), "a roll after the cooldown is allowed");
        check(!RollRules.CanRoll(10000, 0, true, false, false, false), "no rolls while down");
        check(!RollRules.CanRoll(10000, 0, false, true, false, false), "no rolls on horseback");
        check(!RollRules.CanRoll(10000, 0, false, false, true, false), "no rolls in a cutscene");
        check(!RollRules.CanRoll(10000, 0, false, false, false, true), "no rolls while the scene is quiet");

        check(RollRules.Immune(10100, 10000), "immune early in the roll");
        check(!RollRules.Immune(10350, 10000), "immunity ends at 350 ms");
        check(RollRules.Rolling(10900, 10000) && !RollRules.Rolling(11000, 10000), "aim debuff lasts a second");
        check(!RollRules.Immune(9000, 10000), "a clock that runs backwards is not a roll");

        check(RollRules.AimAfter(60) == 24 && RollRules.AimAfter(100) == 40 && RollRules.AimAfter(0) == 0,
            "enemy accuracy is cut to 40 percent");
    }
}
