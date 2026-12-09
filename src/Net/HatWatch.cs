// The owner's hat, watched on the owner side (plan step 3.6). A hat can leave the head by being knocked off
// or by a wardrobe change; only the first is an event, and a dropped hat near the player tells them apart.
// The hat back on is an event only if it went off that way. Pure logic: what a stand-in does with the order
// is the Puppet's business.
namespace RDR2Coop.Net
{
    public enum HatChange
    {
        None = 0,
        Off = 1,
        On = 2,
    }

    public sealed class HatWatch
    {
        public const int ScanEveryMs = 250;   // ~80 native calls per read: four times a second is enough
        public const int DropGraceMs = 1000;  // the dropped hat object can appear a moment after the head is bare

        public bool HatOn;                    // the last scan saw a hat on the head
        public bool KnockedOff;               // the hat went off that way, so it coming back is an event

        bool _primed;
        bool _clockStarted;
        long _lastScanMs;
        long _goneMs;                         // when the hat left the head with no dropped hat yet (0: not waiting)

        /// <summary>Whether it is time to scan again: the first call, then every ScanEveryMs.</summary>
        public bool Due(long now)
        {
            if (_clockStarted && now - _lastScanMs < ScanEveryMs) return false;
            _clockStarted = true;
            _lastScanMs = now;
            return true;
        }

        /// <summary>One look at the head and at the ground nearby. The first look only primes.</summary>
        public HatChange Scan(bool wearing, bool droppedNear, long now)
        {
            bool was = HatOn;
            HatOn = wearing;   // always follows the head, whatever the change is
            if (!_primed)
            {
                _primed = true;
                return HatChange.None;
            }
            if (was && !wearing)
            {
                if (droppedNear)
                {
                    KnockedOff = true;
                    return HatChange.Off;
                }
                _goneMs = now;   // maybe the hat object is still falling: wait for it
                KnockedOff = false;
                return HatChange.None;
            }
            if (!was && !wearing && _goneMs != 0)
            {
                if (droppedNear && now - _goneMs <= DropGraceMs)
                {
                    _goneMs = 0;
                    KnockedOff = true;
                    return HatChange.Off;
                }
                if (now - _goneMs > DropGraceMs)
                {
                    _goneMs = 0;   // no dropped hat in time: a wardrobe change, not a knock-off
                    KnockedOff = false;
                }
                return HatChange.None;
            }
            if (!was && wearing)
            {
                _goneMs = 0;
                if (!KnockedOff) return HatChange.None;   // put on from the wardrobe: the look re-dress handles it
                KnockedOff = false;
                return HatChange.On;
            }
            return HatChange.None;
        }
    }
}
