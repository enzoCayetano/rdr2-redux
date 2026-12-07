// Install mistakes the log alone would hide from the player, said on screen once the game is up. The ones
// the loader and CoopScript already fix or report (two copies of the mod, ScriptHookRDRDotNet.asi) aren't here.
using System.IO;

namespace RDR2Coop.Net
{
    public static class InstallCheck
    {
        // Where people put the settings by mistake: the game folder itself, or the unpacked download's own folder.
        static readonly string[] Misplaced = { "RDR2Coop.ini", Path.Combine("RDR2Redux", "scripts", "RDR2Coop.ini"), Path.Combine("RDR2Redux", "RDR2Coop.ini"), Path.Combine("RDR2-Coop", "scripts", "RDR2Coop.ini"), Path.Combine("RDR2-Coop", "RDR2Coop.ini") };

        /// <summary>
        /// The runtime file a FileNotFoundException names, "System.Foo.dll", or null when it isn't one of the mod's
        /// own .NET runtime files. From BigCheeseThe3st/rdr2-coop 0.9.1-beta.7: six players had one go missing.
        /// </summary>
        public static string MissingRuntimeDll(string exceptionFileName)
        {
            if (exceptionFileName == null || !exceptionFileName.StartsWith("System.", System.StringComparison.Ordinal)) return null;
            return exceptionFileName.Split(',')[0] + ".dll";
        }

        /// <summary>What the player should fix, or null when the install looks right.</summary>
        public static string Problem(string gameDir, bool iniFound, string password, bool runServer, string key = "F10")
        {
            if (!iniFound)
            {
                foreach (var rel in Misplaced)
                    if (gameDir != null && File.Exists(Path.Combine(gameDir, rel)))
                        return $"Co-op: your settings are in {rel}, so the mod can't see them. Move RDR2Coop.ini into the game's scripts folder, or run RDR2ReduxSetup.exe.";
                return "Co-op: no settings file (scripts\\RDR2Coop.ini in the game folder). Run RDR2ReduxSetup.exe from the download, or copy its scripts\\RDR2Coop.ini there.";
            }
            if (string.IsNullOrEmpty(password))
                return runServer
                    ? $"Co-op: no room password set, so nobody can join you. Press {key}, pick your own game and type one (or run RDR2ReduxSetup.exe)."
                    : $"Co-op: no room password set. Ask the host for it, then press {key}, pick their game and type it (or run RDR2ReduxSetup.exe).";
            return null;
        }

        const string LawOff = "Co-op: law overhaul off. It needs Lenny's Mod Loader and Crime and Law Rebalance; see INSTALL-GUIDE.md, then run RDR2ReduxSetup.exe again.";

        /// <summary>The law overhaul's missing pieces, or null when the loader and both law mods are in place.</summary>
        public static string LawProblem(string gameDir)
        {
            if (gameDir == null) return LawOff;
            foreach (var rel in new[] { "vfs.asi", Path.Combine("lml", "crime_law", "install.xml"), Path.Combine("lml", "rdr2coop_law", "install.xml") })
                if (!File.Exists(Path.Combine(gameDir, rel))) return LawOff;
            return null;
        }

        const string HuntsOff = "Co-op: bounty hunts off. Run RDR2ReduxSetup.exe again: the law overhaul has to switch off the base game's own bounty hunters first.";

        /// <summary>Hunts need the tuned bounty hunters file; without it they stay off and say so once.</summary>
        public static string HuntProblem(string gameDir)
        {
            if (gameDir == null) return HuntsOff;
            return File.Exists(Path.Combine(gameDir, "lml", "rdr2coop_law", "bountyhunters.meta")) ? null : HuntsOff;
        }
    }
}
