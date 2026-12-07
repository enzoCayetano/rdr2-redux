using System;
using RDR2Coop.Net;

static class WantedPosterTests
{
    public static void Run(Action<bool, string> check)
    {
        var spots = WantedPosterSites.All;
        check(spots.Length == 8, "a poster spot at every sheriff's office");

        bool nearOwn = true;
        bool unique = true;
        for (int i = 0; i < spots.Length; i++)
        {
            var spot = spots[i];
            if (PosseJobSites.Drop(spot.At).Name != spot.Name) nearOwn = false;
            for (int j = 0; j < i; j++)
                if (spots[j].Name == spot.Name || Vec3.Distance(spots[j].At, spot.At) < 1f) unique = false;
        }
        check(nearOwn, "each spot is nearest its own office");
        check(unique, "one spot per office, no two on top of each other");

        var valentine = new Vec3(-278.21f, 807.05f, 119.38f);
        check(WantedPosterSites.Nearest(valentine).Name == "Valentine sheriff", "Valentine picks the Valentine poster");

        check(PosterRules.Wanted(false, 60f, 1, false), "a wanted posse puts the poster up at 60 m");
        check(!PosterRules.Wanted(false, 60.1f, 1, false), "and not a step further");
        check(PosterRules.Wanted(true, 80f, 1, false), "a poster already up stays at 80 m");
        check(!PosterRules.Wanted(true, 80.1f, 1, false), "and drops a step past that");
        check(!PosterRules.Wanted(false, 5f, 0, false), "nobody wanted, no poster");
        check(!PosterRules.Wanted(true, 5f, 1, true), "a torn poster stays down");
        check(!PosterRules.Wanted(false, float.NaN, 1, false), "a half-loaded position puts nothing up");

        check(PosterRules.CanRead(2.5f) && !PosterRules.CanRead(2.6f), "the poster is read from 2.5 m");

        var named = new BoardEntry { Name = "Arthur Morgan", BountyCents = 1250 };
        var lines = HuntBoardRules.PosterLines(named);
        check(lines.Title == "WANTED" && lines.Name == "Arthur Morgan" && lines.Reward == "$12.50", "a poster shows WANTED, the name and the reward");

        var masked = new BoardEntry { Name = "Arthur Morgan", BountyCents = 1250, Masked = true };
        check(HuntBoardRules.PosterLines(masked).Name == "unknown masked rider", "a masked rider's poster has no name on it");
        bool leaked = false;
        foreach (string line in HuntBoardRules.PosterLines(masked).Details)
            if (line.IndexOf("Arthur", StringComparison.Ordinal) >= 0) leaked = true;
        check(!leaked, "and the small print gives no name away either");
    }
}
