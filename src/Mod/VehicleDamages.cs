// Reads an owner's wagon damage off a live vehicle and applies the plan from the wire rule
// (src/Net/VehicleDamage.cs). Natives and indexes measured live on 12 Dec.
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class VehicleDamages
    {
        const int Wheels = 4, Doors = 8;

        /// <summary>The vehicle's own broken wheels (read bits 0-3), broken doors and body health share.</summary>
        public static VehicleDamage Read(int veh)
        {
            var d = new VehicleDamage { BodyPct = VehicleDamage.BodyUnknown };
            if (!Peds.Exists(veh)) return d;
            for (int i = 0; i < Wheels; i++)
                if (VEHICLE._IS_VEHICLE_WHEEL_DESTROYED(veh, i)) d.Wheels |= (byte)(1 << i);
            for (int i = 0; i < Doors; i++)
                if (VEHICLE._IS_VEHICLE_DOOR_BROKEN(veh, i)) d.Doors |= (byte)(1 << i);
            float body = VEHICLE.GET_VEHICLE_BODY_HEALTH(veh);
            if (body >= 0f && body <= 1000f) d.BodyPct = (byte)(body / 10f + 0.5f);
            return d;
        }

        /// <summary>False when the vehicle is gone: nothing was done and the plan stays due.</summary>
        public static bool Apply(int veh, VehicleDamagePlan plan, VehicleDamage wanted)
        {
            if (!Peds.Exists(veh)) return false;
            if (plan.Repair) VEHICLE.SET_VEHICLE_FIXED(veh);   // wheels and body back; livery, tint and extras stay
            bool draft = VEHICLE.IS_DRAFT_VEHICLE(veh);
            for (int bit = 0; bit < Wheels; bit++)
            {
                if ((plan.BreakWheels & (1 << bit)) == 0) continue;
                int index = VehicleDamageMap.WheelBreakIndex(bit);
                if (draft) VEHICLE._BREAK_OFF_DRAFT_WHEEL(veh, index, 1000f);
                else VEHICLE._BREAK_OFF_VEHICLE_WHEEL(veh, index);
            }
            for (int i = 0; i < Doors; i++)
                if ((plan.BreakDoors & (1 << i)) != 0) VEHICLE.SET_VEHICLE_DOOR_BROKEN(veh, i, false);
            if (plan.SetBody && wanted.BodyPct != VehicleDamage.BodyUnknown) VEHICLE.SET_VEHICLE_BODY_HEALTH(veh, wanted.BodyPct * 10f);
            return true;
        }
    }
}
