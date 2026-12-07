// Guns wear out slowly ([Comfort] SlowWeaponWear). The game's own wear rate for this player's weapons is scaled down,
// so every gun, the one holstered as well as the one in hand, loses condition a quarter as fast. Cleaning still does
// what it did. Re-asserted every couple of seconds, in case a weapon change sets the rate back; with the switch off
// the rate is only written once, on the way back to normal, so it never overrides someone else's.
using RDR2.Native;

namespace RDR2Coop.Mod
{
    static class WeaponWear
    {
        const float Scale = 0.25f;
        const int AssertMs = 2000;
        static bool? _on;
        static long _setMs = long.MinValue / 2;

        public static void Tick(long now, bool worldOpen)
        {
            bool on = Comfort.SlowWeaponWear && worldOpen;
            if (_on != on)
            {
                if (_on != null) CoopScript.Log(on ? $"comfort: guns wear at x{Scale:0.00}" : "comfort: guns wear at the normal rate again");
                _on = on;
            }
            else if (!on || now - _setMs < AssertMs) return;   // off and already off: someone else's rate stays theirs
            _setMs = now;
            PLAYER._SET_WEAPON_DEGRADATION_MODIFIER(PLAYER.PLAYER_ID(), on ? Scale : 1f);
        }
    }
}
