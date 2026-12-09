// State parts for the free-roam sync framework (plan step 2): every synced entity's state is split into
// these parts, each with its own change test and send rate, so a packet carries only what moved.
//
// Pure C#, no game calls, C# 7.3 like the rest of the network layer. Quantization is fixed and lossy on
// purpose: the values are what a stand-in can show without visible stepping.
using System;

namespace RDR2Coop.Net
{
    public enum PartKind : byte
    {
        None = 0,
        Transform = 1,
        Aim = 2,
        Health = 3,
        Weapon = 4,
        Task = 5,
        Looks = 6,
        Ride = 7,
    }

    public enum EntityKind : byte { Ped = 0, Horse = 1, Wagon = 2 }

    /// <summary>Where it is and how it moves. 2 cm, 0.1 m/s, 1 degree.</summary>
    public struct TransformPart
    {
        public float X, Y, Z;      // metres, net space
        public float VX, VY, VZ;   // m/s
        public float Heading;      // degrees, 0..360
        public byte State;         // 0 on foot, 1 mounted, 2 in a vehicle

        public static TransformPart From(float x, float y, float z, float vx, float vy, float vz, float heading, byte state)
        {
            return new TransformPart { X = x, Y = y, Z = z, VX = vx, VY = vy, VZ = vz, Heading = head(heading), State = state };
        }

        static float head(float h) { h %= 360f; return h < 0 ? h + 360f : h; }

        public bool SameAs(ref TransformPart o)
        {
            return Q.Same(X, o.X) && Q.Same(Y, o.Y) && Q.Same(Z, o.Z)
                && Q.Same(VX, o.VX) && Q.Same(VY, o.VY) && Q.Same(VZ, o.VZ)
                && Q.Same(Heading, o.Heading, 0.5f) && State == o.State;
        }
    }

    /// <summary>Where it looks and shoots. Angles from the ped's own body, 0.5 degree.</summary>
    public struct AimPart
    {
        public float Yaw, Pitch;   // degrees; yaw relative to heading, pitch up positive
        public ushort Target;      // net id or 0
        public byte Flags;         // 1 aiming, 2 holding a gun

        public static AimPart From(float yaw, float pitch, ushort target, bool aiming, bool armed)
        {
            return new AimPart { Yaw = wrap(yaw), Pitch = Math.Max(-89f, Math.Min(89f, pitch)), Target = target, Flags = (byte)((aiming ? 1 : 0) | (armed ? 2 : 0)) };
        }

        static float wrap(float d) { d %= 360f; return d < 0 ? d + 360f : d; }

        public bool Aiming { get { return (Flags & 1) != 0; } }
        public bool Armed { get { return (Flags & 2) != 0; } }

        public bool SameAs(ref AimPart o)
        {
            return Q.Same(Yaw, o.Yaw, 0.5f) && Q.Same(Pitch, o.Pitch, 0.5f) && Target == o.Target && Flags == o.Flags;
        }
    }

    /// <summary>Health and the states that change the pose without a task.</summary>
    public struct HealthPart
    {
        public byte Percent;       // 0..100
        public byte Flags;         // 1 downed, 2 dead, 4 ragdoll, 8 knocked out

        public static HealthPart From(int percent, bool downed, bool dead, bool ragdoll, bool knockedOut)
        {
            return new HealthPart
            {
                Percent = (byte)Math.Max(0, Math.Min(100, percent)),
                Flags = (byte)((downed ? 1 : 0) | (dead ? 2 : 0) | (ragdoll ? 4 : 0) | (knockedOut ? 8 : 0)),
            };
        }

        public bool Downed { get { return (Flags & 1) != 0; } }
        public bool Dead { get { return (Flags & 2) != 0; } }
        public bool Ragdoll { get { return (Flags & 4) != 0; } }
        public bool KnockedOut { get { return (Flags & 8) != 0; } }

        public bool SameAs(ref HealthPart o) { return Percent == o.Percent && Flags == o.Flags; }
    }

    /// <summary>What is in the hands and what is on the belt: one 32-bit slot mask, 5 s heartbeat.</summary>
    public struct WeaponPart
    {
        public uint InHand;        // weapon hash, 0 empty-handed
        public uint Slots;         // which of the 4 carry slots hold a weapon
        public byte Flags;         // 1 reloading

        public static WeaponPart From(uint inHand, uint slots, bool reloading)
        {
            return new WeaponPart { InHand = inHand, Slots = slots, Flags = (byte)(reloading ? 1 : 0) };
        }

