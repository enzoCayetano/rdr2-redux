// The copy's horse aims far along their travel (plan step 3.7, third approach): TASK_GO_STRAIGHT_TO_COORD eases
// off as the horse nears its point whatever gait is asked, so a 0.15 s lead held it 2.6-3.9 m behind at a gallop.
// The order aims AimMetres ahead of where they are, along their flat direction of travel, and the per-frame gait
// alone sets the speed.
using System;
using RDR2Coop.Net;

static class HorseAimTests
{
    public static void Run(Action<bool, string> check)
    {
        var p = new HorsePace();
        check(Near(p.AimMetres, 6f), "aim: the default is 6 m ahead (20 ran ahead; 6 balanced, 10 Dec replays)");
        p.AimMetres = 20f;

        var at = new Vec3(100f, 200f, 30f);

        // Ahead along their travel, by AimMetres whatever their speed.
        var a = p.Aim(at, new Vec3(5f, 0f, 0f));
        check(Near(a.X, 120f) && Near(a.Y, 200f), "aim: 20 m ahead along their travel");
        var fast = p.Aim(at, new Vec3(12f, 0f, 0f));
        check(Near(fast.X, a.X) && Near(fast.Y, a.Y), "aim: the distance doesn't grow with speed");
        var diag = p.Aim(at, new Vec3(3f, 4f, 0f));
        check(Near(diag.X, 112f) && Near(diag.Y, 216f), "aim: along a diagonal too");

        // Flat: a climb or a fall doesn't tip the point into the ground or the sky.
        var climb = p.Aim(at, new Vec3(3f, 0f, 4f));
        check(Near(climb.X, 120f) && Near(climb.Z, 30f), "aim: horizontal only, at their height");

        // Standing or barely moving: their own spot, so the horse still parks there.
        var still = p.Aim(at, new Vec3(0.5f, 0f, 0f));
        check(Near(still.X, 100f) && Near(still.Y, 200f) && Near(still.Z, 30f), "aim: under MinSpeed it is their spot");
        var vertical = p.Aim(at, new Vec3(0f, 0f, -5f));
        check(Near(vertical.X, 100f) && Near(vertical.Y, 200f), "aim: falling straight down is no direction");

        // Tunable.
        p.AimMetres = 10f;
        check(Near(p.Aim(at, new Vec3(0f, -6f, 0f)).Y, 190f), "aim: the distance is tunable");
    }

    static bool Near(float a, float b) => Math.Abs(a - b) < 0.001f;
}
