// The release zip a full update needs, staged beside the game so the loader can move it in at the next
// launch, when none of it is in use. The mod downloads and writes here; host/RDR2Coop.cpp applies the tree
// to RDR2Coop\ before .NET starts. Nothing counts as staged until "ready" (holding the version) is written
// last, so a crash or a full disk halfway through leaves a folder the loader ignores.
using System;
using System.IO;
using System.IO.Compression;

namespace RDR2Coop.Net
{
    public static class BundleStage
    {
        public const string PendingDir = "RDR2Coop.pending";
        const string ReadyFile = "ready";

        // "RDR2Redux/RDR2Coop/x/y.dll" -> "RDR2Coop\\x\\y.dll"; "RDR2Redux/RDR2Coop.asi" -> "RDR2Coop.asi";
        // anything else, a folder entry, a ".." segment or a rooted path -> null. scripts\ (the ini) never stages.
        public static string StagedPath(string zipEntry)
        {
            const string Top = "RDR2Redux/";
            if (zipEntry == null || !zipEntry.StartsWith(Top, StringComparison.Ordinal)) return null;
            string rel = zipEntry.Substring(Top.Length);
            if (rel.EndsWith("/")) return null;
            if (rel == "RDR2Coop.asi") return rel;
            if (!rel.StartsWith("RDR2Coop/", StringComparison.Ordinal)) return null;
            foreach (var part in rel.Split('/'))
                if (part == ".." || part == "." || part.Length == 0) return null;
            if (Path.IsPathRooted(rel) || rel.IndexOf(':') >= 0) return null;
            return rel.Replace('/', '\\');
        }

        // Deletes an older staging, extracts every entry StagedPath accepts, then writes "ready" last.
        // fromVersion: the mod build this was staged on, so the loader can drop it when a newer install landed since.
        public static void Stage(byte[] zip, string gameDir, string version, string fromVersion)
        {
            string pending = Path.Combine(Path.GetFullPath(gameDir), PendingDir);
            if (Directory.Exists(pending)) Directory.Delete(pending, true);
            Directory.CreateDirectory(pending);
            string root = pending.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            using (var z = new ZipArchive(new MemoryStream(zip)))
            {
                bool asi = false;
                foreach (var e in z.Entries)
                {
                    string rel = StagedPath(e.FullName);
                    if (rel == null) continue;
                    if (rel == "RDR2Coop.asi") asi = true;
                    Extract(e, root, rel);
                }
                if (!asi) throw new IOException("no RDR2Coop.asi in the zip");
            }
            File.WriteAllText(Path.Combine(pending, "from"), fromVersion ?? "");
            File.WriteAllText(Path.Combine(pending, ReadyFile), version);   // last: nothing counts as staged before this
        }

        static void Extract(ZipArchiveEntry e, string root, string rel)
        {
            string to = Path.GetFullPath(Path.Combine(root, rel));
            if (!to.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new IOException("a path outside the staging folder in the zip: " + e.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            using (var s = e.Open())
            using (var f = File.Create(to + ".new")) s.CopyTo(f);
            File.Copy(to + ".new", to, true);
            File.Delete(to + ".new");
        }

        // Renames a running RDR2Coop.asi (a loaded file can be renamed, not overwritten) and moves the staged one in.
        public static bool SwapLoader(string gameDir, long ticks)
        {
            try
            {
                string game = Path.GetFullPath(gameDir), staged = Path.Combine(game, PendingDir, "RDR2Coop.asi");
                if (!File.Exists(staged)) return true;
                string loaded = Path.Combine(game, "RDR2Coop.asi");
                if (File.Exists(loaded)) File.Move(loaded, loaded + ".old-" + ticks);
                File.Move(staged, loaded);
                return true;
            }
            catch (Exception) { return false; }
        }

        // The version staged for the next launch, or null.
        public static string Ready(string gameDir)
        {
            try
            {
                string path = Path.Combine(Path.GetFullPath(gameDir), PendingDir, ReadyFile);
                return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
            }
            catch (Exception) { return null; }
        }
    }
}
