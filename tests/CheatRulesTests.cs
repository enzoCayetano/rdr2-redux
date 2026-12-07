using System;
using System.Linq;
using RDR2Coop.Net;

// The F10 Cheats tab's decisions, kept out of the game so they can be checked here: who may cheat at all, the
// values the menu offers, and the spawn cap that keeps a held Enter from flooding the world.
static class CheatRulesTests
{
    public static void Run(Action<bool, string> check)
    {
        check(CheatRules.Allowed(connected: false, iAmHost: false), "solo may cheat");
        check(CheatRules.Allowed(connected: true, iAmHost: true), "a connected host may cheat");
        check(!CheatRules.Allowed(connected: true, iAmHost: false), "a connected guest may not");
        check(CheatRules.Hours.Length == 24 && CheatRules.Hours[0] == "00:00" && CheatRules.Hours[23] == "23:00", "24 hour labels");
        check(CheatRules.Weathers.Length >= 5 && CheatRules.Weathers.Contains("SUNNY"), "weather names");
        check(CheatRules.CashSteps.All(c => c > 0 && c <= 10_000_00), "every cash step fits one Money move");
        check(CheatRules.Spawn("lawman") != null && CheatRules.Spawn("LAWMAN") != null, "spawn kinds are case-insensitive");
        check(CheatRules.Spawn("nope") == null, "an unknown kind is null");
        check(CheatRules.Spawns.All(s => s.Model.Length > 0 && s.Label.Length > 0), "every preset is labelled and has a model");
        check(CheatRules.Spawns.Count(s => s.Vehicle) >= 2 && CheatRules.Spawns.Count(s => !s.Vehicle) >= 4, "peds and vehicles");
        check(!CheatRules.CanSpawn(40, 1) && CheatRules.CanSpawn(37, 3) && !CheatRules.CanSpawn(38, 3), "the cap is 40");
        check(CheatRules.Items.Length >= 2 && CheatRules.Items.All(i => i.Key.Length > 0 && i.Label.Length > 0), "the item list");
        check(CheatRules.DebugTab != CheatRules.Tab && CheatRules.DebugTab.Length > 0, "Testing has its own tab");
        check(CheatRules.Toggles.Length >= 6, "the toggle list");
        check(CheatRules.Toggles.Select(t => t.Key).Distinct().Count() == CheatRules.Toggles.Length, "toggle keys are unique");
        check(CheatRules.Toggles.All(t => t.Key.Length > 0 && t.Label.Length > 0 && t.Hint.Length > 0), "every toggle is labelled and hinted");
    }
}
