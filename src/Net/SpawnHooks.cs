// The loader's spawn-event queue (host/hooks.h SpawnQueue): one record per ped the game's own population makes. The
// record is the C++ struct byte for byte, the caller's return address names the spawn path, and the log keeps what
// the dev bridge shows plus per-path totals for the whole run.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace RDR2Coop.Net
{
    [StructLayout(LayoutKind.Sequential)]
    public struct SpawnRecord
    {
        public ulong ResultPtr, CallerRva;
        public float X, Y, Z;
        public uint Kind, Model;
        public uint Flags;   // bit 0: the loader refused this spawn; bits 8 to 11: the box that refused it (0 the dev probe, 1 to 8 Bubbles)
        public ulong TimeMs;

        public int Slot => (int)((Flags >> 8) & 15);
    }

    public static class SpawnPaths
    {
        /// <summary>The path a factory call came from, by the return address the loader recorded (game build 1.0.1491.50).</summary>
        public static string Name(ulong callerRva)
        {
            switch (callerRva)
            {
                case 0xBF2BC3: return "in_car";      // CPedPopulation - In Car: the occupants of a vehicle spawned far out
                case 0xC42166: return "ambient";     // CPedPopulation::AddAmbientPedToPopulation
                case 0xC16F28: return "scheduled";   // CPedPopulation::SpawnScheduledAmbientPed
                case 0x1DAE04A:
                case 0x1DADF79: return "scenario";   // scenario people
                default: return "other";
            }
        }
    }

    // Pumped and polled from two threads: the script tick adds, the dev bridge thread takes.
    public sealed class SpawnLog
    {
        public const int RecordSize = 48;
        public const int Capacity = 256;

        struct Entry
        {
            public SpawnRecord Record;
            public double Distance;   // from the player at pump time; NaN when the position was not read
            public ulong AgeMs;
        }

        readonly object _gate = new object();
        readonly List<Entry> _entries = new List<Entry>();
        readonly SortedDictionary<string, long> _counts = new SortedDictionary<string, long>(StringComparer.Ordinal);
        readonly Dictionary<ulong, long> _callers = new Dictionary<ulong, long>();

        public int Count
        {
            get { lock (_gate) return _entries.Count; }
        }

        public void Add(IList<SpawnRecord> records, ulong nowMs, float playerX, float playerY, float playerZ)
        {
            if (records == null) return;
            lock (_gate)
            {
                for (int i = 0; i < records.Count; i++)
                {
                    SpawnRecord r = records[i];
                    string path = SpawnPaths.Name(r.CallerRva);
                    _counts.TryGetValue(path, out long n);
                    _counts[path] = n + 1;
                    _callers.TryGetValue(r.CallerRva, out long c);
                    _callers[r.CallerRva] = c + 1;
                    double dx = r.X - playerX, dy = r.Y - playerY, dz = r.Z - playerZ;
                    _entries.Add(new Entry
                    {
                        Record = r,
                        Distance = Math.Sqrt(dx * dx + dy * dy + dz * dz),
                        AgeMs = r.TimeMs > nowMs ? 0 : nowMs - r.TimeMs,
                    });
                }
                int over = _entries.Count - Capacity;
                if (over > 0) _entries.RemoveRange(0, over);
            }
        }

        public void Clear()
        {
            lock (_gate) { _entries.Clear(); _counts.Clear(); _callers.Clear(); }
        }

        // Removes and returns up to max oldest entries. The totals are for the whole run and are not drained.
        public string Json(int max, ulong dropped, string blockJson = null, string boxesJson = null)
        {
            lock (_gate)
            {
                int take = max < 0 ? 0 : (max > _entries.Count ? _entries.Count : max);
                var sb = new StringBuilder(256)
                    .Append("{\"ok\":true,\"hook\":\"on\",\"dropped\":").Append(dropped.ToString(CultureInfo.InvariantCulture))
                    .Append(",\"counts\":{");
                bool first = true;
                foreach (var kv in _counts)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append('"').Append(kv.Key).Append("\":").Append(kv.Value.ToString(CultureInfo.InvariantCulture));
                }
                sb.Append("},\"callers\":[");
                var callers = new List<KeyValuePair<ulong, long>>(_callers);
                callers.Sort((a, b) =>
                {
                    int byCount = b.Value.CompareTo(a.Value);
                    return byCount != 0 ? byCount : a.Key.CompareTo(b.Key);
                });
                int callerTake = callers.Count > 20 ? 20 : callers.Count;
                for (int i = 0; i < callerTake; i++)
                {
                    if (i > 0) sb.Append(',');
                    ulong rva = callers[i].Key;
                    sb.Append("{\"rva\":\"0x").Append(rva.ToString("X", CultureInfo.InvariantCulture))
                      .Append("\",\"path\":\"").Append(SpawnPaths.Name(rva))
                      .Append("\",\"count\":").Append(callers[i].Value.ToString(CultureInfo.InvariantCulture)).Append('}');
                }
                sb.Append(']');
                if (blockJson != null) sb.Append(",\"block\":").Append(blockJson);
                if (boxesJson != null) sb.Append(",\"boxes\":").Append(boxesJson);
                sb.Append(",\"events\":[");
                for (int i = 0; i < take; i++)
                {
                    Entry e = _entries[i];
                    if (i > 0) sb.Append(',');
                    SpawnRecord r = e.Record;
                    bool placed = !(float.IsNaN(r.X) || float.IsNaN(r.Y) || float.IsNaN(r.Z));
                    sb.Append("{\"path\":\"").Append(SpawnPaths.Name(r.CallerRva))
                      .Append("\",\"kind\":").Append(r.Kind.ToString(CultureInfo.InvariantCulture))
                      .Append(",\"model\":").Append(r.Model.ToString(CultureInfo.InvariantCulture));
                    if (placed)
                        sb.Append(",\"pos\":[").Append(Num(r.X)).Append(',').Append(Num(r.Y)).Append(',').Append(Num(r.Z))
                          .Append("],\"distance\":").Append(Num((float)e.Distance));
                    else
                        sb.Append(",\"pos\":null,\"distance\":null");
                    sb.Append(",\"ptr\":\"0x").Append(r.ResultPtr.ToString("X", CultureInfo.InvariantCulture))
                      .Append("\",\"ageMs\":").Append(e.AgeMs.ToString(CultureInfo.InvariantCulture));
                    if ((r.Flags & 1) != 0)
                    {
                        sb.Append(",\"blocked\":true");
                        if (r.Slot != 0) sb.Append(",\"slot\":").Append(r.Slot.ToString(CultureInfo.InvariantCulture));
                    }
                    sb.Append('}');
                }
                _entries.RemoveRange(0, take);
                return sb.Append("]}").ToString();
            }
        }

        internal static string Num(float v) => v.ToString("0.#", CultureInfo.InvariantCulture);
    }

    /// <summary>The probe's block request, kept inside what is safe to ask of the loader.</summary>
    public struct SpawnBlockArgs
    {
        public const int DefaultSecs = 300, MaxSecs = 1800, DefaultMask = 14, AllPaths = 31;
        public const float MaxRadius = 400f;

        public float Radius;
        public int Secs, Mask;

        public static SpawnBlockArgs Clamp(float radius, int? secs, int? mask)
        {
            var a = new SpawnBlockArgs();
            a.Radius = float.IsNaN(radius) || radius < 0f ? 0f : Math.Min(radius, MaxRadius);
            a.Secs = Math.Max(1, Math.Min(secs ?? DefaultSecs, MaxSecs));
            a.Mask = Math.Max(0, Math.Min(mask ?? DefaultMask, AllPaths));
            return a;
        }

        public static string Json(bool on, float radius, int mask, int secs, ulong refused)
        {
            return "{\"on\":" + (on ? "true" : "false") + ",\"radius\":" + SpawnLog.Num(radius)
                 + ",\"mask\":" + mask.ToString(CultureInfo.InvariantCulture)
                 + ",\"secs\":" + secs.ToString(CultureInfo.InvariantCulture)
                 + ",\"refused\":" + refused.ToString(CultureInfo.InvariantCulture) + "}";
        }
    }
}
