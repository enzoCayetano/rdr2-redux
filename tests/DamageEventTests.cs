using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using RDR2Coop.Net;

// The damage events the loader's hook queues (host/hooks.h DamageEvent), as the dev bridge shows them:
// the record layout has to match the C++ struct byte for byte, an entity pointer becomes a script handle
// only while it is fresh, and the JSON says which pointers it could not name.
static class DamageEventTests
{
    public static void Run(Action<bool, string> check)
    {
        check(DamageEvents.RecordSize == 56 && Marshal.SizeOf(typeof(DamageRecord)) == 56, "damage record is 56 bytes like the loader's struct");
        check((int)Marshal.OffsetOf(typeof(DamageRecord), "Victim") == 0 && (int)Marshal.OffsetOf(typeof(DamageRecord), "Attacker") == 8
              && (int)Marshal.OffsetOf(typeof(DamageRecord), "Source") == 16 && (int)Marshal.OffsetOf(typeof(DamageRecord), "Weapon") == 24
              && (int)Marshal.OffsetOf(typeof(DamageRecord), "Hash2") == 28 && (int)Marshal.OffsetOf(typeof(DamageRecord), "InputDamage") == 32
              && (int)Marshal.OffsetOf(typeof(DamageRecord), "FinalDamage") == 36 && (int)Marshal.OffsetOf(typeof(DamageRecord), "Flag9") == 40
              && (int)Marshal.OffsetOf(typeof(DamageRecord), "TimeMs") == 48, "damage record fields sit where the loader writes them");

        var handles = new Dictionary<ulong, int> { { 0xADB8A6240UL, 69634 }, { 0xADB8BA0C0UL, 346886 } };
        check(DamageEvents.Resolve(0xADB8A6240UL, handles, 10000, 10000) == 69634, "a known pointer becomes its handle");
        check(DamageEvents.Resolve(0xADB8A6240UL, handles, 10000, 9000) == 69634, "a pointer exactly 1 s old still resolves");
        check(DamageEvents.Resolve(0xADB8A6240UL, handles, 10000, 8999) == 0, "a pointer older than 1 s may be a reused slot: no handle");
        check(DamageEvents.Resolve(0xADB8A6240UL, handles, 10000, 12000) == 69634, "an event stamped after the mapping clock counts as fresh");
        check(DamageEvents.Resolve(0xDEADBEEFUL, handles, 10000, 10000) == 0, "an unknown pointer has no handle");
        check(DamageEvents.Resolve(0, handles, 10000, 10000) == 0, "a null pointer has no handle");
        check(DamageEvents.Resolve(0xADB8A6240UL, null, 10000, 10000) == 0, "no map means no handle, not a crash");

        var hit = new DamageRecord
        {
            Victim = 0xADB8BA0C0UL, Attacker = 0xADB8A6240UL, Source = 0xADB8A6240UL, Weapon = 0x169F59F7u, Hash2 = 0xC50B6FE0u,
            InputDamage = 30f, FinalDamage = 100f, Flag9 = 1, TimeMs = 9900
        };
        var noAttacker = new DamageRecord { Victim = 0xADB8A6240UL, Attacker = 0, Source = 0xAF7F301A0UL, Weapon = 0xCDC174B0u, InputDamage = 0.115f, TimeMs = 9950 };
        string json = DamageEvents.Json(new[] { hit, noAttacker }, handles, 10000, 3);
        check(json.StartsWith("{\"ok\":true,\"hook\":\"on\",\"dropped\":3,\"events\":["), "json opens with the hook state and the drop count");
        check(json.Contains("\"victim\":346886,\"attacker\":69634"), "json names victim and attacker by script handle");
        check(json.Contains("\"weapon\":\"0x169F59F7\"") && json.Contains("\"hash2\":\"0xC50B6FE0\""), "json shows weapon and second hash as hex");
        check(json.Contains("\"inputDamage\":30") && json.Contains("\"finalDamage\":100") && json.Contains("\"inputDamage\":0.115"), "json carries both damages with a dot decimal");
        check(json.Contains("\"ageMs\":100") && json.Contains("\"ageMs\":50"), "json says how old each event is");
        check(json.Contains("\"attacker\":0") && json.Contains("\"attackerPtr\":\"0x0\"") && json.Contains("\"sourcePtr\":\"0xAF7F301A0\""), "an event with no attacker shows 0 and keeps the raw pointers");
        check(DamageEvents.Json(new DamageRecord[0], handles, 10000, 0) == "{\"ok\":true,\"hook\":\"on\",\"dropped\":0,\"events\":[]}", "an empty drain is an empty list");
        check(DamageEvents.Off() == "{\"ok\":true,\"hook\":\"off\"}", "a loader without the hook answers off");
    }
}
