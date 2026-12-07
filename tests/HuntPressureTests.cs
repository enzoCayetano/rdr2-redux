using System;
using RDR2Coop.Net;

static class HuntPressureTests
{
    public static void Run(Action<bool, string> check)
    {
        var p = new HuntPressure();
        p.Observe(0, 0); p.Observe(40_00, 1000);          // $40 rise
        check(p.Value == 20 && p.WantsHunt(600001), "+1 pressure per $2, and a hunt is wanted at 20");
        p.Observe(40_00, 2000);
        check(p.Value == 20, "an unchanged bounty adds nothing");

        p.BeginHunt(3000);
        check(!p.WantsHunt(3010), "no second hunt while one is running");
        p.OnKill(3100); p.OnKill(3110);
        check(p.Value == 0, "two kills take 15 each, floored at zero");
        p.EndHunt(2, 2, 3200);
        check(p.QuietUntilMs == 3200 + HuntRules.QuietBaseMs + HuntRules.KillHalfBonusMs, "killing the whole group adds ten minutes");

        var e = new HuntPressure();
        e.Observe(200_00, 0); e.Observe(300_00, 1000);    // $100 rise
        e.BeginHunt(2000); e.EndHunt(0, 3, 3000);          // escaped
        check(e.QuietUntilMs == 3000 + HuntRules.QuietMs(e.Value, false, false), "escaping fits the plain quiet timer");
        e.Decay(e.QuietUntilMs - 1);
        double before = e.Value;
        e.Decay(e.QuietUntilMs + 59999);
        check(e.Value == before - HuntRules.PerMinute, "a minute past the quiet time cools it a little");

        var c = new HuntPressure();
        c.Observe(100_00, 0); c.Clear(0, 5000);
        check(c.Value == 0 && !c.Active, "paying off clears it");
        check(!c.WantsHunt(999999), "no hunt without a bounty");

        // Tearing a wanted poster down: hunters lose the trail for ten minutes (spec Part 4).
        var t = new HuntPressure();
        t.Observe(200_00, 0);
        double beforeTear = t.Value;
        t.TrailLost(1000);
        check(t.Value == beforeTear - 10, "a poster torn down takes 10 off the pressure");
        check(t.QuietUntilMs == 1000 + 600000, "and buys ten quiet minutes");
        check(!t.WantsHunt(1000 + 599999), "no hunt during those minutes");
        t.Clear(0, 2000);
        t.TrailLost(3000);
        check(t.Value == 0, "torn posters never push pressure below zero");

        // While the hunters are waiting out their own timer, the trail must not go cold underneath
        // it: at $50 the decay beat the timer and no second hunt ever came (in game, 6 Dec).
        var q = new HuntPressure();
        q.Observe(50_00, 0);
        q.BeginHunt(1000);
        q.EndHunt(0, 2, 2000);
        double held = q.Value;
        q.Decay(q.QuietUntilMs - 1);
        check(q.Value == held, "pressure holds while the quiet timer runs");
        q.Decay(q.QuietUntilMs + 60000);
        check(q.Value < held, "after the quiet time the trail starts to go cold");

        // A mask hides the name, not the crime: masked heat is half rate and hunts still come.
        var m = new HuntPressure();
        m.ObserveMasked(40_00, 0);
        check(m.Value == 10 && m.MaskedCents == 40_00 && m.BountyCents == 0,
              "a masked crime adds half the pressure and no named bounty");
        check(!m.WantsHunt(600001), "half heat at $40 is not enough for a hunt");

        var m2 = new HuntPressure();
        m2.ObserveMasked(80_00, 0);
        check(m2.Value == 20, "half heat at $80 is exactly the hunt threshold");
        check(!m2.WantsHunt(HuntRules.FirstQuietMs - 1), "the first masked crime waits like a first named one");
        check(m2.WantsHunt(HuntRules.FirstQuietMs), "then it can hunt with no named bounty at all");

        var riders = new HuntPressure();
        riders.ObserveMasked(400_00, 0);
        check(riders.HeatCents == 200_00, "masked cents count at half for the hunt size");
        check(HuntRules.Riders(riders.HeatCents) == HuntRules.Riders(200_00), "a masked $400 sends the riders of a named $200");

        // A witness seeing the mask come off turns it into a named bounty at the full rate.
        var v = new HuntPressure();
        v.ObserveMasked(80_00, 0);
        v.Reveal(80_00, 1000);
        v.Observe(80_00, 2000);
        check(v.Value == 40 && v.MaskedCents == 0, "unmasking turns half heat into a full named bounty, not one and a half");

        var u = new HuntPressure();
        u.ObserveMasked(80_00, 0);
        u.Observe(0, 1000);
        u.Observe(0, 2000);
        check(u.Value == 20, "the bounty read that follows a masked crime leaves its heat alone");

        var payMasked = new HuntPressure();
        payMasked.ObserveMasked(80_00, 0);
        payMasked.Observe(100_00, 1000);
        payMasked.Observe(0, 2000);
        check(payMasked.Value == 0 && payMasked.MaskedCents == 0 && !payMasked.WantsHunt(9999999),
              "a pay-off clears masked heat too");

        var cl = new HuntPressure();
        cl.ObserveMasked(80_00, 0);
        cl.Observe(0, 600000);
        cl.Observe(0, 1200000);
        check(cl.Value > 0, "masked heat keeps for twenty minutes with no bounty");
        cl.Observe(0, 2400000);
        check(cl.Value == 0 && cl.MaskedCents == 0, "thirty clean minutes clear masked heat too");

        var rs = new HuntPressure();
        rs.ObserveMasked(80_00, 0);
        rs.ObserveMasked(80_00, 1200000);
        rs.Observe(0, 2400000);
        check(rs.Value > 0, "a fresh masked crime restarts the clean clock");

        var nq = new HuntPressure();
        nq.ObserveMasked(80_00, 0);
        long firstQuiet = nq.QuietUntilMs;
        nq.Observe(50_00, 1000);
        check(nq.QuietUntilMs == firstQuiet, "a named bounty after masked heat does not restart the first wait");

        var rr = new HuntPressure();
        rr.Restore(20, 0, 80_00, 0, false, 0);
        check(rr.MaskedCents == 80_00 && rr.HeatCents == 40_00 && rr.WantsHunt(0), "masked heat survives a reload");
    }
}
