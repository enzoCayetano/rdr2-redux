// The loader's damage-event queue (host/hooks.h DamageQueue): pumped once per script tick, it feeds the hit
// ledger (each real hit goes out as the existing Hit message) and the log GET /hooks/damage (CoopScript.Dev.cs)
// reports. An entity pointer is named with the script handle of a ped alive this tick: a pointer older than a
// second may point at a reused pool slot, so DamageEvents.Resolve refuses it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using RDR2Coop.Net;
using RDR2.Native;

namespace RDR2Coop.Mod
{
    static class DamageHook
    {
#if NET48
        public static void Pump(IEnumerable<RDR2.Math.Vector3> anchors = null) { }
        public static string Query(int max) => DamageEvents.Off();
#else
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        unsafe delegate int EventsFn(DamageRecord* outRecords, int max);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate ulong DroppedFn();

        // Same ScriptHookRDR2 export api/Core/NativeMemory.cs uses: handle -> the game's entity address.
        [DllImport("ScriptHookRDR2.dll", ExactSpelling = true, EntryPoint = "?getScriptHandleBaseAddress@@YAPEAEH@Z")]
        static extern IntPtr GetScriptHandleBaseAddress(int handle);

        static EventsFn _events;
        static DroppedFn _dropped;
        static bool _loaded, _loadErrorLogged, _mapErrorLogged;
        static long _nextLoadTryMs;
        static readonly DamageRecord[] _records = new DamageRecord[256];   // one tick's drain, reused: no 14 KB a tick

        /// <summary>Read by the dev bridge; only ever touched on the script thread.</summary>
        public static DamageLog Log = new DamageLog();
        static long _dropped64;   // the dev bridge thread reads it while the script thread pumps
        public static ulong Dropped => (ulong)Interlocked.Read(ref _dropped64);

        /// <summary>Drains the queue once. Never throws: a hook that stopped answering is just off.</summary>
        /// <param name="anchors">Points whose nearby peds are named too (a partner's stand-in), read only when records came.</param>
        public static void Pump(IEnumerable<RDR2.Math.Vector3> anchors = null)
        {
            try
            {
                if (!_loaded && !Load()) { Off(); return; }
                if (_events == null) { Off(); return; }

                int n;
                unsafe { fixed (DamageRecord* p = _records) n = _events(p, _records.Length); }
                if (n < 0) { Off(); return; }

                ulong now = (ulong)Environment.TickCount64;
                Interlocked.Exchange(ref _dropped64, (long)_dropped());
                HookHitLedger.Shared.Live = true;
                if (n > 0)
                {
                    var drained = new DamageRecord[n];
                    Array.Copy(_records, drained, n);
                    Dictionary<ulong, int> map;
                    try { map = HandleMap(anchors); }
                    catch (Exception e)
                    {
                        if (!_mapErrorLogged) { _mapErrorLogged = true; CoopScript.Log("damage hook: handle map failed: " + e.Message); }
                        map = new Dictionary<ulong, int>();
                    }
                    HookHitLedger.Shared.Add(drained, map, now);
                    Log.Add(drained, map, now);
                }
                HookHitLedger.Shared.Prune(now);
            }
            catch (Exception e)
            {
                CoopScript.Log("damage hook: " + e.Message);
                Off();
            }
        }

        // Hits from before the hook went must not land later as if they were this tick's.
        static void Off()
        {
            if (HookHitLedger.Shared.Live) HookHitLedger.Shared.Clear();
            HookHitLedger.Shared.Live = false;
            Log.Clear();
        }

        public static string Query(int max)
        {
            if (!HookHitLedger.Shared.Live) return DamageEvents.Off();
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
                if (NativeLibrary.TryGetExport(lib, "RDR2Coop_damageEvents", out IntPtr events)
                    && NativeLibrary.TryGetExport(lib, "RDR2Coop_damageDropped", out IntPtr dropped))
                {
                    _events = Marshal.GetDelegateForFunctionPointer<EventsFn>(events);
                    _dropped = Marshal.GetDelegateForFunctionPointer<DroppedFn>(dropped);
                    _loaded = true;
                    return true;
                }
                CoopScript.Log("damage hook: the loader is older than this mod (no damage exports): off");
                _loaded = true;
                return false;
            }
            catch (Exception e)
            {
                _nextLoadTryMs = now + 5000;
                if (!_loadErrorLogged) { _loadErrorLogged = true; CoopScript.Log("damage hook: " + e.Message); }
                return false;
            }
        }

        // Only peds alive this tick: an address that left the pool would name someone else. Throws on a native fault.
        static Dictionary<ulong, int> HandleMap(IEnumerable<RDR2.Math.Vector3> anchors)
        {
            int me = PLAYER.PLAYER_PED_ID();
            // The pool list alone fails for long stretches (EntityScan's header), so ask the game for the peds near us too.
            // A partner's stand-in is only named if its patch of the map is scanned as well: its NPC hits come from peds near it.
            var points = new List<RDR2.Math.Vector3>(9);
            if (me != 0) points.Add(Peds.Position(me));
            int taken = 0;
            if (anchors != null)
                foreach (var at in anchors)
                {
                    if (taken++ >= 8) break;   // one volume call per point, 9 is plenty
                    points.Add(at);
                }
            var handles = points.Count > 0 ? EntityScan.Peds(points, 80f) : new List<int>();
            if (me != 0) handles.Add(me);
            var map = new Dictionary<ulong, int>();
            foreach (int handle in handles)
            {
                ulong address = (ulong)GetScriptHandleBaseAddress(handle).ToInt64();
                if (address != 0) map[address] = handle;
            }
            return map;
        }
#endif
    }
}
