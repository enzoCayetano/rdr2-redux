// Serialization for the state parts (plan step 2): fixed layout, little endian, hand written like
// Protocol.cs so the net48 build needs nothing extra.
//
// Positions are stored relative to the packet's origin (2 cm steps), so a whole area fits in 16 bits.
using System;

namespace RDR2Coop.Net
{
    public static class PartCodec
    {
        public const int HeaderSize = 4;   // entity id (2), part kind (1), version (1)

        public static int Size(PartKind kind)
        {
            switch (kind)
            {
                case PartKind.Transform: return 15;
                case PartKind.Aim: return 7;
                case PartKind.Health: return 2;
                case PartKind.Weapon: return 9;
                case PartKind.Task: return 8;
                case PartKind.Looks: return 9;
                case PartKind.Ride: return 3;
                default: return 0;
            }
        }

        static void U16(byte[] b, int at, ushort v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); }
        static void U32(byte[] b, int at, uint v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); b[at + 2] = (byte)(v >> 16); b[at + 3] = (byte)(v >> 24); }
        static ushort R16(byte[] b, int at) { return (ushort)(b[at] | (b[at + 1] << 8)); }
        static uint R32(byte[] b, int at) { return (uint)(b[at] | (b[at + 1] << 8) | (b[at + 2] << 16) | (b[at + 3] << 24)); }

        public static int Write(byte[] dst, int at, PartKind kind, ref TransformPart p, Vec3 origin)
        {
            U16(dst, at, (ushort)Q.Pos(p.X - origin.X)); U16(dst, at + 2, (ushort)Q.Pos(p.Y - origin.Y)); U16(dst, at + 4, (ushort)Q.Pos(p.Z - origin.Z));
            U16(dst, at + 6, (ushort)Q.Vel(p.VX)); U16(dst, at + 8, (ushort)Q.Vel(p.VY)); U16(dst, at + 10, (ushort)Q.Vel(p.VZ));
            U16(dst, at + 12, Q.Angle(p.Heading)); dst[at + 14] = p.State;
            return 15;
        }

        public static int Read(byte[] src, int at, Vec3 origin, out TransformPart p)
        {
            p = new TransformPart
            {
                X = origin.X + Q.PosBack((short)R16(src, at)), Y = origin.Y + Q.PosBack((short)R16(src, at + 2)), Z = origin.Z + Q.PosBack((short)R16(src, at + 4)),
                VX = Q.VelBack((short)R16(src, at + 6)), VY = Q.VelBack((short)R16(src, at + 8)), VZ = Q.VelBack((short)R16(src, at + 10)),
                Heading = Q.AngleBack(R16(src, at + 12)), State = src[at + 14],
            };
            return 15;
        }

        public static int Write(byte[] dst, int at, PartKind kind, ref AimPart p)
        {
            U16(dst, at, (ushort)Angle(p.Yaw, 720));
            U16(dst, at + 2, (ushort)Angle(p.Pitch + 90f, 360));
            U16(dst, at + 4, p.Target); dst[at + 6] = p.Flags;
            return 7;
        }

        // Round, not truncate: 10.3 degrees lands on the 0.5 step nearest to it.
        static int Angle(float degrees, int steps) { return (int)((Math.Round(degrees / Q.AimStep) % steps + steps) % steps); }

        public static int Read(byte[] src, int at, out AimPart p)
        {
            p = new AimPart
            {
                Yaw = R16(src, at) * Q.AimStep,
                Pitch = R16(src, at + 2) * Q.AimStep - 90f,
                Target = R16(src, at + 4),
                Flags = src[at + 6],
            };
            return 7;
        }

        public static int Write(byte[] dst, int at, PartKind kind, ref HealthPart p) { dst[at] = p.Percent; dst[at + 1] = p.Flags; return 2; }

        public static int Read(byte[] src, int at, out HealthPart p) { p = new HealthPart { Percent = src[at], Flags = src[at + 1] }; return 2; }

        public static int Write(byte[] dst, int at, PartKind kind, ref WeaponPart p)
        {
            U32(dst, at, p.InHand); U32(dst, at + 4, p.Slots); dst[at + 8] = p.Flags;
            return 9;
        }

        public static int Read(byte[] src, int at, out WeaponPart p)
        {
            p = new WeaponPart { InHand = R32(src, at), Slots = R32(src, at + 4), Flags = src[at + 8] };
            return 9;
        }

        public static int Write(byte[] dst, int at, PartKind kind, ref TaskPart p)
        {
            U16(dst, at, p.Task); U16(dst, at + 2, p.Target); U32(dst, at + 4, p.Scenario);
            return 8;
        }

        public static int Read(byte[] src, int at, out TaskPart p)
        {
            p = new TaskPart { Task = R16(src, at), Target = R16(src, at + 2), Scenario = R32(src, at + 4) };
            return 8;
        }

        public static int Write(byte[] dst, int at, PartKind kind, ref LooksPart p)
        {
            U32(dst, at, p.Model); U32(dst, at + 4, p.Outfit); dst[at + 8] = p.Flags;
            return 9;
        }

        public static int Read(byte[] src, int at, out LooksPart p)
        {
            p = new LooksPart { Model = R32(src, at), Outfit = R32(src, at + 4), Flags = src[at + 8] };
            return 9;
        }

        public static int Write(byte[] dst, int at, PartKind kind, ref RidePart p)
        {
            U16(dst, at, p.Mount); dst[at + 2] = (byte)p.Seat;
            return 3;
        }

        public static int Read(byte[] src, int at, out RidePart p)
        {
            p = new RidePart { Mount = R16(src, at), Seat = (sbyte)src[at + 2] };
            return 3;
        }
    }
}
