// One packet of state parts plus the ack field (plan step 2). A packet is a header (ack sequence,
// part count) followed by parts, each with its 4-byte header and fixed-size body.
//
// Pure and hand written like Protocol.cs; the transport keeps its own envelope.
using System.Collections.Generic;

namespace RDR2Coop.Net
{
    public static class PartsPacket
    {
        public const int HeaderSize = 6;      // ack (4), part count (1), reserved (1)
        public const int MaxParts = 200;

        public static int WriteHeader(byte[] buf, uint ack, byte count)
        {
            buf[0] = (byte)ack; buf[1] = (byte)(ack >> 8); buf[2] = (byte)(ack >> 16); buf[3] = (byte)(ack >> 24);
            buf[4] = count; buf[5] = 0;
            return HeaderSize;
        }

        public static uint ReadAck(byte[] buf) { return (uint)(buf[0] | (buf[1] << 8) | (buf[2] << 16) | (buf[3] << 24)); }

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

        /// <summary>Splits parts over packets so each stays under <paramref name="maxBytes"/>.</summary>
        public static List<int> Plan(List<PartKind> kinds, int maxBytes)
        {
            var sizes = new List<int>();
            int at = HeaderSize, count = 0;
            for (int i = 0; i < kinds.Count; i++)
            {
                int size = PartSize(kinds[i]);
                if (size <= 0) continue;
                if (count > 0 && at + size > maxBytes)
                {
                    sizes.Add(count);
                    at = HeaderSize;
                    count = 0;
                }
                if (at + size > maxBytes) continue;   // cannot ever fit: caller chose a bad part
                at += size;
                count++;
            }
            if (count > 0) sizes.Add(count);
            return sizes;
        }
    }
}
