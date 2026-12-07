using System;
using System.Collections.Generic;
using RDR2Coop.Net;

static class HuntBoardTests
{
    public static void Run(Action<bool, string> check)
    {
        // A board line is live, not permanent: a partner who turns hunts off mid-session goes stale.
        check(HuntBoardRules.Fresh(100000, 20000) && !HuntBoardRules.Fresh(100000, 5000), "a board line is good for 90 s");

        // Who is in the hunt (spec Part 2). me = player 9.
        byte me = 9;
        var here = new Vec3(0, 0, 0);
        long now = 600000;
        var peers = new List<HuntPeer>
        {
            new HuntPeer { Id = 1, Pos = new Vec3(100, 0, 0), HasBoard = true },
            new HuntPeer { Id = 2, Pos = new Vec3(200, 0, 0), HasBoard = true },
            new HuntPeer { Id = 3, Pos = new Vec3(2000, 0, 0), LastNearMs = now - 240000, HasBoard = true },
            new HuntPeer { Id = 4, Pos = new Vec3(2000, 0, 0), LastNearMs = now - 360000, HasBoard = true },
            new HuntPeer { Id = 5, Pos = new Vec3(10, 0, 0), HasBoard = false },
        };
        check(string.Join(",", HuntRules.Targets(me, here, peers, now)) == "9,1,3", "near or seen together counts; no board line means out");
        check(HuntRules.ShareOneHunt(299f, true) && !HuntRules.ShareOneHunt(301f, true) && !HuntRules.ShareOneHunt(10f, false),
              "a running hunt is shared within 300 m");
    }
}
