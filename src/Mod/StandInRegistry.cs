// Every stand-in ped and horse the mod spawns, kept in AppDomain data: the .NET 9 loader keeps one AppDomain for every
// reload, so a new copy of the mod finds the list an earlier copy left and deletes the stand-ins that are still ours
// (Peds.Ours starts empty on a reload, so without this they stay in the world for good).
using System;
using System.Collections.Generic;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class StandInRegistry
    {
        const string Key = "rdr2coop.standIns";
        const string PendingKey = "rdr2coop.standIns.pending";   // leftovers no copy has resolved yet
        const long WaitMs = 120000;   // how long a copy waits for a stand-in of its own to learn our script owner from

        static Dictionary<int, uint> _mine;       // handle -> model, this copy's stand-ins
        static Dictionary<int, uint> _leftovers;  // handle -> model, an earlier copy's: deleted or dropped by Check
        static HashSet<int> _initAdded;           // the leftovers Init put into Peds.Ours, so not this copy's own
        static readonly List<int> _gone = new List<int>();
        static uint _ourOwner;
        static long _since = -1;
        static bool _loggedOwner;

        public static void Init()
        {
            _mine = new Dictionary<int, uint>();
            _leftovers = new Dictionary<int, uint>();
            _initAdded = new HashSet<int>();
            Merge(PendingKey);
            Merge(Key);   // the last copy's list wins where both name a handle
            AppDomain.CurrentDomain.SetData(Key, _mine);          // this copy's list, for the next copy
            AppDomain.CurrentDomain.SetData(PendingKey, _leftovers);   // what no copy has resolved yet, ditto
            foreach (var kv in _leftovers)
            {
                Peds.Ours.Add(kv.Key);   // until Check decides, the guest sweep must neither hide them nor show them again
                _initAdded.Add(kv.Key);
            }
        }

        // A ped this copy spawned: a handle Init held as an earlier copy's is this copy's own now.
        public static void Spawned(int ped)
        {
            if (_initAdded != null) _initAdded.Remove(ped);
        }

        public static void Record(int ped, uint model)
        {
            if (_mine == null || ped == 0) return;
            // Entries whose ped is gone (deleted some other way) would never be removed otherwise: keep the list live.
            _gone.Clear();
            foreach (var kv in _mine) if (!Peds.Exists(kv.Key)) _gone.Add(kv.Key);
            foreach (int h in _gone) _mine.Remove(h);
            _mine[ped] = model;
        }

        public static void Remove(int ped)
        {
            if (_mine != null) _mine.Remove(ped);
        }

        public static void Check(long now)
        {
            if (_leftovers == null || _leftovers.Count == 0 || !Peds.Gate.Open) return;   // nothing to do, or not mid-load
            if (_since < 0) _since = now;
            try
            {
                if (_ourOwner == 0 && !FindOwner())
                {
                    if (now - _since >= WaitMs) GiveUp();
                    return;
                }
                Sweep();
            }
            catch (Exception e)
            {
                CoopScript.LogError($"leftovers: check failed, leaving the rest alone: {e.Message}");
                Drop();   // the pending list stays: whatever wasn't deleted is retried by the next copy
            }
        }

        // Our stand-ins' script owner, read from one this copy spawned and still has in the world.
        static bool FindOwner()
        {
            foreach (var kv in _mine)
            {
                if (!Peds.Exists(kv.Key)) continue;
                _ourOwner = Owner(kv.Key);
                if (_ourOwner == 0) return false;   // not readable yet: ask again next tick
                if (!_loggedOwner)
                {
                    _loggedOwner = true;
                    CoopScript.Log($"leftovers: our stand-ins belong to script {_ourOwner:X8}");
                }
                return true;
            }
            return false;
        }

        static unsafe void Sweep()
        {
            int deleted = 0, kept = 0;
            foreach (var kv in _leftovers)
            {
                int h = kv.Key;
                var p = new LeftoverPed { Exists = Peds.Exists(h) };
                if (p.Exists)
                {
                    p.IsPlayer = PED.IS_PED_A_PLAYER(h);
                    p.Mission = ENTITY.IS_ENTITY_A_MISSION_ENTITY(h);
                    p.Model = ENTITY.GET_ENTITY_MODEL(h);
                    p.Owner = Owner(h);
                    p.SpawnedByThisCopy = Peds.Ours.Contains(h) && !_initAdded.Contains(h);
                }
                if (Leftovers.IsOurs(kv.Value, p, _ourOwner)) { Peds.Delete(h); deleted++; }
                else kept++;
            }
            AppDomain.CurrentDomain.SetData(PendingKey, null);   // looked at: no later copy needs them
            CoopScript.Log($"leftovers: deleted {deleted} stand-ins an earlier copy of the mod left ({kept} kept: not ours any more)");
            Drop();
        }

        // No stand-in of our own to compare with: leave them for a later copy (a save load or a reload soon), but stop
        // standing in the guest sweep's way meanwhile.
        static void GiveUp()
        {
            CoopScript.Log($"leftovers: no stand-in of ours to compare with, {_leftovers.Count} left alone");
            Drop();
        }

        static void Drop()
        {
            foreach (int h in _initAdded) Peds.Ours.Remove(h);   // the ones deleted already left Ours in Peds.Delete
            _initAdded.Clear();
            _leftovers = null;
        }

        // Never walk the old copy's dictionary: its thread may still be writing to it. Retry the copy once, then skip.
        static void Merge(string key)
        {
            var prev = AppDomain.CurrentDomain.GetData(key) as Dictionary<int, uint>;
            if (prev == null) return;
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    foreach (var kv in new Dictionary<int, uint>(prev)) _leftovers[kv.Key] = kv.Value;
                    return;
                }
                catch (Exception e)
                {
                    if (attempt > 0)
                    {
                        CoopScript.LogError($"leftovers: couldn't read what an earlier copy left in '{key}' ({e.Message}); skipping it");
                        return;
                    }
                }
            }
        }

        static unsafe uint Owner(int entity)
        {
            ulong* arg = stackalloc ulong[4];
            return ENTITY._GET_ENTITY_SCRIPT(entity, arg);
        }
    }
}
