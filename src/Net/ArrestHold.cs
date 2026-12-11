// Whether our own player is being arrested: no co-op move until the game has played out the busted fade and given
// us up to AfterMs later (a move during the sequence is undone or drops us into the black). The game side is
// src/Mod/Arrest.cs; this is the part that needs no game.
namespace RDR2Coop.Net
{
    public sealed class ArrestHold
    {
        public const int AfterMs = 10000;

        long _lastSeen = -1;

        public bool Held { get; private set; }

        /// <summary>arrested: the game says our player is being arrested. screenFaded: its black busted fade is
        /// up. now: milliseconds. True only on the tick the hold starts or ends.</summary>
        public bool Tick(bool arrested, bool screenFaded, long now)
        {
            if (arrested || (Held && screenFaded)) _lastSeen = now;
            bool held = arrested || (Held && now - _lastSeen < AfterMs);
            if (held == Held) return false;
            Held = held;
            return true;
        }

        /// <summary>The game's death/arrest restart waits for a partner only while we're not arrested: its hold
        /// also holds back the arrest itself, which left players stuck after one.</summary>
        public static bool GuardDeath(bool canRevive, bool held) => canRevive && !held;
    }
}
