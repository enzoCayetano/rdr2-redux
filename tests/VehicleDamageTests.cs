// Vehicle damage (gap 8, second half): broken wheels, broken doors and body health of the owner's vehicles, as
// State block type 4, and the pure rule for what a copy must change to match. Pure, so the tests run without the
// game; src/Net/VehicleDamage.cs and src/Net/StateExtras.cs implement them.
using System;
using System.Collections.Generic;
using System.IO;
using RDR2Coop.Net;

static class VehicleDamageTests
{
    static VehicleDamage Dmg(ushort id, byte wheels, byte doors, byte body) =>
        new VehicleDamage { Id = id, Wheels = wheels, Doors = doors, BodyPct = body };

    static byte[] Envelope(byte type, byte[] body)
    {
        var b = new byte[StateExtrasCodec.BlockHead + body.Length];
        b[0] = StateExtrasCodec.Marker; b[1] = type; b[2] = (byte)body.Length; b[3] = (byte)(body.Length >> 8);
        Buffer.BlockCopy(body, 0, b, StateExtrasCodec.BlockHead, body.Length);
        return b;
    }

    static StateExtras Decode(byte[] bytes)
    {
        using (var ms = new MemoryStream(bytes))
        using (var r = new BinaryReader(ms)) return StateExtrasCodec.TryDecode(r);
    }

    static StateExtras WithDamage(int n)
    {
        var x = new StateExtras { SelfId = 0x1001, Origin = new Vec3(1f, 2f, 3f) };
        for (int i = 0; i < n; i++) x.VehicleDamages.Add(Dmg((ushort)(200 + i), (byte)(i & 0xF), (byte)i, (byte)(100 - i)));
        return x;
    }

