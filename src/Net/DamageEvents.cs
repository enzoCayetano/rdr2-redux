// The loader's damage-event queue (host/hooks.h DamageQueue) as the dev bridge reports it: a record is the
// C++ struct byte for byte, an entity pointer becomes a script handle only while it is fresh (a freed slot
// can be reused inside a second), and the JSON keeps the raw pointers it could not name.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace RDR2Coop.Net
{
    [StructLayout(LayoutKind.Sequential)]
    public struct DamageRecord
    {
        public ulong Victim, Attacker, Source;
        public uint Weapon, Hash2;
        public float InputDamage, FinalDamage;
        public byte Flag9;
        public ulong TimeMs;
    }

    public static class DamageEvents
    {
        public const int RecordSize = 56;
        public const ulong MaxPointerAgeMs = 1000;

        public static int Resolve(ulong pointer, IDictionary<ulong, int> handles, ulong nowMs, ulong eventMs)
        {
            if (pointer == 0 || handles == null) return 0;
            ulong age = eventMs > nowMs ? 0 : nowMs - eventMs;
            if (age > MaxPointerAgeMs || !handles.TryGetValue(pointer, out int handle)) return 0;
            return handle;
        }

        public static string Json(IList<DamageRecord> events, IDictionary<ulong, int> handles, ulong nowMs, ulong dropped)
        {
            var sb = new StringBuilder(128 + events.Count * 256);
            sb.Append("{\"ok\":true,\"hook\":\"on\",\"dropped\":").Append(dropped.ToString(CultureInfo.InvariantCulture))
              .Append(",\"events\":[");
            for (int i = 0; i < events.Count; i++)
            {
                DamageRecord e = events[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"victim\":").Append(Resolve(e.Victim, handles, nowMs, e.TimeMs).ToString(CultureInfo.InvariantCulture))
                  .Append(",\"attacker\":").Append(Resolve(e.Attacker, handles, nowMs, e.TimeMs).ToString(CultureInfo.InvariantCulture))
                  .Append(",\"victimPtr\":\"").Append(Hex(e.Victim))
                  .Append("\",\"attackerPtr\":\"").Append(Hex(e.Attacker))
                  .Append("\",\"sourcePtr\":\"").Append(Hex(e.Source))
                  .Append("\",\"weapon\":\"").Append(Hex(e.Weapon))
                  .Append("\",\"hash2\":\"").Append(Hex(e.Hash2))
                  .Append("\",\"inputDamage\":").Append(e.InputDamage.ToString("0.###", CultureInfo.InvariantCulture))
                  .Append(",\"finalDamage\":").Append(e.FinalDamage.ToString("0.###", CultureInfo.InvariantCulture))
                  .Append(",\"flag9\":").Append(e.Flag9.ToString(CultureInfo.InvariantCulture))
                  .Append(",\"ageMs\":").Append((e.TimeMs > nowMs ? 0 : nowMs - e.TimeMs).ToString(CultureInfo.InvariantCulture))
                  .Append('}');
            }
            return sb.Append("]}").ToString();
        }

        public static string Off() => "{\"ok\":true,\"hook\":\"off\"}";

        static string Hex(ulong v) => "0x" + v.ToString("X", CultureInfo.InvariantCulture);
        static string Hex(uint v) => "0x" + v.ToString("X", CultureInfo.InvariantCulture);
    }
}
