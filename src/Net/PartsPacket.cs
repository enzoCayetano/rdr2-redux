// One packet of state parts (plan step 2). A packet is a header, then parts, each with its 4-byte
// header and fixed-size body. The header holds one ack per peer and an origin, so a whole area's
// positions fit in 16 bits (2 cm steps, +-655 m around the origin) and each peer's event channel is
// acknowledged on its own.
//
// Pure and hand written like Protocol.cs; the transport keeps its own envelope.
using System;
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public struct AckEntry
    {
        public byte Peer;
        public uint Seq;
    }

    public struct PartAt
    {
        public PartKind Kind;
        public Vec3 Position;
    }

    public static class PartsPacket
    {
        public const int MaxAcks = 3;         // one per other player (four in a session)
        public const int AckSize = 5;         // peer (1), sequence (4)
        public const int OriginSize = 12;     // three floats
        public const int HeaderSize = 1 + MaxAcks * AckSize + OriginSize;   // 28
        public const int MaxParts = 200;

        // Acks: count in byte 0, then one entry each. The spare entries and the origin follow.
        public static int WriteHeader(byte[] buf, int at, List<AckEntry> acks, Vec3 origin)
        {
            int n = acks == null ? 0 : Math.Min(acks.Count, MaxAcks);
            buf[at] = (byte)n;
            for (int i = 0; i < n; i++)
            {
                int e = at + 1 + i * AckSize;
                buf[e] = acks[i].Peer;
                U32(buf, e + 1, acks[i].Seq);
            }
            for (int i = n; i < MaxAcks; i++)
            {
                int e = at + 1 + i * AckSize;
                buf[e] = 0;
                U32(buf, e + 1, 0);
            }
            int o = at + AckOffset;
            F32(buf, o, origin.X); F32(buf, o + 4, origin.Y); F32(buf, o + 8, origin.Z);
            return at + HeaderSize;
        }

        static int AckOffset { get { return 1 + MaxAcks * AckSize; } }

        public static int ReadAckCount(byte[] buf, int at) { return Math.Min((int)buf[at], MaxAcks); }

        public static AckEntry ReadAck(byte[] buf, int at, int i)
        {
            int e = at + 1 + i * AckSize;
            return new AckEntry { Peer = buf[e], Seq = GetU32(buf, e + 1) };
        }

        public static Vec3 ReadOrigin(byte[] buf, int at)
        {
            int o = at + AckOffset;
            return new Vec3(R32(buf, o), R32(buf, o + 4), R32(buf, o + 8));
        }

        public static int WritePart(byte[] buf, int at, ushort entityId, PartKind kind, byte[] body, int bodyLen)
        {
            buf[at] = (byte)(entityId >> 8);      // network order for the id: the low byte carries the part kind
            buf[at + 1] = (byte)entityId;
            buf[at + 2] = (byte)kind;
            buf[at + 3] = 1;                      // layout version
            System.Buffer.BlockCopy(body, 0, buf, at + PartCodec.HeaderSize, bodyLen);
            return at + PartCodec.HeaderSize + bodyLen;
        }

        public static bool TryReadPart(byte[] buf, ref int at, out ushort entityId, out PartKind kind, out byte[] body)
        {
            entityId = 0; kind = PartKind.None; body = null;
            if (at + PartCodec.HeaderSize > buf.Length) return false;
            entityId = (ushort)((buf[at] << 8) | buf[at + 1]);
            kind = (PartKind)buf[at + 2];
            int size = PartCodec.Size(kind);
            if (size == 0 || at + PartCodec.HeaderSize + size > buf.Length) return false;
            body = new byte[size];
            System.Buffer.BlockCopy(buf, at + PartCodec.HeaderSize, body, 0, size);
            at += PartCodec.HeaderSize + size;
            return true;
        }

        /// <summary>Bytes a part needs on the wire, body included.</summary>
        public static int PartSize(PartKind kind) { return PartCodec.HeaderSize + PartCodec.Size(kind); }

        /// <summary>
        /// Groups part indices into packets: each under <paramref name="maxBytes"/> and no further from
        /// its origin than a 16-bit 2 cm step reaches. The first part of a packet is its origin.
        /// </summary>
        public static List<List<int>> PlanAt(List<PartAt> parts, int maxBytes)
        {
            var packets = new List<List<int>>();
            List<int> cur = null;
            Vec3 origin = new Vec3(0, 0, 0);
            int size = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                int bytes = PartSize(parts[i].Kind);
                if (bytes <= 0 || bytes > maxBytes) continue;   // cannot ever fit: caller chose a bad part
                bool fits = cur != null && size + bytes <= maxBytes && Compact.InRange(parts[i].Position, origin);
                if (!fits)
                {
                    cur = new List<int>();
                    packets.Add(cur);
                    origin = parts[i].Position;
                    size = 0;
                }
                cur.Add(i);
                size += bytes;
            }
            return packets;
        }

        static void U32(byte[] b, int at, uint v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); b[at + 2] = (byte)(v >> 16); b[at + 3] = (byte)(v >> 24); }
        static uint GetU32(byte[] b, int at) { return (uint)(b[at] | (b[at + 1] << 8) | (b[at + 2] << 16) | (b[at + 3] << 24)); }
        static void F32(byte[] b, int at, float v) { var x = BitConverter.GetBytes(v); b[at] = x[0]; b[at + 1] = x[1]; b[at + 2] = x[2]; b[at + 3] = x[3]; }
        static float R32(byte[] b, int at) { return BitConverter.ToSingle(new[] { b[at], b[at + 1], b[at + 2], b[at + 3] }, 0); }
    }
}
