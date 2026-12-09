// Reads a peer's parts back into the state the playback uses (plan steps 3.2 and 3.3): the Transform and
// Health parts win over the fixed PlayerState fields they duplicate. Kept apart from PlayerState itself,
// which session logic still reads, so the two can disagree only while the parts are still being switched on.
//
// Pure, so the tests run without the game.
namespace RDR2Coop.Net
{
    public static class PartsOverlay
    {
        /// <summary>
        /// Applies what the block carries for the sender's own ped. False when it carried neither part, so
        /// the caller knows the state came through untouched.
        /// </summary>
        public static bool Apply(ref PlayerState s, StateExtras x)
        {
            if (x == null || x.SelfId == 0) return false;
            bool any = false;
            byte[] body;
            if (x.TryPart(x.SelfId, PartKind.Transform, out body) && body.Length >= PartCodec.Size(PartKind.Transform))
            {
                TransformPart t;
                PartCodec.Read(body, 0, x.Origin, out t);
                s.Position = new Vec3(t.X, t.Y, t.Z);
                s.Velocity = new Vec3(t.VX, t.VY, t.VZ);
                s.Heading = t.Heading;
                any = true;
            }
            if (x.TryPart(x.SelfId, PartKind.Aim, out body) && body.Length >= PartCodec.Size(PartKind.Aim))
            {
                AimPart a;
                PartCodec.Read(body, 0, out a);
                var eye = new Vec3(s.Position.X, s.Position.Y, s.Position.Z + AimMath.EyeHeight);
                var dir = AimMath.Direction(s.Heading, a.Yaw, a.Pitch);
                // A point 30 m along the aim, rebuilt from the copy's own eye and body: the part carries the
                // direction, so where the copy stands does not change where it points.
                s.AimAt = new Vec3(eye.X + dir.X * 30f, eye.Y + dir.Y * 30f, eye.Z + dir.Z * 30f);
                Set(ref s.Pose, PoseFlags.Aiming, a.Aiming);
                any = true;
            }
            if (x.TryPart(x.SelfId, PartKind.Health, out body) && body.Length >= PartCodec.Size(PartKind.Health))
            {
                HealthPart h;
                PartCodec.Read(body, 0, out h);
                Set(ref s.Flags, StateFlags.Downed, h.Downed);
                Set(ref s.Flags, StateFlags.Dead, h.Dead);
                any = true;
            }
            // A vehicle stays on the old fields: MountPosition and MountHeading are the wagon's there.
            if ((s.Flags & StateFlags.Driving) == 0
                && x.TryPart(x.SelfId, PartKind.Ride, out body) && body.Length >= PartCodec.Size(PartKind.Ride))
            {
                RidePart r;
                PartCodec.Read(body, 0, out r);
                // The Ride part, not the duplicate flag, says whether the copy sits on a horse.
                Set(ref s.Flags, StateFlags.Mounted, r.Mount != 0);
                // Only the horse the Ride part names may move the mount: a Transform for anything else is not it.
                if (r.Mount != 0 && x.TryPart(r.Mount, PartKind.Transform, out body)
                    && body.Length >= PartCodec.Size(PartKind.Transform))
                {
                    TransformPart t;
                    PartCodec.Read(body, 0, x.Origin, out t);
                    s.MountPosition = new Vec3(t.X, t.Y, t.Z);
                    s.MountHeading = t.Heading;
                }
                any = true;
            }
            return any;
        }

        static void Set(ref StateFlags flags, StateFlags bit, bool on)
        {
            if (on) flags |= bit;
            else flags &= ~bit;
        }

        static void Set(ref PoseFlags flags, PoseFlags bit, bool on)
        {
            if (on) flags |= bit;
            else flags &= ~bit;
        }
    }
}
