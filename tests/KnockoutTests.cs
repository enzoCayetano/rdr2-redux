// The downed stand-in's pose keeper (plan step 3.3): the fallback to ragdoll is not lost when the pose
// is given again, and a model that refuses it is not jerked every second.
using RDR2Coop.Net;

static class KnockoutTests
{
    public static void Run(System.Action<bool, string> check)
    {
        var w = new KnockoutWatch();
        w.Start(0);
        check(!w.Due(999) && w.Check(999, false) == KoAction.None, "ko: no check before 1 s");

        w.Start(0);
        check(w.Check(1000, true) == KoAction.None, "ko: a held pose is not re-ordered");
        for (long t = 2000; t <= 60000; t += 1000) w.Check(t, true);
        check(!w.FellBack && w.Reissues == 0, "ko: held pose never reissues over 60 s");

        w.Start(0);
        check(w.Check(1000, false) == KoAction.Reissue, "ko: a dropped pose is ordered again");
        check(w.Check(2000, true) == KoAction.None, "ko: a pose that took is left alone");
        for (long t = 3000; t <= 60000; t += 1000) w.Check(t, true);
        check(!w.FellBack && w.Reissues == 1, "ko: dropped once then held -> one reissue, no fallback");

        w.Start(0);
        check(w.Check(1000, false) == KoAction.Reissue, "ko: refused pose reissue 1");
        check(w.Check(2000, false) == KoAction.Reissue, "ko: refused pose reissue 2");
        check(w.Check(3000, false) == KoAction.Reissue, "ko: refused pose reissue 3");
        check(w.Check(4000, false) == KoAction.Fallback, "ko: refused pose falls back after 3 tries");
        check(w.Check(5000, false) == KoAction.None && w.Check(9000, false) == KoAction.None,
            "ko: the fallback happens once");
        check(w.FellBack && w.Reissues == 3, "ko: fallback counted, three orders given");

        // Two missed checks in a row, then it takes: never falls back.
        w.Start(0);
        w.Check(1000, false); w.Check(2000, false);
        for (long t = 3000; t <= 9000; t += 1000) w.Check(t, true);
        check(!w.FellBack && w.Reissues == 2, "ko: a miss count resets when the pose takes");
    }
}
