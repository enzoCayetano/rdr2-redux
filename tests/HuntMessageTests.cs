using System;
using RDR2Coop.Net;

static class HuntMessageTests
{
    public static void Run(Action<bool, string> check)
    {
        var req = new HuntRequestMsg { HuntId = 7, Riders = 4, Targets = new byte[] { 1, 3 }, Tip = 2, PayCents = 1234 };
        check(HuntMessage.TryRequest(HuntMessage.Request(req), out var back) && back.HuntId == 7 && back.Riders == 4
              && string.Join(",", back.Targets) == "1,3" && back.Tip == 2 && back.PayCents == 1234, "request round-trips");
        var plain = new HuntRequestMsg { HuntId = 8, Riders = 2, Targets = new byte[] { 5 } };
        check(HuntMessage.TryRequest(HuntMessage.Request(plain), out var p) && p.Tip == null && p.PayCents == 0, "no tip means no tip fields");
        check(!HuntMessage.TryRequest("H1 R 7 x 1,3", out _), "a malformed request is refused");
        check(!HuntMessage.TryKill("H1 X 1 2", out _, out _), "another line is not a kill");
        check(HuntMessage.TryBoard(HuntMessage.Board(150000, 1, 2, 3, true, 99), out var b) && b.Masked && b.LookSig == 99 && b.BountyCents == 150000, "board round-trips");
        check(HuntMessage.TryTip(HuntMessage.Tip(4, 2, 2500), out var id, out var t, out var pay) && id == 4 && t == 2 && pay == 2500, "tip round-trips");
        check(HuntMessage.TryState(HuntMessage.State(9, HuntState.Lapsed), out var sid, out var st, out _) && sid == 9 && st == HuntState.Lapsed, "state round-trips");
    }
}
