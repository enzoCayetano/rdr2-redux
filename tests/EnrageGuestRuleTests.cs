// enRage off while we're a guest, on both builds (sync step 7.4): the decision EnrageGuest made inline, now shared.
// A guest with enRage running stops it once; once no guest for BackAfterMs it starts again; a guest tick in between
// restarts the wait.
using RDR2Coop.Net;

static class EnrageGuestRuleTests
{
    public static void Run(System.Action<bool, string> check)
    {
        check(EnrageGuestRule.BackAfterMs == 30000, "enRage guest: back after 30 s");

        var r = new EnrageGuestRule();
        check(r.Tick(false, true, 0) == EnrageGuestStep.None && !r.Stopped, "enRage guest: no guest, never stopped, nothing");
        check(r.Tick(true, false, 100) == EnrageGuestStep.None && !r.Stopped, "enRage guest: a guest without enRage running, nothing");
        check(r.Tick(true, true, 200) == EnrageGuestStep.Stop && r.Stopped, "enRage guest: a guest with enRage running stops it");
        check(r.Tick(true, false, 300) == EnrageGuestStep.None && r.Stopped, "enRage guest: stopped once, not again");

        check(r.Tick(false, false, 1000) == EnrageGuestStep.None, "enRage guest: no guest, the wait starts");
        check(r.Tick(false, false, 1000 + EnrageGuestRule.BackAfterMs - 1) == EnrageGuestStep.None && r.Stopped, "enRage guest: not yet");
        check(r.Tick(true, false, 20000) == EnrageGuestStep.None && r.Stopped, "enRage guest: a guest again, still stopped");
        check(r.Tick(false, false, 21000) == EnrageGuestStep.None, "enRage guest: the wait starts over");
        check(r.Tick(false, false, 21000 + EnrageGuestRule.BackAfterMs - 1) == EnrageGuestStep.None, "enRage guest: the old wait doesn't count");
        check(r.Tick(false, false, 21000 + EnrageGuestRule.BackAfterMs) == EnrageGuestStep.Start && !r.Stopped, "enRage guest: started again after 30 s");
        check(r.Tick(false, true, 60000) == EnrageGuestStep.None, "enRage guest: started once, not again");
        check(r.Tick(true, true, 70000) == EnrageGuestStep.Stop, "enRage guest: a new guest session stops it again");
    }
}
