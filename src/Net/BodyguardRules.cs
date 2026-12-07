// The bodyguard's rules (src/Mod/Bodyguard.cs uses them): who may hire one, when it leaves, what it may shoot,
// whether it may start a fight in a story mission, and what name and kit each hire gets. Pure: no game calls.
using System;
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    // What the bodyguard has been told to do. Attack carries no target: the game code asks the player's aim.
    public enum BodyguardOrder : byte { Follow, Hold, Attack, Close, Mount, Far }

    public static class BodyguardRules
    {
        public const int WalkAwayMs = 15000;         // deleted after this even if still nearby
        public const float GoneDistance = 60f;       // deleted once this far from the player and off screen

        public const float ColdCelsius = 0f;         // the spot this cold and he wants winter clothes
        public const float WarmCelsius = 3f;         // and this warm before he takes them off again

        /// <summary>Winter clothes on below 0 °C and off above 3 °C; in between he keeps what he has, so riding
        /// along the snow line does not have him changing clothes every few seconds.</summary>
        public static bool WantsWinter(bool wearingWinter, float celsius) =>
            celsius <= ColdCelsius || wearingWinter && celsius <= WarmCelsius;

        // Outer winter articles copied from the player's own outfit, read off the game's own categories while
        // wearing a winter coat in the cold: the coat and the gloves. A hat is not listed because the game hands
        // that category back as a hash this build has not named yet.
        public static readonly uint[] WinterArticles = { 0x3EDBFBFDu, 0xFA59D35Eu };

        public static bool IsWinterArticle(uint category)
        {
            for (int i = 0; i < WinterArticles.Length; i++)
                if (WinterArticles[i] == category) return true;
            return false;
        }

        // Alone: nobody else is in our game, and we are not a guest in someone else's. No link at all (solo or a
        // failed connection) counts, and so does hosting with an empty roster. The bodyguard exists for this only.
        public static bool Alone(bool linked, bool connected, bool host, int rosterCount) =>
            !linked || !connected || host && rosterCount <= 1;

        // The mission map decides when it knows the ped; the friendly guess (OwnedWorld.MissionAlly) decides otherwise.
        // Anyone fighting us is fair game either way: a mission's own man can turn on us (the bar brawl). Guests
        // already hit an ally who is hostile (Net/MissionMap.cs, MissionHit.ByMap); this is the same idea, narrowed
        // to a man actually in a fight with us.
        public static bool MayTarget(MissionRole mapped, bool fallbackAlly, bool hostile) =>
            hostile || mapped == MissionRole.Enemy || (mapped == MissionRole.None && !fallbackAlly);

        // Names a hire could have: Western, not the game's own characters, so nobody mistakes him for Arthur or Dutch.
        public static readonly string[] FirstNames =
        {
            "Silas", "Jebediah", "Amos", "Eli", "Clayton", "Wyatt", "Virgil", "Abner", "Ezra", "Cyrus",
            "Hollis", "Jesse", "Boone", "Otis", "Luther", "Josiah", "Rufus", "Calvin", "Ward", "Thaddeus",
            "Gideon", "Levi", "Nathaniel", "Emmett", "Harlan", "Tobias", "Zeke", "Augustus", "Wesley", "Roy",
        };
        public static readonly string[] LastNames =
        {
            "Crowe", "McCready", "Hale", "Barlow", "Whitlock", "Granger", "Pike", "Colter", "Shaw", "Hatcher",
            "Doyle", "Kincaid", "Ransom", "Tolliver", "Briggs", "Cutler", "Garrity", "Holloway", "Pruitt", "Slade",
            "Tate", "Voss", "Wheeler", "Yates", "Bannon", "Cobb", "Dunmore", "Fenton", "Gault", "Mercer",
        };

        // What a hire may carry. The long guns are all strong and him holding one is what the kit is for; the sidearm
        // is the fallback while riding, where the game puts a small gun in his hand.
        public static readonly string[] Sidearms =
        {
            "WEAPON_REVOLVER_CATTLEMAN", "WEAPON_REVOLVER_SCHOFIELD", "WEAPON_REVOLVER_DOUBLEACTION",
            "WEAPON_PISTOL_VOLCANIC", "WEAPON_PISTOL_MAUSER",
        };
        public static readonly string[] LongGuns =
        {
            "WEAPON_REPEATER_CARBINE", "WEAPON_REPEATER_WINCHESTER", "WEAPON_REPEATER_HENRY",
            "WEAPON_RIFLE_SPRINGFIELD", "WEAPON_SHOTGUN_PUMP",
        };
        public const string Knife = "WEAPON_MELEE_KNIFE";

        // What he may carry, one setting for the whole crew ([Gameplay] BodyguardWeapons): All, Sidearm (no long
        // gun), Fists (no guns). Holstered when nothing is happening.
        public enum GuardWeapons : byte { All, Sidearm, Fists }
        public enum HeldWeapon : byte { Unarmed, Sidearm, LongGun, Knife }
        // What the enemy brings, smallest first: he matches it, and a level once raised stays until the fight is quiet.
        public enum Threat : byte { Fists, Blade, Gun }
        public const int HolsterAfterMs = 5000;   // this long out of the fight and the gun goes away

        /// <summary>BodyguardWeapons: "Sidearm..." and "Fists..." are matched loosely; anything else is All.</summary>
        public static GuardWeapons ParseWeapons(string text)
        {
            string s = text == null ? "" : text.Trim();
            if (s.StartsWith("side", StringComparison.OrdinalIgnoreCase)) return GuardWeapons.Sidearm;
            if (s.StartsWith("fist", StringComparison.OrdinalIgnoreCase)) return GuardWeapons.Fists;
            return GuardWeapons.All;
        }

        /// <summary>The weapon he holds: none while nothing is happening, fists against fists, the knife against a
        /// blade (or ever in Fists mode), and the long gun on foot or the sidearm in the saddle against a gun.</summary>
        public static HeldWeapon WantedWeapon(GuardWeapons mode, Threat threat, bool fighting, bool mounted, long idleMs)
        {
            if (!fighting && idleMs >= HolsterAfterMs) return HeldWeapon.Unarmed;
            if (threat == Threat.Fists) return HeldWeapon.Unarmed;
            if (threat == Threat.Blade || mode == GuardWeapons.Fists) return HeldWeapon.Knife;
            return mounted || mode == GuardWeapons.Sidearm ? HeldWeapon.Sidearm : HeldWeapon.LongGun;
        }

        /// <summary>What the enemy does, as the level he answers: a shot or a gun or bow out is Gun, any other melee
        /// weapon out is Blade, and fists are Fists.</summary>
        public static Threat ThreatOf(bool shooting, bool holdsGun, bool holdsBlade) =>
            shooting || holdsGun ? Threat.Gun : holdsBlade ? Threat.Blade : Threat.Fists;

        public static Threat Raise(Threat current, Threat seen) => seen > current ? seen : current;

        /// <summary>A level once raised stays for the fight: only this long with nothing happening brings it back.</summary>
        public static Threat Settle(Threat current, bool fighting, long idleMs) =>
            !fighting && idleMs >= HolsterAfterMs ? Threat.Fists : current;

        /// <summary>One tick of the level: the quiet clock settles the old level first, then what the enemy is holding
        /// now raises it. The other order drops a gun drawn at the start of a fight straight back to Fists.</summary>
        public static Threat ThreatStep(Threat current, Threat seen, bool fighting, long idleMs) =>
            Raise(Settle(current, fighting, idleMs), seen);

        /// <summary>Which weapons he may carry at this level. A weapon he doesn't carry cannot be drawn by the
        /// game's own combat AI, so the kit is the only lever that holds.</summary>
        public static (bool knife, bool sidearm, bool longGun) KitFor(GuardWeapons mode, Threat threat) =>
            (threat >= Threat.Blade, threat == Threat.Gun && mode != GuardWeapons.Fists,
                threat == Threat.Gun && mode == GuardWeapons.All);

        /// <summary>How far behind the player he follows: close or far when told, wider behind a wagon so he doesn't
        /// clip it, and 1.5 m per extra man so the crew does not stack up.</summary>
        public static float FollowGap(BodyguardOrder order, int slot, bool behindWagon) =>
            order == BodyguardOrder.Close ? 2f
            : order == BodyguardOrder.Far ? (behindWagon ? 25f + 2f * slot : 15f + 1.5f * slot)
            : (behindWagon ? 10f + 2f * slot : 6f + 1.5f * slot);

        public static string PickName(Random r) =>
            FirstNames[r.Next(FirstNames.Length)] + " " + LastNames[r.Next(LastNames.Length)];

        // A name no living or fallen man already has; null after 50 draws (900 possible names, so only a full
        // roster of the same kinds of names could do it).
        public static string UniqueName(Random r, ICollection<string> taken)
        {
            for (int i = 0; i < 50; i++)
            {
                string name = PickName(r);
                if (taken == null || !taken.Contains(name)) return name;
            }
            return null;
        }

        public static (string sidearm, string longGun) PickLoadout(Random r) =>
            (Sidearms[r.Next(Sidearms.Length)], LongGuns[r.Next(LongGuns.Length)]);
    }

    // In a story mission the bodyguard never starts a fight: it fights once the player has fired or been hurt in
    // this mission, and stays let loose until the mission ends. Outside a mission it engages on its own.
    public sealed class HoldFire
    {
        bool _inMission, _letLoose;

        public bool MayEngage => !_inMission || _letLoose;

        public void Update(bool inMission, bool playerShotOrHurt)
        {
            if (inMission && !_inMission) _letLoose = false;   // a new mission starts quiet
            if (inMission && playerShotOrHurt) _letLoose = true;
            _inMission = inMission;
        }
    }
}
