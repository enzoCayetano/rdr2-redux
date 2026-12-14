using System;
using System.Collections.Generic;
using RDR2Coop.Net;

// Hook-backed Bubbles: which partners get a spawn-refusal box, which loader slot each uses, and the missing-NPC number.
static class BubbleSpawnBoxesTests
{
    static OtherPlayer At(float x, bool away = false) => new OtherPlayer { Position = new Vec3(x, 0, 0), Away = away };

    public static void Run(Action<bool, string> check)
    {
        var me = new Vec3(0, 0, 0);

        // host is 1; I am 5
        var linked = new Dictionary<byte, OtherPlayer> { { 1, At(100) }, { 3, At(150) }, { 7, At(120) } };
        var boxes = BubbleSpawnBoxes.Plan(5, 1, me, linked);
        check(boxes.Count == 2 && boxes[0].Id == 1 && boxes[1].Id == 3, "only partners who outrank me get a box (the host and a lower id), sorted by id");
        check(boxes[0].Radius == Bubbles.SpawnBlock && boxes[0].Mask == 14 && boxes[0].Centre.X == 100f, "radius is the bubble spawn block, mask is ambient+scheduled+scenario, centre is the partner");

        var away = new Dictionary<byte, OtherPlayer> { { 1, At(100, true) }, { 3, At(150) } };
        check(BubbleSpawnBoxes.Plan(5, 1, me, away).Count == 1, "an away partner gets no box");

        // the linked set already holds a partner out to UnlinkAt (hysteresis in Bubbles.Linked); the planner must not cut sooner,
        // or a partner hovering near LinkAt would flip the box on and off every refresh
        var far = new Dictionary<byte, OtherPlayer> { { 1, At(Bubbles.UnlinkAt + 10f) }, { 3, At(Bubbles.UnlinkAt) }, { 4, At(Bubbles.LinkAt + 10f) } };
        var farBoxes = BubbleSpawnBoxes.Plan(5, 1, me, far);
        check(farBoxes.Count == 2 && farBoxes[0].Id == 3 && farBoxes[1].Id == 4, "a linked partner keeps its box out to the unlink distance (no cut at the link distance), none past it");

        check(BubbleSpawnBoxes.Plan(1, 1, me, new Dictionary<byte, OtherPlayer> { { 3, At(150) }, { 7, At(120) } }).Count == 0, "the host outranks everyone: no boxes");
        check(BubbleSpawnBoxes.Plan(5, 1, me, new Dictionary<byte, OtherPlayer>()).Count == 0, "no partners, no boxes");

        var many = new Dictionary<byte, OtherPlayer>();
        for (byte i = 1; i <= 12; i++) many[i] = At(10);
        var capped = BubbleSpawnBoxes.Plan(200, 100, me, many);
        check(capped.Count == BubbleSpawnBoxes.MaxBoxes && capped[0].Id == 1 && capped[7].Id == 8, "at most eight boxes, the lowest ids first");

        // slots: 1..8, an id keeps its slot, freed slots are reused lowest first
        var slots = new BoxSlots();
        var map = slots.Update(new byte[] { 4, 2 });
        check(map[2] == 1 && map[4] == 2 && slots.Freed.Count == 0, "slots are handed out lowest first in id order");
        map = slots.Update(new byte[] { 2, 4, 9 });
        check(map[2] == 1 && map[4] == 2 && map[9] == 3, "a present id keeps its slot, a new one takes the next free");
        map = slots.Update(new byte[] { 4, 9 });
        check(map.Count == 2 && map[4] == 2 && map[9] == 3 && slots.Freed.Count == 1 && slots.Freed[0] == 1, "a partner who left frees their slot, reported once");
        map = slots.Update(new byte[] { 4, 9, 6 });
        check(map[6] == 1 && slots.Freed.Count == 0, "the freed slot is reused first");
        var held = slots.Clear();
        check(held.Count == 3 && held.Contains(1) && held.Contains(2) && held.Contains(3), "clear returns every held slot");
        check(slots.Update(new byte[] { 8 })[8] == 1, "after clear the slots start again at 1");

        // missing-NPC metric
        check(NpcCoverage.Missing(10, 7, 1) == 2, "missing is what's advertised minus what's shown and hidden");
        check(NpcCoverage.Missing(3, 5, 0) == 0 && NpcCoverage.Missing(0, 0, 0) == 0, "never negative");
        check(NpcCoverage.JsonFields(10, 7, 1) == "\"advertised\":10,\"shown\":7,\"missing\":2", "the watchdog prints advertised, shown and missing");
    }
}
