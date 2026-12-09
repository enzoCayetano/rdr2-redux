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

        // The aim part's angles, from the eye the sender read.
        float ry, rp;
        AimMath.Angles(new Vec3(0, 0, 0), new Vec3(0, 10, 0), 0f, out ry, out rp);
        check(ry == 0f && rp == 0f, "angles: straight ahead reads zero");
        AimMath.Angles(new Vec3(0, 0, 0), new Vec3(10, 0, 0), 0f, out ry, out rp);
        check(Math.Abs(ry - 270f) < 0.001f, "angles: a target to the right of the body");
        AimMath.Angles(new Vec3(0, 0, 0), new Vec3(0, 10, 10), 0f, out ry, out rp);
        check(Math.Abs(rp - 45f) < 0.001f, "angles: a target as high as it is far away is 45 up");
        AimMath.Angles(new Vec3(0, 0, 0), new Vec3(0, 10, 0), 90f, out ry, out rp);
        check(Math.Abs(ry - 270f) < 0.001f, "angles: yaw is relative to the body's heading");
        AimMath.Angles(new Vec3(1, 2, 3), new Vec3(1, 2, 3), 40f, out ry, out rp);
        check(ry == 0f && rp == 0f, "angles: an aim on the eye reads zero, not a divide by nothing");
        AimMath.Angles(new Vec3(0, 0, 1.7f), new Vec3(0, 10, 1.7f), 0f, out ry, out rp);
        check(Math.Abs(rp) < 0.001f, "angles: the eye's height is not mistaken for pitch");

        // The aim part carries a direction, and the playback rebuilds a point along it: the two must agree.
        foreach (float h in new[] { 0f, 90f, 217.5f })
        {
            foreach (float yawIn in new[] { 0f, 45f, 350f })
            {
                foreach (float pitchIn in new[] { -60f, 0f, 12.5f })
                {
                    var eye = new Vec3(3f, -7f, 20f);
                    var d = AimMath.Direction(h, yawIn, pitchIn);
                    AimMath.Angles(eye, new Vec3(eye.X + d.X * 30f, eye.Y + d.Y * 30f, eye.Z + d.Z * 30f), h, out ry, out rp);
                    bool okYaw = Math.Abs(AimMath.Delta(yawIn, ry)) < 0.01f;
                    bool okPitch = Math.Abs(pitchIn - rp) < 0.01f;
                    check(okYaw && okPitch, $"angles: direction and angles agree (heading {h}, yaw {yawIn}, pitch {pitchIn})");
                }
            }
        }
    }
}
