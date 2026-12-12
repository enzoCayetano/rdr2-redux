// Rope ownership rules (partner lasso, slice 1): the thrower owns the rope. The victim's tracker starts and ends from
// the thrower's events, falls back on the thrower's Task part when an event is lost, and may break out. Same timings
// as a grapple, kept as their own constants so a probe can tune them apart.
using RDR2Coop.Net;

static class RopeRulesTests
{
    public static void Run(System.Action<bool, string> check)
    {
        check(RopeRules.StaleStartMs == 1500 && RopeRules.PartLostMs == 600 && RopeRules.UnconfirmedMs == 2500 && RopeRules.SilenceMs == 15000,
            "rope rules: same timings as a grapple to begin with");

        var v = new RopeVictim();
        check(!v.Held, "rope victim: a fresh tracker holds nothing");
        check(v.OnStart(5, 1000, 1050, 0) == GrappleAction.Start && v.Held && v.Session == 5, "rope victim: a fresh start starts");
        check(v.OnStart(5, 1000, 1100, 50) == GrappleAction.Ignore, "rope victim: the same start twice is ignored");
        check(v.OnEnd(4, 100) == GrappleAction.Ignore && v.Held, "rope victim: an end for another session is ignored");
        check(v.OnEnd(5, 200) == GrappleAction.End && !v.Held, "rope victim: the matching end ends");
        check(v.OnStart(5, 1000, 1300, 300) == GrappleAction.Ignore, "rope victim: an ended session never restarts");
        check(v.OnStart(6, 2000, 2000, 400) == GrappleAction.Start && v.Session == 6, "rope victim: the next session starts");

        v = new RopeVictim();
        check(v.OnStart(1, 1000, 1000 + RopeRules.StaleStartMs + 1, 0) == GrappleAction.Ignore && !v.Held, "rope victim: a start older than 1500 ms is dropped");
        check(v.OnStart(0, 1000, 1000, 0) == GrappleAction.Ignore, "rope victim: session 0 is no session");

        // The start event was lost: the part starts it.
        v = new RopeVictim();
        check(v.Tick(true, 0, 0) == GrappleAction.Start && v.Held, "rope victim: the part naming us starts it when the event was lost");
        check(v.Tick(true, 100, 100) == GrappleAction.None, "rope victim: and only once");
        check(v.Tick(false, 700, 100 + RopeRules.PartLostMs) == GrappleAction.End && !v.Held, "rope victim: not named for 600 ms ends it");

        // Quiet thrower.
        v = new RopeVictim();
        v.OnStart(3, 0, 0, 0);
        v.Tick(true, 0, 10);
        check(v.Tick(true, 0, RopeRules.SilenceMs - 1) == GrappleAction.None, "rope victim: quiet under 15 s: hold");
        check(v.Tick(true, 0, RopeRules.SilenceMs) == GrappleAction.End, "rope victim: quiet for 15 s ends it");

        // Breaking out.
        v = new RopeVictim();
        check(!v.Breakout(0), "rope victim: nothing to break out of");
        v.OnStart(8, 0, 0, 0);
        check(v.Breakout(10) && !v.Held, "rope victim: breakout ends a held rope and says so");

        // A rope on a player always lets go: after 45 s, or when the two are over 25 m apart.
        check(RopeRules.MaxHoldMs == 45000 && RopeRules.MaxGap == 25f, "rope rules: a hold lasts at most 45 s and 25 m");
        check(!RopeRules.Expired(10f, 1000), "rope rules: close and young holds on");
        check(!RopeRules.Expired(25f, RopeRules.MaxHoldMs - 1), "rope rules: exactly 25 m and just under 45 s holds on");
        check(RopeRules.Expired(10f, RopeRules.MaxHoldMs), "rope rules: 45 s lets go");
        check(RopeRules.Expired(25.1f, 1000), "rope rules: over 25 m lets go");
        check(RopeRules.Expired(float.NaN, 1000) && RopeRules.Expired(float.PositiveInfinity, 1000), "rope rules: an unreadable gap lets go");

        // A hogtie on a player always lets go after 20 s: it takes all control, so its cap is shorter than the rope's.
        check(RopeRules.MaxHogtieMs == 20000 && RopeRules.MaxHogtieMs < RopeRules.MaxHoldMs, "rope rules: a hogtie lasts at most 20 s, less than a rope");
        check(!RopeRules.HogtieExpired(0) && !RopeRules.HogtieExpired(RopeRules.MaxHogtieMs - 1), "rope rules: a young hogtie holds on");
        check(RopeRules.HogtieExpired(RopeRules.MaxHogtieMs) && RopeRules.HogtieExpired(RopeRules.MaxHogtieMs + 5000), "rope rules: 20 s lets go");
        check(RopeRules.HogtieExpired(-1), "rope rules: a clock that ran backwards lets go");

        // Whether we take a partner's rope: not down, not mounted, not blocked, within a throw (15 m).
        check(RopeRules.CanAccept(false, false, false, 8f), "rope rules: a free player in reach takes it");
        check(RopeRules.CanAccept(false, false, false, Restraints.RopeReach), "rope rules: exactly in reach takes it");
        check(!RopeRules.CanAccept(true, false, false, 8f), "rope rules: down or dead refuses");
        check(!RopeRules.CanAccept(false, true, false, 8f), "rope rules: mounted or in a vehicle refuses");
        check(!RopeRules.CanAccept(false, false, true, 8f), "rope rules: a cutscene, mission scene or blocked state refuses");
        check(!RopeRules.CanAccept(false, false, false, Restraints.RopeReach + 0.1f), "rope rules: out of reach refuses");
        check(!RopeRules.CanAccept(false, false, false, float.NaN), "rope rules: an unreadable gap refuses");
    }
}
