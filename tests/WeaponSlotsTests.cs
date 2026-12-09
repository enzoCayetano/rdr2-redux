// The four carry slots of WeaponPart.Slots (plan step 3.5): bit i is set when carry slot i holds a weapon object.
// The slots are attach points 2, 3, 9 and 10 (right holster, left holster, rifle, rifle alt), read in game with
// GET_CURRENT_PED_WEAPON at that point and GET_CURRENT_PED_WEAPON_ENTITY_INDEX.
using System.Collections.Generic;
using RDR2Coop.Net;

static class WeaponSlotsTests
{
    const uint Lancaster = 0xA84762EC, Cattleman = 0x169F59F7, Unarmed = 0xA2719263, Lasso = 0x7A8A724A;

    public static void Run(System.Action<bool, string> check)
    {
        check(WeaponPart.CarryPoints.Length == 4 && WeaponPart.CarryPoints[0] == 2 && WeaponPart.CarryPoints[1] == 3
            && WeaponPart.CarryPoints[2] == 9 && WeaponPart.CarryPoints[3] == 10, "slots: carry points are 2, 3, 9, 10 in bit order");

        // The player's belt as read in game: Cattleman at 2, a knife at 4, the lasso at 5, the lantern at 11.
        var hash = new Dictionary<int, uint> { { 0, Unarmed }, { 1, Unarmed }, { 2, Cattleman }, { 4, 0xDB21AC8C }, { 5, Lasso }, { 11, 0x4A59E501 } };
        var obj = new HashSet<int> { 2, 4, 5, 11 };
        uint m = WeaponPart.SlotMask(p => hash.TryGetValue(p, out uint h) ? h : 0u, p => obj.Contains(p));
        check(m == 1u, "slots: a holstered Cattleman is bit 0 alone; knife, lasso and lantern are not carry slots");

        // A townsman with the Lancaster on its back (point 10) and the Cattleman in its holster.
        hash = new Dictionary<int, uint> { { 2, Cattleman }, { 10, Lancaster } };
        obj = new HashSet<int> { 2, 10 };
        m = WeaponPart.SlotMask(p => hash.TryGetValue(p, out uint h) ? h : 0u, p => obj.Contains(p));
        check(m == (1u | 8u), "slots: holster and rifle-alt are bits 0 and 3");

        // All four.
        m = WeaponPart.SlotMask(p => Lancaster, p => true);
        check(m == 15u, "slots: four carried weapons are 0b1111");

        // A slot that names a weapon with no object, or names unarmed or nothing, is empty.
        m = WeaponPart.SlotMask(p => Cattleman, p => false);
        check(m == 0u, "slots: a hash without a weapon object is not carried");
        m = WeaponPart.SlotMask(p => Unarmed, p => true);
        check(m == 0u, "slots: unarmed at a point is empty");
        m = WeaponPart.SlotMask(p => 0u, p => true);
        check(m == 0u, "slots: no hash at a point is empty");

        // Only the four points are ever asked about.
        var asked = new List<int>();
        WeaponPart.SlotMask(p => { asked.Add(p); return 0u; }, p => { asked.Add(p); return false; });
        bool onlyFour = true;
        foreach (int p in asked) if (p != 2 && p != 3 && p != 9 && p != 10) onlyFour = false;
        check(onlyFour && asked.Count > 0, "slots: only the carry points are read");
    }
}
