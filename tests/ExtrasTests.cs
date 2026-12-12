// The blocks behind a State packet's fixed fields (plan step 3.2): parts, events, and an older reader
// that knows none of them.
// Pure, so the tests run without the game; src/Net/StateExtras.cs and PartCache.cs use them.
using System;
using RDR2Coop.Net;

static class ExtrasTests
{
    public static void Run(Action<bool, string> check)
    {
        var s = new PlayerState
        {
            Seq = 7, TimeMs = 1234, Flags = StateFlags.Mounted, PedModel = 0x12345,
            Position = new Vec3(-283f, 790f, 118f), Heading = 90f, Velocity = new Vec3(0f, 1f, 0f),
            Weapon = 0x28A56A2A, Health = 200, Honor = 3,
        };
        var origin = new Vec3(-283f, 790f, 118f);
        var x = new StateExtras { SelfId = 0x1001, Origin = origin };
        AddPart(x, 0x1001, PartKind.Transform, MakeTransform(origin, 90f));
        AddPart(x, 0x1002, PartKind.Transform, MakeTransform(origin + new Vec3(1f, 0, 0), 45f));
        AddPart(x, 0x1001, PartKind.Aim, MakeAim(10.3f, -4.2f));
        AddPart(x, 0x1001, PartKind.Health, MakeHealth(78, true));
        AddPart(x, 0x1001, PartKind.Weapon, MakeWeapon(0x28A56A2A, true));
        AddPart(x, 0x1001, PartKind.Looks, MakeLooks(0x12345, 0x999));
        AddPart(x, 0x1001, PartKind.Ride, MakeRide(0x1002, 0));
        for (int i = 1; i <= 8; i++)
            x.Events.Add(new EventBlob
            {
                Seq = (uint)i,
                Payload = SyncEventCodec.Write(new SyncEvent
                {
                    Kind = SyncEventKind.Shot, Entity = 0x1001, Weapon = 0x28A56A2A,
                    Origin = origin, Direction = new Vec3(0f, 1f, 0f), TimeMs = 500 + i,
                }),
            });

        var full = Protocol.State(s, x);
        var plain = Protocol.State(s);
        check(full.Length > plain.Length, "extras: the packet grows with its blocks");
        check(full.Length <= Protocol.WorldPartBudget, $"extras: all parts and eight shots stay under the cap ({full.Length} bytes)");

        // A newer reader: every part and event comes back.
        var got = Protocol.Read(full, full.Length);
        check(got != null && got.Extras != null, "extras: the block is read");
        check(got.Extras.SelfId == 0x1001, "extras: the sender's own net id");
        check(got.Extras.Parts.Count == 7, "extras: seven parts");
        check(got.Extras.Events.Count == 8, "extras: eight events");
        check(got.State.Position.X == -283f && got.State.Weapon == 0x28A56A2A && got.State.Health == 200,
            "extras: the fixed fields survive the blocks");

        byte[] body;
        check(got.Extras.TryPart(0x1002, PartKind.Transform, out body), "extras: the horse's transform is there");
        TransformPart horse;
        PartCodec.Read(body, 0, origin, out horse);
        check(Math.Abs(horse.X - (-282f)) <= 0.01f && Math.Abs(horse.Heading - 45f) <= 0.5f, "extras: a part keeps its values");

        check(got.Extras.TryPart(0x1001, PartKind.Aim, out body), "extras: aim");
        AimPart aim;
        PartCodec.Read(body, 0, out aim);
        check(Math.Abs(aim.Yaw - 10.5f) < 0.01f && Math.Abs(aim.Pitch + 4.0f) <= 0.5f, "extras: aim angles survive the block");

        SyncEvent shot;
        check(SyncEventCodec.TryRead(got.Extras.Events[3].Payload, out shot) && shot.Kind == SyncEventKind.Shot
              && shot.Entity == 0x1001 && shot.TimeMs == 504, "extras: an event payload survives");
        check(Math.Abs(shot.Direction.Y - 1f) < 0.001f, "extras: the shot direction survives");

        // An older reader stops at the end of the fixed fields and ignores the rest.
        var old = Protocol.Read(full, plain.Length);
        check(old != null && old.Extras == null, "extras: a reader without the block sees none");
        check(old.State.Position.X == -283f && old.State.Weapon == 0x28A56A2A && old.State.ActState == 0,
            "extras: it reads the same fields an old build wrote");

        // A garbled block costs the blocks, never the state.
        var broken = (byte[])full.Clone();
        broken[plain.Length] = 0x00;   // the block marker
        var either = Protocol.Read(broken, broken.Length);
        check(either != null && either.Extras == null && either.State.Seq == 7, "extras: a bad marker keeps the state");

        // A block from a newer build with a part layout this build doesn't know: everything before it is
        // kept, and reading stops there (the rest of the block is not guessed at).
        var ms = new System.IO.MemoryStream();
        var bw = new System.IO.BinaryWriter(ms);
        bw.Write((ushort)0x1001);
        var head = new byte[PartsPacket.HeaderSize];
        PartsPacket.WriteHeader(head, 0, null, origin);
        bw.Write(head);
        var t = MakeTransform(origin, 90f);
        bw.Write((ushort)0x1001); bw.Write((byte)PartKind.Transform); bw.Write((byte)1); bw.Write(t);
        bw.Write((ushort)0x1001); bw.Write((byte)PartKind.Looks); bw.Write((byte)2);
        bw.Write(new byte[PartCodec.Size(PartKind.Looks) + 1]);
        var h = MakeHealth(50, false);
        bw.Write((ushort)0x1001); bw.Write((byte)PartKind.Health); bw.Write((byte)1); bw.Write(h);
        var vbody = ms.ToArray();
        var vblock = new byte[StateExtrasCodec.BlockHead + vbody.Length];
        vblock[0] = StateExtrasCodec.Marker; vblock[1] = StateExtrasCodec.TypeParts;
        vblock[2] = (byte)vbody.Length; vblock[3] = (byte)(vbody.Length >> 8);
        Buffer.BlockCopy(vbody, 0, vblock, StateExtrasCodec.BlockHead, vbody.Length);
        var newer = new byte[plain.Length + vblock.Length];
        Buffer.BlockCopy(plain, 0, newer, 0, plain.Length);
        Buffer.BlockCopy(vblock, 0, newer, plain.Length, vblock.Length);
        var v2 = Protocol.Read(newer, newer.Length);
        check(v2 != null && v2.Extras != null && v2.Extras.Parts.Count == 1
              && v2.Extras.Parts[0].Kind == PartKind.Transform,
            "extras: a part of an unknown layout ends the read, keeping what came before");
        check(v2 != null && v2.State.Seq == 7, "extras: the state still arrives with a newer block");

        // A non-finite origin is refused: every part is origin + steps, so one NaN reaches the game as a NaN position.
        // The reader keeps the acks and drops the parts; the writer sends no parts block at all.
        var badOrigins = new[] { new Vec3(float.NaN, 0f, 0f), new Vec3(0f, float.PositiveInfinity, 0f), new Vec3(0f, 0f, float.NegativeInfinity) };
        foreach (var bad in badOrigins)
        {
            var acks = new System.Collections.Generic.List<AckEntry> { new AckEntry { Peer = 2, Seq = 9 } };
            var bms = new System.IO.MemoryStream();
            var bbw = new System.IO.BinaryWriter(bms);
            bbw.Write((ushort)0x1001);
            var bhead = new byte[PartsPacket.HeaderSize];
            PartsPacket.WriteHeader(bhead, 0, acks, bad);
            bbw.Write(bhead);
            bbw.Write((ushort)0x1001); bbw.Write((byte)PartKind.Transform); bbw.Write((byte)1); bbw.Write(MakeTransform(origin, 90f));
            var bbody = bms.ToArray();
            var bblock = new byte[StateExtrasCodec.BlockHead + bbody.Length];
            bblock[0] = StateExtrasCodec.Marker; bblock[1] = StateExtrasCodec.TypeParts;
            bblock[2] = (byte)bbody.Length; bblock[3] = (byte)(bbody.Length >> 8);
            Buffer.BlockCopy(bbody, 0, bblock, StateExtrasCodec.BlockHead, bbody.Length);
            var badPacket = new byte[plain.Length + bblock.Length];
            Buffer.BlockCopy(plain, 0, badPacket, 0, plain.Length);
            Buffer.BlockCopy(bblock, 0, badPacket, plain.Length, bblock.Length);
            var readBad = Protocol.Read(badPacket, badPacket.Length);
            check(readBad != null && readBad.State.Seq == 7, "origin: the state still arrives with a non-finite origin");
            check(readBad != null && readBad.Extras != null && readBad.Extras.Parts.Count == 0,
                "origin: no parts are taken from a block whose origin is " + bad.X + "," + bad.Y + "," + bad.Z);
            check(readBad != null && readBad.Extras != null && readBad.Extras.Acks.Count == 1 && readBad.Extras.Acks[0].Seq == 9,
                "origin: the acks still arrive");

            var sent = new StateExtras { SelfId = 0x1001, Origin = bad };
            sent.Acks.Add(new AckEntry { Peer = 2, Seq = 9 });
            AddPart(sent, 0x1001, PartKind.Transform, MakeTransform(origin, 90f));
            var wire = Protocol.Read(Protocol.State(s, sent), Protocol.State(s, sent).Length);
            check(wire != null && wire.State.Seq == 7 && wire.Extras == null,
                "origin: the writer sends no parts block for a non-finite origin");
        }
        var okOrigin = new StateExtras { SelfId = 0x1001, Origin = origin };
        AddPart(okOrigin, 0x1001, PartKind.Transform, MakeTransform(origin, 90f));
        var okWire = Protocol.Read(Protocol.State(s, okOrigin), Protocol.State(s, okOrigin).Length);
        check(okWire != null && okWire.Extras != null && okWire.Extras.Parts.Count == 1
              && okWire.Extras.Origin.X == origin.X && okWire.Extras.Origin.Y == origin.Y && okWire.Extras.Origin.Z == origin.Z,
            "origin: a finite origin round trips unchanged");

        // Parts go out on change, and again on their heartbeat.
        var cache = new PartCache();
        var hp = MakeHealth(80, false);
        check(cache.Due(0x1001, PartKind.Health, hp, 0), "cache: the first one goes");
        check(cache.Due(0x1001, PartKind.Health, hp, 50) && cache.Due(0x1001, PartKind.Health, hp, 100),
            "cache: a change rides the next two packets, so one lost packet does not hold it back");
        check(!cache.Due(0x1001, PartKind.Health, hp, 150), "cache: an unchanged part waits");
        check(cache.Due(0x1001, PartKind.Health, hp, 2000), "cache: the heartbeat sends it again");
        var lower = MakeHealth(79, false);
        check(cache.Due(0x1001, PartKind.Health, lower, 2100), "cache: a change goes at once");
        check(cache.Due(0x1001, PartKind.Health, lower, 2150) && cache.Due(0x1001, PartKind.Health, lower, 2200)
              && !cache.Due(0x1001, PartKind.Health, lower, 2250), "cache: a second change restarts the repeats");
        check(cache.Due(0x1001, PartKind.Transform, MakeTransform(origin, 1f), 2101), "cache: a fast part goes every time");
        check(cache.Due(0x1001, PartKind.Transform, MakeTransform(origin, 1f), 2102), "cache: an unchanged fast part goes again, so a loss is made up");
        check(cache.Due(0x1001, PartKind.Transform, MakeTransform(origin, 1f), 2103), "cache: and again on the next packet");
        cache.Forget(0x1001);
        check(cache.Due(0x1001, PartKind.Health, hp, 2103), "cache: a forgotten entity starts again");
        check(PartRates.HeartbeatMs(PartKind.Transform) == 0,
            "cache: Transform stays every packet until change detection compares absolute positions");

        // A block over the cap is left out and counted, rather than sent truncated.
        int dropped = StateExtrasCodec.DroppedBlocks;
        var big = new StateExtras { SelfId = 0x1001, Origin = origin };
        for (int i = 0; i < 70; i++)
            big.Parts.Add(new PartBlob { Entity = (ushort)(0x1000 + i), Kind = PartKind.Transform, Body = MakeTransform(origin, 0f) });
        check(StateExtrasCodec.Blocks(big).Count == 0, "extras: a block over the cap is left out whole");
        check(StateExtrasCodec.DroppedBlocks == dropped + 1, "extras: and the drop is counted, not silent");

        // The playback takes position and the downed flag from the parts when the block carries them.
        var shifted = new StateExtras { SelfId = 0x1001, Origin = origin };
        AddPart(shifted, 0x1001, PartKind.Transform, MakeTransform(origin + new Vec3(5f, 0f, 0f), 90f));
        AddPart(shifted, 0x1001, PartKind.Health, MakeHealth(78, true));
        var played = s;
        check(PartsOverlay.Apply(ref played, shifted), "parts: the block applies to the state");
        check(Math.Abs(played.Position.X - (s.Position.X + 5f)) < 0.02f, "parts: position comes from the transform part");
        check((played.Flags & StateFlags.Downed) != 0, "parts: the downed flag comes from health");

        var upState = s;
        var noDown = new StateExtras { SelfId = 0x1001, Origin = origin };
        AddPart(noDown, 0x1001, PartKind.Health, MakeHealth(90, false));
        PartsOverlay.Apply(ref upState, noDown);
        check((upState.Flags & StateFlags.Downed) == 0, "parts: health without downed clears it");
        check(upState.Position.X == s.Position.X, "parts: a block without a transform leaves the position alone");

        // The aim part is a direction: the copy rebuilds a point along it from its own eye.
        var aimed = s;
        var aimOnly = new StateExtras { SelfId = 0x1001, Origin = origin };
        AddPart(aimOnly, 0x1001, PartKind.Aim, MakeAim(90f, 0f));
        PartsOverlay.Apply(ref aimed, aimOnly);
        check((aimed.Pose & PoseFlags.Aiming) != 0, "parts: an aiming part sets the aiming pose");
        check(aimed.AimAt.Y < aimed.Position.Y - 5f && Math.Abs(aimed.AimAt.Z - (aimed.Position.Z + AimMath.EyeHeight)) < 0.01f,
            "parts: 90 degrees right of a heading of 90 aims down -Y, level with the eye");
        var notAiming = new StateExtras { SelfId = 0x1001, Origin = origin };
        AddPart(notAiming, 0x1001, PartKind.Aim, MakeAim(0f, 0f, false));
        var notAimed = s;
        PartsOverlay.Apply(ref notAimed, notAiming);
        check((notAimed.Pose & PoseFlags.Aiming) == 0, "parts: a part that is not aiming clears the pose");

        var untouched = s;
        check(!PartsOverlay.Apply(ref untouched, null), "parts: no block changes nothing");
    }

