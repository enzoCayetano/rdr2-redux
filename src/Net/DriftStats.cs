// The echo copy's drift, kept by phase (plan step 3.3). One peak over a whole run is set by a start, a
// stop or a bump and hides what the steering does, so walking, settling after a stop and standing still
// are measured apart. A percentile rather than a peak, so one bad frame is not the number.
//
// Pure, so the tests run without the game; Echo feeds it every frame.
using System;

namespace RDR2Coop.Net
{
    public enum DriftPhase { Moving, Settling, Still }

    public sealed class DriftStats
    {
        /// <summary>
        /// Every sample since the counters were reset (about 16 minutes at 20 Hz), not a short window: a
        /// window of 128 frames covered barely two seconds, so a walking run was judged on its last stretch.
        /// </summary>
        public const int Window = 20000;
        public const int SettleMs = 1000;   // how long after the target stops still counts as settling

        sealed class Ring
        {
            readonly float[] _v = new float[Window];
            int _at, _count;
            public void Add(float v) { _v[_at] = v; _at = (_at + 1) % Window; if (_count < Window) _count++; }
            public void Clear() { _at = 0; _count = 0; }
            public int Count { get { return _count; } }
            public float Percentile(float p)
            {
                if (_count == 0) return -1f;
                var copy = new float[_count];
                Array.Copy(_v, copy, _count);
                Array.Sort(copy);
                int i = (int)Math.Ceiling(p * _count) - 1;
                if (i < 0) i = 0;
                if (i >= _count) i = _count - 1;
                return copy[i];
            }
            public float Max()
            {
                float m = -1f;
                for (int i = 0; i < _count; i++) if (_v[i] > m) m = _v[i];
                return m;
            }
        }

        readonly Ring _moving = new Ring(), _settling = new Ring(), _still = new Ring();
        DriftPhase _phase = DriftPhase.Still;
        long _lastMovingAt = long.MinValue / 2;

        /// <summary>The drift when a settle ended: how far the copy was still out once the player had stopped.</summary>
        public float SettleWorst { get; private set; }

        public DriftPhase Phase { get { return _phase; } }

        public void Add(float drift, float targetSpeed, long now)
        {
            var next = targetSpeed > 0.5f ? DriftPhase.Moving
                     : now - _lastMovingAt <= SettleMs ? DriftPhase.Settling : DriftPhase.Still;
            if (next == DriftPhase.Moving) _lastMovingAt = now;
            if (next == DriftPhase.Still && _phase == DriftPhase.Settling && drift > SettleWorst) SettleWorst = drift;
            _phase = next;
            Of(next).Add(drift);
        }

        Ring Of(DriftPhase p) { return p == DriftPhase.Moving ? _moving : p == DriftPhase.Settling ? _settling : _still; }

        public float P95(DriftPhase p) { return Of(p).Percentile(0.95f); }
        public float Max(DriftPhase p) { return Of(p).Max(); }
        public int Count(DriftPhase p) { return Of(p).Count; }

        public void Clear() { _moving.Clear(); _settling.Clear(); _still.Clear(); _phase = DriftPhase.Still; _lastMovingAt = long.MinValue / 2; SettleWorst = 0f; }
    }
}
