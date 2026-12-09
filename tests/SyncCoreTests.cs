// Net ids, ownership handover and the reliable event channel (plan step 2).
// Pure, so the tests run without the game; src/Net/NetEntities.cs and EventChannel.cs use them.
using System;
using System.Collections.Generic;
using RDR2Coop.Net;

static class SyncCoreTests
{
    public static void Run(Action<bool, string> check)
    {
        // Ids carry their owner, so two games never allocate the same one.
        var ids = new NetEntities();
        ushort me1 = ids.Add(1, EntityKind.Ped, 0);
        ushort me2 = ids.Add(1, EntityKind.Ped, 0);
        ushort him = ids.Add(2, EntityKind.Ped, 0);
        check(me1 != 0 && me2 != 0 && him != 0, "ids: allocated");
        check(me1 != me2 && me1 != him && me2 != him, "ids: unique");
        check(NetEntities.OwnerOf(me1) == 1 && NetEntities.OwnerOf(him) == 2, "ids: owner in the id");

        check(ids.Add(0, EntityKind.Ped, 0) == 0 && ids.Add(16, EntityKind.Ped, 0) == 0, "ids: bad owner refused");

        // Handover: the entity keeps its identity through an alias instead of being respawned.
        ushort moved = ids.HandOver(him, 1, 1000);
        check(moved != 0 && NetEntities.OwnerOf(moved) == 1, "handover: new owner in the new id");
        check(ids.Resolve(him) == moved && ids.Resolve(moved) == moved, "handover: old id follows to the new one");
        EntityRecord rec;
        check(ids.TryGet(him, out rec) && rec.Owner == 1, "handover: lookup by the old id still works");

        // Stale entries are removed once nobody mentions them.
        ids.Seen(me1, 5000);
        var gone = new List<ushort>();
        ids.Collect(7000, 3000, gone);
        check(gone.Contains(me2) && !gone.Contains(me1), "collect: stale ones only");

        // Event channel: ordered, exactly once, through loss, duplicates and reordering.
        var a = new EventChannel();
        var b = new EventChannel();
        a.RttMs = 60;
        b.RttMs = 60;

        var sent = new List<uint>();
        for (int i = 0; i < 40; i++) sent.Add(a.Send(new byte[] { (byte)i }, 0));
        check(sent.TrueForAll(s => s != 0), "events: queued");

        var inflight = new List<(uint seq, byte[] payload)>();
        var played = new List<byte>();
        var ready = new List<byte[]>();
        long now = 0;
        int rng = 12345;
        int Next(int mod) { rng = (rng * 1103515245 + 12345) & 0x7fffffff; return rng % mod; }

        for (int step = 0; step < 400 && played.Count < 40; step++)
        {
            now += 10;

            // One of the pending events goes on the wire (the first time or a resend), sometimes lost.
            var again = new List<byte[]>();
            a.Resend(now, again);
            foreach (var payload in again)
                if (Next(10) > 2) inflight.Add((0, payload));   // 3 in 10 lost

            // Deliver in a shuffled order with duplicates.
            for (int i = inflight.Count - 1; i >= 0; i--)
            {
                if (Next(3) != 0) continue;
                var item = inflight[i];
                inflight.RemoveAt(i);
                uint seq = guessSeq(item.payload);            // no seq on the wire in this test: derive it
                if (seq == 0) continue;
                b.Receive(seq, item.payload, ready);
                foreach (var p in ready) played.Add(p[0]);
                ready.Clear();
                if (Next(4) == 0) { b.Receive(seq, item.payload, ready); ready.Clear(); }   // duplicate
            }

            a.Ack(b.Received());
        }

        bool inOrder = true;
        for (int i = 0; i < played.Count; i++) if (played[i] != i) inOrder = false;
        check(played.Count == 40 && inOrder, "events: all delivered once, in order");
        check(a.PendingCount == 0, "events: acks clear the queue");

        // A gap holds later events until it is filled.
        var c = new EventChannel();
        var got = new List<byte[]>();
        c.Receive(2, new byte[] { 2 }, got);
        check(got.Count == 0, "events: early event held back");
        c.Receive(1, new byte[] { 1 }, got);
        check(got.Count == 2 && got[0][0] == 1 && got[1][0] == 2, "events: gap filled, both play in order");
    }

    // The test network has no sequence numbers on the wire, so the payload byte doubles as one.
    static uint guessSeq(byte[] payload) { return (uint)(payload[0] + 1); }
}
