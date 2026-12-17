using System;
using RDR2Coop.Net;

// S1/S1b: copy AI fight counters: fights (frames past 0.5 m, the lag number), away (grew > 0.05 m past 0.5 m from
// the previous frame), still (> 0.5 m off a target unchanged for 1 s), far (frames past 2.5 m), snaps (our own
// corrections), rates per minute and the worst five by far rate.
static class CopyFightsTests
{
    static Vec3 P(float x) => new Vec3(x, 0, 0);

    public static void Run(Action<bool, string> check)
    {
        var f = new CopyFights();
        check(f.FightCount(3) == 0 && f.AwayCount(3) == 0 && f.StillCount(3) == 0 && f.FarCount(3) == 0 && f.SnapCount(3) == 0
              && f.Json(0) == "{\"n\":0,\"fights\":0,\"away\":0,\"still\":0,\"far\":0,\"snaps\":0,\"worst\":[]}",
              "copy fights: an empty counter prints no copies");

        f.Set(3, P(0));
        f.Observe(3, P(0.5f), 0, false);
        check(f.FightCount(3) == 0, "copy fights: exactly 0.5 m from the position we set is not a fight");
        f.Observe(3, P(0.7f), 100, false);
        check(f.FightCount(3) == 1 && f.AwayCount(3) == 1, "copy fights: growing past 0.5 m counts a fight and away");
        f.Observe(3, P(0.6f), 200, false);
        f.Observe(3, P(0.4f), 300, false);
        check(f.FightCount(3) == 2 && f.AwayCount(3) == 1, "copy fights: steering back towards the set position is a lag frame, not away");

        var g = new CopyFights();
        g.Set(1, P(0));
        g.Observe(1, P(0.6f), 0, false);
        g.Observe(1, P(0.64f), 100, false);
        check(g.FightCount(1) == 2 && g.AwayCount(1) == 0, "copy fights: growth of 0.05 m or less is not away");
        g.Observe(1, P(0.70f), 200, false);
        check(g.FightCount(1) == 3 && g.AwayCount(1) == 1, "copy fights: growth of more than 0.05 m past 0.5 m is away");

        // the closest float distances to a 0.05 m growth: 1.0 -> 1.05 is 0.04999995 (no), 0.5 -> 0.55 is 0.05000001 (yes)
        var hi = new CopyFights();
        hi.Set(1, P(0));
        hi.Observe(1, P(1f), 0, false);
        hi.Observe(1, P(1.05f), 100, false);
        check(hi.FightCount(1) == 2 && hi.AwayCount(1) == 0, "copy fights: growth just under 0.05 m is not away");
        var lo = new CopyFights();
        lo.Set(1, P(0));
        lo.Observe(1, P(0.5f), 0, false);
        lo.Observe(1, P(0.55f), 100, false);
        check(lo.FightCount(1) == 1 && lo.AwayCount(1) == 1, "copy fights: growth just over 0.05 m past 0.5 m counts away");

        var fd = new CopyFights();
        fd.Set(1, P(0));
        fd.Observe(1, P(2.0f), 0, false);
        check(fd.FightCount(1) == 1 && fd.FarCount(1) == 0, "copy fights: exactly 2 m from the set position is not far");
        fd.Observe(1, P(2.1f), 100, false);
        check(fd.FightCount(1) == 2 && fd.FarCount(1) == 1 && Math.Abs(fd.FarPerMinute(1, 2000) - 30.0) < 1e-6, "copy fights: past 2 m counts as far");

        var s = new CopyFights();
        s.Set(1, P(0));
        s.Observe(1, P(0.6f), 0, false);
        s.Set(1, P(10f));
        s.Observe(1, P(15f), 100, false);
        check(s.FightCount(1) == 2 && s.AwayCount(1) == 0, "copy fights: a new set position resets the previous distance");
        s.Observe(1, P(10.3f), 200, false);
        check(s.FightCount(1) == 2, "copy fights: a new set position moves the baseline");
        s.Observe(1, P(10.5f), 300, false);
        s.Observe(1, P(10.6f), 400, false);
        check(s.FightCount(1) == 3 && s.AwayCount(1) == 1, "copy fights: distance is measured from the latest set position");

        var pm = new CopyFights();
        pm.Set(1, P(0));
        pm.Observe(1, P(1f), 0, false);
        pm.Observe(1, P(1f), 10000, false);
        pm.Set(1, P(5f));
        pm.Observe(1, P(6f), 11000, false);
        check(Math.Abs(pm.PerMinute(1, 11000) - 3 * 60000.0 / 11000) < 1e-6, "copy fights: a new set position keeps the observation window");

        var c = new CopyFights();
        c.Set(2, P(0));
        c.Observe(2, P(0.6f), 0, false);
        c.Observe(2, P(5f), 100, true);
        check(c.FightCount(2) == 1 && c.AwayCount(2) == 0 && c.FarCount(2) == 0 && c.SnapCount(2) == 0, "copy fights: a correction that is not a steering snap is excluded and not counted as a snap");
        c.Observe(2, P(5f), 150, true, true);
        check(c.FightCount(2) == 1 && c.FarCount(2) == 0 && c.SnapCount(2) == 1, "copy fights: a steering snap counts one snap, not a fight or far");
        c.Observe(2, P(0.9f), 200, false);
        check(c.FightCount(2) == 2 && c.AwayCount(2) == 0 && c.SnapCount(2) == 1, "copy fights: a corrected frame resets the previous distance");
        c.Observe(2, P(1.1f), 300, false);
        check(c.AwayCount(2) == 1, "copy fights: growing away after a corrected frame counts again");

        var so = new CopyFights();
        so.Set(1, P(0));
        so.Observe(1, P(5f), 0, true, true);
        so.Observe(1, P(0.1f), 10000, false);
        check(so.SnapCount(1) == 1 && Math.Abs(so.SnapPerMinute(1, 20000) - 3.0) < 1e-6, "copy fights: snaps count in the observation window from the first observe");

        var wo = new CopyFights();
        wo.Set(1, P(0));
        wo.Observe(1, P(0.1f), 0, false);
        wo.Observe(1, P(5f), 100, true, true);
        var w1 = wo.Worst(1000, 5);
        check(w1.Count == 1 && w1[0].Id == 1 && w1[0].Fights == 0 && w1[0].Far == 0 && w1[0].Snaps == 1 && Math.Abs(w1[0].SnapPerMinute - 60.0) < 1e-6, "copy fights: a copy that only has snaps still shows in the worst list");

        var t = new CopyFights();
        t.Set(4, P(0));
        t.Observe(4, P(1f), 0, false);
        t.Observe(4, P(1f), 999, false);
        check(t.StillCount(4) == 0, "copy fights: still does not count before the target has stood 1 s");
        t.Observe(4, P(1f), 1000, false);
        t.Observe(4, P(0.2f), 1100, false);
        t.Observe(4, P(1.2f), 1200, false);
        check(t.StillCount(4) == 2 && t.FightCount(4) == 4, "copy fights: still counts each frame past 0.5 m off an unchanged target after 1 s");
        t.Set(4, P(0));
        t.Observe(4, P(1f), 1300, false);
        t.Observe(4, P(1f), 2299, false);
        check(t.StillCount(4) == 2, "copy fights: a new set position restarts the 1 s window");
        t.Observe(4, P(1f), 2300, false);
        check(t.StillCount(4) == 3, "copy fights: still counts again 1 s after the last set");

        var u = new CopyFights();
        u.Set(1, P(0));
        u.Observe(1, P(1f), 0, true);
        u.Observe(1, P(1f), 999, false);
        u.Observe(1, P(1f), 1000, false);
        check(u.StillCount(1) == 1, "copy fights: the 1 s window starts at the first observe after set, even a corrected one");
        check(u.SnapCount(1) == 0, "copy fights: a plain correction does not count as a snap");

        // per-minute rate over the observed window: 10 fight frames and 9 away frames over 30 s = 20 and 18/min
        var r = new CopyFights();
        r.Set(1, P(0));
        for (int i = 0; i < 600; i++)
        {
            bool far = i % 60 == 0;
            r.Observe(1, far ? P(1f) : P(0.1f), i * 50, false);
        }
        check(r.FightCount(1) == 10 && Math.Abs(r.PerMinute(1, 30000) - 20.0) < 1e-6
              && r.AwayCount(1) == 9 && Math.Abs(r.AwayPerMinute(1, 30000) - 18.0) < 1e-6
              && r.StillCount(1) == 9 && r.FarCount(1) == 0, "copy fights: fights, away and still counts and rates per minute over the observed window");

        // worst five peds by far rate: id i gets i far frames over the same 9.9 s window
        var w = new CopyFights();
        for (ushort id = 1; id <= 7; id++)
        {
            w.Set(id, P(0));
            w.Observe(id, P(0.1f), 0, false);
            for (int k = 1; k <= 99; k++) w.Observe(id, k <= id ? P(3f) : P(0.1f), k * 100, false);
        }
        var worst = w.Worst(10000, 5);
        check(worst.Count == 5 && worst[0].Id == 7 && worst[4].Id == 3, "copy fights: the worst five peds by far rate");
        check(worst.TrueForAll(x => x.Id != 1 && x.Id != 2), "copy fights: peds below the top five are left out");
        check(w.Json(10000).Contains("{\"id\":7,\"fights\":7,\"away\":1,\"still\":0,\"far\":7,\"snaps\":0,"), "copy fights: json names the worst ped's id and counts");

        var eq = new CopyFights();
        eq.Set(4, P(0)); eq.Set(2, P(0));
        for (int i = 0; i < 100; i++)
        {
            eq.Observe(4, i == 1 ? P(3f) : P(0.1f), i * 100, false);
            eq.Observe(2, i == 1 ? P(3f) : P(0.1f), i * 100, false);
        }
        var eqw = eq.Worst(10000, 5);
        check(eqw.Count == 2 && eqw[0].Id == 2 && eqw[1].Id == 4, "copy fights: equal far rates order by id");

        var sp = new CopyFights();
        sp.Set(4, P(0)); sp.Set(2, P(0));
        for (int i = 0; i < 100; i++)
        {
            sp.Observe(4, i == 1 ? P(3f) : P(0.1f), i * 100, false);
            sp.Observe(2, i == 1 ? P(3f) : P(0.1f), i * 100, false);
        }
        sp.Observe(4, P(0.1f), 10000, true, true);
        var spw = sp.Worst(10000, 5);
        check(spw.Count == 2 && spw[0].Id == 4 && spw[1].Id == 2, "copy fights: equal far rates order by snap rate");

        var fr = new CopyFights();
        fr.Set(4, P(0)); fr.Set(2, P(0));
        for (int i = 0; i < 100; i++)
        {
            fr.Observe(4, i == 1 ? P(3f) : i == 2 ? P(1f) : P(0.1f), i * 100, false);
            fr.Observe(2, i == 1 ? P(3f) : P(0.1f), i * 100, false);
        }
        var frw = fr.Worst(10000, 5);
        check(frw.Count == 2 && frw[0].Id == 4 && frw[1].Id == 2, "copy fights: equal far and snap rates order by fights rate, then id");

        var j = new CopyFights();
        j.Set(3, P(0));
        j.Observe(3, P(1f), 0, false);
        j.Observe(3, P(1f), 30000, false);
        check(j.Json(30000) == "{\"n\":1,\"fights\":2,\"away\":0,\"still\":1,\"far\":0,\"snaps\":0,\"worst\":[{\"id\":3,\"fights\":2,\"away\":0,\"still\":1,\"far\":0,\"snaps\":0,\"perMin\":4.0}]}", "copy fights: json summary with one decimal rate");

        j.Forget(3);
        check(j.FightCount(3) == 0 && j.AwayCount(3) == 0 && j.StillCount(3) == 0 && j.FarCount(3) == 0 && j.SnapCount(3) == 0
              && j.Json(30000).Contains("\"n\":0"), "copy fights: forgetting a removed copy clears its record");

        r.Reset();
        check(r.FightCount(1) == 0 && r.AwayCount(1) == 0 && r.StillCount(1) == 0 && r.FarCount(1) == 0 && r.SnapCount(1) == 0
              && r.Json(0) == "{\"n\":0,\"fights\":0,\"away\":0,\"still\":0,\"far\":0,\"snaps\":0,\"worst\":[]}", "copy fights: reset clears everything");
    }
}
