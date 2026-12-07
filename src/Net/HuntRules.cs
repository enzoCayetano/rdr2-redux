using System;
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    // The bounty hunt's numbers in one place: what a bounty sends after you, how long it stays away,
    // and who counts as riding with you. Why these values: .plans/2026-12-06-bounty-hunts.md.
    // Bounty amounts are cents everywhere, as the game keeps them.
    static class HuntRules
    {
        public const int StartThreshold = 20, MaxPressure = 100;
        public const double PerDollar = 0.5, PerMinute = 0.5, MaskedShare = 0.5;
        public const int PerKill = 15;
        // A clean state line is not a clean name: only a pay-off, the cheat, or this long with no
        // bounty anywhere ends a hunt (spec Part 0).
        public const long MinQuietMs = 180000, FirstQuietMs = 300000, KillHalfBonusMs = 600000, ClearAfterMs = 1800000;
        public const long SeenTogetherMs = 300000, QuietBaseMs = 1200000;
        public const float NearTargetMetres = 150f, SeenTogetherMetres = 50f, TargetLeashMetres = 300f;

        public static int Riders(long bountyCents) =>
            bountyCents < 50_00 ? 2 : bountyCents < 200_00 ? 3 : bountyCents < 500_00 ? 4 : bountyCents < 1000_00 ? 5 : 6;

        // How long before the next hunt. Pressure low means the last fight still stings.
        public static long QuietMs(double pressure, bool killedHalf, bool first)
        {
            if (first) return FirstQuietMs;
            double share = 1 - Math.Max(0, Math.Min(MaxPressure, pressure)) / MaxPressure;
            long quiet = (long)(QuietBaseMs * share);
            if (quiet < MinQuietMs) quiet = MinQuietMs;
            return killedHalf ? quiet + KillHalfBonusMs : quiet;
        }

        // Two wanted players riding together share one hunt (spec Part 2).
        public static bool ShareOneHunt(float distanceMetres, bool otherHuntIncludesMe) =>
            otherHuntIncludesMe && distanceMetres <= TargetLeashMetres;

        // A partner who left mid-hunt is dropped, but never the last target: the riders still owe
        // someone a visit, and an empty list would divide by zero on the next spawn (review).
        public static bool DropTarget(List<byte> targets, byte id)
        {
            if (targets == null || targets.Count <= 1) return false;
            return targets.Remove(id);
        }

        // Who this hunt goes after: me, and every partner near me now or seen beside me when my bounty
        // went up. A partner whose game never announced their board (older build, hunts off) is out.
        public static List<byte> Targets(byte me, Vec3 myPos, IEnumerable<HuntPeer> others, long now)
        {
            var ids = new List<byte> { me };
            if (others == null) return ids;
            foreach (var p in others)
            {
                if (p.Id == me || !p.HasBoard) continue;
                bool near = Vec3.Distance(p.Pos, myPos) <= NearTargetMetres;
                bool seen = p.LastNearMs >= 0 && now - p.LastNearMs <= SeenTogetherMs;
                if (near || seen) ids.Add(p.Id);
            }
            return ids;
        }
    }

    // What one partner looks like to the hunt decision: where they are, and when they were last beside me.
    public struct HuntPeer
    {
        public byte Id;
        public Vec3 Pos;
        public long LastNearMs;   // -1: never, this session
        public bool HasBoard;     // their game has sent an H1 B line
    }
}
