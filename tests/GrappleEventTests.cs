// Grapple and punch events (sync step 4.1): GrappleStart, GrappleEnd and Punch ride the events block after the
// old kinds, with the same 7-byte header. Short payloads and unknown kinds or outcomes are refused.
using RDR2Coop.Net;

static class GrappleEventTests
{
    public static void Run(System.Action<bool, string> check)
    {
        var start = new SyncEvent
        {
            Kind = SyncEventKind.GrappleStart, Entity = 0x1001, Target = 0x2002, Session = 7,
            Style = 0xDEADBEEF, Origin = new Vec3(10.5f, -20.25f, 3f), Heading = 271.5f, TimeMs = 123456,
        };
        byte[] b = SyncEventCodec.Write(start);
        check(b.Length == 34, "grapple event: GrappleStart is 34 bytes");
        check(SyncEventCodec.TryRead(b, out var s) && s.Kind == SyncEventKind.GrappleStart && s.Entity == 0x1001
            && s.Target == 0x2002 && s.Session == 7 && s.Style == 0xDEADBEEF && s.Origin.X == 10.5f
            && s.Origin.Y == -20.25f && s.Origin.Z == 3f && s.Heading == 271.5f && s.TimeMs == 123456,
            "grapple event: GrappleStart round-trips");
        check(!SyncEventCodec.TryRead(Cut(b, 33), out _), "grapple event: a short GrappleStart is refused");

        var end = new SyncEvent { Kind = SyncEventKind.GrappleEnd, Entity = 0x1001, Session = 7, Outcome = GrappleOutcome.Breakout, TimeMs = 99 };
        b = SyncEventCodec.Write(end);
        check(b.Length == 13, "grapple event: GrappleEnd is 13 bytes");
        check(SyncEventCodec.TryRead(b, out var e) && e.Kind == SyncEventKind.GrappleEnd && e.Session == 7
            && e.Outcome == GrappleOutcome.Breakout && e.TimeMs == 99, "grapple event: GrappleEnd round-trips");
        check(!SyncEventCodec.TryRead(Cut(b, 12), out _), "grapple event: a short GrappleEnd is refused");
        foreach (var o in new[] { GrappleOutcome.Release, GrappleOutcome.Throw, GrappleOutcome.Knockout, GrappleOutcome.Abort })
        {
            end.Outcome = o;
            check(SyncEventCodec.TryRead(SyncEventCodec.Write(end), out e) && e.Outcome == o, "grapple event: outcome " + o + " round-trips");
        }
        b = SyncEventCodec.Write(end);
        b[12] = 0;
        check(!SyncEventCodec.TryRead(b, out _), "grapple event: outcome 0 is refused");
        b[12] = 6;
        check(!SyncEventCodec.TryRead(b, out _), "grapple event: an outcome past Abort is refused");

        var punch = new SyncEvent { Kind = SyncEventKind.Punch, Entity = 0x1001, Target = 0x2002, Detail = 3, TimeMs = 5000 };
        b = SyncEventCodec.Write(punch);
        check(b.Length == 14, "grapple event: Punch is 14 bytes");
        check(SyncEventCodec.TryRead(b, out var p) && p.Kind == SyncEventKind.Punch && p.Entity == 0x1001
            && p.Target == 0x2002 && p.Detail == 3 && p.TimeMs == 5000, "grapple event: Punch round-trips");
        punch.Target = 0;
        check(SyncEventCodec.TryRead(SyncEventCodec.Write(punch), out p) && p.Target == 0, "grapple event: a punch at nobody keeps target 0");
        check(!SyncEventCodec.TryRead(Cut(b, 13), out _), "grapple event: a short Punch is refused");

        b = SyncEventCodec.Write(punch);
        b[0] = (byte)SyncEventKind.MountDown + 1;
        check(!SyncEventCodec.TryRead(b, out _), "grapple event: a kind past MountDown is refused");

        // The step 3 kinds read the same as before.
        var draw = new SyncEvent { Kind = SyncEventKind.Draw, Entity = 0x1001, Weapon = 0xA84762EC };
        b = SyncEventCodec.Write(draw);
        check(b.Length == 7 && SyncEventCodec.TryRead(b, out var d) && d.Kind == SyncEventKind.Draw && d.Weapon == 0xA84762EC,
            "grapple event: Draw is still 7 bytes and reads the same");
        var shot = new SyncEvent { Kind = SyncEventKind.Shot, Entity = 1, Weapon = 2, TimeMs = 3, Origin = new Vec3(1, 2, 3), Direction = new Vec3(0, 1, 0) };
        b = SyncEventCodec.Write(shot);
        check(b.Length == 35 && SyncEventCodec.TryRead(b, out var sh) && sh.TimeMs == 3 && sh.Direction.Y == 1f,
            "grapple event: Shot is still 35 bytes and reads the same");
    }

    static byte[] Cut(byte[] b, int n)
    {
        var c = new byte[n];
        System.Array.Copy(b, c, n);
        return c;
    }
}
