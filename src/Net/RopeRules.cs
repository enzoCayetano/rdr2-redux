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
}
