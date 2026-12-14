// Hits and handoffs on the acked channel (next-steps plan S3). Pure, so the tests run without the game.
// One EventChannel per peer each way: what a peer acked stops going out, what it did not is sent again,
// and its own acks ride in the parts header of its State packets.
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public struct ReliableBlob
    {
        public const int HeadSize = 7;   // to (1), seq (4), length (2)
        public byte To;          // the peer it is for
        public uint Seq;         // on the sender's channel to that peer
        public byte[] Payload;   // a Protocol.HitPacket / ActionPacket, whole
    }

    public sealed class ReliableHits
    {
        const int FillBytes = 400;       // whole reliable block body per Fill: the relay drops packets over 1400 bytes, and parts and events share them
        const int MaxPayload = FillBytes - 2 - ReliableBlob.HeadSize;   // a payload that can never fit is refused at Send
        const int BlobOverhead = ReliableBlob.HeadSize;
        const int FillBlobs = StateExtrasCodec.MaxReliableBlobs;

        readonly byte _myId;
        readonly Dictionary<byte, EventChannel> _send = new Dictionary<byte, EventChannel>();
        readonly Dictionary<byte, EventChannel> _recv = new Dictionary<byte, EventChannel>();
        readonly List<EventBlob> _due = new List<EventBlob>();
        readonly List<byte[]> _ready = new List<byte[]>();

        public ReliableHits(byte myId) { _myId = myId; }

        public uint SendHit(byte to, Hit hit, long now) { return queue(to, Protocol.HitPacket(hit, to), now); }

        public uint SendAction(byte to, GuestAction action, long now) { return queue(to, Protocol.ActionPacket(action, to), now); }

        uint queue(byte to, byte[] payload, long now)
        {
            if (to == 0 || to == _myId || payload == null || payload.Length > MaxPayload) return 0;
            return channel(_send, to).Send(payload, now);
        }

        public int Pending(byte to)
        {
            EventChannel c;
            return _send.TryGetValue(to, out c) ? c.PendingCount : 0;
        }

        /// <summary>Queues whatever is due for every peer and acks what came in. One State packet's worth.</summary>
        public void Fill(StateExtras x, long now) { Fill(x, now, FillBytes); }

        /// <summary>
        /// As above, with the room the caller has left in the packet: the relay drops anything over 1400 bytes, so
        /// the caller passes what the rest of the State packet leaves (never more than FillBytes is used).
        /// </summary>
        public void Fill(StateExtras x, long now, int budgetBytes)
        {
            if (x == null) return;
            var peers = new List<byte>(_send.Keys);
            peers.Sort();
            int left = (budgetBytes < FillBytes ? budgetBytes : FillBytes) - 2;   // the block's count
            foreach (byte peer in peers)
            {
                int room = FillBlobs - x.Reliable.Count;
                if (left <= 0 || room <= 0) break;
                left -= _send[peer].Due(now, left, BlobOverhead, room, _due);
                foreach (var e in _due) x.Reliable.Add(new ReliableBlob { To = peer, Seq = e.Seq, Payload = e.Payload });
            }
            var senders = new List<byte>(_recv.Keys);
            senders.Sort();
            foreach (byte sender in senders)
            {
                uint got = _recv[sender].Received();
                if (got == 0) continue;
                if (x.Acks.Count >= PartsPacket.MaxAcks) break;
                x.Acks.Add(new AckEntry { Peer = sender, Seq = got });
            }
        }

        /// <summary>Applies the sender's acks, then plays the blobs in this State packet that are for us.</summary>
        public void Receive(byte from, StateExtras x, List<Hit> hits, List<GuestAction> actions)
        {
            if (x == null) return;
            for (int i = 0; i < x.Acks.Count; i++)
            {
                if (x.Acks[i].Peer != _myId) continue;
                EventChannel c;
                if (_send.TryGetValue(from, out c)) c.Ack(x.Acks[i].Seq);
            }
            EventChannel recv = null;
            foreach (var blob in x.Reliable)
            {
                if (blob.To != _myId) continue;
                if (recv == null) recv = channel(_recv, from);
                _ready.Clear();
                recv.Receive(blob.Seq, blob.Payload, _ready);
                foreach (var payload in _ready)
                {
                    var p = Protocol.Read(payload, payload.Length);
                    if (p == null) continue;             // never guessed at: a bad blob is dropped whole
                    if (p.Type == PacketType.Hit) { if (hits != null) hits.Add(p.Hit); }
                    else if (p.Type == PacketType.Action) { if (actions != null) actions.Add(p.Action); }
                }
            }
        }

        /// <summary>A peer left: both channels go, so a rejoin starts at sequence 1 again.</summary>
        public void DropPeer(byte peer)
        {
            _send.Remove(peer);
            _recv.Remove(peer);
        }

        static EventChannel channel(Dictionary<byte, EventChannel> map, byte peer)
        {
            EventChannel c;
            if (!map.TryGetValue(peer, out c)) { c = new EventChannel(); map[peer] = c; }
            return c;
        }
    }
}
