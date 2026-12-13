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
#else
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        unsafe delegate int EventsFn(SpawnRecord* outRecords, int max);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate ulong DroppedFn();

        static EventsFn _events;
        static DroppedFn _dropped;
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
                var me = Peds.Position(PLAYER.PLAYER_PED_ID());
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
            return Log.Json(Math.Max(1, Math.Min(max, 256)), Dropped);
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
