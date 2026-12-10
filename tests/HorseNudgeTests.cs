// The copy's horse nudged by velocity (plan step 3.7, fourth approach): every task-based idea (move rate, gait,
// far aim) sits at ~5 m p95, because where the order points sets a ridden horse's speed and the gait barely
// does. Like a vehicle copy (VehicleSteer.Glide), the body gets their velocity plus a pull onto their position
// every frame; the task keeps the legs going. Horizontal only: the caller keeps the horse's own vertical speed.
using System;
using RDR2Coop.Net;

static class HorseNudgeTests
{
    public static void Run(Action<bool, string> check)
    {
        var p = new HorsePace();
        // Off by default (the person, 10 Dec): over 3 replays it was not shown to beat no nudge, and pushing a ridden
        // horse could look like sliding. Kept as a setting (`horsepace pull=6`).
        check(Near(p.Pull, 0f) && Near(p.MaxPull, 10f), "nudge: off by default, cap 10 m/s for when it is on");
        Vec3 none;
        check(!p.Nudge(new Vec3(99f, 200f, 30f), new Vec3(100f, 200f, 30f), new Vec3(6f, 0f, 0f), out none), "nudge: the default does nothing");
        p.Pull = 6f;

        var at = new Vec3(100f, 200f, 30f);
        Vec3 want;

        // On their spot: their own velocity, flat.
        check(p.Nudge(at, at, new Vec3(6f, 0f, 2f), out want) && Near(want.X, 6f) && Near(want.Y, 0f) && Near(want.Z, 0f),
              "nudge: on the spot it is their flat velocity");

        // Behind: faster by Pull x the gap; beside: drawn sideways onto their line.
        p.Pull = 2f; p.MaxPull = 10f;
        check(p.Nudge(new Vec3(99f, 200f, 30f), at, new Vec3(6f, 0f, 0f), out want) && Near(want.X, 8f) && Near(want.Y, 0f),
              "nudge: one metre behind is Pull m/s faster");
        check(p.Nudge(new Vec3(101f, 200f, 30f), at, new Vec3(6f, 0f, 0f), out want) && Near(want.X, 4f),
              "nudge: one metre ahead is Pull m/s slower");
        check(p.Nudge(new Vec3(100f, 201f, 30f), at, new Vec3(6f, 0f, 0f), out want) && Near(want.X, 6f) && Near(want.Y, -2f),
              "nudge: one metre beside is drawn back onto their line");
        check(p.Nudge(new Vec3(100f, 200f, 25f), at, new Vec3(6f, 0f, 0f), out want) && Near(want.X, 6f) && Near(want.Z, 0f),
              "nudge: a height difference is left to the ground");

        // The pull is capped, so a big gap is no launch (snapping stays Steer's job).
        p.MaxPull = 3f;
        check(p.Nudge(new Vec3(90f, 200f, 30f), at, new Vec3(6f, 0f, 0f), out want) && Near(want.X, 9f) && Near(want.Y, 0f),
              "nudge: the pull is capped at MaxPull");
        check(p.Nudge(new Vec3(90f, 190f, 30f), at, new Vec3(6f, 0f, 0f), out want)
              && Near((float)Math.Sqrt((want.X - 6f) * (want.X - 6f) + want.Y * want.Y), 3f),
              "nudge: capped by length, not per axis");

        // Standing or switched off: left to the task, so idle animations and turns stay natural.
        check(!p.Nudge(new Vec3(99f, 200f, 30f), at, new Vec3(0.5f, 0f, 0f), out want), "nudge: not under MinSpeed");
        p.Pull = 0f;
        check(!p.Nudge(new Vec3(99f, 200f, 30f), at, new Vec3(6f, 0f, 0f), out want), "nudge: Pull 0 is off");
    }

    static bool Near(float a, float b) => Math.Abs(a - b) < 0.001f;
}