    static void AddPart(StateExtras x, ushort entity, PartKind kind, byte[] body) =>
        x.Parts.Add(new PartBlob { Entity = entity, Kind = kind, Body = body });

    static byte[] MakeTransform(Vec3 at, float heading)
    {
        var p = TransformPart.From(at.X, at.Y, at.Z, 0f, 1f, 0f, heading, 0);
        var body = new byte[PartCodec.Size(PartKind.Transform)];
        PartCodec.Write(body, 0, PartKind.Transform, ref p, new Vec3(-283f, 790f, 118f));
        return body;
    }

    static byte[] MakeAim(float yaw, float pitch, bool aiming = true)
    {
        var p = AimPart.From(yaw, pitch, 0, aiming, true);
        var body = new byte[PartCodec.Size(PartKind.Aim)];
        PartCodec.Write(body, 0, PartKind.Aim, ref p);
        return body;
    }

    static byte[] MakeHealth(int percent, bool downed)
    {
        var p = HealthPart.From(percent, downed, false, false, downed);
        var body = new byte[PartCodec.Size(PartKind.Health)];
        PartCodec.Write(body, 0, PartKind.Health, ref p);
        return body;
    }

    static byte[] MakeWeapon(uint inHand, bool reloading)
    {
        var p = WeaponPart.From(inHand, 0, reloading);
        var body = new byte[PartCodec.Size(PartKind.Weapon)];
        PartCodec.Write(body, 0, PartKind.Weapon, ref p);
        return body;
    }

    static byte[] MakeLooks(uint model, uint outfit)
    {
        var p = LooksPart.From(model, outfit, true, false, false);
        var body = new byte[PartCodec.Size(PartKind.Looks)];
        PartCodec.Write(body, 0, PartKind.Looks, ref p);
        return body;
    }

    static byte[] MakeRide(ushort mount, int seat)
    {
        var p = RidePart.From(mount, seat);
        var body = new byte[PartCodec.Size(PartKind.Ride)];
        PartCodec.Write(body, 0, PartKind.Ride, ref p);
        return body;
    }
}
