using System;
using RDR2Coop.Net;

// The story missions' in-game titles (src/Net/MissionTitles.cs).
static class MissionTitlesTests
{
    public static void Run(Action<bool, string> check)
    {
        check(MissionTitles.Title("mudtown3") == "Polite Society, Valentine Style", "known script gives its title");
        check(MissionTitles.Title("MUDTOWN3B") == "Pouring Forth Oil IV", "script names match in any case");
        check(MissionTitles.Label("mudtown2") == "mudtown2 (Americans at Rest)", "label keeps the script name first");
        check(MissionTitles.Title("dreamanim") == null && MissionTitles.Label("dreamanim") == "dreamanim", "unknown script keeps its name");
        check(MissionTitles.Title(null) == null && MissionTitles.Label(null) == null, "no mission, no title");
        foreach (var n in new[] { "winter1", "winter2", "winter4", "mudtown1", "mudtown4", "mudtown5", "utopia1", "finale3" })
            check(MissionTitles.Title(n) != null, "titled: " + n);
    }
}
