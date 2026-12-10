// A partner whose game (or test tool) restarts comes back under the same player id with its sequence counting
// from 1 again. Seen 10 Dec: every new state was refused as out of order, so neither the stand-in nor the step 4
// events moved. A sequence far behind the last one is a restart, not a late packet.
using RDR2Coop.Net;

static class InterpolatorRestartTests
{
    public static void Run(System.Action<bool, string> check)
    {
        var i = new Interpolator();
        check(i.Push(new PlayerState { Seq = 18000, TimeMs = 600000 }, 600000), "restart: the old session's packet");
        check(!i.Push(new PlayerState { Seq = 17999, TimeMs = 599990 }, 600010), "restart: one late packet is still refused");
        check(!i.Push(new PlayerState { Seq = 18000 - Interpolator.RestartGap, TimeMs = 1000 }, 600020), "restart: exactly the gap behind is still late");
        check(i.Push(new PlayerState { Seq = 1, TimeMs = 1000 }, 600030), "restart: a sequence far behind starts over");
        check(i.Push(new PlayerState { Seq = 2, TimeMs = 1033 }, 600063), "restart: and the new count goes on");
    }
}
