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

        /// <summary>[Testing] DebugTools=Yes: the Debug tab also shows the tools that used to live behind [Keys] lines.</summary>
        public static bool DebugTools;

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
                () => { int n = Cheats.RemoveSpawned(); Say($"Cheats: removed {n} spawned"); }, CheatRules.Tab, hold: true));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Clear the area around you" : null,
                () => { Cheats.ClearArea(50f); Say("Cheats: cleared the area around you"); }, CheatRules.Tab, hold: true));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Give items..." : null,
                () => Pick("Give items", CheatRules.Items.Select(i => (i.Label, (Action)(() => { Cheats.GiveItem(i.Key); Say("Cheats: gave " + i.Label); }))).ToList()), CheatRules.Tab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Add money..." : null,
                () => Pick("Add money", CheatRules.CashSteps.Select(c => (Money.Dollars(c), (Action)(() =>
                {
                    if (Money.Give(c)) Say($"Cheats: {Money.Dollars(c)} more, {Money.Dollars(Money.Cents)} in all");
                    else Say("Cheats: the game refused the money");
                }))).ToList(), "Up to $10,000 a press; the game caps you at $1,000,000."), CheatRules.Tab));

            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Teleport to waypoint" : null,
                () => { string why = Cheats.TeleportToWaypoint(); Say(why == null ? "Debug: travelling to the waypoint" : "Debug: " + why); }, CheatRules.DebugTab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Travel to a story mission..." : null,
                PickMission, CheatRules.DebugTab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Fail the current mission" : null,
                () => { string why = _script.FailMission(); Say(why == null ? "Debug: the mission is failing" : "Debug: " + why); }, CheatRules.DebugTab, hold: true));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => allowed() ? "Cancel mission (fail screen)" : null,
                () => { string why = _script.CancelFailScreen(); Say(why == null ? "Debug: mission cancelled" : "Debug: " + why); }, CheatRules.DebugTab, hold: true));

            // The rest are the tools that used to live behind [Keys] lines: shown only with [Testing] DebugTools=Yes.
            Func<string, string> dbg = label => DebugTools && allowed() ? label : null;
            ServerBrowser.Extras.Add(MenuExtra.Do(() => dbg("Spawn a wagon"), () => _script.DebugSpawnWagon(), CheatRules.DebugTab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => dbg("Spawn a train"), () => _script.DebugSpawnTrain(), CheatRules.DebugTab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => dbg("Set the clock"), () => _script.DebugSetClock(), CheatRules.DebugTab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => dbg("Poker: next player folds"), () => Say(PokerWatch.ArmFold()), CheatRules.DebugTab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => dbg("Poker: next hand from the mod's deck"), () => Say(PokerWatch.ArmDeck()), CheatRules.DebugTab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => dbg("Poker: a player leaves after this hand"), () => Say(PokerWatch.SendAway()), CheatRules.DebugTab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => dbg("Play the cutscene test"), () => _script.DebugPlayCutscene(0), CheatRules.DebugTab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => dbg("Play the conversation test"), () => _script.DebugPlayConversation(0), CheatRules.DebugTab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => dbg("Save probe (softsave round trip)"), () => _script.DebugSoftsave.Probe(0), CheatRules.DebugTab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => dbg("Dump this world's save"), () => _script.DebugSoftsave.Dump(), CheatRules.DebugTab));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => dbg("Inject the dumped world"),
                () => { if (_script.DebugSoftsave.LoadInject()) _script.DebugSoftsave.Probe(0); }, CheatRules.DebugTab, hold: true));
            ServerBrowser.Extras.Add(MenuExtra.Do(() => dbg("Show co-op status"), () => _script.DebugShowStatus(), CheatRules.DebugTab));
            ServerBrowser.Extras.Add(MenuExtra.Switch(() => dbg("Poker trace"),
                () => PokerWatch.On, () => SettingsTab.Save("Testing", "PokerTrace", PokerWatch.On ? "No" : "Yes"), CheatRules.DebugTab,
                () => "Records the game's own poker to scripts\\RDR2Coop.poker.log."));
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

        static void Pick(string title, IList<(string label, Action act)> rows, string note = null) => PickList.Open(title, rows, null, note);

        static void Say(string line) { CoopScript.Say(line); CoopScript.Log(line); }
    }
}
