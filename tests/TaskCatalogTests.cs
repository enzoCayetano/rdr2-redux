// Task catalog: scan priority, playback shape and target need (plan step 1 of the sync framework).
// Pure, so the tests run without the game; src/Net/TaskCatalog.cs is used by the capture and playback sides.
using System;
using RDR2Coop.Net;

static class TaskCatalogTests
{
    public static void Run(Action<bool, string> check)
    {
        // Priority: a downed ped reports knocked out even while a weapon task is also running.
        var running = new System.Collections.Generic.HashSet<TaskId> { TaskId.KnockedOut, TaskId.Gun, TaskId.Aiming };
        check(TaskCatalog.Highest(id => running.Contains(id)) == TaskId.KnockedOut, "catalog: knocked out wins over aiming and gun");

        running.Remove(TaskId.KnockedOut);
        check(TaskCatalog.Highest(id => running.Contains(id)) == TaskId.Gun, "catalog: then the gun");

        check(TaskCatalog.Highest(id => false) == TaskId.None, "catalog: nothing running is None");

        // Playback shapes the playback side depends on.
        check(TaskCatalog.Play(TaskId.HandsUp) == TaskPlay.HandsUp, "play: hands up");
        check(TaskCatalog.Play(TaskId.Grapple) == TaskPlay.Grapple && TaskCatalog.Play(TaskId.Grappled) == TaskPlay.Grappled,
            "play: grapple sides are different");
        check(TaskCatalog.Play(TaskId.Flee) == TaskPlay.Flee, "play: flee");
        check(TaskCatalog.Play(TaskId.Aiming) == TaskPlay.AimAtPoint, "play: aiming uses the aim part");
        check(TaskCatalog.Play((TaskId)735) == TaskPlay.Nothing, "play: unknown is Nothing");

        // Targets matter: a punch without a target must not be sent as a completed event.
        check(TaskCatalog.NeedsTarget(TaskId.Melee) && TaskCatalog.NeedsTarget(TaskId.AimedAt), "target: needed");
        check(!TaskCatalog.NeedsTarget(TaskId.Flee) && !TaskCatalog.NeedsTarget(TaskId.HandsUp), "target: not needed");
    }
}
