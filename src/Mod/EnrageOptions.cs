// Two of enRage's own settings, set from F10 > Settings > enRage (patch 0.7.9, in the private enRage workspace):
// who gets a health word on a name card, and how long a dead nemesis's or bodyguard's card stays up. enRage owns
// the values and saves them to NemesisMod.ini; this side only carries them over the script domain, the way
// EnrageCompanions.cs carries the bodyguards, so enRage's own menu and this page always show the same thing.
using System;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class EnrageOptions
    {
        const string GetKey = "rdr2coop.enrageSettingGet", SetKey = "rdr2coop.enrageSettingSet";
        const string HealthKey = "HealthBars", CardsKey = "FallenCardSeconds";

        /// <summary>Null when the page's rows work here, otherwise why they don't.</summary>
        public static string Blocked()
        {
            if (EnrageLink.StoppedForGuest) return "Only the host's enRage runs in a co-op game.";
            if (!EnrageLink.EnrageHere) return "Needs enRage with its co-op patch.";
            string v = AppDomain.CurrentDomain.GetData("rdr2coop.patch") as string;
            return Version.TryParse(v, out var version) && version >= new Version(0, 7, 9)
                ? null
                : "Needs enRage co-op patch 0.7.9 or newer. Update the mod, then restart the game.";
        }

        /// <summary>enRage's value for one of the two, or -1 when there is nothing to ask.</summary>
        public static int Get(string key)
        {
            try { return AppDomain.CurrentDomain.GetData(GetKey) is Func<string, int> f ? f(key) : -1; }
            catch (Exception e) { CoopScript.Log("enrage setting: " + e.Message); return -1; }
        }

        public static void Set(string key, int value)
        {
            try { (AppDomain.CurrentDomain.GetData(SetKey) as Action<string, int>)?.Invoke(key, value); }
            catch (Exception e) { CoopScript.Log("enrage setting: " + e.Message); CoopScript.Say("Co-op: enRage couldn't change that setting: " + e.Message); }
        }

        public static string HealthText(int v) => SettingsCatalog.HealthText(v);   // no answer (-1) reads as enRage's default

        public static string CardText(int s) => SettingsCatalog.CardText(s);

        /// <summary>With the card time Off a dead man's card doesn't stay, so the co-op mod says who died again.</summary>
        public static bool CardsOff
        {
            get
            {
                if (Blocked() != null) return false;
                return Get(CardsKey) == 0;
            }
        }

        /// <summary>The page's two rows (SettingsTab.Register): a list of choices each, Enter picks and saves.</summary>
        public static void Register()
        {
            ServerBrowser.Extras.Add(MenuExtra.Open(
                () => "Health on name cards: " + HealthText(Get(HealthKey)),
                () => Health(),
                MenuExtra.Settings,
                () => "A word under a name card while its man is hurt: Grazed, Wounded, Badly hurt, or Bleeding out while a bodyguard is down. enRage's own setting.",
                Blocked, category: SettingsCatalog.Enrage));
            ServerBrowser.Extras.Add(MenuExtra.Open(
                () => "Dead man's card: " + CardText(Get(CardsKey)),
                () => Cards(),
                MenuExtra.Settings,
                () => "How long a nemesis's or bodyguard's name card stays up after he dies. Off: no skull card, and a line says he died. enRage's own setting.",
                Blocked, category: SettingsCatalog.Enrage));
        }

        static void Health()
        {
            var rows = new System.Collections.Generic.List<(string, Action)>();
            for (int i = 0; i < SettingsCatalog.HealthChoices.Length; i++)
            {
                int v = i;
                rows.Add((SettingsCatalog.HealthChoices[i], () => { Set(HealthKey, v); CoopScript.Log($"settings: enRage {HealthKey} = {v} (F10 > Settings)"); CoopScript.Say("enRage: health on name cards: " + HealthText(v)); }));
            }
            PickList.Open("Health on name cards", rows, null, "enRage's setting, also in its own menu");
        }

        static void Cards()
        {
            var rows = new System.Collections.Generic.List<(string, Action)>();
            foreach (int choice in SettingsCatalog.CardChoices)
            {
                int s = choice;
                rows.Add((CardText(s), () => { Set(CardsKey, s); CoopScript.Log($"settings: enRage {CardsKey} = {s} (F10 > Settings)"); CoopScript.Say("enRage: dead man's card: " + CardText(s)); }));
            }
            PickList.Open("Dead man's card", rows, null, "Seconds it stays up after a nemesis or a bodyguard dies");
        }
    }
}
