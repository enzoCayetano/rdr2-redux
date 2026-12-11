// enRage off while we're a guest: the decision EnrageGuest (src/Mod/EnrageLink.cs) made inline, shared by both builds.
// A guest with enRage running stops it once, and it comes back after BackAfterMs of no guest. Pure: no game or loader
// calls, so tests/NetTests.csproj runs it.
namespace RDR2Coop.Net
{
    public enum EnrageGuestStep { None, Stop, Start }

    public sealed class EnrageGuestRule
    {
        public const int BackAfterMs = 30000;   // a host's drop or a reshuffle of the room shouldn't restart enRage

        long _notGuestSince = -1;

        public bool Stopped { get; private set; }

        /// <summary>guest: we're a guest in the host's world. enrageRunning: enRage (NemesisMod.dll) runs in this game.
        /// now: milliseconds. What to do with it on this tick.</summary>
        public EnrageGuestStep Tick(bool guest, bool enrageRunning, long now)
        {
            if (guest)
            {
                _notGuestSince = -1;
                if (Stopped || !enrageRunning) return EnrageGuestStep.None;
                Stopped = true;
                return EnrageGuestStep.Stop;
            }
            if (!Stopped) return EnrageGuestStep.None;
            if (_notGuestSince < 0) { _notGuestSince = now; return EnrageGuestStep.None; }
            if (now - _notGuestSince < BackAfterMs) return EnrageGuestStep.None;
            Stopped = false;
            return EnrageGuestStep.Start;
        }
    }
}
