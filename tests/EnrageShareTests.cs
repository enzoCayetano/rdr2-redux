// enRage hears about a new stand-in or copy at once (sync step 7.3): the share to enRage runs every 250 ms, or at
// once when a handle it hasn't been told about appears. A handle that went away waits for the next 250 ms share.
using RDR2Coop.Net;

static class EnrageShareTests
{
    public static void Run(System.Action<bool, string> check)
    {
        var shared = new[] { 10, 20 };
        check(EnrageShare.EveryMs == 250, "enRage share: every 250 ms");
        check(!EnrageShare.Due(1100, 1000, new[] { 10, 20 }, shared), "enRage share: nothing new inside 250 ms waits");
        check(EnrageShare.Due(1250, 1000, new[] { 10, 20 }, shared), "enRage share: due at 250 ms");
        check(EnrageShare.Due(1010, 1000, new[] { 10, 20, 30 }, shared), "enRage share: a new handle goes at once");
        check(EnrageShare.Due(1010, 1000, new[] { 30 }, new int[0]), "enRage share: the first handle goes at once");
        check(!EnrageShare.Due(1010, 1000, new[] { 10 }, shared), "enRage share: a handle gone waits for the 250 ms share");
        check(!EnrageShare.Due(1010, 1000, new int[0], new int[0]), "enRage share: nothing at all waits");
    }
}
