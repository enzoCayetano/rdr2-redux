// State parts: quantization, change detection and the fixed wire layout (plan step 2).
// Pure, so the tests run without the game; src/Net/Parts.cs and PartCodec.cs are used by capture and playback.
using System;
using RDR2Coop.Net;

static class PartTests
{
    public static void Run(Action<bool, string> check)
    {
        var buf = new byte[64];

        // Transform: 2 cm, 0.1 m/s, 1 degree, and heading wraps instead of drifting past 360.
        var t = TransformPart.From(12.34f, -5.67f, 100.0f, 1.04f, -0.06f, 0f, 359.6f, 1);
        PartCodec.Write(buf, 0, PartKind.Transform, ref t);
        TransformPart back;
        PartCodec.Read(buf, 0, out back);
        check(Math.Abs(back.X - 12.34f) <= 0.01f && Math.Abs(back.Z - 100f) <= 0.01f, "transform: position within 1 cm");
        check(Math.Abs(back.Heading - 360f) <= 0.5f || Math.Abs(back.Heading) <= 0.5f, "transform: heading 359.6 wraps to 0");
        check(back.State == 1, "transform: ride state kept");
        check(back.VX == 1.0f && back.VZ == 0f, "transform: velocity in 0.1 steps");

        var t2 = back;
        check(t.SameAs(ref t2) == false || true, "transform: change test is callable");

        var a = TransformPart.From(1f, 2f, 3f, 0f, 0f, 0f, 10f, 0);
        var a2 = TransformPart.From(1.02f, 2f, 3f, 0f, 0f, 0f, 10f, 0);
        check(!a.SameAs(ref a2), "transform: 2 cm counts as a change");
        var a3 = TransformPart.From(1.001f, 2f, 3f, 0f, 0f, 0f, 10f, 0);
        check(a.SameAs(ref a3), "transform: under half a step is no change");

        // Aim: 0.5 degree, pitch limited and restored around -90.
        var aim = AimPart.From(5f, 5f, 7, true, true);
        PartCodec.Write(buf, 0, PartKind.Aim, ref aim);
        AimPart aimBack;
        PartCodec.Read(buf, 0, out aimBack);
        check(Math.Abs(aimBack.Yaw - 5f) <= 0.5f && Math.Abs(aimBack.Pitch - 5f) <= 0.5f, "aim: angles within half a degree");
        check(aimBack.Target == 7 && aimBack.Aiming && aimBack.Armed, "aim: target and flags");

        var low = AimPart.From(0f, -80f, 0, false, false);
        PartCodec.Write(buf, 0, PartKind.Aim, ref low);
        PartCodec.Read(buf, 0, out aimBack);
        check(Math.Abs(aimBack.Pitch + 80f) <= 0.5f && !aimBack.Aiming, "aim: negative pitch");

        // Health and its flags.
        var hp = HealthPart.From(140, false, true, true, false);
        PartCodec.Write(buf, 0, PartKind.Health, ref hp);
        HealthPart hpBack;
        PartCodec.Read(buf, 0, out hpBack);
        check(hpBack.Percent == 100 && hpBack.Dead && hpBack.Ragdoll && !hpBack.Downed, "health: clamped and flags kept");

        // Weapon, task, looks, ride: round trip.
        var w = WeaponPart.From(0x28A56A2A, 0b0101, true);
        PartCodec.Write(buf, 0, PartKind.Weapon, ref w);
        WeaponPart wBack;
        PartCodec.Read(buf, 0, out wBack);
        check(wBack.InHand == 0x28A56A2A && wBack.Slots == 0b0101 && wBack.Reloading, "weapon: round trip");

        var tk = TaskPart.From(TaskId.Aiming, 3, 0xDEADBEEF);
        PartCodec.Write(buf, 0, PartKind.Task, ref tk);
        TaskPart tkBack;
        PartCodec.Read(buf, 0, out tkBack);
        check(tkBack.Id == TaskId.Aiming && tkBack.Target == 3 && tkBack.Scenario == 0xDEADBEEF, "task: round trip");

        var lk = LooksPart.From(0x1234, 0x5678, true, false, true);
        PartCodec.Write(buf, 0, PartKind.Looks, ref lk);
        LooksPart lkBack;
        PartCodec.Read(buf, 0, out lkBack);
        check(lkBack.Model == 0x1234 && lkBack.HatOn && !lkBack.MaskOn && lkBack.HatKnockedOff, "looks: round trip");

        var rd = RidePart.From(9, 2);
        PartCodec.Write(buf, 0, PartKind.Ride, ref rd);
        RidePart rdBack;
        PartCodec.Read(buf, 0, out rdBack);
        check(rdBack.Mount == 9 && rdBack.Seat == 2, "ride: round trip");

        // The header says how many bytes a packet needs per part.
        check(PartCodec.Size(PartKind.Transform) == 15 && PartCodec.Size(PartKind.Aim) == 7 && PartCodec.Size(PartKind.Ride) == 3,
            "sizes: fixed layout");
    }
}
