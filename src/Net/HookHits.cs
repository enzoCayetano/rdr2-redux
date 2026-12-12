// The damage hook's records as hits for the existing Hit message: the ledger decides what is a real hit
// (not the dying-ped stream, not damage with no ped behind it), hands each out once and expires the rest;
// the log keeps what the dev bridge shows, named at pump time because a pointer is stale a second later.
using System;
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public struct HookHit
    {
        public int Victim, Attacker;
        public uint Weapon;
        public short Damage;
        public ulong TimeMs;
    }

    // Script thread only, no locking.
    public sealed class HookHitLedger
    {
        public static readonly HookHitLedger Shared = new HookHitLedger();

        public const ulong ExpireMs = 1000;
        public const int PerVictimMax = 64, TotalMax = 256;
        public const uint DyingWeapon = 0xCDC174B0u;
        public const float MinDamage = 0.5f;

        readonly List<HookHit> _hits = new List<HookHit>();

        // Set by DamageHook.Pump once the loader answers.
        public volatile bool Live;

        public int Count => _hits.Count;

        public void Add(IList<DamageRecord> records, IDictionary<ulong, int> handles, ulong nowMs)
        {
            if (records == null || handles == null) return;
            for (int i = 0; i < records.Count; i++)
            {
                DamageRecord rec = records[i];
                int victim = DamageEvents.Resolve(rec.Victim, handles, nowMs, rec.TimeMs);
                if (victim == 0) continue;
                int attacker = DamageEvents.Resolve(rec.Attacker, handles, nowMs, rec.TimeMs);
                if (attacker == 0 || rec.Weapon == DyingWeapon) continue;
                if (!(rec.FinalDamage >= MinDamage)) continue;   // NaN and negatives fail this

                _hits.Add(new HookHit
                {
                    Victim = victim,
                    Attacker = attacker,
                    Weapon = rec.Weapon,
                    Damage = Damage(rec.FinalDamage),
                    TimeMs = rec.TimeMs,
                });
                Trim(victim);
            }
        }

        static short Damage(float finalDamage)
        {
            if (finalDamage >= Hit.MaxDamage) return Hit.MaxDamage;
            double rounded = Math.Round((double)finalDamage, MidpointRounding.AwayFromZero);
            if (rounded < 1) return 1;
            return rounded > Hit.MaxDamage ? (short)Hit.MaxDamage : (short)rounded;
        }

        void Trim(int victim)
        {
            int first = -1, seen = 0;
            for (int i = 0; i < _hits.Count; i++)
            {
                if (_hits[i].Victim != victim) continue;
                if (first < 0) first = i;
                seen++;
            }
            if (seen > PerVictimMax) _hits.RemoveAt(first);
            while (_hits.Count > TotalMax) _hits.RemoveAt(0);
        }

        // Oldest first, removing only what the caller takes.
        public List<HookHit> Take(int victim, Func<int, bool> attackerOk)
        {
            var taken = new List<HookHit>();
            for (int i = 0; i < _hits.Count; )
            {
                HookHit h = _hits[i];
                if (h.Victim == victim && (attackerOk == null || attackerOk(h.Attacker)))
                {
                    taken.Add(h);
                    _hits.RemoveAt(i);
                    continue;
                }
                i++;
            }
            return taken;
        }

        public void Prune(ulong nowMs)
        {
            for (int i = 0; i < _hits.Count; )
            {
                // A stamp after the clock counts as age 0, as Resolve treats it.
                ulong age = _hits[i].TimeMs > nowMs ? 0 : nowMs - _hits[i].TimeMs;
                if (age > ExpireMs) _hits.RemoveAt(i); else i++;
            }
        }

        public void Forget(int victim)
        {
            for (int i = 0; i < _hits.Count; )
            {
                if (_hits[i].Victim == victim) _hits.RemoveAt(i); else i++;
            }
        }

        public void Clear() => _hits.Clear();

        // One tick's burst: the tail is summed into one hit so the packets stay small.
        public static List<HookHit> Cap(List<HookHit> hits, int max = 8)
        {
            if (max < 1) max = 1;
            var capped = new List<HookHit>(hits);
            if (capped.Count <= max) return capped;

            HookHit last = capped[capped.Count - 1];
            int sum = 0;
            for (int i = max - 1; i < capped.Count; i++) sum += capped[i].Damage;
            capped.RemoveRange(max - 1, capped.Count - (max - 1));
            last.Damage = sum > Hit.MaxDamage ? (short)Hit.MaxDamage : (short)sum;
            capped.Add(last);
            return capped;
        }
    }

    // Pumped and polled from two threads: script tick adds, dev bridge thread takes.
    public sealed class DamageLog
    {
        public const int Capacity = 256;

        struct Entry
        {
            public DamageRecord Record;
            public int Victim, Attacker;
            public ulong AgeMs;
        }

        readonly object _gate = new object();
        readonly List<Entry> _entries = new List<Entry>();

        public int Count
        {
            get { lock (_gate) return _entries.Count; }
        }

        public void Add(IList<DamageRecord> records, IDictionary<ulong, int> handles, ulong nowMs)
        {
            if (records == null) return;
            lock (_gate)
            {
                for (int i = 0; i < records.Count; i++)
                {
                    DamageRecord rec = records[i];
                    _entries.Add(new Entry
                    {
                        Record = rec,
                        Victim = DamageEvents.Resolve(rec.Victim, handles, nowMs, rec.TimeMs),
                        Attacker = DamageEvents.Resolve(rec.Attacker, handles, nowMs, rec.TimeMs),
                        AgeMs = rec.TimeMs > nowMs ? 0 : nowMs - rec.TimeMs,
                    });
                }
                int over = _entries.Count - Capacity;
                if (over > 0) _entries.RemoveRange(0, over);
            }
        }

        public void Clear()
        {
            lock (_gate) _entries.Clear();
        }

        // Removes and returns up to max oldest entries, as DamageEvents.Json prints them.
        public string Json(int max, ulong dropped)
        {
            lock (_gate)
            {
                int take = max < 0 ? 0 : (max > _entries.Count ? _entries.Count : max);
                var sb = DamageEvents.JsonStart(dropped);
                for (int i = 0; i < take; i++)
                {
                    Entry e = _entries[i];
                    if (i > 0) sb.Append(',');
                    DamageEvents.JsonEvent(sb, e.Record, e.Victim, e.Attacker, e.AgeMs);
                }
                _entries.RemoveRange(0, take);
                return DamageEvents.JsonEnd(sb);
            }
        }
    }
}
