// Reads an owner's wagon look off a live vehicle and applies the plan from the wire rule
// (src/Net/VehicleLook.cs). Everything that costs a native is behind the cheap exists check.
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class VehicleLooks
    {
        /// <summary>The vehicle's own look. Livery and tint are -1 when the game gives no usable index.</summary>
        public static VehicleLook Read(int veh)
        {
            var look = new VehicleLook { Livery = -1, Tint = -1, PropSet = VehicleLook.PropSetUnknown };
            if (!Peds.Exists(veh)) return look;
            look.Livery = Index(VEHICLE._GET_VEHICLE_LIVERY(veh));
            look.Tint = Index(VEHICLE._GET_VEHICLE_TINT(veh));
            for (int id = 1; id <= 32; id++)
            {
                if (!VEHICLE.DOES_EXTRA_EXIST(veh, id)) continue;
                uint bit = 1u << (id - 1);
                look.ExtrasPresent |= bit;
                if (VEHICLE.IS_VEHICLE_EXTRA_TURNED_ON(veh, id)) look.Extras |= bit;
            }
            look.PropSet = PROPSET._GET_VEHICLE_PROP_SET_HASH(veh);   // 0: the wagon carries no prop set
            return look;
        }

        static sbyte Index(int value) => value < 0 || value > sbyte.MaxValue ? (sbyte)-1 : (sbyte)value;

        /// <summary>Does the plan. False means the caller should retry: the cargo set is still streaming.</summary>
        public static bool Apply(int veh, VehicleLookPlan plan, VehicleLook wanted)
        {
            if (!Peds.Exists(veh)) return false;
            // Tint first: setting a tint overwrites the livery in the game, so the livery must come after it.
            if (plan.SetTint) VEHICLE._SET_VEHICLE_TINT(veh, wanted.Tint);
            if (plan.SetLivery) VEHICLE._SET_VEHICLE_LIVERY(veh, wanted.Livery);
            for (int id = 1; id <= 32; id++)
            {
                uint bit = 1u << (id - 1);
                if ((plan.ExtrasOn & bit) != 0) VEHICLE.SET_VEHICLE_EXTRA(veh, id, false);
                if ((plan.ExtrasOff & bit) != 0) VEHICLE.SET_VEHICLE_EXTRA(veh, id, true);
            }
            if (plan.PropSet == PropSetAction.Replace)
            {
                PROPSET._REMOVE_VEHICLE_PROP_SETS(veh);
                PROPSET._ADD_PROP_SET_FOR_VEHICLE(veh, wanted.PropSet);
                return PROPSET._IS_VEHICLE_PROP_SET_LOADED(veh);
            }
            if (plan.PropSet == PropSetAction.Remove) PROPSET._REMOVE_VEHICLE_PROP_SETS(veh);
            return true;
        }
    }
}
