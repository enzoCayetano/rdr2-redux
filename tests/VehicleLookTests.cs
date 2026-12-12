// Vehicle looks (gap 8): livery, tint, extras and the cargo prop set of the owner's wagons, as State block type 3,
// and the pure rule for what a copy must change to match. Pure, so the tests run without the game;
// src/Net/VehicleLook.cs and src/Net/StateExtras.cs implement them.
using System;
using System.Collections.Generic;
using System.IO;
using RDR2Coop.Net;

static class VehicleLookTests
{
    static VehicleLook Look(ushort id, sbyte livery, sbyte tint, uint extras, uint present, uint propSet) =>
        new VehicleLook { Id = id, Livery = livery, Tint = tint, Extras = extras, ExtrasPresent = present, PropSet = propSet };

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

    static StateExtras WithLooks(int n)
    {
        var x = new StateExtras { SelfId = 0x1001, Origin = new Vec3(1f, 2f, 3f) };
        for (int i = 0; i < n; i++) x.VehicleLooks.Add(Look((ushort)(100 + i), (sbyte)i, (sbyte)(i % 4), (uint)(i * 3), 0xFFu, (uint)(0xA000 + i)));
        return x;
    }

    public static void Run(Action<bool, string> check)
    {
        // The layout: block type 3, a count, then 16 bytes a look.
        check(StateExtrasCodec.TypeVehicleLooks == 3 && VehicleLook.WireSize == 16 && StateExtrasCodec.MaxVehicleLooks == 16,
            "vehicle looks: block type 3, 16 bytes a look, at most 16");
        var one = WithLooks(1);
        var oneBody = StateExtrasCodec.VehicleLooksBlock(one);
        check(oneBody != null && oneBody.Length == 2 + 16, "vehicle looks: one look is a 2 byte count and 16 bytes");
        var blocks = StateExtrasCodec.Blocks(one);
        check(blocks.Count == 1 && blocks[0][0] == StateExtrasCodec.Marker && blocks[0][1] == 3
              && (blocks[0][2] | (blocks[0][3] << 8)) == 18 && blocks[0].Length == StateExtrasCodec.BlockHead + 18,
            "vehicle looks: the envelope names type 3 and its length");
        var sixteen = StateExtrasCodec.VehicleLooksBlock(WithLooks(16));
        check(sixteen != null && sixteen.Length == 2 + 16 * 16, "vehicle looks: sixteen looks are 258 bytes");

        // A look comes back whole, negative indices included.
        var x = new StateExtras();
        x.VehicleLooks.Add(Look(0x1234, 3, -1, 0x80000005u, 0xF0000007u, 0xDEADBEEFu));
        x.VehicleLooks.Add(Look(0x0002, -1, 2, 0u, 0u, 0u));
        var back = Decode(Envelope(3, StateExtrasCodec.VehicleLooksBlock(x)));
        check(back != null && back.VehicleLooks.Count == 2, "vehicle looks: two looks come back");
        var a = back.VehicleLooks[0];
        check(a.Id == 0x1234 && a.Livery == 3 && a.Tint == -1 && a.Extras == 0x80000005u && a.ExtrasPresent == 0xF0000007u && a.PropSet == 0xDEADBEEFu,
            "vehicle looks: every field of a look survives");
        var b = back.VehicleLooks[1];
        check(b.Id == 2 && b.Livery == -1 && b.Tint == 2 && b.Extras == 0 && b.ExtrasPresent == 0 && b.PropSet == 0,
            "vehicle looks: a look with no livery and no extras survives");

        // More than sixteen: only sixteen are read, the first ones.
        var many = Decode(Envelope(3, StateExtrasCodec.VehicleLooksBlock(WithLooks(17))));
        check(many != null && many.VehicleLooks.Count == 16 && many.VehicleLooks[0].Id == 100 && many.VehicleLooks[15].Id == 115,
            "vehicle looks: seventeen go in, the first sixteen come out");

        // A count that promises more than the body holds keeps the whole entries only.
        var three = StateExtrasCodec.VehicleLooksBlock(WithLooks(3));
        var cut = new byte[2 + 16 * 2 + 7];
        Buffer.BlockCopy(three, 0, cut, 0, cut.Length);
        var cutRead = Decode(Envelope(3, cut));
        check(cutRead != null && cutRead.VehicleLooks.Count == 2, "vehicle looks: a truncated body keeps its whole looks only");
        var liar = new byte[2 + 16];
        Buffer.BlockCopy(oneBody, 0, liar, 0, liar.Length);
        liar[0] = 0x60; liar[1] = 0xEA;   // 60000 looks claimed
        var liarRead = Decode(Envelope(3, liar));
        check(liarRead != null && liarRead.VehicleLooks.Count == 1, "vehicle looks: a count of 60000 over one look reads one");
        var zero = Decode(Envelope(3, new byte[] { 0, 0 }));
        check(zero != null && zero.VehicleLooks.Count == 0, "vehicle looks: a count of zero reads nothing");
        var tiny = Decode(Envelope(3, new byte[] { 1 }));
        check(tiny == null || tiny.VehicleLooks.Count == 0, "vehicle looks: a body of one byte reads nothing and does not throw");

        // Nothing to send, nothing written.
        var empty = new StateExtras();
        check(StateExtrasCodec.VehicleLooksBlock(empty) == null && StateExtrasCodec.Blocks(empty).Count == 0, "vehicle looks: no looks, no block");
        check(WithLooks(3).Count == 3, "vehicle looks: they count as extras");
        var cleared = WithLooks(3);
        cleared.Clear();
        check(cleared.VehicleLooks.Count == 0 && cleared.Count == 0, "vehicle looks: Clear empties them");

        // A State packet with parts, events and looks carries all three, in any block order.
        var s = new PlayerState { Seq = 9, TimeMs = 4321, PedModel = 0x777, Position = new Vec3(10f, 20f, 30f), Weapon = 0x28A56A2A, Health = 150 };
        var full = new StateExtras { SelfId = 0x1001, Origin = new Vec3(10f, 20f, 30f) };
        full.Parts.Add(new PartBlob { Entity = 0x1001, Kind = PartKind.Health, Body = null });
        full.Events.Add(new EventBlob
        {
            Seq = 1,
            Payload = SyncEventCodec.Write(new SyncEvent { Kind = SyncEventKind.PropOff, Entity = 0x1001, TimeMs = 5 }),
        });
        full.VehicleLooks.Add(Look(7, 1, 2, 5u, 7u, 0xBEEFu));
        full.VehicleLooks.Add(Look(8, -1, -1, 0u, 0u, 0u));
        var packet = Protocol.State(s, full);
        var got = Protocol.Read(packet, packet.Length);
        check(got != null && got.Extras != null && got.Extras.Parts.Count == 1 && got.Extras.Events.Count == 1 && got.Extras.VehicleLooks.Count == 2,
            "vehicle looks: a State packet carries parts, events and looks together");
        check(got.State.Position.X == 10f && got.State.Weapon == 0x28A56A2A && got.State.Health == 150, "vehicle looks: the fixed fields survive the block");

        var fixedPart = Protocol.State(s);
        var all = StateExtrasCodec.Blocks(full);
        check(all.Count == 3, "vehicle looks: parts, events and looks make three blocks");
        byte[] looksBlock = null; var others = new List<byte[]>();
        foreach (var blk in all) { if (blk[1] == 3) looksBlock = blk; else others.Add(blk); }
        check(looksBlock != null && others.Count == 2, "vehicle looks: the looks are their own block");
        foreach (int slot in new[] { 0, 1, 2 })
        {
            var order = new List<byte[]>(others);
            order.Insert(slot, looksBlock);
            var raw = new List<byte>(fixedPart);
            foreach (var blk in order) raw.AddRange(blk);
            var bytes = raw.ToArray();
            var r = Protocol.Read(bytes, bytes.Length);
            check(r != null && r.Extras != null && r.Extras.Parts.Count == 1 && r.Extras.Events.Count == 1 && r.Extras.VehicleLooks.Count == 2,
                $"vehicle looks: the looks block in slot {slot} costs nothing else");
        }

        // A block type nobody knows between them is skipped by its length.
        var withJunk = new List<byte>(fixedPart);
        withJunk.AddRange(others[0]);
        withJunk.AddRange(Envelope(9, new byte[] { 1, 2, 3, 4, 5 }));
        withJunk.AddRange(looksBlock);
        withJunk.AddRange(others[1]);
        var junkBytes = withJunk.ToArray();
        var junk = Protocol.Read(junkBytes, junkBytes.Length);
        check(junk != null && junk.Extras != null && junk.Extras.Parts.Count == 1 && junk.Extras.Events.Count == 1 && junk.Extras.VehicleLooks.Count == 2,
            "vehicle looks: an unknown block next to them is skipped");

        // The protocol itself does not move.
        check(Protocol.Version == 14, "vehicle looks: no protocol bump");

        // What a copy must change to match the owner's look.
        var wanted = Look(5, 2, 1, 5u, 7u, 0xAAu);   // extras 1 and 3 on, extra 2 off but present
        var first = VehicleLookDiff.Plan(false, default(VehicleLook), wanted);
        check(first.SetLivery && first.SetTint && first.ExtrasOn == 5u && first.ExtrasOff == 2u && first.PropSet == PropSetAction.Replace,
            "look diff: a first look sets everything the owner has, every present extra either way");

        var same = VehicleLookDiff.Plan(true, wanted, wanted);
        check(!same.SetLivery && !same.SetTint && same.ExtrasOn == 0 && same.ExtrasOff == 0 && same.PropSet == PropSetAction.None,
            "look diff: the same look twice changes nothing");

        var noIndex = VehicleLookDiff.Plan(false, default(VehicleLook), Look(5, -1, -1, 0u, 0u, 0u));
        check(!noIndex.SetLivery && !noIndex.SetTint && noIndex.ExtrasOn == 0 && noIndex.ExtrasOff == 0 && noIndex.PropSet == PropSetAction.None,
            "look diff: a vehicle with no livery, tint, extras or cargo gets nothing set");

        var liveryOnly = VehicleLookDiff.Plan(true, Look(5, 1, 1, 5u, 7u, 0xAAu), Look(5, 2, 1, 5u, 7u, 0xAAu));
        check(liveryOnly.SetLivery && !liveryOnly.SetTint && liveryOnly.ExtrasOn == 0 && liveryOnly.ExtrasOff == 0 && liveryOnly.PropSet == PropSetAction.None,
            "look diff: only the livery changed, only the livery is set");

        // Setting a tint overwrites the livery in the game (probed 12 Dec), so a tint change sets the livery again after it.
        var tintOnly = VehicleLookDiff.Plan(true, Look(5, 2, 1, 0u, 0u, 0u), Look(5, 2, 3, 0u, 0u, 0u));
        check(tintOnly.SetTint && tintOnly.SetLivery, "look diff: a tint change sets the livery again, the tint wipes it");
        var tintNoLivery = VehicleLookDiff.Plan(true, Look(5, -1, 1, 0u, 0u, 0u), Look(5, -1, 3, 0u, 0u, 0u));
        check(tintNoLivery.SetTint && !tintNoLivery.SetLivery, "look diff: a tint change on a vehicle with no livery sets only the tint");
        var tintFirst = VehicleLookDiff.Plan(false, default(VehicleLook), Look(5, 4, 1, 0u, 0u, 0u));
        check(tintFirst.SetTint && tintFirst.SetLivery, "look diff: a first look sets both");
        var tintBook = new VehicleLookBook();
        tintBook.Applied(6, Look(6, 4, 1, 0u, 0u, 0u));
        var tintBookPlan = tintBook.Plan(6, Look(6, 4, 7, 0u, 0u, 0u));
        check(tintBookPlan.SetTint && tintBookPlan.SetLivery, "look book: a tint change sets the livery again here too");

        var flip = VehicleLookDiff.Plan(true, Look(5, 0, 0, 1u, 3u, 0u), Look(5, 0, 0, 2u, 3u, 0u));
        check(flip.ExtrasOn == 2u && flip.ExtrasOff == 1u, "look diff: an extra turned on and another off, nothing else");

        var strangers = VehicleLookDiff.Plan(true, Look(5, 0, 0, 0u, 3u, 0u), Look(5, 0, 0, 0xAu, 3u, 0u));
        check(strangers.ExtrasOn == 2u && strangers.ExtrasOff == 0u, "look diff: an extra the vehicle does not have is never touched");

        var drop = VehicleLookDiff.Plan(true, Look(5, 0, 0, 0u, 0u, 0xAAu), Look(5, 0, 0, 0u, 0u, 0u));
        check(drop.PropSet == PropSetAction.Remove, "look diff: the owner lost its cargo set, the copy's goes too");
        var swap = VehicleLookDiff.Plan(true, Look(5, 0, 0, 0u, 0u, 0xAAu), Look(5, 0, 0, 0u, 0u, 0xBBu));
        check(swap.PropSet == PropSetAction.Replace, "look diff: another cargo set replaces the old one");
        var gain = VehicleLookDiff.Plan(true, Look(5, 0, 0, 0u, 0u, 0u), Look(5, 0, 0, 0u, 0u, 0xBBu));
        check(gain.PropSet == PropSetAction.Replace, "look diff: a new cargo set is added");
        var keep = VehicleLookDiff.Plan(true, Look(5, 0, 0, 0u, 0u, 0xAAu), Look(5, 0, 0, 0u, 0u, 0xAAu));
        check(keep.PropSet == PropSetAction.None, "look diff: the same cargo set stays");

        var idOnly = VehicleLookDiff.Plan(true, Look(5, 1, 1, 1u, 1u, 1u), Look(6, 1, 1, 1u, 1u, 1u));
        check(!idOnly.SetLivery && !idOnly.SetTint && idOnly.ExtrasOn == 0 && idOnly.ExtrasOff == 0 && idOnly.PropSet == PropSetAction.None,
            "look diff: the owner's id is not part of the look");

        // A cargo set the owner's game could not read is "unknown", never "none": the copy keeps what it has.
        check(VehicleLook.PropSetUnknown == uint.MaxValue, "look diff: unknown cargo is 0xFFFFFFFF");
        var unknownFirst = VehicleLookDiff.Plan(false, default(VehicleLook), Look(5, 0, 0, 0u, 0u, VehicleLook.PropSetUnknown));
        check(unknownFirst.PropSet == PropSetAction.None, "look diff: unknown cargo on a first look sets nothing");
        var unknownLater = VehicleLookDiff.Plan(true, Look(5, 0, 0, 0u, 0u, 0xAAu), Look(5, 0, 0, 0u, 0u, VehicleLook.PropSetUnknown));
        check(unknownLater.PropSet == PropSetAction.None, "look diff: unknown cargo never removes the copy's cargo");

        // Looks alone make a packet, and the writer sends at most sixteen.
        var onlyLooks = new StateExtras { SelfId = 0x1001, Origin = new Vec3(10f, 20f, 30f) };
        onlyLooks.VehicleLooks.Add(Look(7, 1, 2, 5u, 7u, 0xBEEFu));
        var lonePacket = Protocol.State(s, onlyLooks);
        var lone = Protocol.Read(lonePacket, lonePacket.Length);
        check(lone != null && lone.Extras != null && lone.Extras.VehicleLooks.Count == 1 && lone.Extras.Parts.Count == 0 && lone.Extras.Events.Count == 0,
            "vehicle looks: a packet with looks and nothing else reads");
        var seventeenBody = StateExtrasCodec.VehicleLooksBlock(WithLooks(17));
        check(seventeenBody != null && seventeenBody.Length == 2 + 16 * 16 && (seventeenBody[0] | (seventeenBody[1] << 8)) == 16,
            "vehicle looks: the writer sends the first sixteen and says sixteen");

        // Sending: at most once a second.
        var gate = new VehicleLookGate();
        check(gate.Due(5000), "look gate: the first look goes out at once");
        check(!gate.Due(5000) && !gate.Due(5999), "look gate: not again within a second");
        check(gate.Due(6000), "look gate: a second later it is due");
        check(!gate.Due(6500) && gate.Due(7000), "look gate: and a second after that");
        gate.Reset();
        check(gate.Due(7001), "look gate: after a reset the next one is due at once");

        // Applying: what the copy last got, per owner id; a removed copy starts over.
        var book = new VehicleLookBook();
        var want = Look(9, 2, 1, 5u, 7u, 0xAAu);
        var p1 = book.Plan(9, want);
        check(p1.SetLivery && p1.SetTint && p1.ExtrasOn == 5u && p1.ExtrasOff == 2u && p1.PropSet == PropSetAction.Replace, "look book: a first look is the full plan");
        check(book.Plan(9, want).SetLivery, "look book: until it is marked applied, the plan stays full");
        book.Applied(9, want);
        var p2 = book.Plan(9, want);
        check(!p2.SetLivery && !p2.SetTint && p2.ExtrasOn == 0 && p2.ExtrasOff == 0 && p2.PropSet == PropSetAction.None, "look book: an applied look plans nothing");
        var p3 = book.Plan(9, Look(9, 2, 3, 5u, 7u, 0xAAu));
        check(p3.SetTint && p3.SetLivery && p3.ExtrasOn == 0 && p3.ExtrasOff == 0 && p3.PropSet == PropSetAction.None,
            "look book: a changed tint plans the tint and the livery it wipes, nothing else");
        check(book.Plan(10, want).SetLivery, "look book: another vehicle has its own history");
        book.Forget(9);
        check(book.Plan(9, want).SetLivery, "look book: a forgotten vehicle starts over");
        book.Applied(9, want);
        book.Clear();
        check(book.Plan(9, want).SetLivery, "look book: Clear forgets every vehicle");

        // An extra that was not on the owner's vehicle at the last look and now is gets its first setting.
        var late = VehicleLookDiff.Plan(true, Look(5, 0, 0, 1u, 1u, 0u), Look(5, 0, 0, 1u, 3u, 0u));
        check(late.ExtrasOff == 2u && late.ExtrasOn == 0u, "look diff: an extra present only now and off is turned off");
        var lateOn = VehicleLookDiff.Plan(true, Look(5, 0, 0, 1u, 1u, 0u), Look(5, 0, 0, 3u, 3u, 0u));
        check(lateOn.ExtrasOn == 2u && lateOn.ExtrasOff == 0u, "look diff: an extra present only now and on is turned on");

        // An unknown cargo read does not make the book forget the set the copy really has.
        var cargo = new VehicleLookBook();
        cargo.Applied(4, Look(4, 0, 0, 0u, 0u, 0xAAu));
        cargo.Applied(4, Look(4, 0, 0, 0u, 0u, VehicleLook.PropSetUnknown));
        check(cargo.Plan(4, Look(4, 0, 0, 0u, 0u, 0xAAu)).PropSet == PropSetAction.None, "look book: the same cargo after an unknown read is not rebuilt");
        check(cargo.Plan(4, Look(4, 0, 0, 0u, 0u, 0xBBu)).PropSet == PropSetAction.Replace, "look book: another cargo after an unknown read replaces it");
        cargo.Applied(5, Look(5, 0, 0, 0u, 0u, VehicleLook.PropSetUnknown));
        check(cargo.Plan(5, Look(5, 0, 0, 0u, 0u, 0xAAu)).PropSet == PropSetAction.Replace, "look book: unknown with no history, a known cargo is set");
    }
}
