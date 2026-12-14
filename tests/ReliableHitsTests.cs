// Hits and handoffs on the acked channel (next-steps plan S3). A hit or a Grant/Taken/Return is queued per peer,
// goes out in a State packet's reliable block (TypeReliable = 5, additive, no protocol bump), is resent until
// the peer's ack comes back in its own State packets, and reaches the game exactly once and in order.
using System;
using System.Collections.Generic;
using System.IO;
using RDR2Coop.Net;

static class ReliableHitsTests
{
    // One State packet's extras across a lossy wire: encoded, maybe dropped, decoded.
    static StateExtras Wire(StateExtras x, Random rand, int lossPercent)
    {
        var bytes = new List<byte>();
        foreach (var b in StateExtrasCodec.Blocks(x)) bytes.AddRange(b);
        if (rand.Next(100) < lossPercent) return null;
        using (var r = new BinaryReader(new MemoryStream(bytes.ToArray())))
            return StateExtrasCodec.TryDecode(r);
    }

    public static void Run(Action<bool, string> check)
    {
        // The block round-trips through the extras codec, next to the other blocks.
        var x = new StateExtras();
        x.Reliable.Add(new ReliableBlob { To = 2, Seq = 5, Payload = new byte[] { 1, 2, 3 } });
        x.Reliable.Add(new ReliableBlob { To = 3, Seq = 6, Payload = new byte[] { 9 } });
        x.Acks.Add(new AckEntry { Peer = 2, Seq = 41 });
        var back = Wire(x, new Random(1), 0);
        check(back != null && back.Reliable.Count == 2 && back.Reliable[0].To == 2 && back.Reliable[0].Seq == 5
              && back.Reliable[0].Payload.Length == 3 && back.Reliable[1].To == 3 && back.Reliable[1].Payload[0] == 9,
            "reliable: the block round-trips");
        check(back != null && back.Acks.Count == 1 && back.Acks[0].Peer == 2 && back.Acks[0].Seq == 41, "reliable: the acks ride in the parts header beside it");
        check(StateExtrasCodec.TypeReliable == 5, "reliable: block type 5");

        // An older reader skips the block: only the types it knows come out. (Same codec, so: the bytes of a block
        // with an unknown type in front of it still decode.)
        var junk = new List<byte> { StateExtrasCodec.Marker, 99, 2, 0, 7, 7 };
        foreach (var b in StateExtrasCodec.Blocks(x)) junk.AddRange(b);
        StateExtras viaJunk;
        using (var r = new BinaryReader(new MemoryStream(junk.ToArray()))) viaJunk = StateExtrasCodec.TryDecode(r);
        check(viaJunk != null && viaJunk.Reliable.Count == 2, "reliable: an unknown block type in front is skipped");

        // The capability marker: an empty reliable block says "I understand this", and nothing is sent without it.
        var cap = new StateExtras { ReliableCapable = true };
        var capBack = Wire(cap, new Random(1), 0);
        check(capBack != null && capBack.ReliableCapable && capBack.Reliable.Count == 0, "reliable: an empty block is the capability marker");
        check(Wire(new StateExtras(), new Random(1), 0) == null, "reliable: no marker, no block");
        check(back != null && back.ReliableCapable, "reliable: a block with blobs marks the sender capable too");

        // A hit goes A -> B, is acked, and stops being resent.
        var a = new ReliableHits(1);
        var bb = new ReliableHits(2);
        uint seq = a.SendHit(2, new Hit { EntityId = 7, Damage = 25, Bone = 21030, Weapon = 0xABCD }, 0);
        check(seq == 1 && a.Pending(2) == 1, "reliable: a queued hit is pending for its peer");
        var xa = new StateExtras();
        a.Fill(xa, 0);
        check(xa.Reliable.Count == 1 && xa.Reliable[0].To == 2 && xa.Reliable[0].Seq == 1, "reliable: it goes out in the first State");
        var hits = new List<Hit>();
        var acts = new List<GuestAction>();
        bb.Receive(1, Wire(xa, new Random(1), 0), hits, acts);
        check(hits.Count == 1 && hits[0].EntityId == 7 && hits[0].Damage == 25 && hits[0].Bone == 21030 && hits[0].Weapon == 0xABCD && acts.Count == 0,
            "reliable: the peer gets the hit with all its fields");
        // Sent again before the resend timer: not repeated.
        var xa2 = new StateExtras();
        a.Fill(xa2, 50);
        check(xa2.Reliable.Count == 0, "reliable: not repeated before the resend timer");
        // B's next State carries the ack; A stops resending.
        var xb = new StateExtras();
        bb.Fill(xb, 60);
        check(xb.Acks.Count == 1 && xb.Acks[0].Peer == 1 && xb.Acks[0].Seq == 1, "reliable: the receiver acks what it got, naming the sender");
        a.Receive(2, Wire(xb, new Random(1), 0), new List<Hit>(), new List<GuestAction>());
        check(a.Pending(2) == 0, "reliable: the ack clears the pending hit");
        var xa3 = new StateExtras();
        a.Fill(xa3, 5000);
        check(xa3.Reliable.Count == 0, "reliable: an acked hit is never sent again");

        // Not acked: resent after the timer, and the receiver plays it once.
        a = new ReliableHits(1); bb = new ReliableHits(2);
        a.SendHit(2, new Hit { EntityId = 8, Damage = 10 }, 0);
        a.Fill(new StateExtras(), 0);                         // sent, lost
        var again = new StateExtras();
        a.Fill(again, 99);
        check(again.Reliable.Count == 0, "reliable: no resend before 100 ms");
        a.Fill(again, 300);
        check(again.Reliable.Count == 1, "reliable: resent once the timer is up");
        hits.Clear();
        bb.Receive(1, Wire(again, new Random(1), 0), hits, acts);
        bb.Receive(1, Wire(again, new Random(1), 0), hits, acts);   // the duplicate
        check(hits.Count == 1, "reliable: a duplicate is dropped");

        // Actions (Grant/Taken/Return) use the same path.
        a = new ReliableHits(1); bb = new ReliableHits(2);
        a.SendAction(2, new GuestAction { Kind = ActionKind.Taken, EntityId = 11, Extra = 222 }, 0);
        var xt = new StateExtras();
        a.Fill(xt, 0);
        hits.Clear(); acts.Clear();
        bb.Receive(1, Wire(xt, new Random(1), 0), hits, acts);
        check(acts.Count == 1 && acts[0].Kind == ActionKind.Taken && acts[0].EntityId == 11 && acts[0].Extra == 222 && hits.Count == 0,
            "reliable: a Taken arrives with its entity and its Extra");

        // A third player sees the broadcast but neither plays it nor acks it.
        var c = new ReliableHits(3);
        hits.Clear(); acts.Clear();
        c.Receive(1, Wire(xt, new Random(1), 0), hits, acts);
        var xc = new StateExtras();
        c.Fill(xc, 10);
        check(hits.Count == 0 && acts.Count == 0 && xc.Acks.Count == 0, "reliable: an event for someone else is ignored and not acked");

        // Order and exactly once: 5% loss on the wire both ways (and a stretch of total loss), 60 hits A -> B and 40 actions B -> A.
        var rand = new Random(11);
        a = new ReliableHits(1); bb = new ReliableHits(2);
        int total = 60, totalBack = 40;
        var gotHits = new List<Hit>();
        var gotActs = new List<GuestAction>();
        int sentHits = 0, sentActs = 0;
        bool bigPacketOk = true;
        for (long now = 0; now < 20000; now += 50)
        {
            if (sentHits < total && now % 100 == 0) { a.SendHit(2, new Hit { EntityId = (ushort)(sentHits + 1), Damage = 5 }, now); sentHits++; }
            if (sentActs < totalBack && now % 150 == 0) { bb.SendAction(1, new GuestAction { Kind = ActionKind.Return, EntityId = (ushort)(sentActs + 1) }, now); sentActs++; }
            int loss = now >= 1000 && now < 2000 ? 100 : 5;   // a second of nothing getting through
            var fa = new StateExtras(); a.Fill(fa, now);
            var fb = new StateExtras(); bb.Fill(fb, now);
            var blocks = StateExtrasCodec.Blocks(fa);
            foreach (var blk in blocks) if (blk.Length > StateExtrasCodec.MaxBlockBytes + StateExtrasCodec.BlockHead) bigPacketOk = false;
            var toB = Wire(fa, rand, loss);
            var toA = Wire(fb, rand, loss);
            if (toB != null) bb.Receive(1, toB, gotHits, new List<GuestAction>());
            if (toA != null) a.Receive(2, toA, new List<Hit>(), gotActs);
        }
        bool inOrder = true;
        for (int i = 0; i < gotHits.Count; i++) if (gotHits[i].EntityId != i + 1) inOrder = false;
        for (int i = 0; i < gotActs.Count; i++) if (gotActs[i].EntityId != i + 1) inOrder = false;
        check(gotHits.Count == total, "reliable: every hit arrives exactly once with 5% loss and a second of total loss (got " + gotHits.Count + ")");
        check(gotActs.Count == totalBack, "reliable: every action arrives exactly once the other way (got " + gotActs.Count + ")");
        check(inOrder, "reliable: in the order they were sent");
        check(a.Pending(2) == 0 && bb.Pending(1) == 0, "reliable: nothing left pending once everything was acked");
        check(bigPacketOk, "reliable: the block stays inside the block cap");

        // A burst larger than one packet is split over several, nothing dropped.
        a = new ReliableHits(1); bb = new ReliableHits(2);
        for (int i = 0; i < 100; i++) a.SendHit(2, new Hit { EntityId = (ushort)(i + 1), Damage = 5, Weapon = 1 }, 0);
        int dropsBefore = StateExtrasCodec.DroppedBlocks;
        gotHits.Clear();
        for (long now = 0; now < 4000; now += 50)
        {
            var fa = new StateExtras(); a.Fill(fa, now);
            var fb = new StateExtras(); bb.Fill(fb, now);
            var toB = Wire(fa, rand, 0);
            if (toB != null) bb.Receive(1, toB, gotHits, new List<GuestAction>());
            var toA = Wire(fb, rand, 0);
            if (toA != null) a.Receive(2, toA, new List<Hit>(), new List<GuestAction>());
        }
        check(gotHits.Count == 100 && StateExtrasCodec.DroppedBlocks == dropsBefore, "reliable: a burst of 100 splits over packets and none is dropped");

        // A peer that leaves: what waited for it is forgotten, and a rejoin starts from 1.
        a = new ReliableHits(1);
        a.SendHit(2, new Hit { EntityId = 1, Damage = 5 }, 0);
        a.DropPeer(2);
        check(a.Pending(2) == 0, "reliable: a leaving peer's queue is forgotten");
        check(a.SendHit(2, new Hit { EntityId = 1, Damage = 5 }, 0) == 1, "reliable: a rejoin starts its sequence again");

        // Sending to yourself or to nobody does nothing.
        check(a.SendHit(1, new Hit { EntityId = 1, Damage = 5 }, 0) == 0 && a.SendHit(0, new Hit { EntityId = 1, Damage = 5 }, 0) == 0,
            "reliable: nothing is queued for ourselves or peer 0");
    }
}
