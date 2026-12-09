// The draw/holster cue (plan step 3.5): one order per change, stale events are not animated, the state has
// the last word, and a gun-to-gun change is one swap.
using RDR2Coop.Net;

static class WeaponCueTests
{
    const uint Lancaster = 0xA84762EC, Cattleman = 0x169F59F7, Unarmed = 0xA2719263;

    public static void Run(System.Action<bool, string> check)
    {
        // A fresh draw: one order, then nothing while the copy catches up.
        var c = new WeaponCue();
        c.State(0, 0);
        check(c.Event(true, Lancaster, 100, 200), "cue: a fresh draw event is taken");
        check(c.Next(0, 200, out uint t1) == WeaponOrder.Draw && t1 == Lancaster, "cue: draw with the gun it names");
        check(c.Next(0, 260, out _) == WeaponOrder.None, "cue: the same draw is not ordered twice");

        // A fresh holster.
        c = new WeaponCue();
        c.State(Lancaster, 0);
        check(c.Event(false, 0, 100, 200), "cue: a fresh holster event is taken");
        check(c.Next(Lancaster, 200, out uint t2) == WeaponOrder.Holster && t2 == 0, "cue: holster puts it away");

        // Too old to animate: the caller equips instantly, the cue orders nothing.
        c = new WeaponCue();
        c.State(0, 0);
        check(!c.Event(true, Lancaster, 0, WeaponCue.StaleMs + 1), "cue: an event older than StaleMs is refused");
        check(c.Next(0, WeaponCue.StaleMs + 1, out _) == WeaponOrder.None, "cue: a stale event plays nothing");
        check(c.Next(0, WeaponCue.StaleMs + 500, out _) == WeaponOrder.None, "cue: and nothing later either");

        // One gun straight to another is a swap, not two orders.
        c = new WeaponCue();
        c.State(Cattleman, 0);
        c.Event(true, Cattleman, 100, 200);
        c.Next(0, 200, out _);   // the Cattleman is being drawn
        check(c.Event(true, Lancaster, 300, 400), "cue: a second gun inside the switch is taken");
        check(c.Next(0, 400, out uint t3) == WeaponOrder.Swap && t3 == Lancaster, "cue: gun to gun is one swap");

        // The state has the last word: an event was lost, and only the state corrects it.
        c = new WeaponCue();
        c.State(Lancaster, 0);
        check(c.Next(0, 100, out uint t4) == WeaponOrder.Draw && t4 == Lancaster, "cue: a lost draw is corrected from the state");
        check(c.Next(Lancaster, 100, out _) == WeaponOrder.None, "cue: no correction once it agrees");
        c.State(0, 5000);
        check(c.Next(Lancaster, 5000, out uint t5) == WeaponOrder.Holster && t5 == 0, "cue: a lost holster is corrected from the state");

        // The state repeating itself never re-orders, however long it runs.
        c = new WeaponCue();
        c.State(Lancaster, 0);
        c.Next(0, 0, out _);
        bool again = false;
        for (long now = 100; now <= 60000; now += 100)
        {
            c.State(Lancaster, now);
            if (c.Next(Lancaster, now, out _) != WeaponOrder.None) again = true;
        }
        check(!again, "cue: a steady state orders nothing for a minute");

        // Empty hands are a state too: no weapon named is no correction.
        c = new WeaponCue();
        c.State(Unarmed, 0);
        check(c.Next(Unarmed, 0, out _) == WeaponOrder.None, "cue: unarmed to unarmed is nothing");

        // A Draw event naming no gun is a broken event, not a holster.
        c = new WeaponCue();
        c.State(Lancaster, 0);
        check(!c.Event(true, 0, 100, 200), "cue: a draw with no weapon is refused");
        check(!c.Event(true, Unarmed, 100, 200), "cue: a draw of unarmed is refused");
        check(c.Next(Lancaster, 200, out _) == WeaponOrder.None, "cue: a broken draw does not put the gun away");

        // The same gun asked for twice inside the switch window is not a swap.
        c = new WeaponCue();
        c.State(0, 0);
        c.Event(true, Lancaster, 100, 200);
        check(c.Next(0, 200, out _) == WeaponOrder.Draw, "cue: the first draw goes out");
        check(c.Event(true, Lancaster, 250, 300), "cue: the same draw again is taken");
        check(c.Next(0, 300, out uint t6) == WeaponOrder.Draw && t6 == Lancaster, "cue: the same gun again is a draw, not a swap");

        // A holster event then the state back on the gun (the draw event lost): the state corrects it.
        c = new WeaponCue();
        c.State(Lancaster, 0);
        c.Next(Lancaster, 0, out _);
        check(c.Event(false, 0, 100, 200), "cue: the holster event is taken");
        c.Next(Lancaster, 200, out _);            // put away
        c.State(0, 300);                          // their hand really is empty
        c.State(Lancaster, 400);                  // and back on the gun: the draw event never came
        check(c.Next(0, 400, out uint t7) == WeaponOrder.Draw && t7 == Lancaster,
            "cue: a repeating state still corrects a lost draw");
        check(c.Next(Lancaster, 500, out _) == WeaponOrder.None, "cue: and only once");
    }
}
