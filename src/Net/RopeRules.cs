// Who owns a partner lasso. The thrower's game owns it: it sends RopeStart and RopeEnd, and while it holds
// someone its Task part names the victim. The victim's game follows those events; the part covers a lost event
// (events are sent once, with no resend). The victim may break out, and the thrower's game then lets go.
// Same logic as a grapple, with its own timings so a probe can tune them apart.
// Pure, so the tests run without the game.
namespace RDR2Coop.Net
{
    public static class RopeRules
    {
        public const int StaleStartMs = 1500;    // a start older than this on the sender's clock is not played
        public const int PartLostMs = 600;       // the part stopped naming us this long ago: the end was lost
        public const int UnconfirmedMs = 2500;   // the part never named us since the start: one lost heartbeat and some
        public const int SilenceMs = 15000;      // nothing heard from the thrower at all
        public const long MaxHoldMs = 45000;     // a rope on a player always lets go after this
        public const float MaxGap = 25f;         // ... or once the two are this far apart
        public const long MaxHogtieMs = 20000;   // a hogtie takes all control, so it lets go sooner than a rope

        /// <summary>A hold ran out of time or out of rope.</summary>
        public static bool Expired(float gap, long heldMs)
            => heldMs >= MaxHoldMs || float.IsNaN(gap) || float.IsInfinity(gap) || gap > MaxGap;

        /// <summary>A hogtie ran out of time, or the clock ran backwards.</summary>
        public static bool HogtieExpired(long heldMs) => heldMs < 0 || heldMs >= MaxHogtieMs;

        /// <summary>Whether we take a partner's rope: free, not blocked and within a throw.</summary>
        public static bool CanAccept(bool downOrDead, bool mountedOrVeh, bool blocked, float gap)
            => !downOrDead && !mountedOrVeh && !blocked && !float.IsNaN(gap) && gap <= Restraints.RopeReach;
    }

    /// <summary>Our side of a partner lasso that holds us. One per partner.</summary>
    public sealed class RopeVictim
    {
        public bool Held { get; private set; }
        public byte Session { get; private set; }   // 0 while held from the part with no start heard yet

        bool _armed = true;     // the part has let go since the last start or end, so naming us again is new
        bool _named;            // the part named us during this hold
        long _startedMs, _lastNamedMs;
        byte _endedSession;

        public GrappleAction OnStart(byte session, int eventMs, int senderNowMs, long now)
        {
            if (session == 0 || senderNowMs - eventMs > RopeRules.StaleStartMs) return GrappleAction.Ignore;
            if (Held)
            {
                if (Session == 0) Session = session;   // the part got here first: this is the same rope
                return GrappleAction.Ignore;
            }
            if (session == _endedSession) return GrappleAction.Ignore;
            Begin(session, now, false);
            return GrappleAction.Start;
        }

        public GrappleAction OnEnd(byte session, long now)
        {
            if (!Held || (Session != 0 && Session != session)) return GrappleAction.Ignore;
            Finish(Session != 0 ? Session : session);
            return GrappleAction.End;
        }

        /// <summary>Every frame, with the thrower's latest Task part: does it name us as its rope target?</summary>
        public GrappleAction Tick(bool partNamesMe, long lastHeardMs, long now)
        {
            if (!Held)
            {
                if (!partNamesMe) { _armed = true; return GrappleAction.None; }
                if (!_armed) return GrappleAction.None;
                Begin(0, now, true);
                return GrappleAction.Start;
            }
            if (partNamesMe)
            {
                _named = true;
                _lastNamedMs = now;
            }
            bool end = now - lastHeardMs >= RopeRules.SilenceMs
                || (!partNamesMe && _named && now - _lastNamedMs >= RopeRules.PartLostMs)
                || (!_named && now - _startedMs >= RopeRules.UnconfirmedMs);
            if (!end) return GrappleAction.None;
            Finish(Session);
            return GrappleAction.End;
        }

        /// <summary>We broke free in our own game: true when there was a hold to end (send RopeEnd(Breakout, Session)).</summary>
        public bool Breakout(long now)
        {
            if (!Held) return false;
            Finish(Session);
            return true;
        }

        public void Reset()
        {
            Held = false;
            Session = 0;
            _armed = true;
            _named = false;
            _endedSession = 0;
        }

        void Begin(byte session, long now, bool named)
        {
            Held = true;
            Session = session;
            _startedMs = now;
            _named = named;
            _lastNamedMs = now;
            _armed = false;
        }

        void Finish(byte session)
        {
            Held = false;
            _endedSession = session;
            _armed = false;
        }
    }

    /// <summary>What a victim tick asks the caller to do about a partner's hogtie.</summary>
    public enum TiedStep
    {
        None = 0,
        Cleared,
        Free,
        ForceFree,
        Release,
    }

    /// <summary>Why a hogtie let go by itself.</summary>
    public enum TiedWhy
    {
        None = 0,
        Time,
        Died,
        Gone,
    }

    /// <summary>What a thrower's rope end means for the victim.</summary>
    public enum TiedEnd
    {
        NotOurs = 0,
        AlreadyReleased,
        Release,
    }

    /// <summary>The victim side of a partner's hogtie: who tied us, when it lets go, and the release retries.</summary>
    public sealed class TiedVictim
    {
        public const long RetryMs = 1500;
        public const int MaxRetries = 6;

        public byte From { get; private set; }      // 0: not tied
        public byte Session { get; private set; }
        public bool Active { get { return From != 0; } }
        public bool Released { get; private set; }
        public TiedWhy Why { get; private set; }    // set by Tick when it returns Release, else None

        long _since, _retryAt;
        int _retries;

        /// <summary>The thrower's part named us as its victim.</summary>
        public void Tie(byte from, byte session, long now)
        {
            From = from;
            Session = session;
            _since = now;
            Released = false;
        }

        /// <summary>The thrower's end: ours when it matches the tie and is not the hogtie itself.</summary>
        public TiedEnd OnEnd(byte from, byte session, RopeOutcome outcome, long now)
        {
            if (From != from || Session != session || outcome == RopeOutcome.Hogtied) return TiedEnd.NotOurs;
            if (Released) return TiedEnd.AlreadyReleased;
            Released = true;
            _retryAt = now + RetryMs;
            return TiedEnd.Release;
        }

        /// <summary>Every frame: does the hogtie hold, end, or need another free attempt?</summary>
        public TiedStep Tick(bool hogtiedHere, bool dead, bool partnerPresent, long now)
        {
            Why = TiedWhy.None;
            if (From == 0) return TiedStep.None;
            if (Released)
            {
                if (!hogtiedHere || _retries >= MaxRetries)
                {
                    Clear();
                    return TiedStep.Cleared;
                }
                if (now < _retryAt) return TiedStep.None;
                _retries++;
                _retryAt = now + RetryMs;
                return _retries >= MaxRetries ? TiedStep.ForceFree : TiedStep.Free;
            }
            Why = RopeRules.HogtieExpired(now - _since) ? TiedWhy.Time
                : dead ? TiedWhy.Died
                : !partnerPresent ? TiedWhy.Gone
                : TiedWhy.None;
            if (Why == TiedWhy.None) return TiedStep.None;
            Released = true;
            _retryAt = now + RetryMs;
            return TiedStep.Release;
        }

        /// <summary>Forget the tie.</summary>
        public void Clear()
        {
            From = 0;
            Session = 0;
            Released = false;
            _retries = 0;
        }
    }
}
