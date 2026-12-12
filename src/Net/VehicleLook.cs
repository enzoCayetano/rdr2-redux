// Vehicle looks (gap 8): an owner's wagon livery, tint, extras and cargo prop set, as a State
// block body, plus the pure rule for what a copy must change to match it. The owner's id is not
// part of the look: it is the key the copy keeps the history under.
//
// Pure and hand written like Protocol.cs.
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public struct VehicleLook
    {
        public ushort Id;
        public sbyte Livery;            // -1: no livery readable, set nothing
        public sbyte Tint;              // -1: no tint readable, set nothing
        public uint Extras;             // bit i-1 = extra i is on
        public uint ExtrasPresent;      // bit i-1 = extra i exists on the owner's vehicle
        public uint PropSet;            // cargo prop set hash; PropSetUnknown when the owner could not read it
        public const int WireSize = 16;
        public const uint PropSetUnknown = 0xFFFFFFFFu;
    }

    public enum PropSetAction : byte { None = 0, Replace = 1, Remove = 2 }

    public struct VehicleLookPlan
    {
        public bool SetLivery;
        public bool SetTint;
        public uint ExtrasOn;           // extras to turn on
        public uint ExtrasOff;          // extras to turn off
        public PropSetAction PropSet;
    }

    public static class VehicleLookDiff
    {
        /// <summary>What a copy must do to turn the applied look into the wanted one.</summary>
        public static VehicleLookPlan Plan(bool hasApplied, VehicleLook applied, VehicleLook wanted)
        {
            var plan = new VehicleLookPlan();
            plan.SetLivery = wanted.Livery >= 0 && (!hasApplied || applied.Livery != wanted.Livery);
            plan.SetTint = wanted.Tint >= 0 && (!hasApplied || applied.Tint != wanted.Tint);
            // The game's tint set overwrites the livery (probed 12 Dec), so a tint set repeats the livery after it.
            if (plan.SetTint && wanted.Livery >= 0) plan.SetLivery = true;

            uint present = wanted.ExtrasPresent;
            if (!hasApplied)
            {
                plan.ExtrasOn = wanted.Extras & present;
                plan.ExtrasOff = present & ~wanted.Extras;
            }
            else
            {
                // An extra that was not on the owner's vehicle at the last look is set as on a first look,
                // however its bit reads in what we applied (it was never there to compare).
                uint added = present & ~applied.ExtrasPresent;
                uint changed = (applied.Extras ^ wanted.Extras) & present & ~added;
                plan.ExtrasOn = (changed & wanted.Extras) | (added & wanted.Extras);
                plan.ExtrasOff = (changed & ~wanted.Extras) | (added & ~wanted.Extras);
            }

            uint have = hasApplied ? applied.PropSet : 0;
            if (wanted.PropSet == VehicleLook.PropSetUnknown) plan.PropSet = PropSetAction.None;
            else if (wanted.PropSet != 0 && wanted.PropSet != have) plan.PropSet = PropSetAction.Replace;
            else if (wanted.PropSet == 0 && have != 0 && have != VehicleLook.PropSetUnknown) plan.PropSet = PropSetAction.Remove;
            return plan;
        }
    }

    /// <summary>At most one look a second: the extras and the cargo set change slowly and each one costs natives.</summary>
    public sealed class VehicleLookGate
    {
        const int IntervalMs = 1000;
        long _lastDueMs = long.MinValue;

        public bool Due(long nowMs)
        {
            if (_lastDueMs != long.MinValue && nowMs - _lastDueMs < IntervalMs) return false;
            _lastDueMs = nowMs;
            return true;
        }

        public void Reset() { _lastDueMs = long.MinValue; }
    }

    /// <summary>What each owner's vehicle last got, so the next plan is only its changes.</summary>
    public sealed class VehicleLookBook
    {
        readonly Dictionary<ushort, VehicleLook> _applied = new Dictionary<ushort, VehicleLook>();

        public VehicleLookPlan Plan(ushort id, VehicleLook wanted)
        {
            VehicleLook applied;
            return VehicleLookDiff.Plan(_applied.TryGetValue(id, out applied), applied, wanted);
        }

        public void Applied(ushort id, VehicleLook wanted)
        {
            VehicleLook old;
            // An unknown read says nothing about the copy's cargo: it still has the set the book knows.
            if (wanted.PropSet == VehicleLook.PropSetUnknown && _applied.TryGetValue(id, out old)) wanted.PropSet = old.PropSet;
            _applied[id] = wanted;
        }

        public void Forget(ushort id) { _applied.Remove(id); }

        public void Clear() { _applied.Clear(); }
    }
}
