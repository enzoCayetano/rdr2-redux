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
            if (x.TryPart(x.SelfId, PartKind.Health, out body) && body.Length >= PartCodec.Size(PartKind.Health))
            {
                HealthPart h;
                PartCodec.Read(body, 0, out h);
                Set(ref s.Flags, StateFlags.Downed, h.Downed);
                Set(ref s.Flags, StateFlags.Dead, h.Dead);
                any = true;
            }
            return any;
        }

        static void Set(ref StateFlags flags, StateFlags bit, bool on)
        {
            if (on) flags |= bit;
            else flags &= ~bit;
        }
    }
}
