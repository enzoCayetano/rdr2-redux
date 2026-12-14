// The lending exchange end to end on the owner's side (next-steps plan S2): Grant, Taken, a Taken that never comes,
// Return, a Taken that arrives after the Return, a quiet holder, a leaving guest. HandoverPoolTests covers the
// ped pool; this covers MigrationTable.
using System.Collections.Generic;
using RDR2Coop.Net;

static class MigrationTests
{
    static readonly Vec3 Owner = new Vec3(100, 0, 0);

    static List<KeyValuePair<ushort, Vec3>> Peds(params ushort[] ids)
    {
        var l = new List<KeyValuePair<ushort, Vec3>>();
        foreach (var id in ids) l.Add(new KeyValuePair<ushort, Vec3>(id, new Vec3(0, 0, 0)));
        return l;
    }

    static Dictionary<byte, Vec3> Guests(params byte[] ids)
    {
        var d = new Dictionary<byte, Vec3>();
        foreach (var id in ids) d[id] = new Vec3(1, 0, 0);
        return d;
    }

    public static void Run(System.Action<bool, string> check)
    {
        // Grant, then Taken.
        var t = new MigrationTable();
        var g = t.Evaluate(Peds(7), Guests(2), Owner, 1000);
        check(g.HasValue && g.Value.id == 7 && g.Value.guest == 2, "migration: a brawl next to a follower is granted to it");
        check(!t.IsOut(7) && t.BusyCount == 1 && t.OutCount == 0, "migration: a grant still waiting is busy but not out (the owner keeps streaming it)");
        check(t.Evaluate(Peds(7), Guests(2), Owner, 1100) == null, "migration: the same entity is not granted twice while it waits");
        check(!t.Taken(7, 3, 1500), "migration: only the guest the grant named can take it");
        check(t.Taken(7, 2, 1500) && t.IsOut(7) && t.HolderOf(7) == 2 && t.OutCount == 1 && t.BusyCount == 1,
            "migration: Taken makes it a loan to that guest");
        check(!t.Taken(7, 2, 1600) && t.IsOut(7) && t.HolderOf(7) == 2, "migration: a repeated Taken changes nothing");

        // Grant, Taken lost: the grant lapses, the owner keeps the entity, and a cooldown holds it back.
        t = new MigrationTable();
        check(t.Evaluate(Peds(7), Guests(2), Owner, 0).HasValue, "migration: lost Taken: granted");
        check(t.Expired(Migration.GrantTtlMs - 1).Count == 0 && t.BusyCount == 1, "migration: lost Taken: still waiting inside the TTL");
        var lapsed = t.Expired(Migration.GrantTtlMs);
        check(lapsed.Count == 1 && lapsed[0] == 7 && t.BusyCount == 0 && !t.IsOut(7), "migration: lost Taken: the grant lapses and the owner resumes");
        check(t.Evaluate(Peds(7), Guests(2), Owner, Migration.GrantTtlMs + 100) == null, "migration: lost Taken: a cooldown before the entity can go out again");
        check(t.Evaluate(Peds(7), Guests(2), Owner, Migration.GrantTtlMs + Migration.CooldownMs).HasValue, "migration: lost Taken: after the cooldown it can");

        // A Taken that arrives after the TTL (the resend was too slow) is refused.
        t = new MigrationTable();
        t.Evaluate(Peds(7), Guests(2), Owner, 0);
        check(!t.Taken(7, 2, Migration.GrantTtlMs) && !t.IsOut(7), "migration: a Taken after the grant lapsed is refused");

        // Return from the holder.
        t = new MigrationTable();
        t.Evaluate(Peds(7), Guests(2), Owner, 0);
        t.Taken(7, 2, 100);
        check(!t.Returned(7, 3, 200) && t.IsOut(7), "migration: only the holder can hand it back");
        check(t.Returned(7, 2, 200) && !t.IsOut(7) && t.BusyCount == 0, "migration: Return from the holder ends the loan");
        check(t.Evaluate(Peds(7), Guests(2), Owner, 300) == null, "migration: a returned entity waits out a cooldown");
        check(t.Evaluate(Peds(7), Guests(2), Owner, 200 + Migration.CooldownMs).HasValue, "migration: then it can go out again");

        // Late Taken after Return (the follower answered, then handed back, and the packets crossed).
        t = new MigrationTable();
        t.Evaluate(Peds(7), Guests(2), Owner, 0);
        check(t.Returned(7, 2, 100), "migration: late Taken: a Return before the Taken is accepted");
        check(!t.Taken(7, 2, 200) && !t.IsOut(7), "migration: late Taken: the Taken that follows the Return is refused");

        // A Return of something that was never out is harmless.
        t = new MigrationTable();
        check(t.Returned(99, 2, 0) && t.BusyCount == 0, "migration: a Return of a stranger is harmless");

        // A quiet holder loses its loans.
        t = new MigrationTable();
        t.Evaluate(Peds(7), Guests(2), Owner, 0);
        t.Taken(7, 2, 100);
        check(t.Abandoned(b => 100, 100 + Migration.LoanAwayMs).Count == 0, "migration: a holder quiet exactly the limit keeps its loans");
        var gone = t.Abandoned(b => 100, 101 + Migration.LoanAwayMs);
        check(gone.Count == 1 && gone[0] == 7 && !t.IsOut(7), "migration: a holder quiet longer loses its loans");

        // A guest that leaves takes nothing with it.
        t = new MigrationTable();
        t.Evaluate(Peds(7), Guests(2), Owner, 0);
        t.Taken(7, 2, 100);
        t.Evaluate(Peds(8), Guests(3), Owner, 200);
        t.Taken(8, 3, 300);
        var back = t.DropGuest(2, 400);
        check(back.Count == 1 && back[0] == 7 && !t.IsOut(7) && t.IsOut(8) && t.HolderOf(8) == 3, "migration: a leaving guest's loans come back, the other's stay");

        // At most MaxOut at once, grants waiting included.
        t = new MigrationTable();
        var many = Peds(1, 2, 3, 4, 5, 6);
        int granted = 0;
        for (int i = 0; i < 6; i++) { var x = t.Evaluate(many, Guests(2), Owner, 0); if (x.HasValue) granted++; }
        check(granted == Migration.MaxOut && t.BusyCount == Migration.MaxOut, "migration: no more than MaxOut loans and waiting grants together");

        // The owner standing in the brawl itself keeps it.
        t = new MigrationTable();
        check(t.Evaluate(Peds(7), Guests(2), new Vec3(0, 0, 0), 0) == null, "migration: the owner in the brawl keeps it");

        // A follower out of claim range gets nothing.
        t = new MigrationTable();
        var far = new Dictionary<byte, Vec3> { { 2, new Vec3(Migration.ClaimRange + 0.1f, 0, 0) } };
        check(t.Evaluate(Peds(7), far, Owner, 0) == null, "migration: a follower beyond claim range gets nothing");

        // Clear forgets everything.
        t = new MigrationTable();
        t.Evaluate(Peds(7), Guests(2), Owner, 0);
        t.Taken(7, 2, 10);
        t.Clear();
        check(t.OutCount == 0 && t.BusyCount == 0 && t.Evaluate(Peds(7), Guests(2), Owner, 20).HasValue, "migration: clear forgets loans and cooldowns");
    }
}
