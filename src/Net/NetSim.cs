// A simulated link for the in-game echo check (plan step 3): our own state is sent through this and comes
// back as if from a peer, so latency, jitter and loss can be put on the sync path without a second player.
//
// Pure: one-way delay is half the round trip, plus jitter from a seeded generator, minus the packets "lost".
using System;
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public sealed class NetSim
    {
        struct Wire
        {
            public long DueMs;
            public byte[] Payload;
        }

        readonly List<Wire> _flight = new List<Wire>();
        readonly List<Wire> _due = new List<Wire>();
        readonly Random _rand;

        public int LatencyMs = 150;   // round trip
        public int JitterMs = 0;      // either way, uniformly
        public int LossPct = 0;       // one way

        public NetSim(int seed) { _rand = new Random(seed); }

        public int InFlightCount { get { return _flight.Count; } }

        public void Send(byte[] payload, long now)
        {
            if (payload == null || payload.Length == 0) return;
            if (LossPct > 0 && _rand.Next(100) < LossPct) return;
            long due = now + LatencyMs / 2 + (JitterMs > 0 ? _rand.Next(-JitterMs, JitterMs + 1) : 0);
            if (due < now) due = now;
            _flight.Add(new Wire { DueMs = due, Payload = payload });
        }

        /// <summary>Everything that has arrived by now, in the order it landed.</summary>
        public void Pump(long now, List<byte[]> arrived)
        {
            arrived.Clear();
            if (_flight.Count == 0) return;
            _due.Clear();
            for (int i = _flight.Count - 1; i >= 0; i--)
            {
                if (_flight[i].DueMs > now) continue;
                _due.Add(_flight[i]);
                _flight.RemoveAt(i);
            }
            if (_due.Count == 0) return;
            _due.Sort((a, b) => a.DueMs.CompareTo(b.DueMs));   // jitter can put a later send ahead of an earlier one
            foreach (var f in _due) arrived.Add(f.Payload);
            _due.Clear();
        }

        public void Clear() { _flight.Clear(); _due.Clear(); }
    }
}
