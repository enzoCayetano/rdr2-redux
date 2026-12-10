// Grapple ownership rules (sync step 4.2): the attacker owns the grapple. The victim's tracker starts and ends
// from the attacker's events, falls back on the attacker's Task part when an event is lost, and may break out.
using RDR2Coop.Net;

static class GrappleRulesTests
{
    public static void Run(System.Action<bool, string> check)
    {
        // A start, then its end.
        var v = new GrappleVictim();
        check(!v.Held, "victim: a fresh tracker holds nothing");
        check(v.OnStart(5, 1000, 1050, 0) == GrappleAction.Start && v.Held && v.Session == 5, "victim: a fresh start starts");
        check(v.OnStart(5, 1000, 1100, 50) == GrappleAction.Ignore, "victim: the same start twice is ignored");
        check(v.OnEnd(4, 100) == GrappleAction.Ignore && v.Held, "victim: an end for another session is ignored");
        check(v.OnEnd(5, 200) == GrappleAction.End && !v.Held, "victim: the matching end ends");
        check(v.OnEnd(5, 250) == GrappleAction.Ignore, "victim: an end when not held is ignored");
        check(v.OnStart(5, 1000, 1300, 300) == GrappleAction.Ignore, "victim: an ended session never restarts");
        check(v.OnStart(6, 2000, 2000, 400) == GrappleAction.Start && v.Session == 6, "victim: the next session starts");

        // Stale and empty starts.
        v = new GrappleVictim();
        check(v.OnStart(1, 1000, 1000 + GrappleRules.StaleStartMs + 1, 0) == GrappleAction.Ignore && !v.Held, "victim: a start older than 1500 ms on the sender's clock is dropped");
        check(v.OnStart(2, 1000, 1000 + GrappleRules.StaleStartMs, 0) == GrappleAction.Start, "victim: a start exactly 1500 ms old still plays");
        v = new GrappleVictim();
        check(v.OnStart(0, 1000, 1000, 0) == GrappleAction.Ignore, "victim: session 0 is no session");

        // The start event was lost: the part starts it, and the late event adopts its session.
        v = new GrappleVictim();
        check(v.Tick(true, 0, 0) == GrappleAction.Start && v.Held && v.Session == 0, "victim: the part naming us starts a grapple when the event was lost");
        check(v.Tick(true, 100, 100) == GrappleAction.None, "victim: and only once");
        check(v.OnStart(9, 0, 50, 150) == GrappleAction.Ignore && v.Session == 9, "victim: a late start adopts its session without restarting");
        check(v.OnEnd(9, 200) == GrappleAction.End, "victim: then its end ends");

        // A part-started grapple whose start never arrives still ends by its end event (any session).
        v = new GrappleVictim();
        v.Tick(true, 0, 0);
        check(v.OnEnd(3, 100) == GrappleAction.End && !v.Held, "victim: an end ends a part-started grapple");

        // The end event was lost: the part stops naming us.
        v = new GrappleVictim();
        v.OnStart(1, 0, 0, 0);
        check(v.Tick(true, 100, 100) == GrappleAction.None, "victim: the part names us: hold");
        check(v.Tick(false, 500, 500) == GrappleAction.None, "victim: not named for 400 ms: still hold");
        check(v.Tick(false, 700, 100 + GrappleRules.PartLostMs) == GrappleAction.End && !v.Held, "victim: not named for 600 ms ends it");

        // An ended grapple is not restarted by a part still naming us: re-armed only once the part lets go.
        check(v.Tick(true, 800, 800) == GrappleAction.None, "victim: after an end, a part still naming us does not restart");
        check(v.Tick(false, 900, 900) == GrappleAction.None, "victim: the part lets go");
        check(v.Tick(true, 1000, 1000) == GrappleAction.Start, "victim: then naming us again starts");
        v = new GrappleVictim();
        v.OnStart(1, 0, 0, 0);
        v.OnEnd(1, 100);
        check(v.Tick(true, 150, 150) == GrappleAction.None, "victim: after an end event, the trailing part does not restart");

        // The part never confirms an event-started grapple.
        v = new GrappleVictim();
        v.OnStart(1, 0, 0, 0);
        check(v.Tick(false, 2000, 2000) == GrappleAction.None, "victim: unconfirmed for 2 s: still hold");
        check(v.Tick(false, 2500, GrappleRules.UnconfirmedMs) == GrappleAction.End, "victim: unconfirmed for 2.5 s ends it");

        // The sender goes quiet.
        v = new GrappleVictim();
        v.OnStart(1, 0, 0, 0);
        v.Tick(true, 0, 0);
        check(v.Tick(true, 0, GrappleRules.SilenceMs - 1) == GrappleAction.None, "victim: quiet under 15 s: hold");
        check(v.Tick(true, 0, GrappleRules.SilenceMs) == GrappleAction.End, "victim: quiet for 15 s ends it");

        // Breaking out.
        v = new GrappleVictim();
        check(!v.Breakout(0), "victim: no breakout when not held");
        v.OnStart(4, 0, 0, 0);
        check(v.Breakout(100) && !v.Held && v.Session == 4, "victim: a breakout ends the hold and keeps the session to send");
        check(v.OnEnd(4, 150) == GrappleAction.Ignore, "victim: the attacker's end after our breakout is ignored");
        check(v.Tick(true, 200, 200) == GrappleAction.None, "victim: and its trailing part does not restart");

        // Reset.
        v.Reset();
        check(!v.Held && v.Tick(true, 300, 300) == GrappleAction.Start, "victim: reset is a fresh tracker");

        // The attacker's side.
        var lead = new GrappleLead();
        check(!lead.Holding && lead.Finish() == 0, "lead: nothing held, finishing ends no session");
        byte s1 = lead.Begin(3, 0);
        check(s1 == 1 && lead.Holding && lead.Victim == 3 && lead.Session == 1, "lead: the first session is 1");
        check(!lead.OnEnd(4, 1) && !lead.OnEnd(3, 2), "lead: a breakout from another victim or session is not ours");
        check(lead.OnEnd(3, 1), "lead: the victim's breakout for our session releases");
        check(lead.Finish() == 1 && !lead.Holding, "lead: finishing returns the session");
        check(lead.Begin(3, 100) == 2, "lead: sessions count up");
        lead = new GrappleLead();
        for (int i = 0; i < 255; i++) lead.Begin(1, i);
        check(lead.Session == 255 && lead.Begin(1, 300) == 1, "lead: the session wraps past 0 to 1");
        check(lead.StartedMs == 300, "lead: remembers when it began");

        // Two tackles at once: the lower player id attacks.
        check(GrappleRules.KeepLead(2, 5, 1000, 1000 + GrappleRules.SimultaneousMs), "simultaneous: the lower id keeps the lead");
        check(!GrappleRules.KeepLead(5, 2, 1000, 1000 + GrappleRules.SimultaneousMs), "simultaneous: the higher id gives it up");
        check(GrappleRules.KeepLead(5, 2, 1000, 1000 + GrappleRules.SimultaneousMs + 1), "simultaneous: a lead older than 300 ms is kept");
    }
}
