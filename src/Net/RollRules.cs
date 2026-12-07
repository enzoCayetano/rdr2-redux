// Rolls that matter ([Comfort] CombatRolls, src/Mod/CombatRoll.cs): a roll shrugs off hits and spoils the aim of
// whoever is shooting, but only once every cooldown, so rolling in a circle isn't a shield. Pure, so the windows
// and the accuracy cut are tested without the game.
namespace RDR2Coop.Net
{
    public static class RollRules
    {
        public const int ImmuneMs = 350;      // this far into a roll, shots don't hurt us
        public const int AimDebuffMs = 1000;  // and enemies aim worse at us this long
        public const int CooldownMs = 1200;   // a roll closer than this to the last one gives nothing
        public const float AimScale = 0.4f;   // their accuracy while we roll

        /// <summary>A roll now earns its immunity: lastRollMs is the last roll that did (0 = never).</summary>
        public static bool CanRoll(long now, long lastRollMs, bool down, bool mounted, bool cutscene, bool sceneQuiet)
            => !down && !mounted && !cutscene && !sceneQuiet && (lastRollMs == 0 || now - lastRollMs >= CooldownMs);

        /// <summary>Shots can't hurt us this frame.</summary>
        public static bool Immune(long now, long lastRollMs) => Inside(now, lastRollMs, ImmuneMs);

        /// <summary>The roll is still spoiling the aim of nearby enemies this frame.</summary>
        public static bool Rolling(long now, long lastRollMs) => Inside(now, lastRollMs, AimDebuffMs);

        /// <summary>What an enemy's accuracy is cut to while we roll.</summary>
        public static int AimAfter(int accuracy) => (int)(accuracy * AimScale);

        // A clock that runs backwards (the game's tick wraps) is not a roll.
        static bool Inside(long now, long lastRollMs, int ms) => now >= lastRollMs && now - lastRollMs < ms;
    }
}
