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
              && Marshal.OffsetOf<SpawnRecord>("Flags").ToInt32() == 36 && Marshal.OffsetOf<SpawnRecord>("TimeMs").ToInt32() == 40, "its fields sit where the C++ struct puts them");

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

        // phase C: a refused spawn is flagged, and only a refused one prints blocked
        log.Clear();
        log.Add(new[] { Rec(0xC42166), new SpawnRecord { ResultPtr = 0, CallerRva = 0xC42166, X = 5f, Flags = 1, TimeMs = 10000 } }, 10100, 0f, 0f, 0f);
        json = log.Json(5, 0);
        int blockedAt = json.IndexOf("\"blocked\":true", StringComparison.Ordinal);
        check(blockedAt > 0 && json.IndexOf("\"blocked\":true", blockedAt + 1, StringComparison.Ordinal) < 0, "only the flagged event prints blocked");
        check(json.IndexOf("\"blocked\"", StringComparison.Ordinal) > json.IndexOf("\"ageMs\"", StringComparison.Ordinal), "blocked comes after the event's other fields, so the first event has none");
        check(new SpawnRecord { Flags = 1 | (3u << 8) }.Slot == 3 && new SpawnRecord { Flags = 1 }.Slot == 0 && new SpawnRecord { Flags = 1 | (15u << 8) | (7u << 12) }.Slot == 15, "the refusing slot is flags bits 8 to 11");
        log.Clear();
        log.Add(new[] { new SpawnRecord { CallerRva = 0xC42166, X = 5f, Flags = 1 | (3u << 8), TimeMs = 10000 }, new SpawnRecord { CallerRva = 0xC42166, X = 6f, Flags = 1, TimeMs = 10000 } }, 10100, 0f, 0f, 0f);
        json = log.Json(5, 0);
        check(json.Contains("\"blocked\":true,\"slot\":3") && json.Contains("\"blocked\":true}"), "a refused event names its box slot; slot 0 (the dev probe) prints none");

        // the request: radius 0..400, secs 1..1800 (default 300), mask 0..31 (default 14)
        check(SpawnBlockArgs.Clamp(150f, null, null).Radius == 150f && SpawnBlockArgs.Clamp(150f, null, null).Secs == 300 && SpawnBlockArgs.Clamp(150f, null, null).Mask == 14, "defaults: 300 s and the mask without in_car");
        check(SpawnBlockArgs.Clamp(9999f, 5, 31).Radius == 400f && SpawnBlockArgs.Clamp(-5f, 5, 31).Radius == 0f, "radius is clamped to 0..400");
        check(SpawnBlockArgs.Clamp(10f, 99999, 31).Secs == 1800 && SpawnBlockArgs.Clamp(10f, 0, 31).Secs == 1 && SpawnBlockArgs.Clamp(10f, -4, 31).Secs == 1, "secs are clamped to 1..1800");
        check(SpawnBlockArgs.Clamp(10f, 5, 999).Mask == 31 && SpawnBlockArgs.Clamp(10f, 5, -1).Mask == 0 && SpawnBlockArgs.Clamp(10f, 5, 0).Mask == 0, "mask is clamped to 0..31");
        check(SpawnBlockArgs.Clamp(float.NaN, 5, 31).Radius == 0f, "a NaN radius is off");
        check(SpawnBlockArgs.Json(false, 0f, 0, 0, 0) == "{\"on\":false,\"radius\":0,\"mask\":0,\"secs\":0,\"refused\":0}"
              && SpawnBlockArgs.Json(true, 150f, 14, 300, 7) == "{\"on\":true,\"radius\":150,\"mask\":14,\"secs\":300,\"refused\":7}", "the block state prints on, radius, mask, secs and the refused count");

        // P1-a: the caller breakdown: per return address, with count and path, top 20, totals kept across drains
        var byCaller = new SpawnLog();
        check(byCaller.Json(5, 0).Contains("\"callers\":[]"), "an empty log prints an empty caller breakdown");
        byCaller.Add(new[] { Rec(0xC42166), Rec(0x123456), Rec(0xC42166), Rec(0x1DAE04A) }, 10100, 0f, 0f, 0f);
        string cjson = byCaller.Json(5, 0);
        check(cjson.Contains("\"callers\":[{\"rva\":\"0xC42166\",\"path\":\"ambient\",\"count\":2}"),
            "the caller breakdown names the busiest return address first, with its path and count");
        check(cjson.Contains("{\"rva\":\"0x123456\",\"path\":\"other\",\"count\":1}") && cjson.Contains("{\"rva\":\"0x1DAE04A\",\"path\":\"scenario\",\"count\":1}"),
            "every caller address is listed; equal counts come in address order");
        check(cjson.IndexOf("0x123456", StringComparison.Ordinal) < cjson.IndexOf("0x1DAE04A", StringComparison.Ordinal),
            "callers with the same count are ordered by address");
        byCaller.Add(new[] { Rec(0xC42166) }, 10100, 0f, 0f, 0f);
        check(byCaller.Json(1, 0).Contains("\"rva\":\"0xC42166\",\"path\":\"ambient\",\"count\":3"),
            "caller totals keep counting after a drain");

        byCaller.Clear();
        var burst = new List<SpawnRecord>();
        for (int i = 0; i < 25; i++)
            for (int n = 0; n <= i; n++) burst.Add(Rec(0x100000UL + (ulong)i));
        byCaller.Add(burst, 10100, 0f, 0f, 0f);
        string top = byCaller.Json(1, 0);
        int start = top.IndexOf("\"callers\":[", StringComparison.Ordinal);
        int end = start < 0 ? -1 : top.IndexOf(']', start);
        string breakdown = start < 0 || end < 0 ? "" : top.Substring(start, end - start + 1);
        int listed = breakdown.Split(new[] { "{\"rva\":" }, StringSplitOptions.None).Length - 1;
        check(listed == 20, "the caller breakdown keeps the top 20 return addresses");
        check(breakdown.Contains("\"rva\":\"0x100018\"") && !breakdown.Contains("\"rva\":\"0x100000\""),
            "the top 20 are the busiest; the rest are dropped");
        check(breakdown.IndexOf("0x100018", StringComparison.Ordinal) < breakdown.IndexOf("0x100005", StringComparison.Ordinal),
            "the top 20 are ordered by count, highest first");
    }
}
