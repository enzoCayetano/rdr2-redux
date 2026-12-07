using System;
using System.IO;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    // The hunt state on disk, as the bodyguard crew keeps its own: a plain file under scripts\,
    // written whole to a temp copy first so a crash never leaves half a record.
    static class HuntsSave
    {
        static readonly string FilePath = Path.Combine("scripts", "RDR2Coop.hunts.json");

        public static HuntSave Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return null;
                return HuntFile.TryRead(File.ReadAllText(FilePath), out var save) ? save : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public static void Save(HuntSave save)
        {
            try
            {
                string tmp = FilePath + ".tmp";
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(tmp, HuntFile.Write(save));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
            }
            catch (IOException e) { CoopScript.Log("hunts: couldn't save: " + e.Message); }
            catch (UnauthorizedAccessException e) { CoopScript.Log("hunts: couldn't save: " + e.Message); }
        }
    }
}
