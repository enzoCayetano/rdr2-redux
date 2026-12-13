// The victim side of a partner's hogtie: who tied us, when it lets go, and how the release retries. Pure, so the tests
// run without the game. The numbers match what RopeSync did inline before this was pulled out.
using RDR2Coop.Net;

static class TiedVictimTests
{
    public static void Run(System.Action<bool, string> check)
    {
        check(TiedVictim.RetryMs == 1500 && TiedVictim.MaxRetries == 6, "tied victim: retries every 1.5 s, six at most");

        var t = new TiedVictim();
        check(!t.Active && t.From == 0 && t.Why == TiedWhy.None, "tied victim: a fresh one is not tied");
        check(t.Tick(true, true, false, 0) == TiedStep.None, "tied victim: a tick with nothing tied does nothing");
        check(t.OnEnd(2, 7, RopeOutcome.Release, 0) == TiedEnd.NotOurs, "tied victim: an end with nothing tied is not ours");

        // Tied.
        t.Tie(2, 7, 1000);
        check(t.Active && t.From == 2 && t.Session == 7 && !t.Released, "tied victim: tie remembers who and which rope");
        check(t.Tick(true, false, true, 1000 + RopeRules.MaxHogtieMs - 1) == TiedStep.None && t.Why == TiedWhy.None,
            "tied victim: young, alive and their stand-in near: holds on");

        // The cap.
        check(t.Tick(true, false, true, 1000 + RopeRules.MaxHogtieMs) == TiedStep.Release && t.Why == TiedWhy.Time && t.Released,
            "tied victim: 20 s lets go, for time");

        // Their end comes in.
        t = new TiedVictim();
        t.Tie(2, 7, 0);
        check(t.OnEnd(2, 7, RopeOutcome.Hogtied, 10) == TiedEnd.NotOurs && !t.Released, "tied victim: the hogtie outcome itself does not release");
        check(t.OnEnd(3, 7, RopeOutcome.Release, 10) == TiedEnd.NotOurs && !t.Released, "tied victim: another partner's end is not ours");
        check(t.OnEnd(2, 8, RopeOutcome.Release, 10) == TiedEnd.NotOurs && !t.Released, "tied victim: another rope's end is not ours");
        check(t.OnEnd(2, 7, RopeOutcome.Breakout, 100) == TiedEnd.Release && t.Released, "tied victim: their matching end releases");
        check(t.OnEnd(2, 7, RopeOutcome.Release, 200) == TiedEnd.AlreadyReleased, "tied victim: the same end again is swallowed");
        check(t.Active, "tied victim: still tracked until the retries finish");

        // Reasons, in order: time, then death, then their stand-in gone.
        t = new TiedVictim();
        t.Tie(1, 1, 0);
        check(t.Tick(true, true, false, 5) == TiedStep.Release && t.Why == TiedWhy.Died, "tied victim: death beats their stand-in leaving");
        t = new TiedVictim();
        t.Tie(1, 1, 0);
        check(t.Tick(true, false, false, 5) == TiedStep.Release && t.Why == TiedWhy.Gone, "tied victim: their stand-in leaving releases");
        t = new TiedVictim();
        t.Tie(1, 1, 0);
        check(t.Tick(true, true, false, RopeRules.MaxHogtieMs) == TiedStep.Release && t.Why == TiedWhy.Time, "tied victim: time beats death");
        t = new TiedVictim();
        t.Tie(1, 1, 100);
        check(t.Tick(true, false, true, 50) == TiedStep.Release && t.Why == TiedWhy.Time, "tied victim: a clock that ran backwards releases");

        // Retries after a release: wait 1.5 s, free, repeat; the sixth try forces.
        t = new TiedVictim();
        t.Tie(1, 1, 0);
        t.Tick(true, true, true, 1000);   // died: released, retry at 2500
        check(t.Tick(true, false, true, 1001) == TiedStep.None && t.Why == TiedWhy.None, "tied victim: why clears once the release is over");
        check(t.Tick(true, false, true, 2499) == TiedStep.None, "tied victim: no retry before 1.5 s");
        check(t.Tick(true, false, true, 2500) == TiedStep.Free, "tied victim: retry one frees");
        check(t.Tick(true, false, true, 3999) == TiedStep.None, "tied victim: and waits again");
        check(t.Tick(true, false, true, 4000) == TiedStep.Free, "tied victim: retry two");
        check(t.Tick(true, false, true, 5500) == TiedStep.Free, "tied victim: retry three");
        check(t.Tick(true, false, true, 7000) == TiedStep.Free, "tied victim: retry four");
        check(t.Tick(true, false, true, 8500) == TiedStep.Free, "tied victim: retry five");
        check(t.Tick(true, false, true, 10000) == TiedStep.ForceFree, "tied victim: the sixth try ignores the carrier's hold");
        check(t.Tick(true, false, true, 11500) == TiedStep.Cleared && !t.Active, "tied victim: after six it clears even if still tied");

        // A clear forgets the retries: the next hogtie starts counting from one again.
        t.Tie(1, 2, 20000);
        check(t.Tick(true, true, true, 20001) == TiedStep.Release, "tied victim: a new hogtie after a clear releases on death");
        check(t.Tick(true, false, true, 20001 + TiedVictim.RetryMs) == TiedStep.Free, "tied victim: its first retry frees, not forces");

        // Freed early: the next tick clears.
        t = new TiedVictim();
        t.Tie(4, 2, 0);
        t.OnEnd(4, 2, RopeOutcome.Release, 10);
        check(t.Tick(false, false, true, 11) == TiedStep.Cleared && !t.Active && t.Session == 0 && !t.Released, "tied victim: no longer hogtied after a release: cleared");

        // A new tie after a clear starts fresh.
        t.Tie(5, 3, 100);
        check(t.Active && t.From == 5 && t.Session == 3 && !t.Released, "tied victim: ties again after a clear");
        t.Clear();
        check(!t.Active && t.From == 0 && t.Session == 0 && !t.Released, "tied victim: clear forgets it");
    }
}
