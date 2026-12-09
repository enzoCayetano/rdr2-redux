// The hat on a ped, for plan step 3.6: whether one is on, knocking it off, and the object it leaves on the
// ground. A dropped hat is a real object, and the game has no animated put-on, so putting it back is deleting
// that object and re-dressing the ped.
using RDR2.Native;

namespace RDR2Coop.Mod
{
    static class Hats
    {
        // Hat on = the ped's component categories contain "hats". The list has ~78 entries and its order
        // changes, so every entry is read (a cap of 64 missed a hat at index 75).
        public static bool Wearing(int ped)
        {
            if (!Peds.Exists(ped)) return false;
            uint hats = MISC.GET_HASH_KEY("hats");
            int n = PED._GET_NUM_COMPONENT_CATEGORIES_IN_PED(ped);
            for (int i = 0; i < n; i++)
                if (PED._GET_PED_COMPONENT_CATEGORY_BY_INDEX(ped, i) == hats) return true;
            return false;
        }

        public static void KnockOff(int ped) => PED.KNOCK_OFF_PED_PROP(ped, false, true, false, false);

        // The hat this ped dropped last, or 0 when there is none on the ground.
        public static int Dropped(int ped)
        {
            if (!Peds.Exists(ped)) return 0;
            int hat = PED._GET_PED_LAST_DROPPED_HAT(ped);
            return Peds.Exists(hat) ? hat : 0;
        }

        public static unsafe void DeleteDropped(int ped)
        {
            int hat = Dropped(ped);
            if (hat == 0) return;
            ENTITY.SET_ENTITY_AS_MISSION_ENTITY(hat, true, true);
            ENTITY.DELETE_ENTITY(&hat);
        }

        // No animated put-on exists: preset 0 re-dresses the ped and the hat is back at once.
        public static void PutBackPreset(int ped)
        {
            PED._EQUIP_META_PED_OUTFIT_PRESET(ped, 0, false);
            PED._UPDATE_PED_VARIATION(ped, false, true, true, true, false);
        }
    }
}
