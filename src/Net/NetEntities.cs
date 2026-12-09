// Network entity registry for the free-roam sync framework (plan step 2): who owns what, and how an
// entity changes hands without being deleted and respawned.
//
// A net id carries its owner so two games can allocate without asking each other: owner in the top 4
// bits (1..15), a per-owner counter in the low 12 (4096 entities per owner). On handover the id changes
// and the old id is kept as an alias until every peer has seen the new one.
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public struct EntityRecord
    {
        public ushort Id;
        public EntityKind Kind;
        public byte Owner;
        public long LastSeenMs;
        public bool Gone;
    }

    public sealed class NetEntities
    {
        public const int MaxOwners = 15, MaxPerOwner = 4096;

        readonly Dictionary<ushort, EntityRecord> _byId = new Dictionary<ushort, EntityRecord>();
        readonly Dictionary<int, int> _nextByOwner = new Dictionary<int, int>();
        readonly Dictionary<ushort, ushort> _alias = new Dictionary<ushort, ushort>();   // old id -> current id

        public int Count { get { return _byId.Count; } }

        public static byte OwnerOf(ushort id) { return (byte)(id >> 12); }

        public ushort Add(byte owner, EntityKind kind, long now)
        {
            if (owner == 0 || owner > MaxOwners) return 0;
            int next;
            _nextByOwner.TryGetValue(owner, out next);
            for (int tries = 0; tries < MaxPerOwner; tries++)
            {
                next = (next + 1) % MaxPerOwner;
                ushort id = (ushort)((owner << 12) | next);
                if (id == 0 || _byId.ContainsKey(id)) continue;
                _nextByOwner[owner] = next;
                _byId[id] = new EntityRecord { Id = id, Kind = kind, Owner = owner, LastSeenMs = now };
                return id;
            }
            return 0;
        }

        public bool TryGet(ushort id, out EntityRecord e)
        {
            if (_alias.TryGetValue(id, out ushort now)) id = now;
            return _byId.TryGetValue(id, out e);
        }

        /// <summary>The id a peer should use now, following any handover.</summary>
        public ushort Resolve(ushort id) { return _alias.TryGetValue(id, out ushort now) ? now : id; }

        public void Seen(ushort id, long now)
        {
            if (_byId.TryGetValue(Resolve(id), out EntityRecord e)) { e.LastSeenMs = now; e.Gone = false; _byId[e.Id] = e; }
        }

        public void Remove(ushort id)
        {
            ushort now = Resolve(id);
            _byId.Remove(now);
            _alias.Remove(id);
        }

        /// <summary>
        /// Give an entity to another owner. The old id stays valid as an alias, so a peer that has not
        /// seen the change yet keeps talking about the same ped instead of spawning a second one.
        /// </summary>
        public ushort HandOver(ushort id, byte newOwner, long now)
        {
            ushort current = Resolve(id);
            if (!_byId.TryGetValue(current, out EntityRecord e)) return 0;
            ushort next = Add(newOwner, e.Kind, now);
            if (next == 0) return 0;
            _alias[current] = next;
            _alias[id] = next;
            _byId.Remove(current);
            return next;
        }

        /// <summary>Entities nobody has mentioned for <paramref name="staleMs"/>: the copy can be removed.</summary>
        public void Collect(long now, long staleMs, List<ushort> gone)
        {
            gone.Clear();
            foreach (var kv in _byId)
                if (now - kv.Value.LastSeenMs > staleMs) gone.Add(kv.Key);
            for (int i = 0; i < gone.Count; i++) _byId.Remove(gone[i]);
        }

        public void Clear() { _byId.Clear(); _alias.Clear(); _nextByOwner.Clear(); }
    }
}
