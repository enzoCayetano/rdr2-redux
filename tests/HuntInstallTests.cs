using System;
using System.IO;
using RDR2Coop.Net;

static class HuntInstallTests
{
    public static void Run(Action<bool, string> check)
    {
        string root = Path.Combine(Path.GetTempPath(), "huntinstall-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "lml", "rdr2coop_law"));
            check(InstallCheck.HuntProblem(root) != null, "without the tuned bounty hunters, hunts stay off with a note");
            File.WriteAllText(Path.Combine(root, "lml", "rdr2coop_law", "bountyhunters.meta"), "<CDispatchData />");
            check(InstallCheck.HuntProblem(root) == null, "the tuned file means hunts are ready");
            check(InstallCheck.HuntProblem(null) != null, "no game folder means the note, not a crash");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }
}
