// The echo copy's drift per phase (plan step 3.3): a walking run, a settle after a stop, and standing.
using RDR2Coop.Net;

static class DriftTests
{
    public static void Run(System.Action<bool, string> check)
    {
        // Nearest rank: the 95th of 1..100 is 95, not 99.
        var d = new DriftStats();
        for (int i = 1; i <= 100; i++) d.Add(i, 2f, i * 50);
        check(d.P95(DriftPhase.Moving) == 95f, "drift: p95 is the 95th value");
        check(d.Max(DriftPhase.Moving) == 100f && d.Count(DriftPhase.Moving) == 100, "drift: max and count kept");

        // A window holds the newest samples only.
        var w = new DriftStats();
        w.Add(9f, 2f, 0);
        for (int i = 0; i < 5000; i++) w.Add(1f, 2f, 50 + i * 50);
        check(w.Max(DriftPhase.Moving) == 9f && w.Count(DriftPhase.Moving) == 5001,
            "drift: an early bad stretch is still counted 4 minutes later");

        // Phases: walking, then settling for a second after the target stops, then still.
        var p = new DriftStats();
        p.Add(0.4f, 2f, 0);
        check(p.Phase == DriftPhase.Moving, "drift: a moving target is Moving");
        p.Add(0.6f, 0f, 500);
        check(p.Phase == DriftPhase.Settling, "drift: just after a stop it is Settling");
        p.Add(0.7f, 0f, 1000);
        check(p.Phase == DriftPhase.Settling, "drift: settling lasts a second");
        p.Add(0.2f, 0f, 1001);
        check(p.Phase == DriftPhase.Still, "drift: after a second of no movement it is Still");

        // How far out the copy still was when the settle ended.
        var s = new DriftStats();
        s.Add(0.3f, 3f, 0);
        s.Add(0.9f, 0f, 100);
        s.Add(0.8f, 0f, 900);
        s.Add(0.45f, 0f, 1100);
        check(s.SettleWorst == 0.45f, "drift: the settle's end value is kept");
        s.Add(0.4f, 0f, 1200);
        check(s.SettleWorst == 0.45f, "drift: later still samples do not change it");
        s.Clear();
        check(s.SettleWorst == 0f && s.Count(DriftPhase.Still) == 0, "drift: clear starts over");
    }
}
