// HUD motion: the panel reveal, the gliding selection frame and arrows, the feed's stack shift and line fade.
// Pure, so the tests run without the game; src/Mod/Ui.cs, SidePanel.cs, Feed.cs and PartnerArrows.cs use them.
using System;
using RDR2Coop.Net;

static class MotionTests
{
    public static void Run(Action<bool, string> check)
    {
        bool Near(float a, float b, float eps = 0.001f) => Math.Abs(a - b) <= eps;

        check(Motion.EaseOut(0f) == 0f && Motion.EaseOut(1f) == 1f && Near(Motion.EaseOut(0.5f), 0.875f), "ease-out: 0, 0.875 at half, 1");

        var open = new Reveal();
        check(open.Update(true, 0) == 0f, "reveal starts closed");
        check(Near(open.Update(true, 100), 0.875f), "reveal: half way in at 100 of 200 ms");
        check(Near(open.Update(true, 200), 1f) && open.Visible, "reveal: fully in at 200 ms");

        var close = new Reveal();
        close.Update(true, 0); close.Update(true, 100); close.Update(true, 200);
        float closing = close.Update(false, 300);
        check(closing > 0.6f && closing < 0.75f, "reveal: closing for 100 of 150 ms (eased)");
        check(close.Update(false, 450) == 0f && !close.Visible, "reveal: out at 150 ms");

        var reopen = new Reveal();
        reopen.Update(true, 0); reopen.Update(true, 100); reopen.Update(true, 200);
        reopen.Update(false, 300);
        check(reopen.Update(true, 316) > 0.7f, "reveal: reopening mid-close continues from where it was");

        var off = new Reveal();
        check(off.Update(true, 0, false) == 1f, "reveal: off is instant");
        check(off.Update(false, 1, false) == 0f && !off.Visible, "reveal: off closes instantly");

        var gap = new Reveal();
        gap.Update(true, 0); gap.Update(true, 1000);
        check(gap.Update(true, 1300) < 0.1f, "reveal: a long gap (a cutscene) starts it over");

        var g = new Glide(40f);
        check(g.Update(100f, 0, true) == 100f, "glide: first call snaps");
        g = new Glide(40f);
        g.Update(0f, 0, true);
        float v = 0f;
        for (long now = 16; now <= 208; now += 16) v = g.Update(100f, now, true);
        check(Near(v, 100f, 1f), "glide: within a pixel by 200 ms");

        var dt = new Glide(40f);
        dt.Update(0f, 0, true);
        float first = dt.Update(100f, 100, true), second = dt.Update(100f, 200, true);
        check(first > 0f && first < 100f && second > first, "glide: a long frame still eases in, never overshoots");
        var snap = new Glide(40f);
        snap.Update(0f, 1000, true);
        check(snap.Update(50f, 1600, true) == 50f, "glide: a long gap snaps to the target");

        var turn = new GlideAngle(60f);
        check(turn.Update(170f, 0, true) == 170f, "angle: first call snaps");
        bool shortWay = true;
        for (long now = 16; now <= 96; now += 16) if (Math.Abs(turn.Update(-170f, now, true)) < 170f) shortWay = false;
        check(shortWay && Near(Math.Abs(turn.Update(-170f, 320, true)), 170f, 1f), "angle: turns the short way across 180");

        var s = new StackShift(50f);
        check(s.Update(5, 22f, 0, true) == 0f, "stack: first call is still");
        check(Near(s.Update(6, 22f, 16, true), 22f), "stack: a line leaving drops the rest a line");
        s.Update(6, 22f, 16, true);
        float shift = 22f;
        for (long t = 32; t <= 216; t += 16) shift = s.Update(6, 22f, t, true);
        check(Math.Abs(shift) < 2f, "stack: eases back up");
        check(s.Update(2, 22f, 300, true) == 0f, "stack: a new oldest line starts still");
        check(new StackShift(50f).Update(6, 22f, 16, false) == 0f, "stack: off is still");

        check(Motion.LineAlpha(1000, 700, true) == 1f && Near(Motion.LineAlpha(1000, 850, true), 0.5f)
              && Motion.LineAlpha(1000, 1000, true) == 0f && Motion.LineAlpha(1000, 1005, true) == 0f,
              "line fade: over its last 300 ms");
        check(Motion.LineAlpha(1000, 700, false) == 1f, "line fade: off shows it at full");

        var notes = new FeedLines();
        notes.Post("one", 0); notes.Post("two", 10);
        var feedRows = notes.VisibleLines(480, 6);
        check(feedRows.Count == 2 && feedRows[1].seq == feedRows[0].seq + 1, "notes: each one has the next place in the list");
    }
}
