// Hook-backed Bubbles: which linked partners get a spawn-refusal box in the loader's spawn hook (host/hooks.h SpawnBlocks),
// and which loader slot each one uses. Pure: the mod feeds the result to the loader every 500 ms with a 3 s expiry.
using System.Collections.Generic;
using System.Linq;

namespace RDR2Coop.Net
{
    public struct SpawnBox
    {
        public byte Id;         // the partner the box follows
        public Vec3 Centre;
        public float Radius;
        public int Mask;        // spawn paths refused (host/hooks.h SpawnPathBit)
    }

    public static class BubbleSpawnBoxes
    {
        public const int MaxBoxes = 8;      // loader slots 1..8; slot 0 is the dev probe's
        public const int Mask = 14;         // ambient, scheduled, scenario; never in_car (driverless vehicles) or "other" (mission people)

        /// <summary>One box per live partner who outranks us and is within UnlinkAt, a linked partner keeps its box out to there, lowest ids first, at most MaxBoxes.</summary>
        public static List<SpawnBox> Plan(byte me, byte host, Vec3 myPos, IDictionary<byte, OtherPlayer> linked)
        {
            return linked
                .Where(kv => !kv.Value.Away && Bubbles.Outranks(kv.Key, me, host) && Vec3.Distance(myPos, kv.Value.Position) <= Bubbles.UnlinkAt)
                .OrderBy(kv => kv.Key)
                .Take(MaxBoxes)
                .Select(kv => new SpawnBox { Id = kv.Key, Centre = kv.Value.Position, Radius = Bubbles.SpawnBlock, Mask = Mask })
                .ToList();
        }
    }

    /// <summary>Partner id to loader slot (1..8). An id keeps its slot while present; a slot freed by a partner who left is reused lowest first.</summary>
    public sealed class BoxSlots
    {
        readonly Dictionary<byte, int> _slots = new Dictionary<byte, int>();
        public List<int> Freed { get; private set; } = new List<int>();

        public Dictionary<byte, int> Update(IEnumerable<byte> ids)
        {
            var want = new SortedSet<byte>(ids);
            Freed = new List<int>();
            foreach (var id in _slots.Keys.Where(id => !want.Contains(id)).ToList())
            {
                Freed.Add(_slots[id]);
                _slots.Remove(id);
            }
            foreach (byte id in want)
            {
                if (_slots.ContainsKey(id)) continue;
                int slot = 1;
                while (_slots.ContainsValue(slot)) slot++;
                if (slot > BubbleSpawnBoxes.MaxBoxes) continue;
                _slots[id] = slot;
            }
            return new Dictionary<byte, int>(_slots);
        }

        /// <summary>Every slot held now (to be cleared in the loader); the map starts over.</summary>
        public List<int> Clear()
        {
            var held = _slots.Values.OrderBy(s => s).ToList();
            _slots.Clear();
            Freed = new List<int>();
            return held;
        }
    }

    /// <summary>The north star's number: people the other games advertise that we don't show.</summary>
    public static class NpcCoverage
    {
        public static int Missing(int advertised, int shown, int hidden) => System.Math.Max(0, advertised - shown - hidden);

        public static string JsonFields(int advertised, int shown, int hidden) =>
            "\"advertised\":" + advertised + ",\"shown\":" + shown + ",\"missing\":" + Missing(advertised, shown, hidden);
    }
}
