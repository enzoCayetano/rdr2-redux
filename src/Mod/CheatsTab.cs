// The F10 menu's Cheats and Testing tabs (0.10.0): the host's cheats, or a solo player's. Guests never see the tabs;
// every row goes through Cheats or the dev bridge's own mission tools, and says what it did in the mod's own feed line.
using System;
using System.Collections.Generic;
using System.Linq;
using RDR2;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class CheatsTab
    {
        static CoopScript _script;   // the running mod, for the mission tools the dev bridge shares

        public static void Register(CoopScript script, Func<bool> allowed)
        {
            _script = script;
            ServerBrowser.CheatTabShown = allowed;
            Cheats.Allowed = allowed;
            ServerBrowser.Extras.Add(MenuExtra.Switch(() => allowed() ? "God mode" : null, () => Cheats.God, () => SetGod(!Cheats.God), CheatRules.Tab,
                () => "You take no damage. Party moves, missions and going down can't switch it off."));
            foreach (var toggle in CheatRules.Toggles)
            {
                var t = toggle;
                ServerBrowser.Extras.Add(MenuExtra.Switch(
                    () => allowed() ? t.Label : null,
                    () => Cheats.IsOn(t.Key),
                    () =>
                    {
                        bool on = !Cheats.IsOn(t.Key);
                        Cheats.Switch(t.Key, on);
                        Say("Cheats: " + t.Label.ToLowerInvariant() + (on ? " on" : " off"));
                    }, CheatRules.Tab, () => t.Hint));
            }
            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Heal to full" : null,
                () => { Cheats.Heal(); Say("Cheats: health, stamina and Dead Eye"); }, CheatRules.Tab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Clear wanted level and bounty" : null,
                () => { Cheats.ClearWanted(); Say("Cheats: wanted level and bounty cleared"); }, CheatRules.Tab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Set the hour..." : null,
                () => Pick("Set the hour", CheatRules.Hours.Select(h => (h, (Action)(() => { Cheats.SetHour(Array.IndexOf(CheatRules.Hours, h)); Say("Cheats: the hour is " + h); }))).ToList()), CheatRules.Tab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Set the weather..." : null,
                () => Pick("Set the weather", CheatRules.Weathers.Select(w => (w, (Action)(() => { Cheats.SetWeather(w); Say("Cheats: the weather is " + w); }))).ToList()), CheatRules.Tab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Spawn..." : null,
                () => Pick("Spawn", CheatRules.Spawns.Select(p => (p.Label, (Action)(() => Spawn(p)))).ToList()), CheatRules.Tab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Remove spawned: " + Cheats.Spawned : null,
                () => { int n = Cheats.RemoveSpawned(); Say($"Cheats: removed {n} spawned"); }, CheatRules.Tab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Clear the area around you" : null,
                () => { Cheats.ClearArea(50f); Say("Cheats: cleared the area around you"); }, CheatRules.Tab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Give items..." : null,
                () => Pick("Give items", CheatRules.Items.Select(i => (i.Label, (Action)(() => { Cheats.GiveItem(i.Key); Say("Cheats: gave " + i.Label); }))).ToList()), CheatRules.Tab));
            foreach (int cents in CheatRules.CashSteps)
            {
                int step = cents;
                ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Add " + Money.Dollars(step) : null,
                    () => { if (Money.Give(step)) Say($"Cheats: {Money.Dollars(step)} more, {Money.Dollars(Money.Cents)} in all"); else Say("Cheats: the game refused the money"); }, CheatRules.Tab));
            }

            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Teleport to waypoint" : null,
                () => { string why = Cheats.TeleportToWaypoint(); Say(why == null ? "Testing: travelling to the waypoint" : "Testing: " + why); }, CheatRules.TestingTab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Travel to a story mission..." : null,
                PickMission, CheatRules.TestingTab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Fail the current mission" : null,
                () => { string why = _script.FailMission(); Say(why == null ? "Testing: the mission is failing" : "Testing: " + why); }, CheatRules.TestingTab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Cancel mission (fail screen)" : null,
                () => { string why = _script.CancelFailScreen(); Say(why == null ? "Testing: mission cancelled" : "Testing: " + why); }, CheatRules.TestingTab));
        }

        static void PickMission()
        {
            if (!MissionProbe.GlobalsOk) { Say("Testing: the script globals don't match this game: no mission list"); return; }
            var offered = MissionProbe.Offered(out _, out _);
            if (offered.Count == 0) { Say("Testing: this save offers no story missions"); return; }
            var me = Peds.Position(PLAYER.PLAYER_PED_ID());
            Pick("Travel to a story mission", offered.Select(o => (o.name + " (" + (o.at - me).Length().ToString("0") + " m)",
                (Action)(() => { CoopScript.TravelTo(o.at, o.name); Say("Testing: travelling to " + o.name); }))).ToList());
        }

        static void SetGod(bool on)
        {
            Cheats.SetGod(on);
            Say("Cheats: god mode " + (on ? "on" : "off"));
        }

        static void Spawn(CheatRules.SpawnPreset preset)
        {
            var me = Game.Player.Character;
            if (me == null || !me.Exists()) { Say("Cheats: no player yet (loading?)"); return; }
            if (!CheatRules.CanSpawn(Cheats.Spawned, preset.Count)) { Say($"Cheats: {CheatRules.MaxSpawns} spawns at most; remove some first"); return; }
            var made = new List<int>();
            int n = Cheats.Spawn(preset.Key, preset.Count, me.Position + me.ForwardVector * 15f, me.Heading + 180f,
                                 null, null, 0, 20, null, true, made);
            Say(n > 0 ? $"Cheats: spawned {n} x {preset.Key}" : $"Cheats: {preset.Key} won't load (yet?); try again");
        }

        static void Pick(string title, IList<(string label, Action act)> rows) => PickList.Open(title, rows);

        static void Say(string line) { CoopScript.Say(line); CoopScript.Log(line); }
    }
}
