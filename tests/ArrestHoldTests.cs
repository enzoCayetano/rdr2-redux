// No co-op moves while we're arrested (sync step 7.2). Held from the first arrested tick, through the fade the game's
// busted sequence plays, and for AfterMs after the last arrested or faded tick. While held the game's death/arrest
// restart isn't held back either (PAUSE_DEATH_ARREST_RESTART holds both).
using RDR2Coop.Net;

static class ArrestHoldTests
{
    public static void Run(System.Action<bool, string> check)
    {
        var a = new ArrestHold();
        check(!a.Held, "arrest: free at the start");
        check(!a.Tick(false, false, 0), "arrest: nothing to report while free");
        check(a.Tick(true, false, 1000) && a.Held, "arrest: held on the first arrested tick, reported once");
        check(!a.Tick(true, false, 1100) && a.Held, "arrest: still held, not reported again");
        check(!a.Tick(false, true, 3000) && a.Held, "arrest: the fade after it keeps the hold");
        check(!a.Tick(false, true, 9000) && a.Held, "arrest: a long fade keeps the hold");
        check(!a.Tick(false, false, 9000 + ArrestHold.AfterMs - 1) && a.Held, "arrest: held until AfterMs after the last faded tick");
        check(a.Tick(false, false, 9000 + ArrestHold.AfterMs) && !a.Held, "arrest: let go AfterMs after the last faded tick, reported once");
        check(!a.Tick(false, false, 30000) && !a.Held, "arrest: free stays free");
        check(a.Tick(true, false, 40000) && a.Held, "arrest: a new arrest holds again");
        check(!a.Tick(false, false, 40000 + ArrestHold.AfterMs - 1) && a.Held, "arrest: no fade, still the AfterMs grace");
        check(a.Tick(false, false, 40000 + ArrestHold.AfterMs) && !a.Held, "arrest: let go after the grace");

        var b = new ArrestHold();
        check(!b.Tick(false, true, 500) && !b.Held, "arrest: a fade alone is no arrest");
        check(ArrestHold.AfterMs == 10000, "arrest: 10 s grace");

        check(ArrestHold.GuardDeath(true, false), "arrest: free and revivable, the death restart is held back");
        check(!ArrestHold.GuardDeath(true, true), "arrest: arrested, the game's restart goes ahead");
        check(!ArrestHold.GuardDeath(false, false), "arrest: nobody to revive us, no hold");
    }
}
