// Reliable, ordered events for the free-roam sync framework (plan step 2). One-off actions (a punch, a
// draw, a hat coming off, a grapple starting) go through here instead of being inferred from state.
//
// Sequence numbers, acks carried on state packets, resend after max(2 x RTT, 100 ms), duplicate drop,
// and out-of-order arrivals held until the gap is filled. Pure, so tests drive it over a fake network.
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public sealed class EventChannel
    {
        public const int ResendFloorMs = 100, MaxPending = 256, MaxHeld = 64;

        struct Pending
        {
            public uint Seq;
            public byte[] Payload;
            public long SentMs;
        }

        readonly List<Pending> _out = new List<Pending>();
        readonly Dictionary<uint, byte[]> _held = new Dictionary<uint, byte[]>();
        uint _next = 1, _expected = 1;
        long _rttMs = 150;

        public int PendingCount { get { return _out.Count; } }

        /// <summary>Latest round-trip estimate, used for the resend timer.</summary>
        public long RttMs { get { return _rttMs; } set { if (value > 0) _rttMs = value; } }

        public long ResendMs { get { long r = _rttMs * 2; return r < ResendFloorMs ? ResendFloorMs : r; } }

        /// <summary>Queue an event. Returns its sequence number, or 0 when the queue is full.</summary>
        public uint Send(byte[] payload, long now)
        {
            if (payload == null || payload.Length == 0 || _out.Count >= MaxPending) return 0;
            uint seq = _next++;
            _out.Add(new Pending { Seq = seq, Payload = payload, SentMs = now });
            return seq;
        }

        /// <summary>An ack from the peer: everything up to and including this sequence is delivered.</summary>
        public void Ack(uint seq)
        {
            for (int i = _out.Count - 1; i >= 0; i--) if (_out[i].Seq <= seq) _out.RemoveAt(i);
        }

        /// <summary>The highest sequence the peer has received, for the ack field of a state packet.</summary>
        public uint Received() { return _expected - 1; }

        /// <summary>What to send again now, oldest first.</summary>
        public void Resend(long now, List<byte[]> again)
        {
            again.Clear();
            for (int i = 0; i < _out.Count; i++)
            {
                if (now - _out[i].SentMs < ResendMs) continue;
                var p = _out[i];
                p.SentMs = now;
                _out[i] = p;
                again.Add(p.Payload);
            }
        }

        /// <summary>
        /// An event from the peer. Returns true when it is next in order and should be played now; events
        /// that arrive early are held until the gap fills, duplicates are dropped.
        /// </summary>
        public bool Receive(uint seq, byte[] payload, List<byte[]> ready)
        {
            if (seq == 0 || payload == null) return false;
            if (seq < _expected) return false;                       // duplicate or already played
            if (seq == _expected)
            {
                deliver(payload, ready);
                _expected++;
                while (_held.TryGetValue(_expected, out byte[] next))
                {
                    _held.Remove(_expected);
                    deliver(next, ready);
                    _expected++;
                }
                return true;
            }
            if (_held.Count < MaxHeld && !_held.ContainsKey(seq)) _held[seq] = payload;
            return false;
        }

        static void deliver(byte[] payload, List<byte[]> ready) { if (ready != null) ready.Add(payload); }

        public void Reset() { _out.Clear(); _held.Clear(); _next = 1; _expected = 1; }
    }
}
