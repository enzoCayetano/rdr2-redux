// The player's hat, watched on the owner side (plan step 3.6): a hat that leaves the head with a dropped hat
// nearby was knocked off (PropOff); that hat back on is PropOn. A wardrobe change plays nothing.
using RDR2Coop.Net;

static class HatWatchTests
{
    public static void Run(System.Action<bool, string> check)
    {
        // The first look only learns the state.
        var w = new HatWatch();
        check(w.Scan(true, false, 0) == HatChange.None, "hat: the first scan only primes");
        check(w.HatOn && !w.KnockedOff, "hat: flags after priming with a hat on");
        w = new HatWatch();
        check(w.Scan(false, true, 0) == HatChange.None, "hat: priming without a hat, even with one on the ground");
        check(!w.HatOn && !w.KnockedOff, "hat: no hat, not knocked off");

        // Knocked off: gone from the head and lying nearby.
        w = new HatWatch();
        w.Scan(true, false, 0);
        check(w.Scan(true, false, 250) == HatChange.None, "hat: still on is nothing");
        check(w.Scan(false, true, 500) == HatChange.Off, "hat: gone with a dropped hat near is knocked off");
        check(!w.HatOn && w.KnockedOff, "hat: flags after the knock-off");
        check(w.Scan(false, true, 750) == HatChange.None, "hat: still off is nothing");
        check(w.Scan(true, false, 5000) == HatChange.On, "hat: the knocked hat back on is On");
        check(w.HatOn && !w.KnockedOff, "hat: flags after it is back on");
        check(w.Scan(true, false, 5250) == HatChange.None, "hat: and only once");

        // The dropped hat shows up a moment after the hat leaves the head: still a knock-off.
        w = new HatWatch();
        w.Scan(true, false, 0);
        check(w.Scan(false, false, 250) == HatChange.None, "hat: gone, nothing on the ground yet: wait");
        check(w.Scan(false, true, 250 + HatWatch.DropGraceMs) == HatChange.Off, "hat: the dropped hat inside the grace is a knock-off");

        // A wardrobe change: gone with no dropped hat, ever.
        w = new HatWatch();
        w.Scan(true, false, 0);
        w.Scan(false, false, 250);
        check(w.Scan(false, true, 251 + HatWatch.DropGraceMs) == HatChange.None, "hat: a hat on the ground after the grace is not ours");
        check(!w.HatOn && !w.KnockedOff, "hat: a wardrobe change is no knock-off");
        check(w.Scan(true, false, 3000) == HatChange.None, "hat: and a hat put on from the wardrobe plays nothing");
        check(w.HatOn, "hat: but the flag follows the head");

        // Off and on again quickly, twice: every change counted once.
        w = new HatWatch();
        w.Scan(true, false, 0);
        int offs = 0, ons = 0;
        for (int i = 0; i < 5; i++)
        {
            long t = 1000 + i * 4000;
            var a = w.Scan(false, true, t);
            var b = w.Scan(true, false, t + 2000);
            if (a == HatChange.Off) offs++;
            if (b == HatChange.On) ons++;
        }
        check(offs == 5 && ons == 5, "hat: five knock-offs and five back on, each once");

        // How often to look: every ScanEveryMs.
        w = new HatWatch();
        check(w.Due(0), "hat: the first look is due");
        check(!w.Due(HatWatch.ScanEveryMs - 1), "hat: not again before ScanEveryMs");
        check(w.Due(HatWatch.ScanEveryMs), "hat: due at ScanEveryMs");
        check(!w.Due(HatWatch.ScanEveryMs + 10), "hat: and the clock restarts there");
    }
}
