// One-off actions as reliable events (plan step 3): a shot, a weapon drawn or holstered. The payload is
// self-contained; the event channel only adds the sequence number and the resending.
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
    }

    public struct SyncEvent
    {
        public SyncEventKind Kind;
        public ushort Entity;      // who did it
        public uint Weapon;
        public Vec3 Origin;        // where the bullet left (Shot)
        public Vec3 Direction;     // unit direction (Shot)
        public int TimeMs;         // the sender's clock, for dropping stale playbacks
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
                    if (e.Kind < SyncEventKind.Shot || e.Kind > SyncEventKind.PropOn) return false;
                    e.Entity = r.ReadUInt16();
                    e.Weapon = r.ReadUInt32();
                    if (e.Kind == SyncEventKind.Shot)
                    {
                        if (payload.Length < 7 + 4 + 24) return false;
                        e.TimeMs = r.ReadInt32();
                        e.Origin = new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        e.Direction = new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    }
                    return true;
                }
            }
            catch (EndOfStreamException) { return false; }
        }
    }
}
