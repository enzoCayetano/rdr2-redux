// The loader's spawn-event queue (host/hooks.h SpawnQueue), pumped once per script tick into a log the dev bridge
// reports (GET /hooks/spawns, CoopScript.Dev.cs). Observation only: nothing here changes what the game spawns.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using RDR2Coop.Net;
using RDR2.Native;

namespace RDR2Coop.Mod
{
    static class SpawnHook
    {
#if NET48
        public static void Pump() { }
        public static string Query(int max) => DamageEvents.Off();
        public static string SetBlock(float x, float y, float z, float radius, int? secs, int? mask) => DamageEvents.Off();
        public static bool BoxesLive => false;
        public static void SetBox(int slot, byte player, float x, float y, float z, float radius, int mask, int secs) { }
        public static void ClearBox(int slot) { }
        public static void ClearBoxes() { }
#else
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        unsafe delegate int EventsFn(SpawnRecord* outRecords, int max);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate ulong DroppedFn();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int BlockFn(float x, float y, float z, float radius, uint mask, int secs);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate ulong BlockedFn();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int BoxFn(int slot, float x, float y, float z, float radius, uint mask, int secs);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate ulong BoxRefusedFn(int slot);

        static BoxFn _setBox;           // null when the loader is older than Bubbles' boxes
        static BoxRefusedFn _boxRefused;
        static readonly object _boxLock = new object();
        static readonly System.Collections.Generic.Dictionary<int, (byte player, float radius)> _boxes = new System.Collections.Generic.Dictionary<int, (byte, float)>();   // slot to who it follows; the bridge thread reads it

        static EventsFn _events;
        static DroppedFn _dropped;
        static BlockFn _setBlock;       // null when the loader is older than the probe's block
        static BlockedFn _blocked;
        static float _blockRadius;      // what was last asked for, so the bridge can say whether the box is still on
        static int _blockMask, _blockSecs;
        static long _blockSetMs;
        static bool _loaded, _loadErrorLogged, _live;
        static long _nextLoadTryMs;
        static readonly SpawnRecord[] _records = new SpawnRecord[256];   // one tick's drain, reused

        public static readonly SpawnLog Log = new SpawnLog();
        static long _dropped64;   // the dev bridge thread reads it while the script thread pumps
        public static ulong Dropped => (ulong)Interlocked.Read(ref _dropped64);

        /// <summary>Drains the queue once. Never throws: a hook that stopped answering is just off.</summary>
        public static void Pump()
        {
            try
            {
                if (!_loaded && !Load()) { Off(); return; }
                if (_events == null) { Off(); return; }

                int n;
                unsafe { fixed (SpawnRecord* p = _records) n = _events(p, _records.Length); }
                if (n < 0) { Off(); return; }

                Interlocked.Exchange(ref _dropped64, (long)_dropped());
                _live = true;
                if (n == 0) return;
                var drained = new SpawnRecord[n];
                Array.Copy(_records, drained, n);
                RDR2.Math.Vector3 me;
                try { me = Peds.Position(PLAYER.PLAYER_PED_ID()); }
                catch (Exception e) { CoopScript.Log("spawn hook: player position: " + e.Message); me = new RDR2.Math.Vector3(0f, 0f, 0f); }   // early in a session: not a dead hook
                Log.Add(drained, (ulong)Environment.TickCount64, me.X, me.Y, me.Z);
            }
            catch (Exception e)
            {
                CoopScript.Log("spawn hook: " + e.Message);
                Off();
            }
        }

        static void Off()
        {
            if (_live) Log.Clear();
            _live = false;
        }

        public static string Query(int max)
        {
            if (!_live) return DamageEvents.Off();
            return Log.Json(Math.Max(1, Math.Min(max, 256)), Dropped, BlockJson(), BoxesJson());
        }

        /// <summary>The loader hook is live and has Bubbles' boxes (a loader from before them has none: Bubbles keeps the whole-map rule).</summary>
        public static bool BoxesLive => _live && _setBox != null;

        /// <summary>Bubbles: refuse the population's spawns round a partner for <paramref name="secs"/> seconds (refreshed by the caller, so a stalled mod lets it lapse).</summary>
        public static void SetBox(int slot, byte player, float x, float y, float z, float radius, int mask, int secs)
        {
            if (!BoxesLive) return;
            try
            {
                if (_setBox(slot, x, y, z, radius, (uint)mask, secs) != 0) return;
                lock (_boxLock) _boxes[slot] = (player, radius);
            }
            catch (Exception e) { CoopScript.Log("spawn hook: box: " + e.Message); }
        }

        public static void ClearBox(int slot)
        {
            if (slot < 1) return;   // slot 0 is the dev probe's; Bubbles only uses 1..8
            lock (_boxLock) _boxes.Remove(slot);
            if (_setBox == null) return;
            try { _setBox(slot, 0f, 0f, 0f, 0f, 0u, 0); }
            catch (Exception e) { CoopScript.Log("spawn hook: box: " + e.Message); }
        }

