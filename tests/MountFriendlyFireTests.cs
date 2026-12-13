// A partner's horse follows friendly fire (gap 2): it can be hurt exactly when the two players can hurt each other
// (both have friendly fire on). Pure rules, so the tests run without the game.
using RDR2Coop.Net;

static class MountFriendlyFireTests
{
    public static void Run(System.Action<bool, string> check)
    {
        // Whether a copy of the owner's horse is shown guarded (invincible, hits never sent).
        check(!FriendlyFireRules.MountGuarded(false, false, true) && !FriendlyFireRules.MountGuarded(false, false, false),
            "mount ff: an ordinary NPC copy is not guarded by this rule");
        check(FriendlyFireRules.MountGuarded(false, true, false), "mount ff: the owner's last mount is guarded with friendly fire off");
        check(!FriendlyFireRules.MountGuarded(false, true, true), "mount ff: the owner's last mount can be hurt with friendly fire mutual");
        check(FriendlyFireRules.MountGuarded(true, false, true), "mount ff: a Protected row stays guarded even with friendly fire on");
        check(FriendlyFireRules.MountGuarded(true, true, true), "mount ff: Protected wins over PlayerHorse");
        check(FriendlyFireRules.MountGuarded(true, false, false), "mount ff: a Protected row is guarded with friendly fire off");

        // Whether we take a partner's hit on our own horse.
        var shooter = new Vec3(0, 0, 0);
        var near = new Vec3(40, 0, 0);
        var far = new Vec3(200, 0, 0);
        check(FriendlyFireRules.CanAcceptMountHit(true, true, false, shooter, near, 100), "mount ff: mutual, alive, in range and fresh is taken");
        check(!FriendlyFireRules.CanAcceptMountHit(false, true, false, shooter, near, 100), "mount ff: not mutual is refused");
        check(!FriendlyFireRules.CanAcceptMountHit(true, false, false, shooter, near, 100), "mount ff: no living horse here is refused");
        check(!FriendlyFireRules.CanAcceptMountHit(true, true, true, shooter, near, 100), "mount ff: busy or in a cutscene is refused");
        check(!FriendlyFireRules.CanAcceptMountHit(true, true, false, shooter, far, 100), "mount ff: over 150 m away is refused");
        check(FriendlyFireRules.CanAcceptMountHit(true, true, false, shooter, new Vec3(FriendlyFireRules.MaxRange, 0, 0), 100), "mount ff: exactly 150 m is taken");
        check(FriendlyFireRules.StaleMountHitMs == 1500, "mount ff: a hit older than 1.5 s on the sender's clock is stale");
        check(FriendlyFireRules.CanAcceptMountHit(true, true, false, shooter, near, FriendlyFireRules.StaleMountHitMs), "mount ff: exactly 1.5 s old is still taken");
        check(!FriendlyFireRules.CanAcceptMountHit(true, true, false, shooter, near, FriendlyFireRules.StaleMountHitMs + 1), "mount ff: older than 1.5 s is refused");
        check(FriendlyFireRules.CanAcceptMountHit(true, true, false, shooter, near, -50), "mount ff: a clock a little ahead is not stale");

        // The damage that goes out and that gets applied: the raw loss, capped; no player headshot minimum.
        check(FriendlyFireRules.MountDamage(0) == 0 && FriendlyFireRules.MountDamage(-3) == 0, "mount ff: no loss, no damage");
        check(FriendlyFireRules.MountDamage(40) == 40, "mount ff: a small loss goes through as it is");
        check(FriendlyFireRules.MountDamage(Hit.MaxDamage) == Hit.MaxDamage, "mount ff: the cap itself is allowed");
        check(FriendlyFireRules.MountDamage(Hit.MaxDamage + 5000) == Hit.MaxDamage, "mount ff: a huge loss is capped at what no gun exceeds");
    }
}
