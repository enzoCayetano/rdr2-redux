// Timing and packet assembly for the state stream (plan step 2).
// Pure, so the tests run without the game; src/Net/JitterBuffer.cs, PartsPacket.cs and EventChannel.cs use them.
using System;
using System.Collections.Generic;
using RDR2Coop.Net;

static class StreamTests
{
    public static void Run(Action<bool, string> check)
    {
        // Steady 30 Hz: the delay sits near one interval, never below the floor.
        var steady = new JitterBuffer();
        for (int i = 0; i < 40; i++) steady.Push(i * 33, false);
        check(Math.Abs(steady.IntervalMs - 33f) < 1f, "jitter: interval measured");
        check(steady.JitterMs < 1f, "jitter: steady stream has no jitter");
        check(steady.DelayMs >= JitterBuffer.MinDelayMs && steady.DelayMs <= 60f, "jitter: delay near one interval");

        // Uneven arrivals raise the delay and it stays under the ceiling.
        var bumpy = new JitterBuffer();
        int[] gaps = { 20, 60, 15, 75, 30, 55, 25, 65 };
        long t = 0;
        foreach (int g in gaps) { t += g; bumpy.Push(t, false); }
        check(bumpy.JitterMs > 5f, "jitter: uneven stream measured");
        check(bumpy.DelayMs > JitterBuffer.MinDelayMs, "jitter: uneven stream waits longer");
        check(bumpy.DelayMs <= JitterBuffer.MaxDelayMs, "jitter: never above the ceiling");

        // A long stall must not push the delay to the ceiling forever.
        var stalled = new JitterBuffer();
        for (int i = 0; i < 20; i++) stalled.Push(i * 30, false);
        stalled.Push(2000, true);      // a resend after two seconds
        check(stalled.DelayMs <= JitterBuffer.MaxDelayMs, "jitter: resend gap ignored, delay bounded");

        // Parts over the wire: header, acks, origin, and every part readable in order.
        var buf = new byte[160];
        var origin = new Vec3(-283f, 790f, 118f);
        var acks = new List<AckEntry>
        {
            new AckEntry { Peer = 2, Seq = 4242 },
            new AckEntry { Peer = 3, Seq = 99 },
        };
        int at = PartsPacket.WriteHeader(buf, 0, acks, origin);
        check(at == PartsPacket.HeaderSize, "packet: header written");

        var tp = TransformPart.From(-280f, 793f, 119f, 0f, 0f, 0f, 90f, 1);
        var tpBytes = new byte[PartCodec.Size(PartKind.Transform)];
        PartCodec.Write(tpBytes, 0, PartKind.Transform, ref tp, origin);
        at = PartsPacket.WritePart(buf, at, 0x1005, PartKind.Transform, tpBytes, tpBytes.Length);

        var hp = HealthPart.From(75, true, false, false, false);
        var hpBytes = new byte[PartCodec.Size(PartKind.Health)];
        PartCodec.Write(hpBytes, 0, PartKind.Health, ref hp);
        int end = PartsPacket.WritePart(buf, at, 0x1005, PartKind.Health, hpBytes, hpBytes.Length);

        check(PartsPacket.ReadAckCount(buf, 0) == 2, "packet: ack count");
        check(PartsPacket.ReadAck(buf, 0, 0).Peer == 2 && PartsPacket.ReadAck(buf, 0, 0).Seq == 4242u, "packet: first ack");
        check(PartsPacket.ReadAck(buf, 0, 1).Peer == 3 && PartsPacket.ReadAck(buf, 0, 1).Seq == 99u, "packet: second ack, per peer");
        var o = PartsPacket.ReadOrigin(buf, 0);
        check(o.X == -283f && o.Y == 790f && o.Z == 118f, "packet: origin kept");

        int read = PartsPacket.HeaderSize;
        ushort id; PartKind kind; byte[] body;
        check(PartsPacket.TryReadPart(buf, ref read, out id, out kind, out body) && id == 0x1005 && kind == PartKind.Transform, "packet: first part header");
        TransformPart tpBack; PartCodec.Read(body, 0, o, out tpBack);
        check(Math.Abs(tpBack.Y - 793f) <= 0.01f && Math.Abs(tpBack.X + 280f) <= 0.01f, "packet: transform body survives around the origin");

        check(PartsPacket.TryReadPart(buf, ref read, out id, out kind, out body) && kind == PartKind.Health, "packet: second part");
        HealthPart hpBack; PartCodec.Read(body, 0, out hpBack);
        check(hpBack.Percent == 75 && hpBack.Downed, "packet: health body survives");
        check(read == end, "packet: no slack left over");

        // A truncated packet is refused, not half read.
        int cut = read;
        check(!PartsPacket.TryReadPart(buf, ref cut, out id, out kind, out body), "packet: end of packet is clean");

        // Planning puts parts on as few packets as fit, and never mixes two places too far apart.
        var kinds = new List<PartAt>();
        for (int i = 0; i < 20; i++) kinds.Add(new PartAt { Kind = PartKind.Transform, Position = new Vec3(-283f, 790f, 118f) });
        var plan = PartsPacket.PlanAt(kinds, 64);
        check(plan.Count > 1 && plan[0].Count * PartsPacket.PartSize(PartKind.Transform) <= 64,
            "packet: split under the size cap");
        int total = 0;
        foreach (var p in plan) total += p.Count;
        check(total == 20, "packet: every part planned");

        var apart = new List<PartAt>
        {
            new PartAt { Kind = PartKind.Transform, Position = new Vec3(-283f, 790f, 118f) },
            new PartAt { Kind = PartKind.Transform, Position = new Vec3(-283f, 790f, 119f) },
            new PartAt { Kind = PartKind.Transform, Position = new Vec3(-5000f, -3000f, 40f) },
        };
        var split = PartsPacket.PlanAt(apart, 1200);
        check(split.Count == 2 && split[0].Count == 2 && split[1].Count == 1, "packet: a far entity starts its own packet");

        // One reliable channel per peer: three peers, 5% loss and 100 ms of jitter each. What the loss
        // drops comes back through Resend, and every event arrives once and in order on its own channel.
        var rand = new Random(7);
        int peers = 3, each = 40;
        var channels = new EventChannel[peers];
        var flights = new List<Flight>[peers];
        var ready = new List<byte[]>();
        var delivered = new int[peers];
        bool ordered = true;
        int lostTotal = 0;
        for (int i = 0; i < peers; i++)
        {
            channels[i] = new EventChannel();
            flights[i] = new List<Flight>();
            for (int n = 0; n < each; n++)
            {
                var payload = new byte[] { (byte)i, (byte)n };
                uint seq = channels[i].Send(payload, 0);
                flights[i].Add(new Flight { At = 50 + rand.Next(0, 100), Seq = seq, Payload = payload, Lost = rand.Next(100) < 5 });
            }
        }
        for (long now = 0; now < 5000; now += 10)
        {
            for (int i = 0; i < peers; i++)
            {
                foreach (var f in flights[i])
                {
                    if (f.Done || now < f.At) continue;
                    f.Done = true;
                    if (f.Lost) { lostTotal++; continue; }
                    ready.Clear();
                    channels[i].Receive(f.Seq, f.Payload, ready);
                    foreach (var got in ready)
                    {
                        if (got[1] != delivered[i]) ordered = false;
                        delivered[i]++;
                    }
                }
            }
        }
        check(ordered, "events: what arrives late waits for the gap, so order holds");
        check(lostTotal > 0, "events: the test really lost some");

        // The ack field carries the highest in-order sequence; Resend then sends exactly what is missing.
        var again = new List<byte[]>();
        int resent = 0;
        for (int i = 0; i < peers; i++)
        {
            channels[i].Ack(channels[i].Received());
            channels[i].Resend(10000, again);
            foreach (var payload in again)
            {
                ready.Clear();
                channels[i].Receive((uint)(payload[1] + 1), payload, ready);
                foreach (var got in ready)
                {
                    if (got[1] != delivered[i]) ordered = false;
                    delivered[i]++;
                }
                resent++;
            }
        }
        bool allThere = true;
        for (int i = 0; i < peers; i++)
        {
            if (delivered[i] != each) allThere = false;
            if (channels[i].Received() != (uint)each) allThere = false;
        }
        check(ordered, "events: order holds across the resend too");
        check(resent >= lostTotal, "events: the resend covers what was missing");
        check(allThere, "events: every one arrives once with 5% loss and 100 ms jitter");

        // A late duplicate is dropped: the same events fed again deliver nothing.
        int before = delivered[0];
        bool anyBelow = false, anyDup = false;
        for (int n = 0; n < each; n++)
        {
            ready.Clear();
            channels[0].Receive((uint)(n + 1), new byte[] { 0, (byte)n }, ready);
            if (ready.Count > 0) anyDup = true;
            if (delivered[0] != before) anyBelow = true;
        }
        check(!anyDup && !anyBelow, "events: a late duplicate is dropped, nothing played twice");
    }

    sealed class Flight
    {
        public long At;
        public uint Seq;
        public byte[] Payload;
        public bool Lost, Done;
    }
}
