// One-off actions as reliable events (plan steps 3 and 4): a shot, a weapon drawn or holstered, a hat off or on,
// a grapple starting or ending, a punch, a partner lasso starting or ending, a shot on a partner's horse,
// and that horse dying. The payload is self-contained; the event channel only adds the sequence number
// and the resending.
//
// Pure, so the tests run without the game.
using System;
using System.IO;

namespace RDR2Coop.Net
{
    public enum SyncEventKind : byte
    {
        None = 0,
        Shot = 1,
        Draw = 2,
        Holster = 3,
        PropOff = 4,
        PropOn = 5,
        GrappleStart = 6,   // step 4: the attacker's game starts a grapple and owns it
        GrappleEnd = 7,
        Punch = 8,
        RopeStart = 9,   // the thrower's game starts a partner lasso and owns it
        RopeEnd = 10,
        MountHit = 11,   // a shot on a partner's horse, sent to its owner (friendly fire on both sides)
        MountDown = 12,   // our horse died: every partner's copy of it dies too
    }

    /// <summary>How a partner lasso ended, as the side that ended it saw it.</summary>
    public enum RopeOutcome : byte
    {
        None = 0,
        Release = 1,
        Hogtied = 2,
        Breakout = 3,
        Abort = 4,
    }

    /// <summary>How a grapple ended, as the side that ended it saw it.</summary>
    public enum GrappleOutcome : byte
    {
        None = 0,
        Release = 1,
        Breakout = 2,
        Throw = 3,
        Knockout = 4,
        Abort = 5,
    }

    public struct SyncEvent
    {
        public SyncEventKind Kind;
        public ushort Entity;      // who did it
        public uint Weapon;
        public Vec3 Origin;        // where the bullet left (Shot); the attacker's position (GrappleStart)
        public Vec3 Direction;     // unit direction (Shot)
        public int TimeMs;         // the sender's clock, for dropping stale playbacks
        public ushort Target;      // the victim's net id (GrappleStart, Punch; 0: nobody)
        public byte Session;       // the attacker's grapple number (GrappleStart, GrappleEnd)
        public uint Style;         // the grapple style hash (GrappleStart)
        public float Heading;      // the attacker's heading (GrappleStart)
        public GrappleOutcome Outcome;   // GrappleEnd
        public byte Detail;        // the punch kind (Punch)
        public RopeOutcome Rope;   // RopeEnd
        public short Damage;       // MountHit: the health the horse lost (1..Hit.MaxDamage)
    }

    public static class SyncEventCodec
    {
        public static byte[] Write(SyncEvent e)
        {
            using (var ms = new MemoryStream(40))
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)e.Kind);
                w.Write(e.Entity);
                w.Write(e.Weapon);
                if (e.Kind == SyncEventKind.Shot)
                {
                    w.Write(e.TimeMs);
                    w.Write(e.Origin.X); w.Write(e.Origin.Y); w.Write(e.Origin.Z);
                    w.Write(e.Direction.X); w.Write(e.Direction.Y); w.Write(e.Direction.Z);
                }
                else if (e.Kind == SyncEventKind.GrappleStart)
                {
                    w.Write(e.TimeMs);
                    w.Write(e.Target);
                    w.Write(e.Session);
                    w.Write(e.Style);
                    w.Write(e.Origin.X); w.Write(e.Origin.Y); w.Write(e.Origin.Z);
                    w.Write(e.Heading);
                }
                else if (e.Kind == SyncEventKind.GrappleEnd)
                {
                    w.Write(e.TimeMs);
                    w.Write(e.Session);
                    w.Write((byte)e.Outcome);
                }
                else if (e.Kind == SyncEventKind.Punch)
                {
                    w.Write(e.TimeMs);
                    w.Write(e.Target);
                    w.Write(e.Detail);
                }
                else if (e.Kind == SyncEventKind.RopeStart)
                {
                    w.Write(e.TimeMs);
                    w.Write(e.Target);
                    w.Write(e.Session);
                }
                else if (e.Kind == SyncEventKind.RopeEnd)
                {
                    w.Write(e.TimeMs);
                    w.Write(e.Session);
                    w.Write((byte)e.Rope);
                }
                else if (e.Kind == SyncEventKind.MountHit)
                {
                    w.Write(e.TimeMs);
                    w.Write(e.Target);
                    w.Write(e.Damage);
                }
                else if (e.Kind == SyncEventKind.MountDown)
                {
                    w.Write(e.TimeMs);
                }
                return ms.ToArray();
            }
        }

        public static bool TryRead(byte[] payload, out SyncEvent e)
        {
            e = new SyncEvent();
            if (payload == null || payload.Length < 7) return false;
            try
            {
                using (var ms = new MemoryStream(payload))
                using (var r = new BinaryReader(ms))
                {
                    e.Kind = (SyncEventKind)r.ReadByte();
                    if (e.Kind < SyncEventKind.Shot || e.Kind > SyncEventKind.MountDown) return false;
                    e.Entity = r.ReadUInt16();
                    e.Weapon = r.ReadUInt32();
                    if (e.Kind == SyncEventKind.Shot)
                    {
                        if (payload.Length < 7 + 4 + 24) return false;
                        e.TimeMs = r.ReadInt32();
                        e.Origin = new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        e.Direction = new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    }
                    else if (e.Kind == SyncEventKind.GrappleStart)
                    {
                        if (payload.Length < 7 + 27) return false;
                        e.TimeMs = r.ReadInt32();
                        e.Target = r.ReadUInt16();
                        e.Session = r.ReadByte();
                        e.Style = r.ReadUInt32();
                        e.Origin = new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        e.Heading = r.ReadSingle();
                    }
                    else if (e.Kind == SyncEventKind.GrappleEnd)
                    {
                        if (payload.Length < 7 + 6) return false;
                        e.TimeMs = r.ReadInt32();
                        e.Session = r.ReadByte();
                        e.Outcome = (GrappleOutcome)r.ReadByte();
                        if (e.Outcome < GrappleOutcome.Release || e.Outcome > GrappleOutcome.Abort) return false;
                    }
                    else if (e.Kind == SyncEventKind.Punch)
                    {
                        if (payload.Length < 7 + 7) return false;
                        e.TimeMs = r.ReadInt32();
                        e.Target = r.ReadUInt16();
                        e.Detail = r.ReadByte();
                    }
                    else if (e.Kind == SyncEventKind.RopeStart)
                    {
                        if (payload.Length < 7 + 7) return false;
                        e.TimeMs = r.ReadInt32();
                        e.Target = r.ReadUInt16();
                        e.Session = r.ReadByte();
                    }
                    else if (e.Kind == SyncEventKind.RopeEnd)
                    {
                        if (payload.Length < 7 + 6) return false;
                        e.TimeMs = r.ReadInt32();
                        e.Session = r.ReadByte();
                        e.Rope = (RopeOutcome)r.ReadByte();
                        if (e.Rope < RopeOutcome.Release || e.Rope > RopeOutcome.Abort) return false;
                    }
                    else if (e.Kind == SyncEventKind.MountHit)
                    {
                        if (payload.Length < 7 + 8) return false;
                        e.TimeMs = r.ReadInt32();
                        e.Target = r.ReadUInt16();
                        e.Damage = r.ReadInt16();
                        if (e.Damage < 1 || e.Damage > Hit.MaxDamage) return false;
                    }
                    else if (e.Kind == SyncEventKind.MountDown)
                    {
                        if (payload.Length < 7 + 4) return false;
                        e.TimeMs = r.ReadInt32();
                    }
                    return true;
                }
            }
            catch (EndOfStreamException) { return false; }
        }
    }
}
