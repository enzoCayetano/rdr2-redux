using System;
using RDR2Coop.Net;

// P2-a: train copy drift samples: engine and last-car gaps, nearest-rank p95, max and a rolling window.
static class TrainDriftTests
{
    public static void Run(Action<bool, string> check)
    {
        var empty = new TrainDrift();
        check(empty.Count == 0 && empty.CarCount == 0 && empty.EngineP95 == -1.0 && empty.EngineMax == -1.0 && empty.CarP95 == -1.0 && empty.CarMax == -1.0,
            "train drift: no samples read -1 for every percentile and max");
        check(empty.Json() == "{\"n\":0,\"engineP95\":-1.0,\"engineMax\":-1.0,\"carN\":0,\"carP95\":-1.0,\"carMax\":-1.0}",
            "train drift: an empty summary prints zero counts and -1.0 stats");

        // Nearest rank: the 95th of 1..100 is 95, not 99.
        var d = new TrainDrift();
        for (int i = 1; i <= 100; i++) d.Add(i, i * 2);
        check(d.Count == 100 && d.CarCount == 100, "train drift: counts keep the engine and last-car samples");
        check(d.EngineP95 == 95.0 && d.EngineMax == 100.0, "train drift: engine p95 is the 95th value, max the highest");
        check(d.CarP95 == 190.0 && d.CarMax == 200.0, "train drift: last-car p95 and max are kept apart from the engine");

        // A NaN last-car gap counts only the engine (the copy had no car to read).
        var busy = new TrainDrift();
        busy.Add(0.5, double.NaN);
        busy.Add(1.5, double.NaN);
        busy.Add(2.0, 3.0);
        check(busy.Count == 3 && busy.CarCount == 1 && busy.CarP95 == 3.0 && busy.CarMax == 3.0,
            "train drift: a NaN last-car gap counts the engine only");

        // The window holds the newest 120 samples (60 s at one per second, with slack).
        var w = new TrainDrift();
        w.Add(100.0, 100.0);
        for (int i = 0; i < TrainDrift.Window; i++) w.Add(1.0, 2.0);
        check(w.Count == TrainDrift.Window && w.CarCount == TrainDrift.Window && w.EngineMax == 1.0 && w.CarMax == 2.0,
            "train drift: the window holds the newest samples only");
        check(TrainDrift.Window == 120, "train drift: the window is 120 samples");

        var j = new TrainDrift();
        j.Add(1.2, 2.5);
        check(j.Json() == "{\"n\":1,\"engineP95\":1.2,\"engineMax\":1.2,\"carN\":1,\"carP95\":2.5,\"carMax\":2.5}",
            "train drift: the summary prints counts and stats with one decimal");

        j.Reset();
        check(j.Count == 0 && j.CarCount == 0 && j.EngineP95 == -1.0 && j.CarP95 == -1.0, "train drift: reset clears both series");
    }
}
