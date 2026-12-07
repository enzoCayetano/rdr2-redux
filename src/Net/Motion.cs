// HUD motion: a panel's slide in and out, the gliding selection frame, the feed's stack shift, a line's fade and
// arrow turning. Pure, so the tests run it without the game; src/Mod/Ui.cs, SidePanel.cs, Feed.cs and
// PartnerArrows.cs use it. Times are ms from one clock (Ui.Now).
using System;

namespace RDR2Coop.Net
{
    public enum SlideFrom { Left, Right, Top, None }

    public static class Motion
    {
        public const int InMs = 200, OutMs = 150, GapMs = 250, MaxDtMs = 100;

        /// <summary>Ease-out cubic: quick off the mark, slowing into place.</summary>
        public static float EaseOut(float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            float u = 1f - t;
            return 1f - u * u * u;
        }

        /// <summary>A line's alpha over its last 300 ms before it goes.</summary>
        public static float LineAlpha(long until, long now, bool animate = true) =>
            !animate ? 1f : Math.Max(0f, Math.Min(1f, (until - now) / 300f));
    }

    /// <summary>0 to 1 as something opens (200 ms, eased) and back (150 ms). A panel or an arrow opening mid-close
    /// carries on from where it was; a gap (a cutscene) starts it over.</summary>
    public sealed class Reveal
    {
        float _progress;
        long _last = long.MinValue;

        /// <summary>The eased progress: a panel's alpha and how far it still is from its place. Step it once a frame.</summary>
        public float Update(bool open, long now, bool animate = true)
        {
            if (!animate) { _progress = open ? 1f : 0f; _last = now; return open ? 1f : 0f; }
            if (_last != long.MinValue)
            {
                long gap = now - _last;
                if (gap > Motion.GapMs) { _progress = 0f; _last = now; return 0f; }
                _progress += (open ? 1f : -1f) * Math.Max(0L, Math.Min(Motion.MaxDtMs, gap)) / (open ? Motion.InMs : (float)Motion.OutMs);
                _progress = Math.Max(0f, Math.Min(1f, _progress));
            }
            _last = now;
            return Motion.EaseOut(_progress);
        }

        /// <summary>Whether it is still on screen: a panel being replayed while it closes, an arrow fading out.</summary>
        public bool Visible => _progress > 0f;
    }

    /// <summary>A short pop: 0 on the frame it starts, easing out to 1 over ms. A tab's slide, a tick's growth and a
    /// line's fade use it. 1 when the game's animations are off, or before any Start.</summary>
    public sealed class Pulse
    {
        long _start = long.MinValue;

        public void Start(long now) { _start = now; }

        public float At(long now, int ms, bool animate = true)
        {
            if (!animate || _start == long.MinValue) return 1f;
            long dt = now - _start;
            if (dt <= 0) return 0f;
            if (dt >= ms) return 1f;
            return Motion.EaseOut(dt / (float)ms);
        }
    }

    /// <summary>A number easing to its target in about 120 ms (time constant 40 ms). The first call and a gap snap.</summary>
    public sealed class Glide
    {
        readonly float _tau;
        float _v;
        long _last = long.MinValue;

        public Glide(float tauMs) { _tau = tauMs; }

        public float Update(float target, long now, bool animate = true)
        {
            if (!animate) { _v = target; _last = now; return _v; }
            if (_last == long.MinValue || now - _last > Motion.MaxDtMs) { _v = target; _last = now; return _v; }
            long dt = Math.Max(0L, now - _last);
            _last = now;
            _v += (target - _v) * (1f - (float)Math.Exp(-dt / _tau));
            return _v;
        }

        /// <summary>Jump to the target: what to do when the jump is a change of screen, not of place in it.</summary>
        public void Snap() => _last = long.MinValue;
    }

    /// <summary>Degrees easing to their target the short way round, so a partner's arrow does not sweep the long
    /// way when it crosses behind the camera.</summary>
    public sealed class GlideAngle
    {
        readonly float _tau;
        float _v;
        long _last = long.MinValue;

        public GlideAngle(float tauMs) { _tau = tauMs; }

        public float Update(float target, long now, bool animate = true)
        {
            while (target > 180f) target -= 360f;
            while (target <= -180f) target += 360f;
            if (!animate || _last == long.MinValue || now - _last > Motion.MaxDtMs) { _v = target; _last = now; return _v; }
            long dt = Math.Max(0L, now - _last);
            _last = now;
            float d = target - _v;
            while (d > 180f) d -= 360f;
            while (d <= -180f) d += 360f;
            _v += d * (1f - (float)Math.Exp(-dt / _tau));
            while (_v > 180f) _v -= 360f;
            while (_v <= -180f) _v += 360f;
            return _v;
        }
    }

    /// <summary>How far the feed's (or chat's) lines start below the row they will take, after the top line left:
    /// one line's height, easing to zero. topSeq: the oldest line showing; a sequence that jumps means a gap.</summary>
    public sealed class StackShift
    {
        readonly float _tau;
        float _offset;
        long _last = long.MinValue, _lastSeq;

        public StackShift(float tauMs) { _tau = tauMs; }

        public float Update(long topSeq, float lineH, long now, bool animate = true)
        {
            if (!animate) { _offset = 0f; _last = now; _lastSeq = topSeq; return 0f; }
            if (_last == long.MinValue) { _last = now; _lastSeq = topSeq; return 0f; }
            long dt = Math.Max(0L, Math.Min(Motion.MaxDtMs, now - _last));
            _last = now;
            _offset *= (float)Math.Exp(-dt / _tau);
            if (topSeq > _lastSeq) _offset += (topSeq - _lastSeq) * lineH;
            else if (topSeq < _lastSeq) _offset = 0f;
            _lastSeq = topSeq;
            return _offset;
        }
    }
}
