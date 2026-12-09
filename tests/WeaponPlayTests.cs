// The stand-in's animated draw or holster (plan step 3.5): when it is over, whether it was really played (the
// game's swap task seen, or the weapon arriving at an animation's pace), and when to give up and equip instantly.
using RDR2Coop.Net;

static class WeaponPlayTests
{
    const uint Lancaster = 0xA84762EC, Cattleman = 0x169F59F7, Unarmed = 0xA2719263;

    public static void Run(System.Action<bool, string> check)
    {
        // Nothing started: nothing to watch.
        var p = new WeaponPlay();
        check(!p.Playing, "play: idle at first");
        check(p.Tick(100, false, 0) == PlayStep.None, "play: an idle tick is None");

        // A draw as the probe saw it: swap task from 25 ms, gun in hand at 500, task over at 650.
        p = new WeaponPlay();
        p.Start(WeaponOrder.Draw, Lancaster, 1000);
        check(p.Playing && p.Order == WeaponOrder.Draw && p.Target == Lancaster, "play: start remembers the order");
        check(p.Tick(1000, false, Unarmed) == PlayStep.Wait, "play: waits before the task starts");
        check(p.Tick(1025, true, Unarmed) == PlayStep.Wait, "play: waits while the swap runs");
        check(p.Tick(1500, true, Lancaster) == PlayStep.Wait, "play: the gun is in but the task still runs: wait");
        check(p.Tick(1650, false, Lancaster) == PlayStep.Done, "play: done once the task ends with the gun in hand");
        check(!p.Playing && p.Shown && p.TookMs == 500, "play: shown, took the time the gun arrived");
        check(p.Tick(1700, false, Lancaster) == PlayStep.None, "play: nothing more after done");

        // A holster: empty hands may read as 0 or as the unarmed hash.
        p = new WeaponPlay();
        p.Start(WeaponOrder.Holster, 0, 0);
        p.Tick(20, true, Lancaster);
        check(p.Tick(560, false, Unarmed) == PlayStep.Done && p.Shown, "play: unarmed counts as holstered");
        p = new WeaponPlay();
        p.Start(WeaponOrder.Holster, Unarmed, 0);
        p.Tick(20, true, Lancaster);
        check(p.Tick(560, false, 0) == PlayStep.Done && p.Shown, "play: 0 counts as unarmed too");

        // Already there on the first look, no task: an instant equip, done but not shown.
        p = new WeaponPlay();
        p.Start(WeaponOrder.Draw, Lancaster, 0);
        check(p.Tick(15, false, Lancaster) == PlayStep.Done, "play: arrived at once is done");
        check(!p.Shown, "play: an instant arrival is not a played draw");

        // No task seen, but the gun arrives at an animation's pace: shown.
        p = new WeaponPlay();
        p.Start(WeaponOrder.Draw, Cattleman, 0);
        p.Tick(100, false, 0);
        check(p.Tick(WeaponPlay.MinShownMs, false, Cattleman) == PlayStep.Done && p.Shown, "play: arrival at MinShownMs is shown");
        p = new WeaponPlay();
        p.Start(WeaponOrder.Draw, Cattleman, 0);
        p.Tick(100, false, 0);
        check(p.Tick(WeaponPlay.MinShownMs - 1, false, Cattleman) == PlayStep.Done && !p.Shown, "play: faster than that is not");
        p = new WeaponPlay();
        p.Start(WeaponOrder.Draw, Cattleman, 0);
        p.Tick(100, false, 0);
        check(p.Tick(WeaponPlay.MaxShownMs + 1, false, Cattleman) == PlayStep.Done && !p.Shown, "play: slower than MaxShownMs with no task is not");

        // A swap: the old gun goes away first (empty hands is not the target), then the new one comes.
        p = new WeaponPlay();
        p.Start(WeaponOrder.Swap, Cattleman, 0);
        p.Tick(30, true, Lancaster);
        check(p.Tick(600, true, Unarmed) == PlayStep.Wait, "play: a swap halfway (empty hands) still waits");
        check(p.Tick(1040, true, Cattleman) == PlayStep.Wait, "play: new gun in, task still on");
        check(p.Tick(1130, false, Cattleman) == PlayStep.Done && p.Shown && p.TookMs == 1040, "play: the swap is shown when the new gun arrives");

        // Never arrives: give up after TimeoutMs, not shown, so the caller equips instantly.
        p = new WeaponPlay();
        p.Start(WeaponOrder.Draw, Lancaster, 0);
        p.Tick(30, true, 0);
        check(p.Tick(WeaponPlay.TimeoutMs, false, 0) == PlayStep.Wait, "play: still waiting at TimeoutMs");
        check(p.Tick(WeaponPlay.TimeoutMs + 1, false, 0) == PlayStep.GaveUp, "play: gives up after TimeoutMs");
        check(!p.Playing && !p.Shown, "play: a play given up is not shown");
        // The task still running at the timeout is no excuse.
        p = new WeaponPlay();
        p.Start(WeaponOrder.Draw, Lancaster, 0);
        check(p.Tick(WeaponPlay.TimeoutMs + 1, true, 0) == PlayStep.GaveUp, "play: a swap task stuck past TimeoutMs gives up");

        // The gun arrived but the task never ends: done at the timeout, shown (it was seen and it arrived).
        p = new WeaponPlay();
        p.Start(WeaponOrder.Draw, Lancaster, 0);
        p.Tick(30, true, 0);
        p.Tick(500, true, Lancaster);
        check(p.Tick(WeaponPlay.TimeoutMs + 1, true, Lancaster) == PlayStep.Done && p.Shown && p.TookMs == 500,
            "play: arrived with the task still on at the timeout is done and shown");

        // A cancelled play is over and leaves the last verdict alone.
        p = new WeaponPlay();
        p.Start(WeaponOrder.Draw, Lancaster, 0);
        p.Tick(30, true, 0);
        p.Tick(500, false, Lancaster);   // done and shown
        p.Start(WeaponOrder.Holster, 0, 1000);
        p.Cancel();
        check(!p.Playing && p.Tick(1100, false, 0) == PlayStep.None, "play: cancel stops it");
        check(p.Shown && p.Order == WeaponOrder.Holster, "play: cancel keeps the last verdict, the order says what was cut");

        // Arrived: the gun is in place while the swap task still runs, so the caller can drop the aim kick
        // (left on, it raised the copy's gun for half a second after every draw: report of 09 Dec).
        p = new WeaponPlay();
        p.Start(WeaponOrder.Draw, Lancaster, 0);
        check(!p.Arrived, "play: not arrived at the start");
        p.Tick(30, true, Unarmed);
        check(!p.Arrived, "play: not arrived while the hand is still empty");
        check(p.Tick(500, true, Lancaster) == PlayStep.Wait && p.Arrived, "play: arrived while the task still runs");
        p.Tick(560, true, Unarmed);
        check(p.Arrived, "play: arrived stays once seen");
        p.Start(WeaponOrder.Holster, 0, 1000);
        check(!p.Arrived, "play: a new start is not arrived");

        // Seen: the swap task has run during this play. The kick may only be dropped once it has, or the
        // animation it was meant to start never runs.
        p = new WeaponPlay();
        p.Start(WeaponOrder.Draw, Lancaster, 0);
        check(!p.Seen, "play: not seen at the start");
        p.Tick(10, false, Lancaster);
        check(!p.Seen, "play: the gun reading as in hand is not the task");
        p = new WeaponPlay();
        p.Start(WeaponOrder.Draw, Lancaster, 0);
        p.Tick(30, true, Unarmed);
        check(p.Seen, "play: seen once the task runs");
        p.Tick(60, false, Unarmed);
        check(p.Seen, "play: seen stays");
        p.Start(WeaponOrder.Holster, 0, 1000);
        check(!p.Seen, "play: a new start is not seen");

        // A 1 ms kick plays only the put-away half of a gun-to-gun change: the swap task ends with empty hands.
        // One more kick then plays the draw (probe, 09 Dec: arrival 1114-1262 ms, no aim pose).
        p = new WeaponPlay();
        p.Start(WeaponOrder.Swap, Lancaster, 0);
        check(!p.SecondKick(true, Cattleman), "kick: not while the first half runs");
        check(!p.SecondKick(false, Cattleman), "kick: not before the swap task was seen");
        p.Tick(30, true, Cattleman);
        check(!p.SecondKick(true, Unarmed), "kick: not while the task still runs");
        p.Tick(590, false, Unarmed);
        check(p.SecondKick(false, Unarmed), "kick: the first half ended empty-handed: kick again");
        check(!p.SecondKick(false, Unarmed), "kick: only once per play");
        check(!p.SecondKick(false, 0), "kick: still only once, whatever empty hands read as");
        p = new WeaponPlay();
        p.Start(WeaponOrder.Swap, Lancaster, 0);
        p.Tick(30, true, Cattleman);
        check(p.SecondKick(false, 0), "kick: 0 is empty hands too");

        // A holster ends empty-handed by design, and a gun already in place needs nothing.
        p = new WeaponPlay();
        p.Start(WeaponOrder.Holster, 0, 0);
        p.Tick(30, true, Lancaster);
        check(!p.SecondKick(false, Unarmed), "kick: never for a holster");
        p = new WeaponPlay();
        p.Start(WeaponOrder.Draw, Lancaster, 0);
        p.Tick(30, true, Unarmed);
        p.Tick(500, true, Lancaster);
        check(!p.SecondKick(false, Lancaster), "kick: never once the gun has arrived");
        // A draw whose task ended with empty hands gets the same second chance.
        p = new WeaponPlay();
        p.Start(WeaponOrder.Draw, Lancaster, 0);
        p.Tick(30, true, Unarmed);
        check(p.SecondKick(false, Unarmed), "kick: a draw that ended empty-handed is kicked again");
        // A new start may kick again.
        p.Start(WeaponOrder.Swap, Cattleman, 1000);
        p.Tick(1030, true, Lancaster);
        check(p.SecondKick(false, Unarmed), "kick: a new play has its own second kick");

        // A 1 ms kick in the same frame as the soft request ends before the request registers (every play gave up
        // in game, 09 Dec): kick again each tick until the swap task shows, for at most RetryKickMs.
        p = new WeaponPlay();
        p.Start(WeaponOrder.Draw, Lancaster, 1000);
        check(p.KickAgain(1016, false), "retry: no swap task yet: kick again");
        check(p.KickAgain(1000 + WeaponPlay.RetryKickMs, false), "retry: still at RetryKickMs");
        check(!p.KickAgain(1001 + WeaponPlay.RetryKickMs, false), "retry: not after RetryKickMs");
        p = new WeaponPlay();
        p.Start(WeaponOrder.Draw, Lancaster, 0);
        check(!p.KickAgain(16, true), "retry: not while the swap task runs");
        p.Tick(16, true, Unarmed);
        check(!p.KickAgain(40, false), "retry: not once the swap task was seen");
        p = new WeaponPlay();
        p.Start(WeaponOrder.Draw, Lancaster, 0);
        p.Tick(16, false, Lancaster);
        check(!p.KickAgain(30, false), "retry: not once the gun arrived");
        p = new WeaponPlay();
        check(!p.KickAgain(10, false), "retry: not when idle");

        // A new start forgets the last play's task sighting.
        p = new WeaponPlay();
        p.Start(WeaponOrder.Draw, Lancaster, 0);
        p.Tick(30, true, 0);
        p.Tick(500, false, Lancaster);
        p.Start(WeaponOrder.Holster, 0, 1000);
        check(p.Tick(1010, false, 0) == PlayStep.Done && !p.Shown, "play: a new start does not inherit the old task sighting");
    }
}
