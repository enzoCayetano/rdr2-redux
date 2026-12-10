// Punches on the owner side (sync step 4.5). The game has no "a punch started" flag we can read
// (IS_PED_PERFORMING_MELEE_ACTION stayed false in the 10 Dec probe), but every melee move starts with
// _GET_PED_MELEE_ACTION_PHASE at -1 for one frame before it runs 0 to 1. That edge inside a melee task is one punch.
// Pure, so the tests run without the game.
namespace RDR2Coop.Net
{
    public sealed class PunchCue
    {
        public const int MinGapMs = 250;   // one punch per quarter second at most: a combo's frames are one move each
        public const int StaleMs = 1000;   // a punch this old on the sender's clock is not shown

        bool _wasNegative;
        bool _sent;
        long _lastMs;

        /// <summary>One frame: are we in a melee task, and the melee action phase. True on a punch's start.</summary>
        public bool Scan(bool inMelee, float phase, long now)
        {
            bool negative = phase < 0f;
            bool edge = inMelee && negative && !_wasNegative;
            _wasNegative = negative;
            if (!edge || (_sent && now - _lastMs < MinGapMs)) return false;
            _sent = true;
            _lastMs = now;
            return true;
        }

        public static bool Stale(int eventMs, int senderNowMs) => senderNowMs - eventMs > StaleMs;
    }
}
