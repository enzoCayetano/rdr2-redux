// Smooths the partner's movement: snapshots arrive ~20 times a second with
// jitter, so we draw them a little in the past and blend between the two
// snapshots either side of that moment. Packets are placed on the sender's own
// clock, so that jitter does not show up as their motion speeding up and slowing down.
using System;
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public sealed class Interpolator
    {
        struct Entry
        {
            public long AtMs;   // the sender's clock, see _offset
            public PlayerState State;
        }

        readonly List<Entry> _buffer = new List<Entry>();
        readonly int _maxExtrapolateMs;
        readonly long[] _offsets = new long[32];   // arrival minus sender time, the last 32 packets
        int _offsetAt, _offsetCount;
        long _offset;        // the clock offset: the fastest trip seen, which is what makes the placement exact
        uint _lastSeq;
        bool _any;
        int _usedDelay;      // what sampling actually draws in the past; DelayMs is only where it is heading
        long _slewAt;
        long _slewCreditMs;

        /// <summary>
        /// How far in the past to draw. Starts at the old fixed value and follows the peer's jitter. It is a
        /// target: the delay actually used moves toward it slowly, so the picture does not jump.
        /// </summary>
        public int DelayMs { get; set; }

        /// <summary>The delay sampling uses right now (what the buffered samples are drawn from).</summary>
        public int DelayUsedMs { get { return _usedDelay; } }

        public Interpolator(int delayMs = 70, int maxExtrapolateMs = 250)
        {
            DelayMs = delayMs;
            _usedDelay = delayMs;
            _maxExtrapolateMs = maxExtrapolateMs;
        }

        public bool HasData => _any;

        public void Clear()
        {
            _buffer.Clear();
            _any = false;
            _lastSeq = 0;
            _offsetAt = 0; _offsetCount = 0; _offset = 0;
        }

        /// <summary>A sequence this far behind the last is a sender that restarted (same player id, counting from 1), not a late packet.</summary>
        public const uint RestartGap = 1000;

        // Returns false for duplicates and stale (out-of-order) snapshots.
        public bool Push(PlayerState s, long arrivedMs)
        {
            if (_any && s.Seq < _lastSeq && _lastSeq - s.Seq > RestartGap) Clear();
            if (_any && s.Seq <= _lastSeq) return false;
            _lastSeq = s.Seq;
            _any = true;
            long trip = arrivedMs - s.TimeMs;   // clock offset plus this packet's trip
            if (_offsetCount == 0 || System.Math.Abs(trip - _offset) > 1000)
            {
                // First packet, or the sender's clock jumped (a reload, a long pause): start over.
                _offsetAt = 0; _offsetCount = 0; _offset = trip;
            }
            _offsets[_offsetAt] = trip;
            _offsetAt = (_offsetAt + 1) % _offsets.Length;
            if (_offsetCount < _offsets.Length) _offsetCount++;
            _offset = _offsets[0];
            for (int i = 1; i < _offsetCount; i++) if (_offsets[i] < _offset) _offset = _offsets[i];
            // Every entry is placed on the sender's clock, so one offset serves them all.
            _buffer.Add(new Entry { AtMs = s.TimeMs, State = s });
            if (_buffer.Count > 32) _buffer.RemoveRange(0, _buffer.Count - 32);
            return true;
        }

        public PlayerState Sample(long nowMs)
        {
            if (_buffer.Count == 0) throw new InvalidOperationException("no snapshots yet");
            Slew(nowMs);
            // Now on the sender's clock: minus how far in the past we draw, minus the clock offset.
            long t = nowMs - _usedDelay - _offset;

            if (t <= _buffer[0].AtMs) return _buffer[0].State;

            for (int i = _buffer.Count - 1; i > 0; i--)
            {
                var a = _buffer[i - 1];
                var b = _buffer[i];
                if (t >= a.AtMs && t <= b.AtMs)
                {
                    float span = Math.Max(1, b.AtMs - a.AtMs);
                    return Blend(a.State, b.State, (t - a.AtMs) / span);
                }
            }

            // Newer than anything we have: carry on along the last velocity,
            // but not for long, so a lost connection doesn't send them flying.
            var last = _buffer[_buffer.Count - 1];
            float ahead = Math.Min(t - last.AtMs, _maxExtrapolateMs) / 1000f;
            var s = last.State;
            s.Position = s.Position + s.Velocity * ahead;
            if (s.Mounted) s.MountPosition = s.MountPosition + s.Velocity * ahead;
            return s;
        }

        // The used delay follows the target at 1 ms per 10 ms of time (100 ms a second), so a peer's jitter
        // estimate settling does not step the picture. Time not yet worth a millisecond is carried.
        void Slew(long nowMs)
        {
            if (_slewAt == 0) { _slewAt = nowMs; return; }
            long dt = nowMs - _slewAt;
            if (dt <= 0) return;
            if (dt > 250) dt = 250;   // a pause or a load catches up in one step, not by jumping on the first frame
            _slewAt = nowMs;
            _slewCreditMs += dt;
            int step = (int)(_slewCreditMs / 10);
            if (step <= 0) return;
            _slewCreditMs -= step * 10L;
            if (DelayMs > _usedDelay) _usedDelay = System.Math.Min(DelayMs, _usedDelay + step);
            else if (DelayMs < _usedDelay) _usedDelay = System.Math.Max(DelayMs, _usedDelay - step);
        }

        static PlayerState Blend(PlayerState a, PlayerState b, float t)
        {
            // Mounting, dismounting or a model change can't be blended; snap
            // to whichever side we're closer to.
            if (a.Flags != b.Flags || a.PedModel != b.PedModel || a.MountModel != b.MountModel)
                return t < 0.5f ? a : b;

            var s = b;
            s.Position = Vec3.Lerp(a.Position, b.Position, t);
            s.Velocity = Vec3.Lerp(a.Velocity, b.Velocity, t);
            s.Heading = LerpAngle(a.Heading, b.Heading, t);
            s.MountPosition = Vec3.Lerp(a.MountPosition, b.MountPosition, t);
            s.MountHeading = LerpAngle(a.MountHeading, b.MountHeading, t);
            return s;
        }

        // Headings are degrees in [0, 360); go the short way round.
        public static float LerpAngle(float a, float b, float t)
        {
            float d = ((b - a) % 360f + 540f) % 360f - 180f;
            float r = a + d * t;
            return (r % 360f + 360f) % 360f;
        }
    }
}
