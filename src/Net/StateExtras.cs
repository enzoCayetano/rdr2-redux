// The extra blocks a State packet can carry behind its fixed fields (plan step 3): the sender's state
// parts, and its reliable events. Each block is `marker, type, length` then its body, so an older
// reader stops after the fixed fields and a newer one skips a block type it does not know.
//
// Pure and hand written like Protocol.cs.
using System.Collections.Generic;
using System.IO;

namespace RDR2Coop.Net
{
    public struct PartBlob
    {
        public ushort Entity;
        public PartKind Kind;
        public byte[] Body;
    }

    public struct EventBlob
    {
        public uint Seq;
        public byte[] Payload;
    }

    /// <summary>What a player's State packet carries beyond PlayerState.</summary>
    public sealed class StateExtras
    {
        public ushort SelfId;                  // the net id the sender uses for their own ped
        public Vec3 Origin;                    // parts are stored relative to it (the sender's position)
        public readonly List<AckEntry> Acks = new List<AckEntry>();
        public readonly List<PartBlob> Parts = new List<PartBlob>();
        public readonly List<EventBlob> Events = new List<EventBlob>();
        public bool ReliableCapable;   // the sender understands block type 5: an empty reliable block says so
        public readonly List<ReliableBlob> Reliable = new List<ReliableBlob>();   // hits and handoffs on the acked channel (ReliableHits)
        public readonly List<VehicleLook> VehicleLooks = new List<VehicleLook>();
        public readonly List<VehicleDamage> VehicleDamages = new List<VehicleDamage>();

        public int Count { get { return Parts.Count + Events.Count + Reliable.Count + VehicleLooks.Count + VehicleDamages.Count; } }
        public void Clear() { Acks.Clear(); Parts.Clear(); Events.Clear(); ReliableCapable = false; Reliable.Clear(); VehicleLooks.Clear(); VehicleDamages.Clear(); }

        public bool TryPart(ushort entity, PartKind kind, out byte[] body)
        {
            body = null;
            for (int i = 0; i < Parts.Count; i++)
                if (Parts[i].Entity == entity && Parts[i].Kind == kind) { body = Parts[i].Body; return true; }
            return false;
        }
    }

    public static class StateExtrasCodec
    {
        public const byte Marker = 0x53;     // 'S'
        public const byte TypeParts = 1, TypeEvents = 2, TypeVehicleLooks = 3, TypeVehicleDamage = 4, TypeReliable = 5;
        public const int BlockHead = 4;      // marker, type, length
        public const int MaxBlockBytes = 1200;
        public const int MaxVehicleLooks = 16;
        public const int MaxVehicleDamage = 16;
        public const int MaxReliableBlobs = 40;

        /// <summary>Blocks left out because their body was over the cap. A silent drop hides a bug: /net shows this.</summary>
        public static int DroppedBlocks;

        public static byte[] PartsBlock(StateExtras x)
        {
            if (!IsFinite(x.Origin)) return null;
            if (x.Parts.Count == 0 && x.Acks.Count == 0) return null;
            using (var ms = new MemoryStream(64))
            using (var w = new BinaryWriter(ms))
            {
                w.Write(x.SelfId);
                var head = new byte[PartsPacket.HeaderSize];
                PartsPacket.WriteHeader(head, 0, x.Acks, x.Origin);
                w.Write(head);
                foreach (var p in x.Parts)
                {
                    var body = p.Body ?? new byte[PartCodec.Size(p.Kind)];
                    w.Write(p.Entity);
                    w.Write((byte)p.Kind);
                    w.Write((byte)1);                  // layout version
                    w.Write(body);
                }
                return ms.ToArray();
            }
        }

        /// <summary>
        /// Every part's position is origin + steps * 0.02, so a NaN or infinite origin would reach the
        /// game as a NaN position: no such block is written, and one read is refused.
        /// </summary>
        static bool IsFinite(Vec3 v)
        {
            return !float.IsNaN(v.X) && !float.IsInfinity(v.X)
                && !float.IsNaN(v.Y) && !float.IsInfinity(v.Y)
                && !float.IsNaN(v.Z) && !float.IsInfinity(v.Z);
        }

        public static byte[] EventsBlock(StateExtras x)
        {
            if (x.Events.Count == 0) return null;
            using (var ms = new MemoryStream(64))
            using (var w = new BinaryWriter(ms))
            {
                w.Write((ushort)x.Events.Count);
                foreach (var e in x.Events)
                {
                    w.Write(e.Seq);
                    w.Write((ushort)e.Payload.Length);
                    w.Write(e.Payload);
                }
                return ms.ToArray();
            }
        }

