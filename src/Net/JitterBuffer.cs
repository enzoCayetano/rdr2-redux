// Adaptive play-out delay for one peer (plan step 2, timing): the fixed 70 ms of the old interpolator
// becomes 2 x measured jitter plus one send interval, clamped to 50..250 ms.
//
// Pure. The playback side asks for DelayMs and draws that far in the past; nothing here reads the game.
namespace RDR2Coop.Net
{
    public sealed class JitterBuffer
    {
        public const int MinDelayMs = 50, MaxDelayMs = 250, IntervalFloorMs = 15;

        readonly long[] _gaps = new long[16];
        int _at, _count;
        long _lastArrival;
        float _delay = MinDelayMs;

        /// <summary>Current play-out delay in milliseconds.</summary>
        public float DelayMs { get { return _delay; } }

        /// <summary>Mean gap between arrivals; the send interval as seen from this side.</summary>
        public float IntervalMs
        {
            get
            {
                if (_count == 0) return 0f;
                float sum = 0f;
                for (int i = 0; i < _count; i++) sum += _gaps[i];
                return sum / _count;
            }
        }

        /// <summary>Mean absolute deviation of the gaps: how uneven the stream is.</summary>
        public float JitterMs
        {
            get
            {
                if (_count == 0) return 0f;
                float mean = IntervalMs, sum = 0f;
                for (int i = 0; i < _count; i++) sum += System.Math.Abs(_gaps[i] - mean);
                return sum / _count;
            }
        }

        public void Push(long arrivalMs, bool resend)
        {
            if (_lastArrival != 0)
            {
                long gap = arrivalMs - _lastArrival;
                // A resend or a duplicate does not tell us anything about pacing.
                if (gap > 0 && gap < 1000)
                {
                    _gaps[_at] = gap;
                    _at = (_at + 1) % _gaps.Length;
                    if (_count < _gaps.Length) _count++;
                    retune();
                }
            }
            _lastArrival = arrivalMs;
        }

        void retune()
        {
            float interval = IntervalMs < IntervalFloorMs ? IntervalFloorMs : IntervalMs;
            float want = 2f * JitterMs + interval;
            if (want < MinDelayMs) want = MinDelayMs;
            if (want > MaxDelayMs) want = MaxDelayMs;
            // Follow quickly up, slowly down, so a good burst does not make the picture jump.
            _delay = want > _delay ? want : _delay + (want - _delay) * 0.1f;
        }

        public void Reset() { _at = 0; _count = 0; _lastArrival = 0; _delay = MinDelayMs; }
    }
}
