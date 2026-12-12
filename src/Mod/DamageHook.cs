// The loader's damage-event queue (host/hooks.h DamageQueue) for GET /hooks/damage (CoopScript.Dev.cs): drain
// what the hook queued since the last poll, then name each entity pointer with the script handle of a ped
// alive this tick. A pointer older than a second may point at a reused pool slot, so DamageEvents.Resolve refuses it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using RDR2Coop.Net;
using RDR2.Native;

namespace RDR2Coop.Mod
{
    static class DamageHook
    {
#if NET48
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

        public static string Query(int max)
        {
            try
            {
                if (!_loaded && !Load()) return DamageEvents.Off();
                if (_events == null) return DamageEvents.Off();

                max = Math.Max(1, Math.Min(max, 256));
                var records = new DamageRecord[max];
                int n;
                unsafe { fixed (DamageRecord* p = records) n = _events(p, max); }
                if (n < 0) return DamageEvents.Off();
                ulong now = (ulong)Environment.TickCount64;
                if (n == 0) return DamageEvents.Json(new DamageRecord[0], null, now, _dropped());
                var drained = new DamageRecord[n];
                Array.Copy(records, drained, n);

                bool anyPointer = false;
                foreach (DamageRecord record in drained)
                    if (record.Victim != 0 || record.Attacker != 0) { anyPointer = true; break; }
                if (!anyPointer) return DamageEvents.Json(drained, null, now, _dropped());

                Dictionary<ulong, int> map;
                try { map = HandleMap(); }
                catch (Exception e)
                {
                    if (!_mapErrorLogged) { _mapErrorLogged = true; CoopScript.Log("damage hook: handle map failed: " + e.Message); }
                    map = new Dictionary<ulong, int>();
                }
                return DamageEvents.Json(drained, map, now, _dropped());
            }
            catch (Exception e)
            {
                CoopScript.Log("damage hook: " + e.Message);
                return DevHttp.Error("damage events unavailable: " + e.Message);
            }
        }

        /// <summary>Opens the loader once. A failed load is retried at most every 5 s, never once per poll.</summary>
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
        static Dictionary<ulong, int> HandleMap()
        {
            var handles = new List<int>();
            foreach (var ped in RDR2.World.GetAllPeds())
                if (ped.Handle != 0) handles.Add(ped.Handle);
            int me = PLAYER.PLAYER_PED_ID();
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