        public static byte[] VehicleLooksBlock(StateExtras x)
        {
            if (x.VehicleLooks.Count == 0) return null;
            int count = x.VehicleLooks.Count < MaxVehicleLooks ? x.VehicleLooks.Count : MaxVehicleLooks;
            using (var ms = new MemoryStream(2 + VehicleLook.WireSize * count))
            using (var w = new BinaryWriter(ms))
            {
                w.Write((ushort)count);
                for (int i = 0; i < count; i++)
                {
                    var look = x.VehicleLooks[i];
                    w.Write(look.Id);
                    w.Write(look.Livery);
                    w.Write(look.Tint);
                    w.Write(look.Extras);
                    w.Write(look.ExtrasPresent);
                    w.Write(look.PropSet);
                }
                return ms.ToArray();
            }
        }

        public static byte[] VehicleDamageBlock(StateExtras x)
        {
            if (x.VehicleDamages.Count == 0) return null;
            int count = x.VehicleDamages.Count < MaxVehicleDamage ? x.VehicleDamages.Count : MaxVehicleDamage;
            using (var ms = new MemoryStream(2 + VehicleDamage.WireSize * count))
            using (var w = new BinaryWriter(ms))
            {
                w.Write((ushort)count);
                for (int i = 0; i < count; i++)
                {
                    var dmg = x.VehicleDamages[i];
                    w.Write(dmg.Id);
                    w.Write(dmg.Wheels);
                    w.Write(dmg.Doors);
                    w.Write(dmg.BodyPct);
                }
                return ms.ToArray();
            }
        }

        public static byte[] ReliableBlock(StateExtras x)
        {
            if (x.Reliable.Count == 0 && !x.ReliableCapable) return null;
            int count = x.Reliable.Count < MaxReliableBlobs ? x.Reliable.Count : MaxReliableBlobs;
            using (var ms = new MemoryStream(2 + ReliableBlob.HeadSize * count))
            using (var w = new BinaryWriter(ms))
            {
                w.Write((ushort)count);
                for (int i = 0; i < count; i++)
                {
                    var blob = x.Reliable[i];
                    w.Write(blob.To);
                    w.Write(blob.Seq);
                    w.Write((ushort)blob.Payload.Length);
                    w.Write(blob.Payload);
                }
                return ms.ToArray();
            }
        }

        /// <summary>Every block, envelope included: what goes behind the fixed State fields.</summary>
        public static List<byte[]> Blocks(StateExtras x)
        {
            var blocks = new List<byte[]>();
            Add(blocks, TypeParts, PartsBlock(x));
            Add(blocks, TypeEvents, EventsBlock(x));
            Add(blocks, TypeVehicleLooks, VehicleLooksBlock(x));
            Add(blocks, TypeVehicleDamage, VehicleDamageBlock(x));
            Add(blocks, TypeReliable, ReliableBlock(x));
            return blocks;
        }

        static void Add(List<byte[]> blocks, byte type, byte[] body)
        {
            if (body == null || body.Length == 0) return;   // nothing to send, not a drop
            if (body.Length > MaxBlockBytes) { DroppedBlocks++; return; }
            var block = new byte[BlockHead + body.Length];
            block[0] = Marker; block[1] = type;
            block[2] = (byte)body.Length; block[3] = (byte)(body.Length >> 8);
            System.Buffer.BlockCopy(body, 0, block, BlockHead, body.Length);
            blocks.Add(block);
        }

        /// <summary>
        /// The blocks behind the fixed fields, or null when there are none. Garbage and unknown block
        /// types are skipped, so one bad block never costs the state that came with it.
        /// </summary>
        public static StateExtras TryDecode(BinaryReader r)
        {
            StateExtras x = null;
            while (r.BaseStream.Length - r.BaseStream.Position >= BlockHead)
            {
                byte marker = r.ReadByte();
                if (marker != Marker) return x;          // not ours: stop, keep what was read
                byte type = r.ReadByte();
                int len = r.ReadByte() | (r.ReadByte() << 8);
                if (len <= 0 || r.BaseStream.Length - r.BaseStream.Position < len) return x;
                var body = r.ReadBytes(len);
                if (x == null) x = new StateExtras();
                if (type == TypeParts) ReadParts(body, x);
                else if (type == TypeEvents) ReadEvents(body, x);
                else if (type == TypeVehicleLooks) ReadVehicleLooks(body, x);
                else if (type == TypeVehicleDamage) ReadVehicleDamage(body, x);
                else if (type == TypeReliable) ReadReliable(body, x);
                // any other type: its length was enough to skip it
            }
            return x;
        }

