// Who owns a grapple between two players (sync step 4). The attacker's game owns it: it sends GrappleStart and
// GrappleEnd, and while it holds someone its Task part names the victim. The victim's game follows those events;
// the part covers a lost event (events are sent once, with no resend). The victim may break out, and the
// attacker's game then lets go. Pure, so the tests run without the game.
namespace RDR2Coop.Net
{
    public enum GrappleAction
    {
        None = 0,     // nothing changed
        Ignore = 1,   // the event was not for us, or not now
        Start = 2,    // play the victim side now
        End = 3,      // stop playing it
    }

    public static class GrappleRules
    {
        public const int StaleStartMs = 1500;    // a start older than this on the sender's clock is not played
        public const int PartLostMs = 600;       // the part stopped naming us this long ago: the end was lost
        public const int UnconfirmedMs = 2500;   // the part never named us since the start: one lost heartbeat and some
        public const int SilenceMs = 15000;      // nothing heard from the attacker at all
        public const int SimultaneousMs = 300;   // two tackles this close are one contest

        /// <summary>Both games tackled each other: whether ours stands. The lower player id attacks.</summary>
        public static bool KeepLead(byte myId, byte theirId, long myStartMs, long now)
            => now - myStartMs > SimultaneousMs || myId < theirId;
    }

    /// <summary>Our side of a grapple a partner holds us in. One per partner.</summary>
    public sealed class GrappleVictim
    {
        public bool Held { get; private set; }
        public byte Session { get; private set; }   // 0 while held from the part with no start heard yet

        bool _armed = true;     // the part has let go since the last start or end, so naming us again is new
        bool _named;            // the part named us during this hold
        long _startedMs, _lastNamedMs;
        byte _endedSession;

        public GrappleAction OnStart(byte session, int eventMs, int senderNowMs, long now)
        {
            if (session == 0 || senderNowMs - eventMs > GrappleRules.StaleStartMs) return GrappleAction.Ignore;
            if (Held)
            {
                if (Session == 0) Session = session;   // the part got here first: this is the same grapple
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

        /// <summary>Every frame, with the attacker's latest Task part: does it name us as its grapple target?</summary>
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
            bool end = now - lastHeardMs >= GrappleRules.SilenceMs
                || (!partNamesMe && _named && now - _lastNamedMs >= GrappleRules.PartLostMs)
                || (!_named && now - _startedMs >= GrappleRules.UnconfirmedMs);
            if (!end) return GrappleAction.None;
            Finish(Session);
            return GrappleAction.End;
        }

        /// <summary>We broke free in our own game: true when there was a hold to end (send GrappleEnd(Breakout, Session)).</summary>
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

    /// <summary>Our side of a grapple we hold a partner's stand-in in.</summary>
    public sealed class GrappleLead
    {
        public bool Holding { get; private set; }
        public byte Victim { get; private set; }     // the partner's player id
        public byte Session { get; private set; }
        public long StartedMs { get; private set; }

        public byte Begin(byte victim, long now)
        {
            Session = (byte)(Session == 255 ? 1 : Session + 1);
            Victim = victim;
            Holding = true;
            StartedMs = now;
            return Session;
        }

        /// <summary>The victim's GrappleEnd: true when it ends the grapple we hold (let the stand-in go).</summary>
        public bool OnEnd(byte victim, byte session) => Holding && Victim == victim && Session == session;

        /// <summary>We let go: the session that ended, or 0 when nothing was held.</summary>
        public byte Finish()
        {
            if (!Holding) return 0;
            Holding = false;
            return Session;
        }
    }
}
