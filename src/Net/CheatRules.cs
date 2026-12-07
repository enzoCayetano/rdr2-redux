// The F10 menu's decisions, kept out of the game so the tests can check them: who may cheat (the host, or
// solo), the toggles and the one line each help shows, the hours, weathers and cash steps the menu offers, the
// spawn presets, and the spawn cap.
using System;
using System.Collections.Generic;
using System.Linq;

namespace RDR2Coop.Net
{
    public static class CheatRules
    {
        public const string Tab = "Cheats", DebugTab = "Debug";
        public const int MaxSpawns = 40, SpawnCount = 3;

        // The Cheats tab's on/off rows (Cheats.Switch): each is re-asserted every tick while on.
        public const string InfiniteAmmo = "INF_AMMO", NoReload = "NO_RELOAD", Cores = "CORES",
                            Horse = "HORSE", NeverWanted = "NEVER_WANTED", SuperMove = "SUPER_MOVE";

        /// <summary>The toggles as the menu lists them, with the one line its help shows.</summary>
        public static readonly (string Key, string Label, string Hint)[] Toggles =
        {
            (InfiniteAmmo, "Infinite ammo", "Your guns never run out of rounds."),
            (NoReload, "No reload", "Your guns never need reloading."),
            (Cores, "Infinite cores", "Health, stamina and Dead Eye cores stay full."),
            (Horse, "Infinite horse", "Your horse's health and stamina stay full."),
            (NeverWanted, "Never wanted", "The law ignores you; no bounty sticks."),
            (SuperMove, "Super jump and fast run", "Jump high and run faster."),
        };

        /// <summary>Cheats are the host's, or a solo player's: a guest's game runs the host's world.</summary>
        public static bool Allowed(bool connected, bool iAmHost) => !connected || iAmHost;

        public static readonly string[] Hours = Enumerable.Range(0, 24).Select(h => h.ToString("00") + ":00").ToArray();

        public static readonly string[] Weathers = { "SUNNY", "CLOUDS", "OVERCAST", "RAIN", "THUNDERSTORM", "FOG", "SNOW", "BLIZZARD" };

        /// <summary>The cash steps as cents, as the game and Money keep it; each fits one Money.Give.</summary>
        public static readonly int[] CashSteps = { 100_00, 1_000_00 };

        /// <summary>What the Give items row can add, by key: only things the mod already gives (SupportInventory).</summary>
        public static readonly (string Key, string Label)[] Items = { ("TONIC", "A tonic (satchel)"), ("AMMO", "200 revolver rounds") };

        /// <summary>A thing the Spawn row can make: one ped of a kind, or one vehicle.</summary>
        public sealed class SpawnPreset
        {
            public string Key, Label, Model, Weapon;
            public bool Hostile, Vehicle;
            public int Count;
        }

        public static readonly SpawnPreset[] Spawns =
        {
            new SpawnPreset { Key = "lawman", Label = "Lawmen", Model = "s_m_m_valdeputy_01", Weapon = "WEAPON_REVOLVER_CATTLEMAN", Hostile = true, Count = SpawnCount },
            new SpawnPreset { Key = "gang", Label = "Gang members", Model = "g_m_m_unibanditos_01", Weapon = "WEAPON_REPEATER_CARBINE", Hostile = true, Count = SpawnCount },
            new SpawnPreset { Key = "townsman", Label = "Townsfolk", Model = "a_m_m_valtownfolk_01", Count = SpawnCount },
            new SpawnPreset { Key = "wolf", Label = "Wolves", Model = "a_c_wolf", Hostile = true, Count = SpawnCount },
            new SpawnPreset { Key = "horse", Label = "A horse", Model = "a_c_horse_morgan_bay", Count = 1 },
            new SpawnPreset { Key = "wagon", Label = "A wagon", Model = "wagon02x", Vehicle = true, Count = 1 },
            new SpawnPreset { Key = "coach", Label = "A stagecoach", Model = "stagecoach001x", Vehicle = true, Count = 1 },
            new SpawnPreset { Key = "cart", Label = "A cart", Model = "cart01", Vehicle = true, Count = 1 },
        };

        static Dictionary<string, SpawnPreset> _byKey;

        public static SpawnPreset Spawn(string key)
        {
            if (_byKey == null) _byKey = Spawns.ToDictionary(s => s.Key, StringComparer.OrdinalIgnoreCase);
            return key != null && _byKey.TryGetValue(key, out var p) ? p : null;
        }

        /// <summary>True when count more spawns fit under the cap (the dev bridge's own limit, now shared).</summary>
        public static bool CanSpawn(int already, int count) => already + count <= MaxSpawns;
    }
}
