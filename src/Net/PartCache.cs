// Sending rules for state parts (plan step 3): a part goes out when its encoded bytes change, and again
// every heartbeat so a peer that missed one still catches up. Transform and Aim ride every state packet.
//
// Pure, so the tests run without the game.
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public static class PartRates
    {
        // Parts go out on change, and again on their heartbeat. Transform is the exception: its bytes are
        // stored relative to the packet's origin, so a sender standing still would look unchanged; it goes
        // every packet until change detection compares absolute positions instead.
        public static int HeartbeatMs(PartKind kind)
        {
            switch (kind)
            {
                case PartKind.Transform: return 0;
                case PartKind.Aim: return 0;
                case PartKind.Task: return 1000;
                case PartKind.Health: return 2000;
                case PartKind.Ride: return 2000;
                case PartKind.Weapon: return 5000;
                case PartKind.Looks: return 15000;
                default: return 2000;
            }
        }

        /// <summary>
        /// How many packets a change rides. One lost packet would otherwise hold it back until the next
        /// heartbeat, which a peer sees as a delayed pose or health bar.
        /// </summary>
        public const int ChangeRepeats = 3;
    }

    /// <summary>What was last sent for each entity's part, so only changes go out.</summary>
    public sealed class PartCache
    {
        struct Slot
        {
            public byte[] Body;
            public long At;
            public int Repeats;   // packets this change still rides
        }

        readonly Dictionary<int, Slot> _sent = new Dictionary<int, Slot>();

        /// <summary>True when this body differs from the last one sent, or its heartbeat has come round.</summary>
        public bool Due(ushort entity, PartKind kind, byte[] body, long now)
        {
            int key = (entity << 8) | (int)kind;
            if (_sent.TryGetValue(key, out Slot slot) && Same(slot.Body, body))
            {
                if (slot.Repeats > 0)
                {
                    slot.Repeats--;
                    _sent[key] = slot;
                    return true;                      // a change rides ChangeRepeats packets in all
                }
                if (now - slot.At < PartRates.HeartbeatMs(kind)) return false;   // 0: every packet, so a loss is made up at once
                slot.At = now;
                _sent[key] = slot;
                return true;
            }
            _sent[key] = new Slot { Body = body, At = now, Repeats = PartRates.ChangeRepeats - 1 };
            return true;
        }

        /// <summary>Forget an entity (it changed hands, died, or the session ended).</summary>
        public void Forget(ushort entity)
        {
            var keys = new List<int>(_sent.Keys);
            foreach (int k in keys) if ((k >> 8) == entity) _sent.Remove(k);
        }

        public void Clear() { _sent.Clear(); }

        static bool Same(byte[] a, byte[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
