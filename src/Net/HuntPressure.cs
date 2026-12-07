using System;

namespace RDR2Coop.Net
{
    // One player's hunt pressure: what their bounty has built up, and when hunters may come again.
    // Their own game keeps it; the game that runs their area hears the result as a hunt request
    // (src/Net/HuntMessage.cs). All times are real milliseconds on the local clock.
    public sealed class HuntPressure
    {
        public double Value { get; private set; }
        public long BountyCents { get; private set; }
        // The colour of money the law has not put a name to: a crime done in a mask, at half weight.
        public long MaskedCents { get; private set; }
        public long HeatCents => BountyCents + MaskedCents / 2;
        public long QuietUntilMs { get; private set; }
        public bool FirstHuntDone { get; private set; }
        public bool Active { get; private set; }

        long _lastMs;
        long _cleanSinceMs = -1;

        // The bounty as the game reports it. A rise raises pressure; a drop is a pay-off; zero for long
        // enough anywhere clears it.
        public void Observe(long bountyCents, long now)
        {
            if (bountyCents < BountyCents) { Clear(bountyCents, now); return; }
            if (bountyCents > BountyCents)
            {
                Value += (bountyCents - BountyCents) * HuntRules.PerDollar / 100.0;
                if (Value > HuntRules.MaxPressure) Value = HuntRules.MaxPressure;
                _cleanSinceMs = -1;
                // The first hunt after a name goes up waits a few minutes, not just the plain timer.
                if (BountyCents == 0 && MaskedCents == 0) QuietUntilMs = now + HuntRules.FirstQuietMs;
            }
            BountyCents = bountyCents;
            _lastMs = now;
            if (bountyCents == 0)
            {
                if (_cleanSinceMs < 0) _cleanSinceMs = now;
                else if (now - _cleanSinceMs >= HuntRules.ClearAfterMs) Clear(0, now);
            }
        }

        public void Clear(long bountyCents, long now)
        {
            Value = 0;
            BountyCents = bountyCents;
            MaskedCents = 0;
            Active = false;
            _cleanSinceMs = bountyCents == 0 ? now : -1;
            _lastMs = now;
        }

        // A crime done in a mask: no name goes up, but the trail is still hot, at half the rate.
        public void ObserveMasked(long cents, long now)
        {
            if (cents <= 0) return;
            bool empty = BountyCents == 0 && MaskedCents == 0;
            MaskedCents += cents;
            Value += cents * HuntRules.PerDollar / 100.0 * HuntRules.MaskedShare;
            if (Value > HuntRules.MaxPressure) Value = HuntRules.MaxPressure;
            _cleanSinceMs = -1;
            if (empty) QuietUntilMs = now + HuntRules.FirstQuietMs;
            _lastMs = now;
        }

        // A witness saw the mask come off: the unnamed heat becomes a named bounty, so its half-rate
        // pressure comes out first and the named rise that follows adds the full rate. Never 1.5x.
        public void Reveal(long cents, long now)
        {
            if (cents <= 0) return;
            long shown = cents > MaskedCents ? MaskedCents : cents;
            MaskedCents -= shown;
            Value -= shown * HuntRules.PerDollar / 100.0 * HuntRules.MaskedShare;
            if (Value < 0) Value = 0;
            _lastMs = now;
        }

        public void OnKill(long now)
        {
            Value -= HuntRules.PerKill;
            if (Value < 0) Value = 0;
            _lastMs = now;
        }

        // A wanted poster torn down: the hunters lose the trail for ten minutes, and the pressure
        // that sent them drops (spec Part 4).
        public void TrailLost(long now)
        {
            Value -= 10;
            if (Value < 0) Value = 0;
            long until = now + 600000;
            if (until > QuietUntilMs) QuietUntilMs = until;
            _lastMs = now;
        }

        // Time alone cools it a little, but only once the quiet time is over: while the hunters are
        // simply waiting out their own timer, the trail must not go cold underneath it.
        public void Decay(long now)
        {
            if (!Active && now >= QuietUntilMs && now > _lastMs)
            {
                Value -= (now - _lastMs) / 60000.0 * HuntRules.PerMinute;
                if (Value < 0) Value = 0;
            }
            _lastMs = now;
        }

        public bool WantsHunt(long now) =>
            !Active && Value >= HuntRules.StartThreshold && (BountyCents > 0 || MaskedCents > 0) && now >= QuietUntilMs;

        public void BeginHunt(long now)
        {
            Active = true;
            _lastMs = now;
        }

        public void EndHunt(int killed, int riders, long now)
        {
            Active = false;
            QuietUntilMs = now + HuntRules.QuietMs(Value, killed * 2 >= riders, false);
            FirstHuntDone = true;
            _lastMs = now;
        }

        // Back from disk (src/Net/HuntSave.cs).
        public void Restore(double value, long bountyCents, long maskedCents, long quietUntilMs, bool firstHuntDone, long now)
        {
            Value = value < 0 ? 0 : value > HuntRules.MaxPressure ? HuntRules.MaxPressure : value;
            BountyCents = bountyCents;
            MaskedCents = maskedCents < 0 ? 0 : maskedCents;
            QuietUntilMs = quietUntilMs;
            FirstHuntDone = firstHuntDone;
            Active = false;
            _cleanSinceMs = bountyCents == 0 ? now : -1;
            _lastMs = now;
        }
    }
}
