using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RDR2Coop.Net;

// Hook-backed hit sync: the damage hook's records become per-victim hits for the existing Hit message.
// The ledger decides what is a real hit (not the dying-ped stream, not damage with no ped behind it),
// hands each out once, and expires what nobody took. The log keeps what the dev bridge shows, named at pump time.
static class HookHitsTests
{
    const ulong Me = 0xA00UL, Lawman = 0xB00UL, Copy = 0xC00UL, Other = 0xD00UL;

    static DamageRecord Rec(ulong victim, ulong attacker, float finalDamage, uint weapon = 0x169F59F7u, ulong timeMs = 10000)
    {
        return new DamageRecord { Victim = victim, Attacker = attacker, Source = attacker, Weapon = weapon, InputDamage = finalDamage, FinalDamage = finalDamage, TimeMs = timeMs };
    }

    public static void Run(Action<bool, string> check)
    {
        var handles = new Dictionary<ulong, int> { { Me, 1 }, { Lawman, 2 }, { Copy, 3 }, { Other, 4 } };
        Func<int, bool> anyone = a => true;

        // what counts as a hit
        var ledger = new HookHitLedger();
        ledger.Add(new[] { Rec(Copy, Me, 17f) }, handles, 10000);
        var got = ledger.Take(3, anyone);
        check(got.Count == 1 && got[0].Victim == 3 && got[0].Attacker == 1 && got[0].Weapon == 0x169F59F7u && got[0].Damage == 17 && got[0].TimeMs == 10000, "a record becomes a hit with handles, weapon and rounded damage");
        check(ledger.Take(3, anyone).Count == 0 && ledger.Count == 0, "a hit is handed out once");

        ledger.Add(new[] { Rec(Copy, Me, 48.8f) }, handles, 10000);
        check(ledger.Take(3, anyone)[0].Damage == 49, "damage is rounded to the nearest whole number");
        ledger.Add(new[] { Rec(Copy, Me, 0.5f) }, handles, 10000);
        check(ledger.Take(3, anyone).Count == 1, "0.5 damage is the smallest hit");
        ledger.Add(new[] { Rec(Copy, Me, 0.49f), Rec(Copy, Me, 0f), Rec(Copy, Me, -3f), Rec(Copy, Me, float.NaN) }, handles, 10000);
        check(ledger.Take(3, anyone).Count == 0, "under 0.5, zero, negative and NaN damage are not hits");
        ledger.Add(new[] { Rec(Copy, Me, 5000f) }, handles, 10000);
        check(ledger.Take(3, anyone)[0].Damage == Hit.MaxDamage, "damage is clamped to the largest a gun does");
        ledger.Add(new[] { Rec(Copy, Me, 20f, 0xCDC174B0u) }, handles, 10000);
        check(ledger.Take(3, anyone).Count == 0, "the dying-ped stream (weapon 0xCDC174B0) is not a hit");
        ledger.Add(new[] { Rec(Copy, 0, 20f) }, handles, 10000);
        check(ledger.Take(3, anyone).Count == 0, "damage with no attacker ped is not a hit (fallback's business)");
        ledger.Add(new[] { Rec(Copy, 0xDEADUL, 20f) }, handles, 10000);
        check(ledger.Take(3, anyone).Count == 0, "an attacker that is not a known ped is not a hit");
        ledger.Add(new[] { Rec(0xDEADUL, Me, 20f) }, handles, 10000);
        check(ledger.Count == 0, "a victim that is not a known ped is not kept");
        ledger.Add(new[] { Rec(Copy, Me, 20f, timeMs: 8000) }, handles, 10000);
        check(ledger.Count == 0, "a record whose pointers are older than 1 s cannot be trusted");
        ledger.Add(new[] { Rec(Copy, Me, 20f) }, null, 10000);
        check(ledger.Count == 0, "no handle map means no hits, not a crash");
        ledger.Add(null, handles, 10000);
        check(ledger.Count == 0, "no records is fine");

        // who takes what
        ledger.Clear();
        ledger.Add(new[] { Rec(Copy, Me, 10f), Rec(Copy, Lawman, 11f), Rec(Lawman, Me, 12f), Rec(Copy, Me, 13f) }, handles, 10000);
        var mine = ledger.Take(3, a => a == 1);
        check(mine.Count == 2 && mine[0].Damage == 10 && mine[1].Damage == 13, "Take returns the victim's hits from the attacker the caller wants, oldest first");
        check(ledger.Count == 2, "hits the caller did not want stay, and so do other victims' hits");
        var rest = ledger.Take(3, a => a != 1);
        check(rest.Count == 1 && rest[0].Attacker == 2 && rest[0].Damage == 11, "a hit rejected earlier is still there for a caller that wants it");
        var skip = new HashSet<int> { 4 };
        ledger.Add(new[] { Rec(Lawman, Other, 7f), Rec(Lawman, Me, 8f) }, handles, 10000);
        var notSkipped = ledger.Take(2, a => a != 1 && !skip.Contains(a));
        check(notSkipped.Count == 0, "a predicate can refuse copies' hits (OwnedWorld.Skip) and the player's own");

        // expiry and limits
        ledger.Clear();
        ledger.Add(new[] { Rec(Copy, Me, 10f, timeMs: 9000), Rec(Copy, Me, 11f, timeMs: 9500) }, handles, 9900);
        ledger.Prune(10000);
        check(ledger.Count == 2, "a hit exactly 1 s old is kept");
        ledger.Prune(10001);
        check(ledger.Count == 1, "a hit older than 1 s expires");
        ledger.Prune(11501);
        check(ledger.Count == 0, "everything expires");
        ledger.Add(new[] { Rec(Copy, Me, 10f, timeMs: 12000) }, handles, 12000);
        ledger.Prune(10000);
        check(ledger.Count == 1, "a hit stamped after the clock is not expired");

        ledger.Clear();
        var burst = new List<DamageRecord>();
        for (int i = 0; i < 70; i++) burst.Add(Rec(Copy, Me, i + 1));
        ledger.Add(burst, handles, 10000);
        var kept = ledger.Take(3, anyone);
        check(kept.Count == 64 && kept[0].Damage == 7 && kept[63].Damage == 70, "one victim keeps its newest 64 hits");
        ledger.Clear();
        var wide = new List<DamageRecord>();
        var crowd = new Dictionary<ulong, int> { { Me, 1 } };
        for (int v = 0; v < 6; v++) crowd[0x1000UL + (ulong)v] = 100 + v;
        for (int i = 0; i < 300; i++) wide.Add(Rec(0x1000UL + (ulong)(i % 6), Me, 1f));
        ledger.Add(wide, crowd, 10000);
        check(ledger.Count == 256, "the ledger holds at most 256 hits");

        ledger.Clear();
        ledger.Add(new[] { Rec(Copy, Me, 10f), Rec(Lawman, Me, 11f) }, handles, 10000);
        ledger.Forget(3);
        check(ledger.Take(3, anyone).Count == 0 && ledger.Take(2, anyone).Count == 1, "Forget drops one victim's hits and nobody else's");
        ledger.Add(new[] { Rec(Copy, Me, 10f) }, handles, 10000);
        ledger.Clear();
        check(ledger.Count == 0, "Clear empties the ledger");

        // one tick's packets for one victim
        var many = new List<HookHit>();
        for (int i = 1; i <= 12; i++) many.Add(new HookHit { Victim = 3, Attacker = 1, Weapon = (uint)i, Damage = (short)(i * 10), TimeMs = 10000 });
        var capped = HookHitLedger.Cap(many, 8);
        check(capped.Count == 8, "a burst is capped at 8 hits per tick");
        check(capped.Take(7).Select(h => (int)h.Damage).SequenceEqual(new[] { 10, 20, 30, 40, 50, 60, 70 }), "the first hits of a capped burst stay as they were");
        check(capped[7].Damage == 8 * 10 + 9 * 10 + 10 * 10 + 11 * 10 + 12 * 10 && capped[7].Weapon == 12u, "the rest is summed into the last hit, with the last one's weapon");
        var huge = new List<HookHit>();
        for (int i = 0; i < 4; i++) huge.Add(new HookHit { Victim = 3, Attacker = 1, Weapon = 1, Damage = 900, TimeMs = 10000 });
        check(HookHitLedger.Cap(huge, 2)[1].Damage == Hit.MaxDamage, "a summed hit never goes over the largest a gun does");
        var few = new List<HookHit> { many[0], many[1] };
        check(HookHitLedger.Cap(few, 8).Count == 2 && HookHitLedger.Cap(new List<HookHit>(), 8).Count == 0, "a short burst is left alone");

        // live flag: false until a pump says otherwise, and the shared instance exists
        check(!new HookHitLedger().Live, "the ledger is not live until the loader answers");
        check(HookHitLedger.Shared != null && ReferenceEquals(HookHitLedger.Shared, HookHitLedger.Shared), "one shared ledger");

        // dev log: names handles when pumped, not when polled
        var log = new DamageLog();
        var hit = Rec(Copy, Me, 17f);
        var noAttacker = Rec(Me, 0, 0.115f, 0xCDC174B0u, 9950);
        log.Add(new[] { hit, noAttacker }, handles, 10000);
        check(log.Count == 2, "the log keeps every record, the dying stream too");
        string expected = DamageEvents.Json(new[] { hit, noAttacker }, handles, 10000, 3);
        check(log.Json(64, 3) == expected, "the log's json is today's json, resolved at pump time");
        check(log.Count == 0, "reading the log removes what it returned");
        log.Add(new[] { hit }, handles, 10000);
        check(log.Json(64, 0).Contains("\"victim\":3,\"attacker\":1") && log.Json(64, 0).Contains("\"events\":[]"), "a later poll gets the handles named at pump time, and an empty log is an empty list");
        log.Add(new[] { Rec(Copy, Me, 1f), Rec(Copy, Me, 2f), Rec(Copy, Me, 3f) }, handles, 10000);
        string first = log.Json(2, 0);
        check(first.Contains("\"finalDamage\":1") && first.Contains("\"finalDamage\":2") && !first.Contains("\"finalDamage\":3") && log.Count == 1, "max limits what a poll takes, oldest first");
        var bigLog = new DamageLog();
        var recs = new List<DamageRecord>();
        for (int i = 0; i < 300; i++) recs.Add(Rec(Copy, Me, 1f));
        bigLog.Add(recs, handles, 10000);
        check(bigLog.Count == DamageLog.Capacity, "the log keeps the last 256 records");

        // pump (script tick) and poll (bridge thread) at once: nothing lost, no crash
        var shared = new DamageLog();
        int polled = 0;
        bool failed = false;
        var writer = new Thread(() =>
        {
            try { for (int i = 0; i < 200; i++) shared.Add(new[] { Rec(Copy, Me, 1f) }, handles, 10000); }
            catch { failed = true; }
        });
        var reader = new Thread(() =>
        {
            try
            {
                for (int i = 0; i < 400; i++)
                {
                    string j = shared.Json(8, 0);
                    int at = 0, n = 0;
                    while ((at = j.IndexOf("\"victim\":", at, StringComparison.Ordinal)) >= 0) { n++; at++; }
                    polled += n;
                }
            }
            catch { failed = true; }
        });
        writer.Start(); reader.Start(); writer.Join(); reader.Join();
        check(!failed && polled + shared.Count == 200, "pumping and polling at once loses nothing and never throws");
    }
}
