using System;
using System.IO;

namespace RDR2Coop.Net
{
    /// <summary>The mod's files in the game folder, swapped so a failed copy never leaves half an install:
    /// stage the new tree, move it in, then drop the old one. Shared by the setup program and the tests.</summary>
    public static class ModInstall
    {
        // Folders kept across an update and never taken from the release: backup\ is the player's own
        // checkpoint and save-guard data. pack-release.py's SKIP carries the same two names.
        public static readonly string[] Kept = { "backup", "enrage-coop-patch" };

        public static void Install(string srcModDir, string srcAsi, string gameDir, string version)
        {
            string dest = Path.Combine(gameDir, "RDR2Coop");
            string asi = Path.Combine(gameDir, "RDR2Coop.asi");
            string staging = dest + ".new", old = dest + ".old", asiNew = asi + ".new";
            DeleteDir(staging);
            DeleteDir(old);
            bool swapped = false;
            try
            {
                CopySkipping(srcModDir, staging);
                if (Directory.Exists(dest))
                    foreach (var name in Kept)
                    {
                        string from = Path.Combine(dest, name), to = Path.Combine(staging, name);
                        if (!Directory.Exists(from)) continue;
                        DeleteDir(to);
                        CopyDir(from, to);   // copied, not moved: a failed swap can still put the old tree back whole
                    }
                File.Copy(srcAsi, asiNew, true);
                if (Directory.Exists(dest)) { Directory.Move(dest, old); swapped = true; }
                Directory.Move(staging, dest);
                if (File.Exists(asi)) File.Replace(asiNew, asi, null); else File.Move(asiNew, asi);
                // An update the mod staged for the next launch: this install is newer, or the player chose it.
                DeleteDir(Path.Combine(gameDir, BundleStage.PendingDir));
                File.WriteAllText(Path.Combine(dest, "RDR2Coop.dll.version"), version);
                DeleteDir(old);
            }
            catch
            {
                if (swapped)
                {
                    try
                    {
                        DeleteDir(dest);
                        if (Directory.Exists(old)) Directory.Move(old, dest);
                    }
                    catch (Exception) { }   // the old tree stays on disk as RDR2Coop.old
                }
                DeleteDir(staging);
                if (File.Exists(asiNew)) File.Delete(asiNew);
                throw;
            }
        }

        /// <summary>Removes the mod, keeping the player's checkpoint in backup\\.</summary>
        public static void Uninstall(string gameDir)
        {
            string dest = Path.Combine(gameDir, "RDR2Coop");
            if (Directory.Exists(dest))
            {
                foreach (var d in Directory.GetDirectories(dest))
                    if (!string.Equals(Path.GetFileName(d), "backup", StringComparison.OrdinalIgnoreCase))
                        Directory.Delete(d, true);
                foreach (var f in Directory.GetFiles(dest)) File.Delete(f);
            }
            string asi = Path.Combine(gameDir, "RDR2Coop.asi");
            if (File.Exists(asi)) File.Delete(asi);
            if (Directory.Exists(Path.Combine(gameDir, BundleStage.PendingDir))) Directory.Delete(Path.Combine(gameDir, BundleStage.PendingDir), true);
        }

        static void CopySkipping(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(from))
            {
                string name = Path.GetFileName(d);
                if (Array.Exists(Kept, k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase))) continue;
                CopySkipping(d, Path.Combine(to, name));
            }
        }

        static void CopyDir(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
        }

        static void DeleteDir(string path) { if (Directory.Exists(path)) Directory.Delete(path, true); }
    }
}
