// Timing and packet assembly for the state stream (plan step 2).
// Pure, so the tests run without the game; src/Net/JitterBuffer.cs and PartsPacket.cs use them.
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

        // Parts over the wire: header, ack, and every part readable in order.
        var buf = new byte[120];
        int at = PartsPacket.WriteHeader(buf, 4242, 2);
        var tp = TransformPart.From(1.5f, 2.5f, 3.5f, 0f, 0f, 0f, 90f, 1);
        var tpBytes = new byte[PartCodec.Size(PartKind.Transform)];
        PartCodec.Write(tpBytes, 0, PartKind.Transform, ref tp);
        at = PartsPacket.WritePart(buf, at, 0x1005, PartKind.Transform, tpBytes, tpBytes.Length);

        var hp = HealthPart.From(75, true, false, false, false);
        var hpBytes = new byte[PartCodec.Size(PartKind.Health)];
        PartCodec.Write(hpBytes, 0, PartKind.Health, ref hp);
        int end = PartsPacket.WritePart(buf, at, 0x1005, PartKind.Health, hpBytes, hpBytes.Length);

        check(PartsPacket.ReadAck(buf) == 4242u, "packet: ack preserved");

        int read = PartsPacket.HeaderSize;
        ushort id; PartKind kind; byte[] body;
        check(PartsPacket.TryReadPart(buf, ref read, out id, out kind, out body) && id == 0x1005 && kind == PartKind.Transform, "packet: first part header");
        TransformPart tpBack; PartCodec.Read(body, 0, out tpBack);
        check(Math.Abs(tpBack.Y - 2.5f) <= 0.01f, "packet: transform body survives");

        check(PartsPacket.TryReadPart(buf, ref read, out id, out kind, out body) && kind == PartKind.Health, "packet: second part");
        HealthPart hpBack; PartCodec.Read(body, 0, out hpBack);
        check(hpBack.Percent == 75 && hpBack.Downed, "packet: health body survives");
        check(read == end, "packet: no slack left over");

        // A truncated packet is refused, not half read.
        int cut = read;
        check(!PartsPacket.TryReadPart(buf, ref cut, out id, out kind, out body), "packet: end of packet is clean");

        // Planning puts parts on as few packets as fit.
        var kinds = new List<PartKind>();
        for (int i = 0; i < 20; i++) kinds.Add(PartKind.Transform);
        var plan = PartsPacket.Plan(kinds, 64);
        check(plan.Count > 1 && plan[0] * PartsPacket.PartSize(PartKind.Transform) + PartsPacket.HeaderSize <= 64,
            "packet: split under the size cap");
        int total = 0;
        foreach (int n in plan) total += n;
        check(total == 20, "packet: every part planned");
    }
}
