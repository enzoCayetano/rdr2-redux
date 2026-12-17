using System;
using RDR2Coop.Net;

// P3-a: the copy AI fight counter: frames a copy sits more than 0.5 m from the position we set, per minute, worst five.
static class CopyFightsTests
{
    static Vec3 P(float x) => new Vec3(x, 0, 0);

    public static void Run(Action<bool, string> check)
    {
        var f = new CopyFights();
        check(f.FightCount(3) == 0 && f.Json(0) == "{\"n\":0,\"fights\":0,\"worst\":[]}", "copy fights: an empty counter prints no copies");

        f.Set(3, P(0));
        f.Observe(3, P(0.5f), 0, false);
        check(f.FightCount(3) == 0, "copy fights: exactly 0.5 m from the position we set is not a fight");
        f.Observe(3, P(0.6f), 100, false);
        f.Observe(3, P(-0.7f), 200, false);
        check(f.FightCount(3) == 2, "copy fights: each frame past 0.5 m counts");

        f.Observe(3, P(5f), 300, true);
        check(f.FightCount(3) == 2, "copy fights: frames where we set the position ourselves are not counted");

        f.Set(3, P(10f));
        f.Observe(3, P(10.3f), 400, false);
        check(f.FightCount(3) == 2, "copy fights: a new set position moves the baseline");
        f.Observe(3, P(10.6f), 500, false);
        check(f.FightCount(3) == 3, "copy fights: distance is measured from the latest set position");

        // per-minute rate over the observed window: 10 fight frames over 30 s = 20/min
        var r = new CopyFights();
        r.Set(1, P(0));
        for (int i = 0; i < 600; i++)
        {
            bool far = i % 60 == 0;
            r.Observe(1, far ? P(1f) : P(0.1f), i * 50, false);
        }
        check(r.FightCount(1) == 10 && Math.Abs(r.PerMinute(1, 30000) - 20.0) < 1e-6, "copy fights: fights per minute over the observed window");

        // worst five peds by rate: id i gets i fight frames over the same 9.9 s window
        var w = new CopyFights();
        for (ushort id = 1; id <= 7; id++)
        {
            w.Set(id, P(0));
            for (int i = 0; i < 100; i++) w.Observe(id, i < id ? P(1f) : P(0.1f), i * 100, false);
        }
        var worst = w.Worst(10000, 5);
        check(worst.Count == 5 && worst[0].Id == 7 && worst[4].Id == 3, "copy fights: the worst five peds by fights per minute");
        check(worst.TrueForAll(x => x.Id != 1 && x.Id != 2), "copy fights: peds below the top five are left out");
        check(w.Json(10000).Contains("{\"id\":7,\"fights\":7,"), "copy fights: json names the worst ped's id and count");

        var t = new CopyFights();
        t.Set(4, P(0)); t.Set(2, P(0));
        for (int i = 0; i < 100; i++)
        {
            t.Observe(4, i < 5 ? P(1f) : P(0.1f), i * 100, false);
            t.Observe(2, i < 5 ? P(1f) : P(0.1f), i * 100, false);
        }
        var tw = t.Worst(10000, 5);
        check(tw.Count == 2 && tw[0].Id == 2 && tw[1].Id == 4, "copy fights: equal rates order by id");

        var j = new CopyFights();
        j.Set(3, P(0));
        j.Observe(3, P(1f), 0, false);
        j.Observe(3, P(1f), 30000, false);
        check(j.Json(30000) == "{\"n\":1,\"fights\":2,\"worst\":[{\"id\":3,\"fights\":2,\"perMin\":4.0}]}", "copy fights: json summary with one decimal rate");

        j.Forget(3);
        check(j.FightCount(3) == 0 && j.Json(30000).Contains("\"n\":0"), "copy fights: forgetting a removed copy clears its record");

        r.Reset();
        check(r.FightCount(1) == 0 && r.Json(0) == "{\"n\":0,\"fights\":0,\"worst\":[]}", "copy fights: reset clears everything");
    }
}
