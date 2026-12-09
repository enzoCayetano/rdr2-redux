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
        public const int SwitchMs = 1200;   // a second gun inside this window of the last order is a swap, not a draw

        const uint Unarmed = 0xA2719263;    // the hash the game uses for empty hands

        uint _desired;                     // the weapon the stand-in should end up holding, 0 for empty hands
        WeaponOrder _pending;              // the one order the current change asks for
        bool _issued = true;               // the current change has already been ordered; no new change, no order
        long _orderMs = long.MinValue / 2; // when the last order went out, for the switch window
        uint _orderTarget;                 // what that last order asked for, to tell a swap from a draw
        uint _state;                       // the last State value, so a repeat is not a change
        bool _stateSeen;

        // Empty hands are 0 everywhere: the tests and the state use both forms of it.
        static uint Normal(uint weapon) => weapon == Unarmed ? 0 : weapon;

        /// <summary>A Draw (draw true) or Holster (draw false) event from a partner, sent at sentMs, the
        /// event's send time already translated to the local clock (0 when they gave none). False when it is
        /// too old to animate or names no gun.</summary>
        public bool Event(bool draw, uint weapon, int sentMs, long now)
        {
            if (now - sentMs > StaleMs) return false;   // refused here leaves no trace: the caller equips instantly
            uint target = draw ? Normal(weapon) : 0;
            if (draw && target == 0) return false;      // a draw naming no gun is a broken event, not a holster
            _pending = target != 0 && _orderTarget != 0 && target != _orderTarget && now - _orderMs <= SwitchMs
                ? WeaponOrder.Swap
                : target != 0 ? WeaponOrder.Draw : WeaponOrder.Holster;
            _desired = target;
            _issued = false;
            return true;
        }

        /// <summary>The weapon their State says is in their hand now. The last word: a lost event leaves the
        /// stand-in holding the wrong gun, and only this can correct it. 0 is empty hands. Every correction is
        /// animated: the caller equips a refused or stale event itself, so no extra flag is needed.</summary>
        public void State(uint inHand, long now)
        {
            uint target = Normal(inHand);
            if (_stateSeen && target == _state && target == _desired) return;   // a repeat that agrees is no change
            _state = target;
            _stateSeen = true;
            if (target == _desired) return;               // an event already asked for this; don't order it twice
            _desired = target;
            _pending = target != 0 ? WeaponOrder.Draw : WeaponOrder.Holster;
            _issued = false;
        }

        /// <summary>What to play next, given the weapon the stand-in has in hand right now. One order per
        /// change; None once it agrees.</summary>
        public WeaponOrder Next(uint applied, long now, out uint target)
        {
            target = 0;
            if (_issued || Normal(applied) == _desired)   // already ordered, or the stand-in is there: nothing to play
            {
                _issued = true;
                _orderMs = now;                           // a satisfied gun is in progress: a change from it is a swap
                _orderTarget = _desired;
                return WeaponOrder.None;
            }
            target = _desired;
            _issued = true;
            _orderMs = now;
            _orderTarget = _desired;
            return _pending;
        }
    }
}
