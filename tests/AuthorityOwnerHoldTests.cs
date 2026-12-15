// Area ownership hold (upstream 0.9.3-beta.1): a guest keeps the host as its area owner through the host's cutscene
// or fade, and otherwise until a change away from the host has stood for 3 s, so a one-tick flip-flop does not clear
// and spawn again every copy.
using RDR2Coop.Net;

static class AuthorityOwnerHoldTests
{
    public static void Run(System.Action<bool, string> check)
    {
        const byte host = 1, me = 2;
        var h = new Authority.OwnerHold();
        check(h.Decide(me, host, host, true, 1000) == host, "owner hold: host in a cutscene: kept");
        check(h.Decide(host, host, host, true, 1050) == host, "owner hold: back in range: host");
        check(h.Decide(me, host, host, false, 2000) == host && h.Holding, "owner hold: one tick away: held");
        check(h.Decide(host, host, host, false, 2050) == host && !h.Holding, "owner hold: the flip-flop never reaches the copies");
        check(h.Decide(me, host, host, false, 3000) == host && h.Holding, "owner hold: away again: waits");
        check(h.Decide(me, host, host, false, 3000 + Authority.OwnerHold.SettleMs) == me, "owner hold: away for SettleMs: our own area");
        check(h.Decide(host, me, host, false, 9000) == host, "owner hold: to the host at once");
        check(h.Decide(me, 0, host, false, 9100) == me, "owner hold: first pick as picked");
        check(h.Decide(3, 3, host, false, 9200) == 3 && h.Decide(me, 3, host, false, 9300) == me, "owner hold: another guest's area: no hold");
    }
}
