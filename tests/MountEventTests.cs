// Partner horse events (gap 2): MountHit (a shot on a partner's horse, sent to its owner) and MountDown (their horse
// died) ride the events block after RopeEnd, with the same 7-byte header. Short payloads, a damage outside
// 1..Hit.MaxDamage and unknown kinds are refused; older kinds read as before; the protocol stays 14.
using RDR2Coop.Net;

static class MountEventTests
{
    public static void Run(System.Action<bool, string> check)
    {
        check((byte)SyncEventKind.MountHit == 11 && (byte)SyncEventKind.MountDown == 12, "mount event: kinds 11 and 12, after RopeEnd");

        var hit = new SyncEvent { Kind = SyncEventKind.MountHit, Entity = 0x1001, Target = 0x2002, Weapon = 0x169F59F7, Damage = 250, TimeMs = 123456 };
        byte[] b = SyncEventCodec.Write(hit);
        check(b.Length == 7 + 4 + 2 + 2, "mount event: MountHit is 15 bytes");
        check(SyncEventCodec.TryRead(b, out var h) && h.Kind == SyncEventKind.MountHit && h.Entity == 0x1001 && h.Target == 0x2002
            && h.Weapon == 0x169F59F7 && h.Damage == 250 && h.TimeMs == 123456, "mount event: MountHit round-trips");
        check(!SyncEventCodec.TryRead(Cut(b, 14), out _), "mount event: a short MountHit is refused");

        hit.Damage = 1;
        check(SyncEventCodec.TryRead(SyncEventCodec.Write(hit), out h) && h.Damage == 1, "mount event: damage 1 is the smallest hit");
        hit.Damage = (short)Hit.MaxDamage;
        check(SyncEventCodec.TryRead(SyncEventCodec.Write(hit), out h) && h.Damage == Hit.MaxDamage, "mount event: the largest damage is accepted");
        foreach (short bad in new short[] { 0, -5, (short)(Hit.MaxDamage + 1), Hit.Kill })
        {
            hit.Damage = bad;
            check(!SyncEventCodec.TryRead(SyncEventCodec.Write(hit), out _), "mount event: damage " + bad + " is refused");
        }

        var down = new SyncEvent { Kind = SyncEventKind.MountDown, Entity = 0x1001, TimeMs = 99 };
        b = SyncEventCodec.Write(down);
        check(b.Length == 7 + 4, "mount event: MountDown is 11 bytes");
        check(SyncEventCodec.TryRead(b, out var d) && d.Kind == SyncEventKind.MountDown && d.Entity == 0x1001 && d.TimeMs == 99,
            "mount event: MountDown round-trips");
        check(!SyncEventCodec.TryRead(Cut(b, 10), out _), "mount event: a short MountDown is refused");

        b = SyncEventCodec.Write(down);
        b[0] = (byte)SyncEventKind.MountDown + 1;
        check(!SyncEventCodec.TryRead(b, out _), "mount event: a kind past MountDown is refused");

        // The older kinds read the same as before.
        var end = new SyncEvent { Kind = SyncEventKind.RopeEnd, Entity = 1, Session = 9, Rope = RopeOutcome.Release, TimeMs = 5 };
        b = SyncEventCodec.Write(end);
        check(b.Length == 13 && SyncEventCodec.TryRead(b, out var e) && e.Kind == SyncEventKind.RopeEnd && e.Rope == RopeOutcome.Release,
            "mount event: RopeEnd is still 13 bytes and reads the same");
        var punch = new SyncEvent { Kind = SyncEventKind.Punch, Entity = 1, Target = 2, Detail = 3, TimeMs = 4 };
        b = SyncEventCodec.Write(punch);
        check(b.Length == 14 && SyncEventCodec.TryRead(b, out var p) && p.Kind == SyncEventKind.Punch && p.Detail == 3,
            "mount event: Punch is still 14 bytes and reads the same");

        // No protocol bump: older builds refuse the new kinds, so the layout they know is unchanged.
        check(Protocol.Version == 14, "mount event: the protocol version stays 14");
    }

    static byte[] Cut(byte[] b, int n)
    {
        var c = new byte[n];
        System.Array.Copy(b, c, n);
        return c;
    }
}
