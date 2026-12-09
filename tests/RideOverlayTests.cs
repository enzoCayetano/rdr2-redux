// The horse as its own entity (plan step 3.7): the horse's Transform and the Ride part replace the duplicate
// mount fields of the old player message; a vehicle stays on the old fields.
using System;
using RDR2Coop.Net;

static class RideOverlayTests
{
    const ushort Me = 0x1001, Horse = 0x1002;
    static readonly Vec3 Origin = new Vec3(-283f, 790f, 118f);

    public static void Run(Action<bool, string> check)
    {
        var s = new PlayerState
        {
            Position = Origin,
            MountPosition = Origin + new Vec3(1f, 1f, 0f),
            MountHeading = 10f,
            Flags = StateFlags.Mounted,
        };

        // Riding: the horse's own Transform gives the mount's place and heading.
        var riding = Block();
        Add(riding, Me, PartKind.Ride, Ride(Horse));
        Add(riding, Horse, PartKind.Transform, Transform(Origin + new Vec3(20f, -4f, 1f), 135f));
        var a = s;
        check(PartsOverlay.Apply(ref a, riding), "ride: the block applies");
        check(Math.Abs(a.MountPosition.X - (Origin.X + 20f)) < 0.02f && Math.Abs(a.MountPosition.Y - (Origin.Y - 4f)) < 0.02f
              && Math.Abs(a.MountPosition.Z - (Origin.Z + 1f)) < 0.02f, "ride: the mount's place is the horse's transform");
        check(Math.Abs(a.MountHeading - 135f) < 1f, "ride: the mount's heading is the horse's");
        check(a.Mounted, "ride: a ride part naming a horse is mounted");

        // A Ride part naming a horse sets Mounted even when the state didn't have it.
        var b = s;
        b.Flags = 0;
        PartsOverlay.Apply(ref b, riding);
        check(b.Mounted, "ride: mounted comes from the ride part");

        // Mount 0: on foot.
        var off = Block();
        Add(off, Me, PartKind.Ride, Ride(0));
        var c = s;
        PartsOverlay.Apply(ref c, off);
        check(!c.Mounted, "ride: a ride part naming no horse is on foot");
        check(c.MountPosition.X == s.MountPosition.X, "ride: on foot leaves the old mount fields alone");

        // No Ride part in this packet: the state stays as it was.
        var none = Block();
        Add(none, Horse, PartKind.Transform, Transform(Origin + new Vec3(50f, 0f, 0f), 0f));
        var d = s;
        PartsOverlay.Apply(ref d, none);
        check(d.Mounted && d.MountPosition.X == s.MountPosition.X, "ride: no ride part, no change, whatever transforms ride along");

        // The Ride part names the horse but its Transform is missing: still mounted, old place kept.
        var noHorse = Block();
        Add(noHorse, Me, PartKind.Ride, Ride(Horse));
        var e = s;
        PartsOverlay.Apply(ref e, noHorse);
        check(e.Mounted && e.MountPosition.X == s.MountPosition.X && e.MountHeading == s.MountHeading,
            "ride: a missing horse transform keeps the old mount place");

        // A Transform for some other entity is not the horse.
        var other = Block();
        Add(other, Me, PartKind.Ride, Ride(Horse));
        Add(other, 0x1003, PartKind.Transform, Transform(Origin + new Vec3(80f, 0f, 0f), 0f));
        var f = s;
        PartsOverlay.Apply(ref f, other);
        check(f.MountPosition.X == s.MountPosition.X, "ride: only the named horse's transform is used");

        // Driving a wagon: MountPosition is the vehicle's, and the parts never touch it.
        var g = s;
        g.Flags = StateFlags.Driving;
        var wagon = Block();
        Add(wagon, Me, PartKind.Ride, Ride(0));
        Add(wagon, Horse, PartKind.Transform, Transform(Origin + new Vec3(30f, 0f, 0f), 0f));
        PartsOverlay.Apply(ref g, wagon);
        check((g.Flags & StateFlags.Driving) != 0 && g.MountPosition.X == s.MountPosition.X && g.MountHeading == s.MountHeading,
            "ride: a vehicle keeps its old fields");
        var h = s;
        h.Flags = StateFlags.Driving | StateFlags.Mounted;
        var namesHorse = Block();
        Add(namesHorse, Me, PartKind.Ride, Ride(Horse));
        Add(namesHorse, Horse, PartKind.Transform, Transform(Origin + new Vec3(30f, 0f, 0f), 0f));
        PartsOverlay.Apply(ref h, namesHorse);
        check(h.MountPosition.X == s.MountPosition.X, "ride: driving wins even if a horse is named");

        // The rider's own transform still drives Position as before.
        var both = Block();
        Add(both, Me, PartKind.Transform, Transform(Origin + new Vec3(20f, -4f, 2f), 135f));
        Add(both, Me, PartKind.Ride, Ride(Horse));
        Add(both, Horse, PartKind.Transform, Transform(Origin + new Vec3(20f, -4f, 1f), 135f));
        var i = s;
        PartsOverlay.Apply(ref i, both);
        check(Math.Abs(i.Position.Z - (Origin.Z + 2f)) < 0.02f && Math.Abs(i.MountPosition.Z - (Origin.Z + 1f)) < 0.02f,
            "ride: rider and horse each keep their own place");
    }

    static StateExtras Block() => new StateExtras { SelfId = Me, Origin = Origin };

    static void Add(StateExtras x, ushort entity, PartKind kind, byte[] body) =>
        x.Parts.Add(new PartBlob { Entity = entity, Kind = kind, Body = body });

    static byte[] Transform(Vec3 at, float heading)
    {
        var p = TransformPart.From(at.X, at.Y, at.Z, 0f, 5f, 0f, heading, 1);
        var body = new byte[PartCodec.Size(PartKind.Transform)];
        PartCodec.Write(body, 0, PartKind.Transform, ref p, Origin);
        return body;
    }

    static byte[] Ride(ushort mount)
    {
        var p = RidePart.From(mount, mount == 0 ? 0 : -1);
        var body = new byte[PartCodec.Size(PartKind.Ride)];
        PartCodec.Write(body, 0, PartKind.Ride, ref p);
        return body;
    }
}