        public bool Reloading { get { return (Flags & 1) != 0; } }

        // RDR2 attach points right holster, left holster, rifle, rifle alt: bit i of Slots is CarryPoints[i].
        public static readonly int[] CarryPoints = { 2, 3, 9, 10 };

        /// <summary>Which carry slots hold a weapon: bit i set when objectAt is true and the hash at that
        /// point is a weapon (not empty hands). Only the four carry points are ever read.</summary>
        public static uint SlotMask(Func<int, uint> hashAt, Func<int, bool> objectAt)
        {
            uint mask = 0;
            for (int i = 0; i < CarryPoints.Length; i++)
            {
                if (!objectAt(CarryPoints[i])) continue;
                uint h = hashAt(CarryPoints[i]);
                if (h != 0 && h != 0xA2719263) mask |= 1u << i;
            }
            return mask;
        }

        public bool SameAs(ref WeaponPart o) { return InHand == o.InHand && Slots == o.Slots && Flags == o.Flags; }
    }

    /// <summary>What it is doing, in the game's own task ids (TaskCatalog), 1 s heartbeat.</summary>
    public struct TaskPart
    {
        public ushort Task;        // TaskId
        public ushort Target;      // net id or 0 when the task needs no other entity
        public uint Scenario;      // scenario hash when the task is a scenario

        public static TaskPart From(TaskId task, ushort target, uint scenario)
        {
            return new TaskPart { Task = (ushort)task, Target = target, Scenario = scenario };
        }

        public TaskId Id { get { return (TaskId)Task; } }

        public bool SameAs(ref TaskPart o) { return Task == o.Task && Target == o.Target && Scenario == o.Scenario; }
    }

    /// <summary>How it looks: model, outfit, hat and mask, 15 s heartbeat.</summary>
    public struct LooksPart
    {
        public uint Model;
        public uint Outfit;
        public byte Flags;         // 1 hat on, 2 mask on, 4 hat knocked off

        public static LooksPart From(uint model, uint outfit, bool hatOn, bool maskOn, bool hatOff)
        {
            return new LooksPart { Model = model, Outfit = outfit, Flags = (byte)((hatOn ? 1 : 0) | (maskOn ? 2 : 0) | (hatOff ? 4 : 0)) };
        }

        public bool HatOn { get { return (Flags & 1) != 0; } }
        public bool MaskOn { get { return (Flags & 2) != 0; } }
        public bool HatKnockedOff { get { return (Flags & 4) != 0; } }

        public bool SameAs(ref LooksPart o) { return Model == o.Model && Outfit == o.Outfit && Flags == o.Flags; }
    }

    /// <summary>What carries it: a mount or a vehicle and a seat, 2 s heartbeat.</summary>
    public struct RidePart
    {
        public ushort Mount;       // net id of the horse or wagon, 0 none
        public sbyte Seat;         // -1 rider/driver, 0..15 a seat

        public static RidePart From(ushort mount, int seat)
        {
            return new RidePart { Mount = mount, Seat = (sbyte)Math.Max(-1, Math.Min(15, seat)) };
        }

        public bool SameAs(ref RidePart o) { return Mount == o.Mount && Seat == o.Seat; }
    }

    /// <summary>Quantization helpers: one place for the step sizes.</summary>
    public static class Q
    {
        public const float PosStep = 0.02f, VelStep = 0.1f, AngleStep = 1f, AimStep = 0.5f;

        public static short Pos(float v) { return (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, Math.Round(v / PosStep))); }
        public static float PosBack(short q) { return q * PosStep; }

        public static short Vel(float v) { return (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, Math.Round(v / VelStep))); }
        public static float VelBack(short q) { return q * VelStep; }

        public static ushort Angle(float v) { return (ushort)((Math.Round(v / AngleStep) % 360 + 360) % 360); }
        public static float AngleBack(ushort q) { return q * AngleStep; }

        public static ushort AimAngle(float v) { return (ushort)Q16(v, AimStep); }
        public static float AimAngleBack(ushort q) { return q * AimStep; }

        static int Q16(float v, float step) { return (int)((Math.Round(v / step) % (360.0 / step) + 360.0 / step) % (360.0 / step)); }

        public static bool Same(float a, float b) => Math.Abs(a - b) < PosStep * 0.5f;
        public static bool Same(float a, float b, float step) => Math.Abs(a - b) < step * 0.5f;
    }
}
