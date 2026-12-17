// The copy AI's fights (plan slice P3-a): frames a copy sits more than 0.5 m from the position we set,
// per minute, worst five peds. Pure, so the tests run without the game; MirrorWorld feeds it every frame.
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
        public double PerMinute;
    }

    public sealed class CopyFights
    {
        public const float FightDistance = 0.5f;
        public const int WorstCount = 5;

        sealed class Record
        {
            public Vec3 Baseline;
            public int Fights;
            public long FirstSeenMs, LastSeenMs;
            public bool HasBaseline, HasSeen;
        }

        readonly Dictionary<ushort, Record> _records = new Dictionary<ushort, Record>();

        public void Set(ushort id, Vec3 target)
        {
            if (!_records.TryGetValue(id, out var r)) _records[id] = r = new Record();
            r.Baseline = target;
            r.HasBaseline = true;
        }

        public void Observe(ushort id, Vec3 pos, long nowMs, bool correctedByUs)
        {
            if (!_records.TryGetValue(id, out var r) || !r.HasBaseline) return;
            if (correctedByUs) return;
            if (!r.HasSeen) { r.HasSeen = true; r.FirstSeenMs = nowMs; }
            r.LastSeenMs = nowMs;
            if (Vec3.Distance(pos, r.Baseline) > FightDistance) r.Fights++;
        }

        public void Forget(ushort id) { _records.Remove(id); }

        public int FightCount(ushort id)
        {
            return _records.TryGetValue(id, out var r) ? r.Fights : 0;
        }

        public double PerMinute(ushort id, long nowMs)
        {
            if (!_records.TryGetValue(id, out var r) || r.Fights == 0) return 0;
            long elapsed = nowMs - r.FirstSeenMs;
            if (elapsed <= 0) return 0;
            return r.Fights * 60000.0 / elapsed;
        }

        public List<CopyFightRow> Worst(long nowMs, int max = WorstCount)
        {
            var rows = new List<CopyFightRow>();
            foreach (var kv in _records)
            {
                if (kv.Value.Fights <= 0) continue;
                rows.Add(new CopyFightRow { Id = kv.Key, Fights = kv.Value.Fights, PerMinute = PerMinute(kv.Key, nowMs) });
            }
            rows.Sort((a, b) =>
            {
                int c = b.PerMinute.CompareTo(a.PerMinute);
                return c != 0 ? c : a.Id.CompareTo(b.Id);
            });
            if (max < 0) max = 0;
            if (rows.Count > max) rows.RemoveRange(max, rows.Count - max);
            return rows;
        }

        public string Json(long nowMs)
        {
            int total = 0;
            foreach (var kv in _records) total += kv.Value.Fights;
            var worst = Worst(nowMs, WorstCount);
            var sb = new StringBuilder();
            sb.Append("{\"n\":").Append(_records.Count).Append(",\"fights\":").Append(total).Append(",\"worst\":[");
            for (int i = 0; i < worst.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("{\"id\":").Append(worst[i].Id)
                  .Append(",\"fights\":").Append(worst[i].Fights)
                  .Append(",\"perMin\":").Append(worst[i].PerMinute.ToString("0.0", CultureInfo.InvariantCulture))
                  .Append('}');
            }
            return sb.Append("]}").ToString();
        }

        public void Reset() { _records.Clear(); }
    }
}