        static void ReadParts(byte[] body, StateExtras x)
        {
            if (body.Length < 2 + PartsPacket.HeaderSize) return;
            int at = 0;
            x.SelfId = (ushort)(body[0] | (body[1] << 8));
            at = 2;
            int acks = PartsPacket.ReadAckCount(body, at);
            for (int i = 0; i < acks; i++) x.Acks.Add(PartsPacket.ReadAck(body, at, i));
            var origin = PartsPacket.ReadOrigin(body, at);
            if (!IsFinite(origin)) return;
            x.Origin = origin;
            at += PartsPacket.HeaderSize;
            while (at < body.Length)
            {
                if (at + 4 > body.Length) return;
                ushort entity = (ushort)(body[at] | (body[at + 1] << 8));
                var kind = (PartKind)body[at + 2];
                byte version = body[at + 3];
                at += 4;
                if (version != 1) return;   // a layout this build doesn't know: stop rather than guess its size
                int size = PartCodec.Size(kind);
                if (size == 0 || at + size > body.Length) return;
                var part = new byte[size];
                System.Buffer.BlockCopy(body, at, part, 0, size);
                at += size;
                x.Parts.Add(new PartBlob { Entity = entity, Kind = kind, Body = part });
            }
        }

        static void ReadEvents(byte[] body, StateExtras x)
        {
            if (body.Length < 2) return;
            int count = body[0] | (body[1] << 8);
            int at = 2;
            for (int i = 0; i < count; i++)
            {
                if (at + 6 > body.Length) return;
                uint seq = (uint)(body[at] | (body[at + 1] << 8) | (body[at + 2] << 16) | (body[at + 3] << 24));
                int len = body[at + 4] | (body[at + 5] << 8);
                at += 6;
                if (len <= 0 || at + len > body.Length) return;
                var payload = new byte[len];
                System.Buffer.BlockCopy(body, at, payload, 0, len);
                at += len;
                x.Events.Add(new EventBlob { Seq = seq, Payload = payload });
            }
        }

        // A count that promises more than the body holds keeps only the blobs that are all there.
        // Any type-5 block marks the sender capable, even a malformed one.
        static void ReadReliable(byte[] body, StateExtras x)
        {
            x.ReliableCapable = true;
            if (body.Length < 2) return;
            int count = body[0] | (body[1] << 8);
            if (count > MaxReliableBlobs) count = MaxReliableBlobs;
            int at = 2;
            for (int i = 0; i < count; i++)
            {
                if (at + ReliableBlob.HeadSize > body.Length) return;
                byte to = body[at];
                uint seq = (uint)(body[at + 1] | (body[at + 2] << 8) | (body[at + 3] << 16) | (body[at + 4] << 24));
                int len = body[at + 5] | (body[at + 6] << 8);
                at += ReliableBlob.HeadSize;
                if (len <= 0 || at + len > body.Length) return;
                var payload = new byte[len];
                System.Buffer.BlockCopy(body, at, payload, 0, len);
                at += len;
                x.Reliable.Add(new ReliableBlob { To = to, Seq = seq, Payload = payload });
            }
        }

        // A count that promises more than the body holds keeps only the looks that are all there.
        static void ReadVehicleLooks(byte[] body, StateExtras x)
        {
            if (body.Length < 2) return;
            int count = body[0] | (body[1] << 8);
            if (count > MaxVehicleLooks) count = MaxVehicleLooks;
            int at = 2;
            for (int i = 0; i < count; i++)
            {
                if (at + VehicleLook.WireSize > body.Length) return;
                x.VehicleLooks.Add(new VehicleLook
                {
                    Id = (ushort)(body[at] | (body[at + 1] << 8)),
                    Livery = (sbyte)body[at + 2],
                    Tint = (sbyte)body[at + 3],
                    Extras = (uint)(body[at + 4] | (body[at + 5] << 8) | (body[at + 6] << 16) | (body[at + 7] << 24)),
                    ExtrasPresent = (uint)(body[at + 8] | (body[at + 9] << 8) | (body[at + 10] << 16) | (body[at + 11] << 24)),
                    PropSet = (uint)(body[at + 12] | (body[at + 13] << 8) | (body[at + 14] << 16) | (body[at + 15] << 24)),
                });
                at += VehicleLook.WireSize;
            }
        }

        // A count that promises more than the body holds keeps only the rows that are all there.
        static void ReadVehicleDamage(byte[] body, StateExtras x)
        {
            if (body.Length < 2) return;
            int count = body[0] | (body[1] << 8);
            if (count > MaxVehicleDamage) count = MaxVehicleDamage;
            int at = 2;
            for (int i = 0; i < count; i++)
            {
                if (at + VehicleDamage.WireSize > body.Length) return;
                x.VehicleDamages.Add(new VehicleDamage
                {
                    Id = (ushort)(body[at] | (body[at + 1] << 8)),
                    Wheels = body[at + 2],
                    Doors = body[at + 3],
                    BodyPct = body[at + 4],
                });
                at += VehicleDamage.WireSize;
            }
        }
    }
}
