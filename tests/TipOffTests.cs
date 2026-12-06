using System;
using RDR2Coop.Net;

static class TipOffTests
{
    public static void Run(Action<bool, string> check)
    {
        long now = 1000000;
        long never = TipOffRules.NeverMs;
        check(TipOffRules.CanTip(true, true, 0, 40000, now, never, false), "an innocent partner may sell out a wanted one");
        check(!TipOffRules.CanTip(true, true, 100, 40000, now, never, false), "a wanted man cannot walk in and sell out a partner");
        check(!TipOffRules.CanTip(true, false, 0, 40000, now, never, false), "on foot only");
        check(!TipOffRules.CanTip(false, true, 0, 40000, now, never, false), "at the office only");
        check(TipOffRules.CanTip(true, true, 0, 40000, now, now - TipOffRules.PerTargetMs, false), "a target waits 30 minutes between tips");
        check(!TipOffRules.CanTip(true, true, 0, 40000, now, now - TipOffRules.PerTargetMs + 1, false), "one millisecond early is refused");
        check(!TipOffRules.CanTip(true, true, 0, 40000, now, never, true), "one pending tip per target");
        check(!TipOffRules.CanTip(true, true, 0, 0, now, never, false), "nothing to sell without a bounty");
        check(TipOffRules.PayCents(40000) == 10000, "a quarter of the bounty");
    }
}
