// The mod stopping (a save load, a reload) sends a last "0" when our tick or the beacon had said "1" (sync step 7.1),
// so partners run again at once instead of 3 s after our last word.
using RDR2Coop.Net;

static class PauseStopTests
{
    public static void Run(System.Action<bool, string> check)
    {
        check(!PauseShare.PartingWord(false, false), "pause stop: nothing said, nothing to take back");
        check(PauseShare.PartingWord(true, false), "pause stop: our tick said paused, a 0 goes");
        check(PauseShare.PartingWord(false, true), "pause stop: the beacon said paused, a 0 goes");
        check(PauseShare.PartingWord(true, true), "pause stop: both said paused, a 0 goes");
    }
}
