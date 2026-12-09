// Playing by the sender's clock, and the delay walking instead of jumping (plan step 3.3).
using System;
using RDR2Coop.Net;

static class InterpolatorTimeTests
{
    static PlayerState Packet(uint seq, int timeMs, float x)
    {
        var s = new PlayerState { Seq = seq, TimeMs = timeMs, Heading = 0f };
        s.Position = new Vec3(x, 0f, 0f);
        s.Velocity = new Vec3(2f, 0f, 0f);
        return s;
    }

    public static void Run(Action<bool, string> check)
    {
        // A steady walk, a packet every 50 ms, jitter 0..40 ms, one packet in four on the fastest trip so
        // the clock offset can be known exactly. Sender time should hold the copy where the walk was;
        // arrival time should let the jitter push it back and forth.
        const int Offset = 1000, Trip = 50, Delay = 50;
        const float Speed = 2f;
        var bySend = new Interpolator(Delay) { BySenderTime = true };
        var byArrival = new Interpolator(Delay);
        var rand = new Random(4);
        var extra = new int[600];
        for (int i = 0; i < extra.Length; i++) extra[i] = i % 4 == 0 ? 0 : rand.Next(0, 41);

        int next = 0;
        float worstSend = 0f, lowArrival = float.MaxValue, highArrival = float.MinValue;
        for (long now = 0; now <= 20000; now += 16)
        {
            while (next < extra.Length && next * 50 + Offset + Trip + extra[next] <= now)
            {
                int senderAt = next * 50;
                var s = Packet((uint)(next + 1), senderAt, Speed * senderAt / 1000f);
                long arrived = senderAt + Offset + Trip + extra[next];
                bySend.Push(s, arrived);
                byArrival.Push(s, arrived);
                next++;
            }
            if (now < 6000) continue;
            float truth = Speed * (now - Delay - Offset - Trip) / 1000f;
            float a = bySend.Sample(now).Position.X - truth;
            float b = byArrival.Sample(now).Position.X - truth;
            if (Math.Abs(a) > worstSend) worstSend = Math.Abs(a);
            if (b < lowArrival) lowArrival = b;
            if (b > highArrival) highArrival = b;
        }
        check(worstSend < 0.02f, $"interp: sender time keeps a steady walk within 2 cm ({worstSend * 100:0.#} cm)");
        check(highArrival - lowArrival > 0.05f,
            $"interp: arrival time wobbles the same walk by over 5 cm ({(highArrival - lowArrival) * 100:0.#} cm)");

        // A sender whose clock restarts (a reload, a long pause) must not freeze the copy.
        var reset = new Interpolator(Delay) { BySenderTime = true };
        for (int i = 0; i < 40; i++) reset.Push(Packet((uint)(i + 1), 100000 + i * 50, i * 0.1f), 200000 + i * 50);
        float before = reset.Sample(201900).Position.X;
        for (int i = 0; i < 80; i++) reset.Push(Packet((uint)(100 + i), 10 + i * 50, 10f + i * 0.1f), 201900 + i * 50);
        float after = reset.Sample(205750).Position.X;
        float later = reset.Sample(205850).Position.X;
        check(after > before + 5f, $"interp: sender clock reset re-anchors instead of freezing ({before:0.0} -> {after:0.0})");
        check(Math.Abs(later - after - 0.2f) < 0.05f, $"interp: and keeps playing at the sender's speed ({after:0.0} -> {later:0.0})");

        // The delay is a target: it walks there, it does not jump, and it never passes it.
        var slew = new Interpolator(50);
        slew.Push(Packet(1, 0, 0f), 1000);
        check(slew.DelayUsedMs == 50, "delay: starts where it was made");
        slew.DelayMs = 150;
        slew.Sample(2000);
        check(slew.DelayUsedMs == 50, "delay: the target alone moves nothing");
        for (long t = 2100; t <= 3000; t += 100) slew.Sample(t);
        check(slew.DelayUsedMs == 150, $"delay: 100 ms of target is reached in a second of time ({slew.DelayUsedMs})");
        slew.DelayMs = 60;
        for (long t = 3100; t <= 5000; t += 100) slew.Sample(t);
        check(slew.DelayUsedMs == 60, "delay: it stops on the target, it does not overshoot");
        slew.Sample(20000);
        check(slew.DelayUsedMs == 60 && slew.DelayMs == 60, "delay: a long pause does not break the walk");
    }
}
