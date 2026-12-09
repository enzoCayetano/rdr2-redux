// Aim angles for the sync framework: the aim part stores yaw relative to the ped's heading and a pitch,
// and the playback side blends them. Both conversions are done in one place because wrap-around at 0/360
// is where this kind of code usually breaks.
//
// Pure; used by the capture side (heading + world aim -> part) and the playback side (part -> world aim).
namespace RDR2Coop.Net
{
    public static class AimMath
    {
        /// <summary>Wrap to [0, 360).</summary>
        public static float Wrap(float degrees)
        {
            degrees %= 360f;
            return degrees < 0f ? degrees + 360f : degrees;
        }

        /// <summary>Shortest signed difference b - a, in (-180, 180].</summary>
        public static float Delta(float a, float b)
        {
            float d = Wrap(b - a);
            return d > 180f ? d - 360f : d;
        }

        /// <summary>World yaw of an aim given the ped's heading and the aim's yaw relative to it.</summary>
        public static float ToWorld(float heading, float yawRelative) { return Wrap(heading + yawRelative); }

        /// <summary>Yaw relative to the ped's heading, for the aim part.</summary>
        public static float ToRelative(float heading, float worldYaw) { return Wrap(worldYaw - heading); }

        /// <summary>
        /// Angles of an aim for the aim part: yaw relative to the ped's heading, and pitch, from where the
        /// eye is. The eye matters: taking it from the body instead tilts the pitch by several degrees.
        /// </summary>
        public static void Angles(Vec3 eye, Vec3 at, float heading, out float yawRelative, out float pitch)
        {
            float dx = at.X - eye.X, dy = at.Y - eye.Y, dz = at.Z - eye.Z;
            float flat = (float)System.Math.Sqrt(dx * dx + dy * dy);
            if (flat < 0.01f) { yawRelative = 0f; pitch = 0f; return; }
            float worldYaw = (float)(System.Math.Atan2(-dx, dy) * 180.0 / System.Math.PI);
            yawRelative = ToRelative(heading, worldYaw);
            pitch = (float)(System.Math.Atan2(dz, flat) * 180.0 / System.Math.PI);
        }

        /// <summary>
        /// The unit direction an aim points in, from the angles the aim part stores. The exact inverse of
        /// <see cref="Angles"/>: heading in game degrees, yaw relative to it, pitch up positive.
        /// </summary>
        public static Vec3 Direction(float heading, float yawRelative, float pitch)
        {
            double yaw = (heading + yawRelative) * System.Math.PI / 180.0;
            double p = pitch * System.Math.PI / 180.0;
            float flat = (float)System.Math.Cos(p);
            return new Vec3((float)(-System.Math.Sin(yaw) * flat), (float)(System.Math.Cos(yaw) * flat), (float)System.Math.Sin(p));
        }

        /// <summary>
        /// Where the copy's eye is taken to be, above the ped's position: the playback has no head bone to ask
        /// on the wire, and a point 30 m out along the aim is barely moved by a decimetre here.
        /// </summary>
        public const float EyeHeight = 1.6f;

        /// <summary>Blend two yaw angles the short way round; t in [0,1].</summary>
        public static float BlendAngle(float a, float b, float t)
        {
            return Wrap(a + Delta(a, b) * t);
        }

        /// <summary>Blend an aim (yaw, pitch) without swinging through the back of the head.</summary>
        public static void Blend(float yawA, float pitchA, float yawB, float pitchB, float t, out float yaw, out float pitch)
        {
            yaw = BlendAngle(yawA, yawB, t);
            pitch = pitchA + (pitchB - pitchA) * t;
            if (pitch < -89f) pitch = -89f;
            if (pitch > 89f) pitch = 89f;
        }
    }
}
