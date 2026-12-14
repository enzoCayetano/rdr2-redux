// Hits and handoffs on the acked channel (next-steps plan S3). Pure, so the tests run without the game.
// STUB: the worker for S3 replaces the bodies; the signatures are fixed by tests/ReliableHitsTests.cs.
using System;
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public struct ReliableBlob
    {
        public byte To;          // the peer it is for
        public uint Seq;         // on the sender's channel to that peer
        public byte[] Payload;   // a Protocol.HitPacket / ActionPacket, whole
    }

    public sealed class ReliableHits
    {
        public ReliableHits(byte myId) { }
        public uint SendHit(byte to, Hit hit, long now) { throw new NotImplementedException(); }
        public uint SendAction(byte to, GuestAction action, long now) { throw new NotImplementedException(); }
        public int Pending(byte to) { throw new NotImplementedException(); }
        public void Fill(StateExtras x, long now) { throw new NotImplementedException(); }
        public void Receive(byte from, StateExtras x, List<Hit> hits, List<GuestAction> actions) { throw new NotImplementedException(); }
        public void DropPeer(byte peer) { throw new NotImplementedException(); }
    }
}
