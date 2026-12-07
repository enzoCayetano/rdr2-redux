namespace RDR2Coop.Net
{
    // Where a town's wanted poster hangs: one spot per sheriff's office, on the wall beside the door the
    // delivery handover uses. Recorded in game with the dev bridge's `poster here` (see .plans/).
    static class WantedPosterSites
    {
        // The game's own bounty-poster paper (bounty_poster.c: WORLD_PLAYER_INSPECT_POSTER_..._P_CS_WANTEDALIVE01X).
        public const string Model = "P_CS_WANTEDALIVE01X";

        public sealed class Spot
        {
            public readonly string Name;
            public readonly Vec3 At;
            public readonly float Heading;
            public Spot(string name, float x, float y, float z, float heading)
            {
                Name = name; At = new Vec3(x, y, z); Heading = heading;
            }
        }

        static readonly Spot[] Spots =
        {
            // Recorded in game with `poster record` (see .plans/2026-12-06-wanted-posters.md).
            new Spot("Valentine sheriff", -274.33f, 802.69f, 119.90f, 186.9f),
            new Spot("Rhodes sheriff", 1353.80f, -1303.90f, 77.37f, 140f),
            new Spot("Saint Denis police", 2513.32f, -1304.58f, 49.70f, -177.9f),
            new Spot("Strawberry sheriff", -1809.21f, -353.53f, 165.45f, -17f),
            new Spot("Blackwater police", -762.40f, -1269.26f, 44.07f, 0f),
            new Spot("Tumbleweed sheriff", -5527.66f, -2953.76f, -0.70f, 0f),
            new Spot("Armadillo sheriff", -3621.78f, -2604.33f, -13.29f, 0f),
            new Spot("Annesburg sheriff", 2907.60f, 1312.02f, 44.94f, 0f),
        };

        public static Spot[] All => Spots;

        public static Spot Nearest(Vec3 at)
        {
            Spot pick = Spots[0]; float best = float.MaxValue;
            foreach (var spot in Spots)
            {
                float distance = Vec3.Distance(at, spot.At);
                if (distance < best) { pick = spot; best = distance; }
            }
            return pick;
        }
    }

    // When the poster prop is out, and when the player is near enough to read or tear it.
    public static class PosterRules
    {
        public const float ReadMetres = 2.5f;
        public const float SpawnMetres = 60f;
        public const float DespawnMetres = 80f;

        // Shown once anyone in the posse is wanted and we are near the office; it stays out a little further
        // than it appears, so walking across the threshold does not make it flicker. A torn poster is gone
        // for the rest of the in-game day.
        public static bool Wanted(bool shownNow, float dist, int entries, bool tornToday) =>
            entries > 0 && !tornToday && InRange(shownNow, dist);

        // Close enough for this office at all: the poster's own range, then not a step further.
        public static bool InRange(bool shownNow, float dist) => dist <= (shownNow ? DespawnMetres : SpawnMetres);

        // NaN counts as far away: a position half-loaded is not a reason to put a poster up.
        public static bool CanRead(float dist) => dist <= ReadMetres;
    }
}
