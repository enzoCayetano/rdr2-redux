// F10 > Settings (2 Dec 2026, the author: "set settings on the fly via the F10 menu"): the everyday settings of
// scripts\RDR2Coop.ini as menu rows (no password row: hosting asks for one each time, and [Coop] Password is the
// last joined game's). Enter flips an on/off row (the menu stays open) or asks for a text; each change is
// written to the ini at once (Ini.Set, comments kept) and the on/off ones take effect straight away. Name, room and
// hosting settings are read when you next join or host. Settings that touch story saves (HostWorld,
// OwnMissionsAsGuest) and the testing ones stay in the file only.
using System;
using System.Collections.Generic;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class SettingsTab
    {
        static string _path;
        static Ini _ini;
        static Action<Ini> _apply;

        public const int NameChars = 24, RoomChars = 40;

        /// <summary>Adds the rows. apply: re-reads the on/off settings into the mod (CoopScript's Visuals/Sync/Extras/Games.Load).</summary>
        public static void Register(string iniPath, Action<Ini> apply)
        {
            _path = iniPath; _apply = apply; _ini = Ini.Load(iniPath);
            Text("Coop", "Name", "Your name", NameChars, () => "Shown to the other players. Takes effect when you next join or host.");
            Text("Coop", "RoomName", "Your game's name", RoomChars, () => "When you host: its name in the Games tab (empty = \"<your name>'s game\"). Takes effect when you next host.");
            foreach (var t in SettingsCatalog.Toggles)
            {
                var row = t;
                if (row.Category == SettingsCatalog.BodyguardTab) continue;   // the Bodyguards tab's own switch
                ServerBrowser.Extras.Add(MenuExtra.Switch(() => row.Label, () => On(row), () => Flip(row), MenuExtra.Settings,
                    () => row.Help + (row.NextGame ? " Takes effect when you next host or join." : ""), category: row.Category));
            }
            EnrageOptions.Register();
        }

        static void Text(string section, string key, string label, int max, Func<string> help)
        {
            ServerBrowser.Extras.Add(MenuExtra.Do(() =>
            {
                string v = _ini.Get(section, key, "");
                return label + ": " + (v.Length == 0 ? "(none)" : v);
            }, () => PickList.AskFor(label, "Type it, then Enter (Esc keeps the old one)", false, max, v =>
            {
                if (v == null) return;
                v = Clean(v, max);
                if (key == "Name" && v.Length == 0) { CoopScript.Say("Co-op: a name can't be empty"); return; }
                if (Save(section, key, v)) CoopScript.Say("Co-op: " + label + ": " + (v.Length == 0 ? "(none)" : v));
            }), MenuExtra.Settings, help, category: SettingsCatalog.Profile));
        }

        /// <summary>One line, trimmed, no ini-breaking characters, at most max characters.</summary>
        public static string Clean(string v, int max)
        {
            var s = new System.Text.StringBuilder();
            foreach (char c in v ?? "") if (c >= ' ' && c != '\u007f') s.Append(c);
            string r = s.ToString().Trim();
            return r.Length > max ? r.Substring(0, max).Trim() : r;
        }

        static bool On(SettingDef t) => IsOn(_ini.Get(t.Section, t.Key, ""), t.Default);

        /// <summary>Re-read the file and apply it (a switch flipped here, or the file edited by hand and reloaded).</summary>
        public static void Reload()
        {
            _ini = Ini.Load(_path);
            _apply?.Invoke(_ini);
        }

        /// <summary>The [Keys] section as the file lists it, for the Misc tab's Keys... list.</summary>
        public static IList<KeyValuePair<string, string>> KeysIni() => Ini.Load(_path).Section("Keys");

        /// <summary>Read the way the mod reads it: empty = the default; a default-on setting is off only for "No...",
        /// a default-off one is on only for "Yes...".</summary>
        public static bool IsOn(string v, bool fallback)
        {
            v = (v ?? "").Trim();
            if (v.Length == 0) return fallback;
            return fallback ? !v.StartsWith("n", StringComparison.OrdinalIgnoreCase) : v.StartsWith("y", StringComparison.OrdinalIgnoreCase);
        }

        static void Flip(SettingDef t)
        {
            bool now = !On(t);
            if (Save(t.Section, t.Key, now ? "Yes" : "No")) CoopScript.Log($"settings: {t.Section} {t.Key} = {(now ? "Yes" : "No")} (F10 > Settings)");
        }

        /// <summary>Writes one setting and applies the file again (false: couldn't, and the player was told).
        /// Before Register (no file yet) nothing is written.</summary>
        public static bool Save(string section, string key, string value)
        {
            if (_path == null) return false;
            try
            {
                Ini.Set(_path, section, new Dictionary<string, string> { { key, value } });
                _ini = Ini.Load(_path);
                _apply?.Invoke(_ini);
                return true;
            }
            catch (Exception e)
            {
                CoopScript.Log("settings: couldn't save " + key + " (" + e.Message + ")");
                CoopScript.Say("Co-op: couldn't save the setting: " + e.Message);
                return false;
            }
        }
    }
}
