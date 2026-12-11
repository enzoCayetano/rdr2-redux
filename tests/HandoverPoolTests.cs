// Area handover keeps the people (sync step 5.1): when the owner changes, our copies wait in a pool for 5 s and
// the new owner's people take one of the same model within 5 m before anything spawns. Leftovers expire.
using RDR2Coop.Net;

static class HandoverPoolTests
{
    public static void Run(System.Action<bool, string> check)
    {
        var p = new HandoverPool();
        check(p.Count == 0 && p.Take(1, new Vec3(0, 0, 0), 0) == 0, "handover: an empty pool gives nothing");

        p.Add(101, 0xAAAA, new Vec3(0, 0, 0), 0);
        p.Add(102, 0xAAAA, new Vec3(3, 0, 0), 0);
        p.Add(103, 0xBBBB, new Vec3(1, 0, 0), 0);
        check(p.Count == 3, "handover: three people wait");
        check(p.Take(0xAAAA, new Vec3(2.6f, 0, 0), 100) == 102, "handover: the nearest of the same model is taken");
        check(p.Count == 2, "handover: a taken person leaves the pool");
        check(p.Take(0xAAAA, new Vec3(2.6f, 0, 0), 100) == 101, "handover: then the next nearest");
        check(p.Take(0xAAAA, new Vec3(0, 0, 0), 100) == 0, "handover: one person per new id, none left of that model");
        check(p.Take(0xBBBB, new Vec3(1 + Adoption.MaxDistance + 0.1f, 0, 0), 100) == 0, "handover: farther than 5 m is someone else");
        check(p.Take(0xBBBB, new Vec3(1 + Adoption.MaxDistance, 0, 0), 100) == 103, "handover: exactly 5 m still counts");

        // Expiry.
        p = new HandoverPool();
        p.Add(201, 0xAAAA, new Vec3(0, 0, 0), 1000);
        p.Add(202, 0xAAAA, new Vec3(50, 0, 0), 3000);
        check(p.Expired(1000 + HandoverPool.KeepMs - 1).Count == 0, "handover: nothing expires before 5 s");
        var gone = p.Expired(1000 + HandoverPool.KeepMs);
        check(gone.Count == 1 && gone[0] == 201 && p.Count == 1, "handover: at 5 s the first one expires and leaves");
        check(p.Take(0xAAAA, new Vec3(0, 0, 0), 1000 + HandoverPool.KeepMs) == 0, "handover: an expired person is never taken");
        check(p.Take(0xAAAA, new Vec3(50, 0, 0), 3000 + HandoverPool.KeepMs - 1) == 202, "handover: a younger one still is");

        // Re-adding the same ped moves it, it doesn't count twice.
        p = new HandoverPool();
        p.Add(301, 0xAAAA, new Vec3(0, 0, 0), 0);
        p.Add(301, 0xAAAA, new Vec3(10, 0, 0), 500);
        check(p.Count == 1, "handover: the same ped twice is one entry");
        check(p.Take(0xAAAA, new Vec3(10, 0, 0), 600) == 301, "handover: at its newest place");

        // Clearing hands every waiting ped back for deletion.
        p = new HandoverPool();
        p.Add(401, 1, new Vec3(0, 0, 0), 0);
        p.Add(402, 2, new Vec3(0, 0, 0), 0);
        var all = p.TakeAll();
        check(all.Count == 2 && p.Count == 0, "handover: take all empties the pool");
        check(p.Add(0, 1, new Vec3(0, 0, 0), 0) == false && p.Count == 0, "handover: handle 0 is never pooled");
    }
}
