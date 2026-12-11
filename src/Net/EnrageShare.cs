// When the handles we publish for enRage (src/Mod/CoopScript.cs ShareWithEnrage) go out: every 250 ms as usual, or at
// once when a stand-in or a copy appears, so enRage never names one as a person or picks it as a nemesis. Pure: no
// game calls, so tests/NetTests.csproj runs it.
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public static class EnrageShare
    {
        public const int EveryMs = 250;

        /// <summary>True when the 250 ms is up, or when a handle in <paramref name="current"/> was never shared.
        /// A handle that went away waits for the timer: enRage forgets it then.</summary>
        public static bool Due(long now, long lastMs, IEnumerable<int> current, ICollection<int> shared)
        {
            if (now - lastMs >= EveryMs) return true;
            foreach (int handle in current)
                if (!shared.Contains(handle)) return true;
            return false;
        }
    }
}
