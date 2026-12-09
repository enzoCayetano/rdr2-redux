// One animated draw or holster by a stand-in (plan step 3.5): when the weapon arrived, whether the game
// really ran the swap animation, and when to stop waiting and equip instantly. Pure logic: the task that
// runs the animation is the Puppet's business.
namespace RDR2Coop.Net
{
    public enum PlayStep
    {
        None = 0,
        Wait = 1,
        Done = 2,
        GaveUp = 3,
    }

    public sealed class WeaponPlay
    {
        public const int MinShownMs = 250;    // faster than this with no swap task: an instant equip, not a draw
        public const int MaxShownMs = 1500;   // slower than this is the state catching up, not an animation
        public const int TimeoutMs = 2000;    // no arrival by now: give up and equip instantly

        public const int RetryKickMs = 500;   // the swap task should show well within this; after it, stop kicking

        const uint Unarmed = 0xA2719263;      // the hash the game uses for empty hands

        long _start;      // when the order was given
        long _arrival;    // when the weapon was first seen in hand
        bool _arrived;
        bool _seen;       // the game's swap task was seen running
        bool _secondKicked; // the second kick for a gun-to-gun change was already issued
        bool _playing;

        public bool Playing { get { return _playing; } }
        public WeaponOrder Order { get; private set; }   // what the last Start was told to play
        public uint Target { get; private set; }         // what it asked for, 0 for empty hands
        public bool Shown { get; private set; }          // the last finished play was really animated
        public bool Arrived { get { return _arrived; } } // the target was seen in hand during the current play
        public bool Seen { get { return _seen; } }       // the swap task ran during the current play
        public long TookMs { get; private set; }         // order to arrival of the last finished play

        // Empty hands are 0 everywhere: the state and the wire use both forms of it.
        static uint Normal(uint weapon) { return weapon == Unarmed ? 0 : weapon; }

        public void Start(WeaponOrder order, uint target, long now)
        {
            _playing = true;
            Order = order;
            Target = target;
            _start = now;
            _arrived = false;
            _seen = false;
            _secondKicked = false;
        }

        public PlayStep Tick(long now, bool switching, uint held)
        {
            if (!_playing) return PlayStep.None;
            if (switching) _seen = true;
            if (!_arrived && Normal(held) == Normal(Target))
            {
                _arrival = now;
                _arrived = true;
            }
            if (_arrived && !switching)
            {
                _playing = false;
                TookMs = _arrival - _start;
                Shown = _seen || (TookMs >= MinShownMs && TookMs <= MaxShownMs);
                return PlayStep.Done;
            }
            if (now - _start > TimeoutMs)
            {
                _playing = false;
                if (_arrived)
                {
                    // It got there and the task never ended: the animation played, so count it.
                    TookMs = _arrival - _start;
                    Shown = _seen || (TookMs >= MinShownMs && TookMs <= MaxShownMs);
                    return PlayStep.Done;
                }
                Shown = false;
                return PlayStep.GaveUp;
            }
            return PlayStep.Wait;
        }

        public void Cancel() { _playing = false; }

        /// <summary>The request and the kick went out together: a 1 ms kick ends before the request
        /// registers. True each tick until the swap task shows, for at most RetryKickMs.</summary>
        public bool KickAgain(long now, bool switching)
        {
            if (!_playing || _seen || _arrived || switching) return false;
            return now - _start <= RetryKickMs;
        }

        /// <summary>A gun-to-gun change: the first kick only put the old gun away, and the task has ended
        /// with empty hands. True once per play, when the caller should kick again to draw the new one.</summary>
        public bool SecondKick(bool switching, uint held)
        {
            if (!_playing || !_seen || switching || _arrived || _secondKicked) return false;
            if (Normal(Target) == 0 || Normal(held) != 0) return false;
            _secondKicked = true;
            return true;
        }
    }
}
