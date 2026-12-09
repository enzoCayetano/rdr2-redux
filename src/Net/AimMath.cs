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
