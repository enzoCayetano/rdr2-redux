// Aim angle conversions and blending (plan step 3, aim part).
// Pure, so the tests run without the game; src/Net/AimMath.cs is used by capture and playback.
using System;
using RDR2Coop.Net;

static class AimMathTests
{
    public static void Run(Action<bool, string> check)
    {
        check(AimMath.Wrap(370f) == 10f && AimMath.Wrap(-10f) == 350f, "wrap: past 360 and below 0");

        check(Math.Abs(AimMath.Delta(350f, 10f) - 20f) < 0.001f, "delta: forward across 0");
        check(Math.Abs(AimMath.Delta(10f, 350f) + 20f) < 0.001f, "delta: backward across 0");
        check(Math.Abs(AimMath.Delta(0f, 180f) - 180f) < 0.001f, "delta: exactly 180 stays positive");

        // Relative yaw is what goes over the wire and it must survive a turn of the body.
        check(AimMath.ToRelative(90f, 100f) == 10f, "relative: body turned 90, aim 100");
        check(AimMath.ToRelative(10f, 350f) == 340f, "relative: wraps left of the body");
        check(Math.Abs(AimMath.ToWorld(10f, 340f) - 350f) < 0.001f, "world: round trip across 0");

        // Blending takes the short way: 350 -> 10 must pass through 0, not sweep the long way.
        check(Math.Abs(AimMath.BlendAngle(350f, 10f, 0.5f)) < 0.001f || Math.Abs(AimMath.BlendAngle(350f, 10f, 0.5f) - 360f) < 0.001f,
            "blend: 350 to 10 passes through 0");
        check(AimMath.BlendAngle(10f, 20f, 0.5f) == 15f, "blend: ordinary midpoint");

        float yaw, pitch;
        AimMath.Blend(100f, 20f, 110f, 30f, 0.5f, out yaw, out pitch);
        check(Math.Abs(yaw - 105f) < 0.001f && Math.Abs(pitch - 25f) < 0.001f, "blend: yaw and pitch together");

        AimMath.Blend(0f, 80f, 0f, 120f, 0.5f, out yaw, out pitch);
        check(pitch <= 89f, "blend: pitch limited");
    }
}
