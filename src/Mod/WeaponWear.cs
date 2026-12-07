// Guns wear out slowly ([Comfort] SlowWeaponWear). The game's own wear rate for this player's weapons is scaled down,
// so every gun, the one holstered as well as the one in hand, loses condition a quarter as fast. Cleaning still does
// what it did. Re-asserted every couple of seconds, in case a weapon change sets the rate back.
using RDR2.Native;

namespace RDR2Coop.Mod
{
    static class WeaponWear
    {
        const float Scale = 0.25f;
        const int AssertMs = 2000;
        static bool _on;
        static long _setMs = long.MinValue / 2;

        public static void Tick(long now, bool worldOpen)
        {
            bool on = Comfort.SlowWeaponWear && worldOpen;
            if (on != _on)
            {
                _on = on;
                CoopScript.Log(on ? $"comfort: guns wear at x{Scale:0.00}" : "comfort: guns wear at the normal rate again");
            }
            else if (now - _setMs < AssertMs) return;
            _setMs = now;
            PLAYER._SET_WEAPON_DEGRADATION_MODIFIER(PLAYER.PLAYER_ID(), on ? Scale : 1f);
        }
    }
}
