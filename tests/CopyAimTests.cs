// Gunpoint aim on NPC copies (sync step 5.2): a copy aims at its target whenever the owner's NPC holds a gun and
// names a player, standing still, not fleeing or busy with hands up, cowering, ragdoll and the like. Before, it
// aimed only between shots, so a lawman holding someone at gunpoint stood idle on the other screen.
using RDR2Coop.Net;

static class CopyAimTests
{
    public static void Run(System.Action<bool, string> check)
    {
        check(CopyAim.ShouldAim(true, 2, 0f, EntityFlags.None, EntityAction.None), "copy aim: gun, a player, standing: aims");
        check(CopyAim.ShouldAim(true, 2, 0.9f, EntityFlags.Hostile, EntityAction.None), "copy aim: shuffling under 1 m/s still aims");
        check(CopyAim.ShouldAim(true, 2, 0f, EntityFlags.Shooting, EntityAction.None), "copy aim: between shots, as before");
        check(!CopyAim.ShouldAim(false, 2, 0f, EntityFlags.None, EntityAction.None), "copy aim: no gun, no aim");
        check(!CopyAim.ShouldAim(true, 0, 0f, EntityFlags.None, EntityAction.None), "copy aim: no player named, no aim");
        check(!CopyAim.ShouldAim(true, 2, 1f, EntityFlags.None, EntityAction.None), "copy aim: moving 1 m/s or more: it walks instead");
        check(!CopyAim.ShouldAim(true, 2, 0f, EntityFlags.Fleeing, EntityAction.None), "copy aim: fleeing, no aim");
        check(!CopyAim.ShouldAim(true, 2, 0f, EntityFlags.Dead, EntityAction.None), "copy aim: dead, no aim");
        foreach (var a in new[] { EntityAction.Scenario, EntityAction.HandsUp, EntityAction.Cower, EntityAction.Ragdoll,
                                  EntityAction.Hogtied, EntityAction.Fighting, EntityAction.Lassoed })
            check(!CopyAim.ShouldAim(true, 2, 0f, EntityFlags.None, a), "copy aim: busy with " + a + ", no aim");
    }
}
