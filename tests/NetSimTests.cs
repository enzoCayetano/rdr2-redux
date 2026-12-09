// The simulated link used by the in-game echo check (plan step 3).
// Pure, so the tests run without the game; src/Net/NetSim.cs uses them.
using System;
using System.Collections.Generic;
using RDR2Coop.Net;

static class NetSimTests
{
    public static void Run(Action<bool, string> check)
    {
        var arrived = new List<byte[]>();

        // Half the round trip either way, and nothing before it is due.
        var sim = new NetSim(1);
        sim.LatencyMs = 150; sim.JitterMs = 0; sim.LossPct = 0;
        sim.Send(new byte[] { 1 }, 0);
        sim.Pump(74, arrived);
        check(arrived.Count == 0, "netsim: one-way delay is half the round trip");
        sim.Pump(75, arrived);
        check(arrived.Count == 1 && arrived[0][0] == 1, "netsim: arrives at half the round trip");
        check(sim.InFlightCount == 0, "netsim: nothing left in flight once delivered");

        // Jitter spreads arrivals within the window and never reorders what already landed.
        var jitter = new NetSim(2);
        jitter.LatencyMs = 100; jitter.JitterMs = 30; jitter.LossPct = 0;
        for (int i = 0; i < 50; i++) jitter.Send(new byte[] { (byte)i }, i * 10);
        int seen = 0;
        long earliest = long.MaxValue, latest = long.MinValue;
        for (long t = 0; t <= 2000; t++)
        {
            jitter.Pump(t, arrived);
            foreach (var p in arrived)
            {
                seen++;
                long due = t;
                if (due < earliest) earliest = due;
                if (due > latest) latest = due;
            }
        }
        check(seen == 50, "netsim: everything arrives with jitter and no loss");
        check(earliest >= 50 - 30 && latest <= 50 + 30 + 500, "netsim: arrivals inside the jitter window");

        // Total loss delivers nothing.
        var lossy = new NetSim(3);
        lossy.LatencyMs = 100; lossy.JitterMs = 0; lossy.LossPct = 100;
        for (int i = 0; i < 20; i++) lossy.Send(new byte[] { (byte)i }, i);
        for (long t = 0; t < 500; t++) lossy.Pump(t, arrived);
        check(arrived.Count == 0 && lossy.InFlightCount == 0, "netsim: 100% loss delivers nothing");

        // Clear throws away what is on the wire.
        var cleared = new NetSim(4);
        cleared.Send(new byte[] { 9 }, 0);
        cleared.Clear();
        cleared.Pump(1000, arrived);
        check(arrived.Count == 0, "netsim: Clear drops what is in flight");
    }
}
