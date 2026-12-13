// Rope events (partner lasso, slice 1): RopeStart and RopeEnd ride the events block after Punch, with the same
// 7-byte header. Short payloads, unknown kinds and unknown outcomes are refused; older kinds read as before.
using RDR2Coop.Net;

static class RopeEventTests
{
    public static void Run(System.Action<bool, string> check)
    {
        var start = new SyncEvent { Kind = SyncEventKind.RopeStart, Entity = 0x1001, Target = 0x2002, Session = 9, TimeMs = 123456 };
        byte[] b = SyncEventCodec.Write(start);
        check(b.Length == 14, "rope event: RopeStart is 14 bytes");
        check(SyncEventCodec.TryRead(b, out var s) && s.Kind == SyncEventKind.RopeStart && s.Entity == 0x1001
            && s.Target == 0x2002 && s.Session == 9 && s.TimeMs == 123456, "rope event: RopeStart round-trips");
        check(!SyncEventCodec.TryRead(Cut(b, 13), out _), "rope event: a short RopeStart is refused");

        var end = new SyncEvent { Kind = SyncEventKind.RopeEnd, Entity = 0x1001, Session = 9, Rope = RopeOutcome.Hogtied, TimeMs = 99 };
        b = SyncEventCodec.Write(end);
        check(b.Length == 13, "rope event: RopeEnd is 13 bytes");
        check(SyncEventCodec.TryRead(b, out var e) && e.Kind == SyncEventKind.RopeEnd && e.Session == 9
            && e.Rope == RopeOutcome.Hogtied && e.TimeMs == 99, "rope event: RopeEnd round-trips");
        check(!SyncEventCodec.TryRead(Cut(b, 12), out _), "rope event: a short RopeEnd is refused");
        foreach (var o in new[] { RopeOutcome.Release, RopeOutcome.Breakout, RopeOutcome.Abort })
        {
            end.Rope = o;
            check(SyncEventCodec.TryRead(SyncEventCodec.Write(end), out e) && e.Rope == o, "rope event: outcome " + o + " round-trips");
        }
        b = SyncEventCodec.Write(end);
        b[12] = 0;
        check(!SyncEventCodec.TryRead(b, out _), "rope event: outcome 0 is refused");
        b[12] = 5;
        check(!SyncEventCodec.TryRead(b, out _), "rope event: an outcome past Abort is refused");

        b = SyncEventCodec.Write(end);
        b[0] = (byte)SyncEventKind.MountDown + 1;
        check(!SyncEventCodec.TryRead(b, out _), "rope event: a kind past MountDown is refused");

        // The older kinds read the same as before.
        var punch = new SyncEvent { Kind = SyncEventKind.Punch, Entity = 0x1001, Target = 0x2002, Detail = 3, TimeMs = 5000 };
        b = SyncEventCodec.Write(punch);
        check(b.Length == 14 && SyncEventCodec.TryRead(b, out var p) && p.Kind == SyncEventKind.Punch && p.Target == 0x2002 && p.Detail == 3,
            "rope event: Punch is still 14 bytes and reads the same");
        var gEnd = new SyncEvent { Kind = SyncEventKind.GrappleEnd, Entity = 1, Session = 7, Outcome = GrappleOutcome.Breakout, TimeMs = 1 };
        b = SyncEventCodec.Write(gEnd);
        check(b.Length == 13 && SyncEventCodec.TryRead(b, out var g) && g.Outcome == GrappleOutcome.Breakout,
            "rope event: GrappleEnd is still 13 bytes and reads the same");

        // No protocol bump: older builds refuse the new kinds, so the layout they know is unchanged.
        check(Protocol.Version == 14, "rope event: the protocol version stays 14");
    }

    static byte[] Cut(byte[] b, int n)
    {
        var c = new byte[n];
        System.Array.Copy(b, c, n);
        return c;
    }
}
