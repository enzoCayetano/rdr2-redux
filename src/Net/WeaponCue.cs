// A partner's draw or holster, on the other screen (plan step 3.5). Their State says which weapon is in the
// hand; a Draw or Holster event says it just changed. The stand-in plays one order per change, never repeats
// one the state already agrees with, and the state has the last word when an event was lost. Pure logic:
// what the order looks like on a ped is the Puppet's business.
namespace RDR2Coop.Net
{
    public enum WeaponOrder
    {
        None = 0,
        Draw = 1,      // bring the gun in target up
        Holster = 2,   // put the gun away (target 0)
        Swap = 3,      // put this one away and bring that one up
    }

    public sealed class WeaponCue
    {
        public const int StaleMs = 1500;    // an event older than this on arrival is not animated: the state moved on
        public const int SwitchMs = 1200;   // one order per switch; a change inside this window replaces it

        /// <summary>A Draw (draw true) or Holster (draw false) event from a partner, sent at their clock value
        /// sentMs (0 when they gave none). False when it is too old to animate.</summary>
        public bool Event(bool draw, uint weapon, int sentMs, long now)
        {
            return false;
        }

        /// <summary>The weapon their State says is in their hand now. The last word: a lost event leaves the
        /// stand-in holding the wrong gun, and only this can correct it. 0 is empty hands.</summary>
        public void State(uint inHand, long now)
        {
        }

        /// <summary>What to play next, given the weapon the stand-in has in hand right now. One order per
        /// change; None once it agrees.</summary>
        public WeaponOrder Next(uint applied, long now, out uint target)
        {
            target = 0;
            return WeaponOrder.None;
        }
    }
}
