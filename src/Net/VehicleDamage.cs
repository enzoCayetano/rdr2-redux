// Vehicle damage (gap 8, second half): broken wheels, broken doors and body health of the owner's
// vehicles, as a State block type 4, plus the pure rule for what a copy must change to match it.
// The owner's id is not part of the damage: it is the key the copy keeps the history under.
//
// Pure and hand written like Protocol.cs.
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public struct VehicleDamage
    {
        public ushort Id;
        public byte Wheels;             // bit i = reported wheel i is broken
        public byte Doors;              // bit i = door i is broken
        public byte BodyPct;            // 0 to 100; BodyUnknown when the owner could not read it
        public const int WireSize = 5;
        public const byte BodyUnknown = 255;
    }

    public struct VehicleDamagePlan
    {
        public bool Repair;             // repair the whole vehicle first, then break what is still broken
        public byte BreakWheels;
        public byte BreakDoors;
        public bool SetBody;
    }

    /// <summary>The wheel index the game breaks differs from the index it reports (probed 12 Dec).</summary>
    public static class VehicleDamageMap
    {
        public static int WheelBreakIndex(int bit)
        {
            return bit < 2 ? bit : bit + 2;
        }
    }

    public static class VehicleDamageDiff
    {
        /// <summary>What a copy must do to turn the applied damage into the wanted one.</summary>
        public static VehicleDamagePlan Plan(bool hasApplied, VehicleDamage applied, VehicleDamage wanted)
        {
            var plan = new VehicleDamagePlan();
            plan.SetBody = wanted.BodyPct != VehicleDamage.BodyUnknown && wanted.BodyPct < 100;

            if (!hasApplied)
            {
                plan.BreakWheels = wanted.Wheels;
                plan.BreakDoors = wanted.Doors;
                return plan;
            }

            // The owner mended a wheel or a door: only a repair undoes that, then the still broken ones go again.
            if ((applied.Wheels & ~wanted.Wheels) != 0 || (applied.Doors & ~wanted.Doors) != 0)
            {
                plan.Repair = true;
                plan.BreakWheels = wanted.Wheels;
                plan.BreakDoors = wanted.Doors;
                return plan;
            }

            plan.BreakWheels = (byte)(wanted.Wheels & ~applied.Wheels);
            plan.BreakDoors = (byte)(wanted.Doors & ~applied.Doors);
            // An unknown body counted as whole, so a readable body after one is always worth a set.
            int appliedBody = applied.BodyPct == VehicleDamage.BodyUnknown ? 100 : applied.BodyPct;
            int bodyDelta = wanted.BodyPct >= appliedBody ? wanted.BodyPct - appliedBody : appliedBody - wanted.BodyPct;
            plan.SetBody = wanted.BodyPct != VehicleDamage.BodyUnknown
                && (bodyDelta >= 5 || (wanted.BodyPct == 100 && appliedBody < 100));
            return plan;
        }
    }

    /// <summary>What each owner's vehicle last got, so the next plan is only its changes.</summary>
    public sealed class VehicleDamageBook
    {
        readonly Dictionary<ushort, VehicleDamage> _applied = new Dictionary<ushort, VehicleDamage>();

        public VehicleDamagePlan Plan(ushort id, VehicleDamage wanted)
        {
            VehicleDamage applied;
            return VehicleDamageDiff.Plan(_applied.TryGetValue(id, out applied), applied, wanted);
        }

        public void Applied(ushort id, VehicleDamage wanted)
        {
            VehicleDamage old;
            // An unknown read says nothing about the copy's body: it still has the body the book knows.
            if (wanted.BodyPct == VehicleDamage.BodyUnknown && _applied.TryGetValue(id, out old)) wanted.BodyPct = old.BodyPct;
            _applied[id] = wanted;
        }

        public void Forget(ushort id) { _applied.Remove(id); }

        public void Clear() { _applied.Clear(); }
    }
}
