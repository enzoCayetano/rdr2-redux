using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using RDR2Coop.Net;

// The loader's spawn-event queue (host/hooks.h SpawnQueue) as the dev bridge reports it: the record is the C++ struct byte for
// byte, the caller's return address names the spawn path, and the log keeps the per-path totals of the whole run.
static class SpawnHooksTests
{
    static SpawnRecord Rec(ulong caller, uint kind = 4, uint model = 419, float x = 100f, float y = 0f, float z = 0f, ulong timeMs = 10000)
    {
        return new SpawnRecord { ResultPtr = 0xADA3AEA40UL, CallerRva = caller, X = x, Y = y, Z = z, Kind = kind, Model = model, TimeMs = timeMs };
    }

    public static void Run(Action<bool, string> check)
    {
        check(Marshal.SizeOf<SpawnRecord>() == SpawnLog.RecordSize && SpawnLog.RecordSize == 48, "a spawn record is 48 bytes, as the loader writes it");
        check(Marshal.OffsetOf<SpawnRecord>("CallerRva").ToInt32() == 8 && Marshal.OffsetOf<SpawnRecord>("X").ToInt32() == 16
              && Marshal.OffsetOf<SpawnRecord>("Kind").ToInt32() == 28 && Marshal.OffsetOf<SpawnRecord>("Model").ToInt32() == 32
              && Marshal.OffsetOf<SpawnRecord>("TimeMs").ToInt32() == 40, "its fields sit where the C++ struct puts them");

        check(SpawnPaths.Name(0xBF2BC3) == "in_car", "the in-car return address is the in_car path");
        check(SpawnPaths.Name(0xC42166) == "ambient", "the AddAmbientPedToPopulation return address is the ambient path");
        check(SpawnPaths.Name(0x1DAE04A) == "scenario" && SpawnPaths.Name(0x1DADF79) == "scenario", "both scenario call sites are the scenario path");
        check(SpawnPaths.Name(0xC16F28) == "scheduled", "SpawnScheduledAmbientPed is the scheduled path");
        check(SpawnPaths.Name(0x123456) == "other" && SpawnPaths.Name(0) == "other", "any other caller is counted as other, never dropped");

        var log = new SpawnLog();
        check(log.Json(10, 0).Contains("\"events\":[]") && log.Json(10, 0).Contains("\"counts\":{}"), "an empty log prints empty counts and events");

        log.Add(new[] { Rec(0xBF2BC3, x: 300f), Rec(0xC42166, kind: 3, x: 0f, y: 40f), Rec(0xBF2BC3) }, 10100, 0f, 0f, 0f);
        string json = log.Json(10, 7);
        check(json.Contains("\"dropped\":7") && json.Contains("\"in_car\":2") && json.Contains("\"ambient\":1"), "counts total each path and the envelope carries dropped");
        check(json.Contains("\"path\":\"in_car\",\"kind\":4,\"model\":419,\"pos\":[300,0,0],\"distance\":300"), "an event prints its path, kind, model, position and distance from the player");
        check(json.Contains("\"distance\":40") && json.Contains("\"ageMs\":100") && json.Contains("\"ptr\":\"0xADA3AEA40\""), "distance, age and the result pointer are printed");
        check(log.Count == 0, "reading the log drains it");

        // totals outlive the drain: they are for the whole run
        log.Add(new[] { Rec(0x1DAE04A) }, 10100, 0f, 0f, 0f);
        json = log.Json(10, 0);
        check(json.Contains("\"in_car\":2") && json.Contains("\"scenario\":1"), "per-path totals keep counting after a drain");

        // paging: oldest first, only what was asked for is removed
        log.Add(new[] { Rec(0xBF2BC3, model: 1), Rec(0xBF2BC3, model: 2), Rec(0xBF2BC3, model: 3) }, 10100, 0f, 0f, 0f);
        string page = log.Json(2, 0);
        check(page.Contains("\"model\":1") && page.Contains("\"model\":2") && !page.Contains("\"model\":3") && log.Count == 1, "max takes the oldest and leaves the rest");

        // no position: NaN prints null, not a number
        log.Clear();
        log.Add(new[] { Rec(0xC42166, x: float.NaN, y: float.NaN, z: float.NaN) }, 10100, 0f, 0f, 0f);
        json = log.Json(5, 0);
        check(json.Contains("\"pos\":null") && json.Contains("\"distance\":null"), "an unread position prints null");

        // capacity
        log.Clear();
        var many = new List<SpawnRecord>();
        for (int i = 0; i < SpawnLog.Capacity + 40; i++) many.Add(Rec(0xBF2BC3, model: (uint)i));
        log.Add(many, 10100, 0f, 0f, 0f);
        check(log.Count == SpawnLog.Capacity, "the log keeps the newest 256");
        string all = log.Json(1, 0);
        check(all.Contains("\"model\":40,"), "the oldest 40 were dropped, the 41st is first");

        // a record stamped after the clock is age 0
        log.Clear();
        log.Add(new[] { Rec(0xBF2BC3, timeMs: 20000) }, 10100, 0f, 0f, 0f);
        check(log.Json(1, 0).Contains("\"ageMs\":0"), "a stamp after the clock counts as age 0");
    }
}
