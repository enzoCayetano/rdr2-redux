// Punches on the owner side (sync step 4.5): each melee move starts with the game's action phase at -1 for one
// frame (probe, 10 Dec). That edge, inside a melee task, is one punch; at most one per 250 ms. On the copy side a
// punch older than 1 s on the sender's clock is not played.
using RDR2Coop.Net;

static class PunchCueTests
{
    public static void Run(System.Action<bool, string> check)
    {
        var c = new PunchCue();
        check(!c.Scan(true, 0f, 0), "punch: in melee at phase 0 is no punch");
        check(c.Scan(true, -1f, 11), "punch: the phase going negative is a punch");
        check(!c.Scan(true, -1f, 22), "punch: still negative is the same punch");
        check(!c.Scan(true, 0.25f, 400), "punch: the move running is nothing");
        check(!c.Scan(true, 0.75f, 800), "punch: nor its end");
        check(!c.Scan(true, 0f, 820), "punch: the phase back to 0 at the end is no punch");
        check(c.Scan(true, -1f, 900), "punch: the next move's start is a punch");

        // Too soon after the last one: one punch.
        check(!c.Scan(true, 0f, 910), "punch: back to 0");
        check(!c.Scan(true, -1f, 900 + PunchCue.MinGapMs - 1), "punch: a second start inside 250 ms is not counted");
        check(!c.Scan(true, 0f, 1200), "punch: back to 0 again");
        check(c.Scan(true, -1f, 900 + PunchCue.MinGapMs + 400), "punch: after 250 ms it counts again");

        // Outside a melee task the phase means nothing.
        c = new PunchCue();
        check(!c.Scan(false, -1f, 0), "punch: a negative phase outside melee is no punch");
        check(!c.Scan(true, -1f, 11), "punch: and entering melee still negative is not a fresh edge");
        check(!c.Scan(true, 0f, 400), "punch: back to 0");
        check(c.Scan(true, -1f, 800), "punch: then a start is a punch");

        // Playback freshness.
        check(!PunchCue.Stale(1000, 1000 + PunchCue.StaleMs), "punch: 1 s old still plays");
        check(PunchCue.Stale(1000, 1001 + PunchCue.StaleMs), "punch: older than 1 s is dropped");
    }
}
