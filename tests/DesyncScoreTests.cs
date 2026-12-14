// The desync score (next-steps plan S1, section 6): 0 to 100, lower is better, four parts capped at 25 each over a
// rolling 60 s window. Stand-in drift p95 (25 at 4 m), copy drift p95 (25 at 4 m), missing partner NPCs (25 at 10),
// unconfirmed hits per minute (25 at 5). Linear below each cap.
using System;
using RDR2Coop.Net;

static class DesyncScoreTests
{
    static bool Near(float a, float b) { return Math.Abs(a - b) < 0.01f; }

    public static void Run(Action<bool, string> check)
    {
        var s = new DesyncScore();
        var r = s.Compute(0);
        check(Near(r.Total, 0f) && Near(r.StandIn, 0f) && Near(r.Copy, 0f) && Near(r.Missing, 0f) && Near(r.Unconfirmed, 0f),
            "desync: nothing measured scores 0");

        // Stand-in drift: p95 over the window, linear to 25 at 4 m.
        s = new DesyncScore();
        for (int i = 0; i < 100; i++) s.AddStandInDrift(2f, i * 100);
        r = s.Compute(10000);
        check(Near(r.StandIn, 12.5f) && Near(r.Total, 12.5f), "desync: a steady 2 m of stand-in drift is half of that part");
        s = new DesyncScore();
        for (int i = 0; i < 100; i++) s.AddStandInDrift(9f, i * 100);
        check(Near(s.Compute(10000).StandIn, 25f), "desync: stand-in drift of 4 m or more is capped at 25");

        // p95, not the peak: one bad frame in a hundred does not move it.
        s = new DesyncScore();
        for (int i = 0; i < 99; i++) s.AddStandInDrift(0.4f, i * 100);
        s.AddStandInDrift(30f, 9900);
        check(Near(s.Compute(10000).StandIn, 2.5f), "desync: one bad frame in a hundred is not the number (p95)");

        // Copy drift is its own part.
        s = new DesyncScore();
        for (int i = 0; i < 50; i++) s.AddCopyDrift(1f, i * 100);
        r = s.Compute(5000);
        check(Near(r.Copy, 6.25f) && Near(r.StandIn, 0f) && Near(r.Total, 6.25f), "desync: copy drift counts apart from stand-in drift");

        // Missing partner NPCs: advertised minus shown, the latest value, never negative.
        s = new DesyncScore();
        s.SetNpcs(12, 7, 0);
        check(Near(s.Compute(0).Missing, 12.5f), "desync: 5 missing of 10 is half of that part");
        s.SetNpcs(20, 3, 1000);
        check(Near(s.Compute(1000).Missing, 25f), "desync: 10 or more missing is capped at 25, and the latest reading wins");
        s.SetNpcs(3, 9, 2000);
        check(Near(s.Compute(2000).Missing, 0f), "desync: more shown than advertised is not negative");

        // Unconfirmed hits in the window: 5 or more is the cap.
        s = new DesyncScore();
        s.AddUnconfirmedHit(1000);
        s.AddUnconfirmedHit(2000);
        check(Near(s.Compute(3000).Unconfirmed, 10f), "desync: 2 unconfirmed hits of 5 is 10");
        for (int i = 0; i < 6; i++) s.AddUnconfirmedHit(3000 + i);
        check(Near(s.Compute(4000).Unconfirmed, 25f), "desync: 5 or more unconfirmed hits is capped at 25");

        // The window rolls: what is older than 60 s is forgotten.
        s = new DesyncScore();
        for (int i = 0; i < 100; i++) s.AddStandInDrift(4f, i * 100);
        s.AddUnconfirmedHit(5000);
        check(Near(s.Compute(10000).Total, 30f), "desync: stand-in cap plus one unconfirmed hit (5) is summed");
        check(Near(s.Compute(10000 + DesyncScore.WindowMs).Total, 0f), "desync: after the window nothing is left");
        for (int i = 0; i < 20; i++) s.AddStandInDrift(1f, 70000 + i * 100);
        check(Near(s.Compute(72000).StandIn, 6.25f), "desync: only the recent samples count");

        // All four capped: 100.
        s = new DesyncScore();
        for (int i = 0; i < 20; i++) { s.AddStandInDrift(5f, i); s.AddCopyDrift(5f, i); s.AddUnconfirmedHit(i); }
        s.SetNpcs(50, 0, 20);
        check(Near(s.Compute(100).Total, 100f), "desync: everything at its cap is 100");

        // Clear starts over (a new session).
        s.Clear();
        check(Near(s.Compute(100).Total, 0f), "desync: clear forgets everything");

        // A readable line for the log and /watchdog.
        s = new DesyncScore();
        s.AddStandInDrift(2.4f, 0);
        string line = s.Compute(100).Line();
        check(line.StartsWith("desync 15") && line.Contains("stand-in") && line.Contains("copies") && line.Contains("npcs") && line.Contains("hits"),
            "desync: the line leads with the rounded total and names the four parts");
    }
}