    public static void Run(Action<bool, string> check)
    {
        // The layout: block type 4, a count, then 5 bytes a vehicle.
        check(StateExtrasCodec.TypeVehicleDamage == 4 && VehicleDamage.WireSize == 5 && StateExtrasCodec.MaxVehicleDamage == 16 && VehicleDamage.BodyUnknown == 255,
            "vehicle damage: block type 4, 5 bytes a vehicle, at most 16");
        var oneBody = StateExtrasCodec.VehicleDamageBlock(WithDamage(1));
        check(oneBody != null && oneBody.Length == 2 + 5, "vehicle damage: one row is a 2 byte count and 5 bytes");
        var blocks = StateExtrasCodec.Blocks(WithDamage(1));
        check(blocks.Count == 1 && blocks[0][0] == StateExtrasCodec.Marker && blocks[0][1] == 4
              && (blocks[0][2] | (blocks[0][3] << 8)) == 7 && blocks[0].Length == StateExtrasCodec.BlockHead + 7,
            "vehicle damage: the envelope names type 4 and its length");
        var sixteen = StateExtrasCodec.VehicleDamageBlock(WithDamage(16));
        check(sixteen != null && sixteen.Length == 2 + 16 * 5, "vehicle damage: sixteen rows are 82 bytes");

        // A row comes back whole.
        var x = new StateExtras();
        x.VehicleDamages.Add(Dmg(0x1234, 0x0B, 0x85, 60));
        x.VehicleDamages.Add(Dmg(0x0002, 0, 0, VehicleDamage.BodyUnknown));
        var back = Decode(Envelope(4, StateExtrasCodec.VehicleDamageBlock(x)));
        check(back != null && back.VehicleDamages.Count == 2, "vehicle damage: two rows come back");
        var a = back.VehicleDamages[0];
        check(a.Id == 0x1234 && a.Wheels == 0x0B && a.Doors == 0x85 && a.BodyPct == 60, "vehicle damage: every field of a row survives");
        var b = back.VehicleDamages[1];
        check(b.Id == 2 && b.Wheels == 0 && b.Doors == 0 && b.BodyPct == 255, "vehicle damage: an unreadable body survives as 255");

        // More than sixteen: only sixteen travel, the first ones.
        var many = Decode(Envelope(4, StateExtrasCodec.VehicleDamageBlock(WithDamage(17))));
        check(many != null && many.VehicleDamages.Count == 16 && many.VehicleDamages[0].Id == 200 && many.VehicleDamages[15].Id == 215,
            "vehicle damage: seventeen go in, the first sixteen come out");
        var seventeenBody = StateExtrasCodec.VehicleDamageBlock(WithDamage(17));
        check(seventeenBody != null && seventeenBody.Length == 2 + 16 * 5 && (seventeenBody[0] | (seventeenBody[1] << 8)) == 16,
            "vehicle damage: the writer sends the first sixteen and says sixteen");

        // A count that promises more than the body holds keeps the whole rows only.
        var three = StateExtrasCodec.VehicleDamageBlock(WithDamage(3));
        var cut = new byte[2 + 5 * 2 + 3];
        Buffer.BlockCopy(three, 0, cut, 0, cut.Length);
        var cutRead = Decode(Envelope(4, cut));
        check(cutRead != null && cutRead.VehicleDamages.Count == 2, "vehicle damage: a truncated body keeps its whole rows only");
        var liar = new byte[2 + 5];
        Buffer.BlockCopy(oneBody, 0, liar, 0, liar.Length);
        liar[0] = 0x60; liar[1] = 0xEA;   // 60000 rows claimed
        var liarRead = Decode(Envelope(4, liar));
        check(liarRead != null && liarRead.VehicleDamages.Count == 1, "vehicle damage: a count of 60000 over one row reads one");
        var zero = Decode(Envelope(4, new byte[] { 0, 0 }));
        check(zero != null && zero.VehicleDamages.Count == 0, "vehicle damage: a count of zero reads nothing");
        var tiny = Decode(Envelope(4, new byte[] { 1 }));
        check(tiny == null || tiny.VehicleDamages.Count == 0, "vehicle damage: a body of one byte reads nothing and does not throw");

        // Nothing to send, nothing written.
        var empty = new StateExtras();
        check(StateExtrasCodec.VehicleDamageBlock(empty) == null && StateExtrasCodec.Blocks(empty).Count == 0, "vehicle damage: no rows, no block");
        check(WithDamage(3).Count == 3, "vehicle damage: they count as extras");
        var cleared = WithDamage(3);
        cleared.Clear();
        check(cleared.VehicleDamages.Count == 0 && cleared.Count == 0, "vehicle damage: Clear empties them");

        // A State packet with parts, events, looks and damage carries all four, in any block order.
        var s = new PlayerState { Seq = 9, TimeMs = 4321, PedModel = 0x777, Position = new Vec3(10f, 20f, 30f), Weapon = 0x28A56A2A, Health = 150 };
        var full = new StateExtras { SelfId = 0x1001, Origin = new Vec3(10f, 20f, 30f) };
        full.Parts.Add(new PartBlob { Entity = 0x1001, Kind = PartKind.Health, Body = null });
        full.Events.Add(new EventBlob
        {
            Seq = 1,
            Payload = SyncEventCodec.Write(new SyncEvent { Kind = SyncEventKind.PropOff, Entity = 0x1001, TimeMs = 5 }),
        });
        full.VehicleLooks.Add(new VehicleLook { Id = 7, Livery = 1, Tint = 2, Extras = 5u, ExtrasPresent = 7u, PropSet = 0xBEEFu });
        full.VehicleDamages.Add(Dmg(7, 1, 0, 60));
        full.VehicleDamages.Add(Dmg(8, 0, 4, 90));
        var packet = Protocol.State(s, full);
        var got = Protocol.Read(packet, packet.Length);
        check(got != null && got.Extras != null && got.Extras.Parts.Count == 1 && got.Extras.Events.Count == 1
              && got.Extras.VehicleLooks.Count == 1 && got.Extras.VehicleDamages.Count == 2,
            "vehicle damage: a State packet carries parts, events, looks and damage together");
        check(got.State.Position.X == 10f && got.State.Weapon == 0x28A56A2A && got.State.Health == 150, "vehicle damage: the fixed fields survive the block");

        var fixedPart = Protocol.State(s);
        var all = StateExtrasCodec.Blocks(full);
        check(all.Count == 4, "vehicle damage: parts, events, looks and damage make four blocks");
        byte[] damageBlock = null; var others = new List<byte[]>();
        foreach (var blk in all) { if (blk[1] == 4) damageBlock = blk; else others.Add(blk); }
        check(damageBlock != null && others.Count == 3, "vehicle damage: the damage is its own block");
        foreach (int slot in new[] { 0, 1, 2, 3 })
        {
            var order = new List<byte[]>(others);
            order.Insert(slot, damageBlock);
            var raw = new List<byte>(fixedPart);
            foreach (var blk in order) raw.AddRange(blk);
            var bytes = raw.ToArray();
            var r = Protocol.Read(bytes, bytes.Length);
            check(r != null && r.Extras != null && r.Extras.Parts.Count == 1 && r.Extras.Events.Count == 1
                  && r.Extras.VehicleLooks.Count == 1 && r.Extras.VehicleDamages.Count == 2,
                $"vehicle damage: the damage block in slot {slot} costs nothing else");
        }

        // An older reader skips a block type it does not know by its length: type 4 looks like that to it.
        var withJunk = new List<byte>(fixedPart);
        withJunk.AddRange(others[0]);
        withJunk.AddRange(Envelope(9, new byte[] { 1, 2, 3, 4, 5 }));
        withJunk.AddRange(damageBlock);
        withJunk.AddRange(others[1]);
        withJunk.AddRange(others[2]);
        var junkBytes = withJunk.ToArray();
        var junk = Protocol.Read(junkBytes, junkBytes.Length);
        check(junk != null && junk.Extras != null && junk.Extras.Parts.Count == 1 && junk.Extras.Events.Count == 1 && junk.Extras.VehicleDamages.Count == 2,
            "vehicle damage: an unknown block next to it is skipped");

        // Damage alone makes a packet.
        var onlyDamage = new StateExtras { SelfId = 0x1001, Origin = new Vec3(10f, 20f, 30f) };
        onlyDamage.VehicleDamages.Add(Dmg(7, 1, 0, 60));
        var lonePacket = Protocol.State(s, onlyDamage);
        var lone = Protocol.Read(lonePacket, lonePacket.Length);
        check(lone != null && lone.Extras != null && lone.Extras.VehicleDamages.Count == 1 && lone.Extras.VehicleLooks.Count == 0 && lone.Extras.Parts.Count == 0,
            "vehicle damage: a packet with damage and nothing else reads");

        // The protocol itself does not move.
        check(Protocol.Version == 14, "vehicle damage: no protocol bump");

        // The wheel index the game wants to break differs from the index it reports (probed 12 Dec).
        check(VehicleDamageMap.WheelBreakIndex(0) == 0 && VehicleDamageMap.WheelBreakIndex(1) == 1
              && VehicleDamageMap.WheelBreakIndex(2) == 4 && VehicleDamageMap.WheelBreakIndex(3) == 5,
            "vehicle damage: reported wheels 0 1 2 3 are broken as 0 1 4 5");

        // What a copy must change to match the owner's damage.
        var first = VehicleDamageDiff.Plan(false, default(VehicleDamage), Dmg(5, 0x05, 0x02, 60));
        check(!first.Repair && first.BreakWheels == 0x05 && first.BreakDoors == 0x02 && first.SetBody,
            "damage diff: a first look breaks everything the owner's is missing and sets a worn body");
        var firstWhole = VehicleDamageDiff.Plan(false, default(VehicleDamage), Dmg(5, 0, 0, 100));
        check(!firstWhole.Repair && firstWhole.BreakWheels == 0 && firstWhole.BreakDoors == 0 && !firstWhole.SetBody,
            "damage diff: a first look at an intact vehicle does nothing");
        var firstUnknown = VehicleDamageDiff.Plan(false, default(VehicleDamage), Dmg(5, 0, 0, VehicleDamage.BodyUnknown));
        check(!firstUnknown.SetBody, "damage diff: an unreadable body is never set");

        var same = VehicleDamageDiff.Plan(true, Dmg(5, 1, 2, 60), Dmg(5, 1, 2, 60));
        check(!same.Repair && same.BreakWheels == 0 && same.BreakDoors == 0 && !same.SetBody, "damage diff: the same damage twice changes nothing");

        var newWheel = VehicleDamageDiff.Plan(true, Dmg(5, 0x01, 0, 100), Dmg(5, 0x05, 0, 100));
        check(!newWheel.Repair && newWheel.BreakWheels == 0x04 && newWheel.BreakDoors == 0 && !newWheel.SetBody,
            "damage diff: one more wheel gone breaks only that wheel");
        var newDoor = VehicleDamageDiff.Plan(true, Dmg(5, 0, 0x01, 100), Dmg(5, 0, 0x05, 100));
        check(!newDoor.Repair && newDoor.BreakDoors == 0x04 && newDoor.BreakWheels == 0, "damage diff: one more door gone breaks only that door");

        var small = VehicleDamageDiff.Plan(true, Dmg(5, 0, 0, 80), Dmg(5, 0, 0, 76));
        check(!small.SetBody, "damage diff: a body 4 points worse is not worth a set");
        var big = VehicleDamageDiff.Plan(true, Dmg(5, 0, 0, 80), Dmg(5, 0, 0, 75));
        check(big.SetBody, "damage diff: a body 5 points worse is set");
        var mended = VehicleDamageDiff.Plan(true, Dmg(5, 0, 0, 98), Dmg(5, 0, 0, 100));
        check(mended.SetBody && !mended.Repair, "damage diff: a body back to 100 is set, even by two points");
        var unknownLater = VehicleDamageDiff.Plan(true, Dmg(5, 0, 0, 60), Dmg(5, 0, 0, VehicleDamage.BodyUnknown));
        check(!unknownLater.SetBody, "damage diff: an unreadable body later sets nothing");
        var fromUnknown = VehicleDamageDiff.Plan(true, Dmg(5, 0, 0, VehicleDamage.BodyUnknown), Dmg(5, 0, 0, 70));
        check(fromUnknown.SetBody, "damage diff: a readable body after an unknown one is set (the old one counted as 100)");

        // The owner mended a wheel or a door: the copy is repaired, then what is still broken is broken again.
        var repair = VehicleDamageDiff.Plan(true, Dmg(5, 0x03, 0x01, 50), Dmg(5, 0x01, 0x01, 100));
        check(repair.Repair && repair.BreakWheels == 0x01 && repair.BreakDoors == 0x01 && !repair.SetBody,
            "damage diff: a mended wheel repairs the copy and breaks the still broken ones again");
        var repairBody = VehicleDamageDiff.Plan(true, Dmg(5, 0x01, 0, 40), Dmg(5, 0, 0, 70));
        check(repairBody.Repair && repairBody.BreakWheels == 0 && repairBody.SetBody, "damage diff: a repair with a worn body sets that body after it");
        var repairWhole = VehicleDamageDiff.Plan(true, Dmg(5, 0x01, 0x04, 20), Dmg(5, 0, 0, 100));
        check(repairWhole.Repair && repairWhole.BreakWheels == 0 && repairWhole.BreakDoors == 0 && !repairWhole.SetBody,
            "damage diff: a fully mended vehicle is just repaired");
        var repairUnknown = VehicleDamageDiff.Plan(true, Dmg(5, 0x01, 0, 40), Dmg(5, 0, 0, VehicleDamage.BodyUnknown));
        check(repairUnknown.Repair && !repairUnknown.SetBody, "damage diff: a repair with an unreadable body sets none");
        var bodyOnly = VehicleDamageDiff.Plan(true, Dmg(5, 0, 0, 40), Dmg(5, 0, 0, 100));
        check(!bodyOnly.Repair && bodyOnly.SetBody, "damage diff: only the body mended is a body set, not a repair");

        // The owner's id is not part of the damage.
        var idOnly = VehicleDamageDiff.Plan(true, Dmg(5, 1, 1, 60), Dmg(6, 1, 1, 60));
        check(!idOnly.Repair && idOnly.BreakWheels == 0 && idOnly.BreakDoors == 0 && !idOnly.SetBody, "damage diff: the owner's id is not part of the damage");

        // Applying: what the copy last got, per owner id; a removed copy starts over.
        var book = new VehicleDamageBook();
        var want = Dmg(9, 0x02, 0x01, 60);
        var p1 = book.Plan(9, want);
        check(p1.BreakWheels == 0x02 && p1.BreakDoors == 0x01 && p1.SetBody, "damage book: a first look is the full plan");
        check(book.Plan(9, want).BreakWheels == 0x02, "damage book: until it is marked applied, the plan stays full");
        book.Applied(9, want);
        var p2 = book.Plan(9, want);
        check(!p2.Repair && p2.BreakWheels == 0 && p2.BreakDoors == 0 && !p2.SetBody, "damage book: an applied look plans nothing");
        var p3 = book.Plan(9, Dmg(9, 0x03, 0x01, 60));
        check(p3.BreakWheels == 0x01 && !p3.Repair, "damage book: one more wheel plans that wheel");
        check(book.Plan(10, want).BreakWheels == 0x02, "damage book: another vehicle has its own history");
        book.Forget(9);
        check(book.Plan(9, want).BreakWheels == 0x02, "damage book: a forgotten vehicle starts over");
        book.Applied(9, want);
        book.Clear();
        check(book.Plan(9, want).BreakWheels == 0x02, "damage book: Clear forgets every vehicle");

        // An unreadable body does not make the book forget the body the copy really has.
        var keepBody = new VehicleDamageBook();
        keepBody.Applied(4, Dmg(4, 0, 0, 60));
        keepBody.Applied(4, Dmg(4, 0, 0, VehicleDamage.BodyUnknown));
        check(!keepBody.Plan(4, Dmg(4, 0, 0, 60)).SetBody, "damage book: the same body after an unreadable read is not set again");
        check(keepBody.Plan(4, Dmg(4, 0, 0, 30)).SetBody, "damage book: another body after an unreadable read is set");
    }
}
