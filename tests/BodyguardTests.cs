using System;
using RDR2Coop.Net;

static class BodyguardTests
{
    public static void Run(Action<bool, string> check)
    {
        check(BodyguardRules.Alone(false, false, false, 0) && BodyguardRules.Alone(true, false, false, 3) && BodyguardRules.Alone(true, true, true, 1),
            "no link, a dropped link, or a host with a roster of one counts as alone");
        check(!BodyguardRules.Alone(true, true, false, 1), "a guest is never alone, even as the only one in the session");
        check(!BodyguardRules.Alone(true, true, true, 2), "a second player in the roster is not alone");

        // Winter clothes: on in the cold, off once it warms up, and no flicker in between.
        check(BodyguardRules.WantsWinter(false, -10f), "freezing puts his winter clothes on");
        check(!BodyguardRules.WantsWinter(false, 10f), "warm weather leaves them off");
        check(!BodyguardRules.WantsWinter(false, 1.5f), "between the marks they stay off if they were off");
        check(BodyguardRules.WantsWinter(true, 1.5f), "between the marks they stay on if they were on");
        check(!BodyguardRules.WantsWinter(true, 3.1f), "above the warm mark they come off");
        check(BodyguardRules.WantsWinter(false, 0f), "exactly 0 °C is cold enough");

        check(!BodyguardRules.MayTarget(MissionRole.Ally, false, false), "never targets a mapped ally");
        check(!BodyguardRules.MayTarget(MissionRole.None, true, false), "a guessed ally is not a target");
        check(BodyguardRules.MayTarget(MissionRole.Enemy, false, false), "targets a mapped enemy");
        check(BodyguardRules.MayTarget(MissionRole.Enemy, true, false), "the map wins over the friendly guess");
        check(BodyguardRules.MayTarget(MissionRole.None, false, false), "an unmapped, unfriendly ped is a target");
        check(BodyguardRules.MayTarget(MissionRole.None, false, true), "an unmapped man fighting us is a target");
        check(BodyguardRules.MayTarget(MissionRole.Ally, true, true), "a mission ally who fights us is fair game (the bar brawl)");
        check(BodyguardRules.MayTarget(MissionRole.Enemy, true, true), "a mapped enemy fighting us stays a target");

        var hold = new HoldFire();
        hold.Update(false, false);
        check(hold.MayEngage, "outside a mission it engages on its own");
        hold.Update(true, false);
        check(!hold.MayEngage, "in a mission it waits until the player starts the fight");
        hold.Update(true, true);
        check(hold.MayEngage, "the player shooting or getting hurt lets it fight");
        hold.Update(true, false);
        check(hold.MayEngage, "once let loose in a mission it stays let loose");
        hold.Update(true, true);
        hold.Update(false, true);
        hold.Update(true, false);
        check(!hold.MayEngage, "a new mission resets the latch");

        // His horse spawns well behind the player, never on top of him (reported 5 Dec).
        bool far = true, spread = true;
        var seen = new System.Collections.Generic.HashSet<string>();
        for (int slot = 0; slot < GuardRules.MaxMen; slot++)
            for (int attempt = 0; attempt < 3; attempt++)
            {
                var (x, y) = GuardRules.HorseSpot(slot, attempt);
                if (Math.Sqrt(x * x + y * y) < GuardRules.HorseMinAway) far = false;
                if (slot == 0) spread &= seen.Add($"{x}|{y}");
            }
        check(far, "his horse spawns at least 6 m from the player on every try");
        check(spread, "the three men's horses come from three different spots");
        check(Math.Sqrt(GuardRules.HorseSpot(0, 2).x * GuardRules.HorseSpot(0, 2).x
            + GuardRules.HorseSpot(0, 2).y * GuardRules.HorseSpot(0, 2).y) >= 15f, "the last fallback is well behind");

        // Revive: the first down is a scare, the second within a game day puts him out.
        check(GuardRules.Revive(0, 5000) == ReviveFate.BackUp, "the first down gets him back on his feet");
        check(GuardRules.Revive(5000, 5100) == ReviveFate.LaidUp, "a second down within the day lays him up");
        check(GuardRules.Revive(5000, 5000 + GuardRules.LaidUpMinutes) == ReviveFate.BackUp, "a day later he gets the second chance again");
        check(GuardRules.Revive(5000, 100) == ReviveFate.BackUp, "a clock that jumped back never costs him the chance");

        // BodyguardWeapons: one setting for the crew, and the gun in his hands follows it.
        check(BodyguardRules.ParseWeapons("Sidearm") == BodyguardRules.GuardWeapons.Sidearm
            && BodyguardRules.ParseWeapons(" fists ") == BodyguardRules.GuardWeapons.Fists
            && BodyguardRules.ParseWeapons("nonsense") == BodyguardRules.GuardWeapons.All
            && BodyguardRules.ParseWeapons(null) == BodyguardRules.GuardWeapons.All, "the weapons setting parses loosely, All otherwise");
        check(BodyguardRules.WantedWeapon(BodyguardRules.GuardWeapons.Fists, BodyguardRules.Threat.Gun, true, false, 0) == BodyguardRules.HeldWeapon.Knife,
            "Fists mode never draws a gun");
        check(BodyguardRules.WantedWeapon(BodyguardRules.GuardWeapons.All, BodyguardRules.Threat.Gun, false, false, 0) == BodyguardRules.HeldWeapon.LongGun,
            "right after a fight the gun is still in his hand");
        check(BodyguardRules.WantedWeapon(BodyguardRules.GuardWeapons.All, BodyguardRules.Threat.Gun, false, false, BodyguardRules.HolsterAfterMs) == BodyguardRules.HeldWeapon.Unarmed,
            "idle for the wait: the gun is holstered");
        check(BodyguardRules.WantedWeapon(BodyguardRules.GuardWeapons.All, BodyguardRules.Threat.Gun, true, false, 0) == BodyguardRules.HeldWeapon.LongGun,
            "fighting on foot: the long gun");
        check(BodyguardRules.WantedWeapon(BodyguardRules.GuardWeapons.All, BodyguardRules.Threat.Gun, true, true, 0) == BodyguardRules.HeldWeapon.Sidearm,
            "fighting in the saddle: the sidearm");
        check(BodyguardRules.WantedWeapon(BodyguardRules.GuardWeapons.Sidearm, BodyguardRules.Threat.Gun, true, false, 0) == BodyguardRules.HeldWeapon.Sidearm,
            "Sidearm mode: never the long gun");

        // Fists first: he matches what the enemy does (asked for, 6 Dec).
        check(BodyguardRules.WantedWeapon(BodyguardRules.GuardWeapons.All, BodyguardRules.Threat.Fists, true, false, 0) == BodyguardRules.HeldWeapon.Unarmed,
            "a fist fight stays a fist fight");
        check(BodyguardRules.WantedWeapon(BodyguardRules.GuardWeapons.All, BodyguardRules.Threat.Blade, true, false, 0) == BodyguardRules.HeldWeapon.Knife,
            "a blade gets his knife");
        check(BodyguardRules.WantedWeapon(BodyguardRules.GuardWeapons.Fists, BodyguardRules.Threat.Gun, true, false, 0) == BodyguardRules.HeldWeapon.Knife,
            "Fists mode answers a gun with the knife at most");
        check(BodyguardRules.ThreatOf(true, false, false) == BodyguardRules.Threat.Gun, "a shot is a gun");
        check(BodyguardRules.ThreatOf(false, true, false) == BodyguardRules.Threat.Gun, "a gun out is a gun");
        check(BodyguardRules.ThreatOf(false, false, true) == BodyguardRules.Threat.Blade, "a blade out is a blade");
        check(BodyguardRules.ThreatOf(false, false, false) == BodyguardRules.Threat.Fists, "fists are fists");
        check(BodyguardRules.Raise(BodyguardRules.Threat.Gun, BodyguardRules.Threat.Fists) == BodyguardRules.Threat.Gun,
            "a holstered gun doesn't calm the fight");
        check(BodyguardRules.Settle(BodyguardRules.Threat.Gun, false, BodyguardRules.HolsterAfterMs) == BodyguardRules.Threat.Fists,
            "quiet for the wait: back to fists");
        check(BodyguardRules.Settle(BodyguardRules.Threat.Gun, true, 99999) == BodyguardRules.Threat.Gun,
            "a fight still on keeps the level");
        check(BodyguardRules.Settle(BodyguardRules.Threat.Gun, false, 0) == BodyguardRules.Threat.Gun,
            "the quiet clock starts when the fight does not");
        check(BodyguardRules.ThreatStep(BodyguardRules.Threat.Fists, BodyguardRules.Threat.Gun, false,
            BodyguardRules.HolsterAfterMs) == BodyguardRules.Threat.Gun,
            "a gun drawn into a quiet fight raises the level in the same tick");
        check(BodyguardRules.ThreatStep(BodyguardRules.Threat.Blade, BodyguardRules.Threat.Fists, true, 0) == BodyguardRules.Threat.Blade,
            "a blade put away mid-fight keeps the level");
        check(BodyguardRules.ThreatStep(BodyguardRules.Threat.Blade, BodyguardRules.Threat.Fists, false,
            BodyguardRules.HolsterAfterMs) == BodyguardRules.Threat.Fists,
            "a quiet fight with nothing seen settles back to fists");
        check(BodyguardRules.KitFor(BodyguardRules.GuardWeapons.All, BodyguardRules.Threat.Fists) == (false, false, false),
            "a fist fight: no kit at all");
        check(BodyguardRules.KitFor(BodyguardRules.GuardWeapons.All, BodyguardRules.Threat.Blade) == (true, false, false),
            "a blade: only the knife");
        check(BodyguardRules.KitFor(BodyguardRules.GuardWeapons.All, BodyguardRules.Threat.Gun) == (true, true, true),
            "a gun: the whole kit");
        check(BodyguardRules.KitFor(BodyguardRules.GuardWeapons.Sidearm, BodyguardRules.Threat.Gun) == (true, true, false),
            "Sidearm mode: no long gun in the kit");
        check(BodyguardRules.KitFor(BodyguardRules.GuardWeapons.Fists, BodyguardRules.Threat.Gun) == (true, false, false),
            "Fists mode: a gun in the enemy's hands still leaves him only the knife");
        check(BodyguardRules.FollowGap(BodyguardOrder.Follow, 0, false) == 6f, "he follows at 6 m");
        check(BodyguardRules.FollowGap(BodyguardOrder.Follow, 2, false) == 9f, "each man adds 1.5 m");
        check(BodyguardRules.FollowGap(BodyguardOrder.Close, 2, true) == 2f, "close is still 2 m");
        check(BodyguardRules.FollowGap(BodyguardOrder.Follow, 0, true) == 10f, "behind a wagon the gap opens up");
        check(BodyguardRules.FollowGap(BodyguardOrder.Far, 0, false) == 15f, "keep your distance: 15 m");
        check(BodyguardRules.FollowGap(BodyguardOrder.Far, 2, false) == 18f, "keep your distance gives each man room too");
        check(BodyguardRules.FollowGap(BodyguardOrder.Far, 1, true) == 27f, "keep your distance behind a wagon: 25 m and room");
        check(BodyguardRules.FollowGap(BodyguardOrder.Mount, 1, true) == 12f, "behind a wagon he keeps clear of it");

        var rng = new Random(7);
        var name = BodyguardRules.PickName(rng);
        var words = name.Split(' ');
        check(words.Length == 2 && Array.IndexOf(BodyguardRules.FirstNames, words[0]) >= 0
            && Array.IndexOf(BodyguardRules.LastNames, words[1]) >= 0, "a picked name is a known first and last name");
        var names = new System.Collections.Generic.HashSet<string>();
        for (int i = 0; i < 200; i++) names.Add(BodyguardRules.PickName(rng));
        check(names.Count >= 10, "200 picks give many different names, so the pick is random");

        for (int i = 0; i < 200; i++)
        {
            var (sidearm, longGun) = BodyguardRules.PickLoadout(rng);
            if (Array.IndexOf(BodyguardRules.Sidearms, sidearm) < 0 || Array.IndexOf(BodyguardRules.LongGuns, longGun) < 0)
            {
                check(false, "a picked loadout comes from the kit lists");
                break;
            }
            if (i == 199) check(Array.IndexOf(BodyguardRules.Sidearms, longGun) < 0, "the long gun is never a sidearm");
        }
    }
}