        public static void ClearBoxes()
        {
            int[] slots;
            lock (_boxLock) { slots = new int[_boxes.Count]; _boxes.Keys.CopyTo(slots, 0); }
            foreach (int s in slots) ClearBox(s);
        }

        static string BoxesJson()
        {
            var boxes = new System.Collections.Generic.List<(int slot, byte player, float radius)>();
            lock (_boxLock)
                foreach (var kv in _boxes) boxes.Add((kv.Key, kv.Value.player, kv.Value.radius));
            var sb = new System.Text.StringBuilder("[");
            bool first = true;
            foreach (var b in boxes)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"slot\":").Append(b.slot).Append(",\"player\":").Append(b.player)
                  .Append(",\"radius\":").Append(b.radius.ToString("0", System.Globalization.CultureInfo.InvariantCulture))
                  .Append(",\"refused\":").Append(_boxRefused != null ? _boxRefused(b.slot) : 0UL).Append('}');   // native call: outside the lock
            }
            return sb.Append(']').ToString();
        }

        static string BlockJson()
        {
            bool on = _blockRadius > 0f && Environment.TickCount64 < _blockSetMs + _blockSecs * 1000L;
            return SpawnBlockArgs.Json(on, _blockRadius, _blockMask, _blockSecs, _blocked != null ? _blocked() : 0UL);
        }

        /// <summary>Dev bridge: refuse the game's population spawns inside a box. radius 0 turns it off.</summary>
        public static string SetBlock(float x, float y, float z, float radius, int? secs, int? mask)
        {
            if (!_live) return DamageEvents.Off();
            if (_setBlock == null) return "{\"ok\":false,\"error\":\"the loader is older than the spawn block: no block exports\"}";
            var a = SpawnBlockArgs.Clamp(radius, secs, mask);
            int rc = _setBlock(x, y, z, a.Radius, (uint)a.Mask, a.Radius > 0f ? a.Secs : 0);
            if (rc != 0) return DamageEvents.Off();
            _blockRadius = a.Radius; _blockMask = a.Mask; _blockSecs = a.Secs; _blockSetMs = Environment.TickCount64;
            CoopScript.Log($"dev bridge: spawn block {(a.Radius > 0f ? $"on at {x:0},{y:0},{z:0} radius {a.Radius:0} mask {a.Mask} for {a.Secs} s" : "off")}");
            return "{\"ok\":true,\"block\":" + BlockJson() + "}";
        }

        /// <summary>Opens the loader once. A failed load is retried at most every 5 s, never once per tick.</summary>
        static bool Load()
        {
            long now = Environment.TickCount64;
            if (now < _nextLoadTryMs) return false;
            try
            {
                IntPtr lib = NativeLibrary.Load(Path.Combine(ScriptMemory.GameDir(), "RDR2Coop.asi"));
                if (NativeLibrary.TryGetExport(lib, "RDR2Coop_spawnEvents", out IntPtr events)
                    && NativeLibrary.TryGetExport(lib, "RDR2Coop_spawnDropped", out IntPtr dropped))
                {
                    _events = Marshal.GetDelegateForFunctionPointer<EventsFn>(events);
                    _dropped = Marshal.GetDelegateForFunctionPointer<DroppedFn>(dropped);
                    if (NativeLibrary.TryGetExport(lib, "RDR2Coop_spawnBlock", out IntPtr block)
                        && NativeLibrary.TryGetExport(lib, "RDR2Coop_spawnBlocked", out IntPtr blocked))
                    {
                        _setBlock = Marshal.GetDelegateForFunctionPointer<BlockFn>(block);
                        _blocked = Marshal.GetDelegateForFunctionPointer<BlockedFn>(blocked);
                    }
                    if (NativeLibrary.TryGetExport(lib, "RDR2Coop_spawnBox", out IntPtr box)
                        && NativeLibrary.TryGetExport(lib, "RDR2Coop_spawnBoxRefused", out IntPtr boxRefused))
                    {
                        _setBox = Marshal.GetDelegateForFunctionPointer<BoxFn>(box);
                        _boxRefused = Marshal.GetDelegateForFunctionPointer<BoxRefusedFn>(boxRefused);
                    }
                    _loaded = true;
                    return true;
                }
                CoopScript.Log("spawn hook: the loader is older than this mod (no spawn exports): off");
                _loaded = true;
                return false;
            }
            catch (Exception e)
            {
                _nextLoadTryMs = now + 5000;
                if (!_loadErrorLogged) { _loadErrorLogged = true; CoopScript.Log("spawn hook: " + e.Message); }
                return false;
            }
        }
#endif
    }
}
