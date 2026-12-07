using System;
using System.IO;
using RDR2Coop.Net;

static class ModInstallTests
{
    public static void Run(Action<bool, string> check)
    {
        string root = Path.Combine(Path.GetTempPath(), "rdr2coop-install-" + Guid.NewGuid().ToString("N"));
        try
        {
            string pkg = Path.Combine(root, "pkg");
            string src = Path.Combine(pkg, "RDR2Coop");
            string game = Path.Combine(root, "game");
            Directory.CreateDirectory(Path.Combine(src, "sub"));
            Directory.CreateDirectory(Path.Combine(src, "backup"));
            File.WriteAllText(Path.Combine(src, "RDR2Coop.dll"), "new dll");
            File.WriteAllText(Path.Combine(src, "sub", "extra.dat"), "new");
            File.WriteAllText(Path.Combine(src, "backup", "own-world.bin"), "the developer's save");   // ships in the release
            File.WriteAllText(Path.Combine(pkg, "RDR2Coop.asi"), "new asi");

            Directory.CreateDirectory(Path.Combine(game, "RDR2Coop", "backup"));
            File.WriteAllText(Path.Combine(game, "RDR2Coop", "backup", "own-world.bin"), "my save");
            File.WriteAllText(Path.Combine(game, "RDR2Coop", "RDR2Coop.dll"), "old dll");
            File.WriteAllText(Path.Combine(game, "RDR2Coop.asi"), "old asi");
            string pending = Path.Combine(game, "RDR2Coop.pending");
            Directory.CreateDirectory(pending);
            File.WriteAllText(Path.Combine(pending, "ready"), "0.10.0-beta.10");

            ModInstall.Install(src, Path.Combine(pkg, "RDR2Coop.asi"), game, "0.10.0-beta.11");
            check(!Directory.Exists(pending), "a fresh install drops the update the mod had staged for the next launch");
            check(File.ReadAllText(Path.Combine(game, "RDR2Coop", "backup", "own-world.bin")) == "my save",
                  "the player's checkpoint survives the update");
            check(File.ReadAllText(Path.Combine(game, "RDR2Coop", "RDR2Coop.dll")) == "new dll"
                  && File.Exists(Path.Combine(game, "RDR2Coop", "sub", "extra.dat")), "the new tree is in place");
            check(File.ReadAllText(Path.Combine(game, "RDR2Coop.asi")) == "new asi", "the asi is replaced");
            check(File.ReadAllText(Path.Combine(game, "RDR2Coop", "RDR2Coop.dll.version")) == "0.10.0-beta.11",
                  "the installer writes the version marker itself");
            check(!Directory.Exists(Path.Combine(game, "RDR2Coop.old")) && !Directory.Exists(Path.Combine(game, "RDR2Coop.new")),
                  "no staging folders are left behind");

            // A copy that fails partway never touches the installed tree.
            string bad = Path.Combine(root, "badpkg", "RDR2Coop");
            Directory.CreateDirectory(bad);
            string locked = Path.Combine(bad, "locked.txt");
            File.WriteAllText(locked, "x");
            bool failed = false;
            using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                try { ModInstall.Install(bad, Path.Combine(root, "badpkg", "RDR2Coop.asi"), game, "9"); }
                catch (Exception) { failed = true; }
            }
            check(failed, "a locked source file fails the install instead of half-copying");
            check(File.ReadAllText(Path.Combine(game, "RDR2Coop", "RDR2Coop.dll")) == "new dll"
                  && File.ReadAllText(Path.Combine(game, "RDR2Coop", "RDR2Coop.dll.version")) == "0.10.0-beta.11",
                  "a failed install leaves the previous tree and marker untouched");

            Directory.CreateDirectory(pending);
            File.WriteAllText(Path.Combine(pending, "ready"), "0.10.0-beta.12");
            ModInstall.Uninstall(game);
            check(!Directory.Exists(pending), "uninstall removes a staged update too");
            check(File.ReadAllText(Path.Combine(game, "RDR2Coop", "backup", "own-world.bin")) == "my save",
                  "uninstall keeps the checkpoint");
            check(!File.Exists(Path.Combine(game, "RDR2Coop", "RDR2Coop.dll")) && !File.Exists(Path.Combine(game, "RDR2Coop.asi")),
                  "uninstall removes the mod files");
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch (Exception) { }
        }
    }
}
