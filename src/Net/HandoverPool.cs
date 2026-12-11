// Area handover keeps the people (sync step 5.1). When the area's owner changes, the copies we show stay standing
// in a pool for a few seconds instead of being deleted; the new owner's people take a pooled copy of the same model
// close by (Adoption's rule) before anything spawns. Whatever nobody takes is deleted when it expires.
// Pure: the game side adds, takes and deletes the handles.
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public sealed class HandoverPool
    {
        public const int KeepMs = 5000;   // the new owner's first snapshots land well inside this

        struct Entry { public uint Model; public Vec3 At; public long AddedMs; }
        readonly Dictionary<int, Entry> _peds = new Dictionary<int, Entry>();

        public int Count => _peds.Count;
        public IEnumerable<int> Handles => _peds.Keys;

        /// <summary>A copy waits for the new owner. False for handle 0. The same ped again just moves.</summary>
        public bool Add(int handle, uint model, Vec3 at, long now)
        {
            if (handle == 0) return false;
            _peds[handle] = new Entry { Model = model, At = at, AddedMs = now };
            return true;
        }

        /// <summary>The nearest waiting ped of this model within Adoption.MaxDistance, removed from the pool; 0 if none.</summary>
        public int Take(uint model, Vec3 at, long now)
        {
            int best = 0;
            float bestD = Adoption.MaxDistance;
            foreach (var kv in _peds)
            {
                if (kv.Value.Model != model || now - kv.Value.AddedMs >= KeepMs) continue;
                float d = Vec3.Distance(kv.Value.At, at);
                if (d <= bestD) { best = kv.Key; bestD = d; }
            }
            if (best != 0) _peds.Remove(best);
            return best;
        }

        /// <summary>Peds nobody took in time: removed from the pool, for the caller to delete.</summary>
        public List<int> Expired(long now)
        {
            var gone = new List<int>();
            foreach (var kv in _peds) if (now - kv.Value.AddedMs >= KeepMs) gone.Add(kv.Key);
            foreach (int h in gone) _peds.Remove(h);
            return gone;
        }

        /// <summary>Everything still waiting, for the caller to delete (session end, a mode change).</summary>
        public List<int> TakeAll()
        {
            var all = new List<int>(_peds.Keys);
            _peds.Clear();
            return all;
        }
    }
}
