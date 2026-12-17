// The copy AI's fights (plan slice P3-a): frames a copy sits more than 0.5 m from the position we set,
// far frames past 2 m, snaps when our steering corrects it, per minute, worst five peds by far rate.
// Pure, so the tests run without the game; MirrorWorld feeds it every frame.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RDR2Coop.Net
{
    public struct CopyFightRow
    {
        public ushort Id;
        public int Fights;
        public int Away;
        public int Still;
        public double PerMinute;
        public double AwayPerMinute;
        public int Far;
        public int Snaps;
        public double FarPerMinute;
        public double SnapPerMinute;
    }

    public sealed class CopyFights
    {
        public const float FightDistance = 0.5f;
        public const float FarDistance = 2.0f;
        public const float AwayStep = 0.05f;
        public const long StillMs = 1000;
        public const int WorstCount = 5;

        sealed class Record
        {
            public Vec3 Baseline;
            public int Fights, Away, Still;
            public int Far, Snaps;
            public long FirstSeenMs, LastSeenMs, StillStartMs;
            public float PrevDistance;
            public bool HasBaseline, HasSeen, HasPrevDistance, HasStillStart;
        }

        readonly Dictionary<ushort, Record> _records = new Dictionary<ushort, Record>();

        public void Set(ushort id, Vec3 target)
        {
            if (!_records.TryGetValue(id, out var r)) _records[id] = r = new Record();
            r.Baseline = target;
            r.HasBaseline = true;
            r.HasPrevDistance = false;
            r.HasStillStart = false;
        }

        public void Observe(ushort id, Vec3 pos, long nowMs, bool correctedByUs, bool snappedBySteer = false)
        {
            if (!_records.TryGetValue(id, out var r) || !r.HasBaseline) return;
            if (!r.HasStillStart) { r.HasStillStart = true; r.StillStartMs = nowMs; }
            if (!r.HasSeen) { r.HasSeen = true; r.FirstSeenMs = nowMs; }
            if (correctedByUs) { if (snappedBySteer) r.Snaps++; r.HasPrevDistance = false; return; }
            r.LastSeenMs = nowMs;
            float distance = Vec3.Distance(pos, r.Baseline);
            if (distance > FightDistance)
            {
                r.Fights++;
                if (r.HasPrevDistance && distance - r.PrevDistance > AwayStep) r.Away++;
                if (nowMs - r.StillStartMs >= StillMs) r.Still++;
                if (distance > FarDistance) r.Far++;
            }
            r.PrevDistance = distance;
            r.HasPrevDistance = true;
        }

        public void Forget(ushort id) { _records.Remove(id); }

        public int FightCount(ushort id)
        {
            return _records.TryGetValue(id, out var r) ? r.Fights : 0;
        }

        public int AwayCount(ushort id)
        {
            return _records.TryGetValue(id, out var r) ? r.Away : 0;
        }

        public int StillCount(ushort id)
        {
            return _records.TryGetValue(id, out var r) ? r.Still : 0;
        }

        public int FarCount(ushort id)
        {
            return _records.TryGetValue(id, out var r) ? r.Far : 0;
        }

        public int SnapCount(ushort id)
        {
            return _records.TryGetValue(id, out var r) ? r.Snaps : 0;
        }

        static double PerMinuteOf(int count, long firstSeenMs, long nowMs)
        {
            if (count == 0) return 0;
            long elapsed = nowMs - firstSeenMs;
            if (elapsed <= 0) return 0;
            return count * 60000.0 / elapsed;
        }

        public double PerMinute(ushort id, long nowMs)
        {
            if (!_records.TryGetValue(id, out var r)) return 0;
            return PerMinuteOf(r.Fights, r.FirstSeenMs, nowMs);
        }

        public double AwayPerMinute(ushort id, long nowMs)
        {
            if (!_records.TryGetValue(id, out var r)) return 0;
            return PerMinuteOf(r.Away, r.FirstSeenMs, nowMs);
        }

        public double FarPerMinute(ushort id, long nowMs)
        {
            if (!_records.TryGetValue(id, out var r)) return 0;
            return PerMinuteOf(r.Far, r.FirstSeenMs, nowMs);
        }

        public double SnapPerMinute(ushort id, long nowMs)
        {
            if (!_records.TryGetValue(id, out var r)) return 0;
            return PerMinuteOf(r.Snaps, r.FirstSeenMs, nowMs);
        }

        public List<CopyFightRow> Worst(long nowMs, int max = WorstCount)
        {
            var rows = new List<CopyFightRow>();
            foreach (var kv in _records)
            {
                if (kv.Value.Fights <= 0 && kv.Value.Snaps <= 0) continue;
                var r = kv.Value;
                rows.Add(new CopyFightRow
                {
                    Id = kv.Key,
                    Fights = r.Fights,
                    Away = r.Away,
                    Still = r.Still,
                    PerMinute = PerMinuteOf(r.Fights, r.FirstSeenMs, nowMs),
                    AwayPerMinute = PerMinuteOf(r.Away, r.FirstSeenMs, nowMs),
                    Far = r.Far,
                    Snaps = r.Snaps,
                    FarPerMinute = PerMinuteOf(r.Far, r.FirstSeenMs, nowMs),
                    SnapPerMinute = PerMinuteOf(r.Snaps, r.FirstSeenMs, nowMs)
                });
            }
            rows.Sort((a, b) =>
            {
                int c = b.FarPerMinute.CompareTo(a.FarPerMinute);
                if (c == 0) c = b.SnapPerMinute.CompareTo(a.SnapPerMinute);
                if (c == 0) c = b.PerMinute.CompareTo(a.PerMinute);
                return c != 0 ? c : a.Id.CompareTo(b.Id);
            });
            if (max < 0) max = 0;
            if (rows.Count > max) rows.RemoveRange(max, rows.Count - max);
            return rows;
        }

        public string Json(long nowMs)
        {
            int fights = 0, away = 0, still = 0, far = 0, snaps = 0;
            foreach (var kv in _records)
            {
                fights += kv.Value.Fights;
                away += kv.Value.Away;
                still += kv.Value.Still;
                far += kv.Value.Far;
                snaps += kv.Value.Snaps;
            }
            var worst = Worst(nowMs, WorstCount);
            var sb = new StringBuilder();
            sb.Append("{\"n\":").Append(_records.Count)
              .Append(",\"fights\":").Append(fights)
              .Append(",\"away\":").Append(away)
              .Append(",\"still\":").Append(still)
              .Append(",\"far\":").Append(far)
              .Append(",\"snaps\":").Append(snaps)
              .Append(",\"worst\":[");
            for (int i = 0; i < worst.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("{\"id\":").Append(worst[i].Id)
                  .Append(",\"fights\":").Append(worst[i].Fights)
                  .Append(",\"away\":").Append(worst[i].Away)
                  .Append(",\"still\":").Append(worst[i].Still)
                  .Append(",\"far\":").Append(worst[i].Far)
                  .Append(",\"snaps\":").Append(worst[i].Snaps)
                  .Append(",\"perMin\":").Append(worst[i].PerMinute.ToString("0.0", CultureInfo.InvariantCulture))
                  .Append('}');
            }
            return sb.Append("]}").ToString();
        }

        public void Reset() { _records.Clear(); }
    }
}
