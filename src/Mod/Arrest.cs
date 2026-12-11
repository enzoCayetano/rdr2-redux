// Our own player is being arrested (sync step 7.2): co-op moves and teleports wait until the game has played out
// its busted fade and AfterMs after that. Rule: src/Net/ArrestHold.cs.
using System.Collections.Generic;
using RDR2;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class Arrest
    {
        static readonly ArrestHold _hold = new ArrestHold();
        static readonly HashSet<string> _skipped = new HashSet<string>();

        /// <summary>Co-op must not move or teleport our player right now.</summary>
        public static bool Held => _hold.Held;

        public static void Tick(long now)
        {
            var me = Game.Player.Character;
            bool arrested = PLAYER.IS_PLAYER_BEING_ARRESTED(Game.Player.Handle, true)
                || (me != null && TASK.IS_PED_BEING_ARRESTED(me.Handle));
            bool faded = CAM.IS_SCREEN_FADED_OUT() || CAM.IS_SCREEN_FADING_OUT();
            if (!_hold.Tick(arrested, faded, now)) return;
            if (_hold.Held)
            {
                // A move already running would teleport us from inside its own tick: stop it where the arrest began.
                if (MoveTo.Busy) { MoveTo.Abort(); Skipped("travel"); }
                if (HostMove.Busy) { HostMove.Abort(); Skipped("move to the host"); }
                CoopScript.Log("arrest: we're being arrested: co-op moves wait until the game lets us go");
            }
            else
            {
                _skipped.Clear();
                CoopScript.Log("arrest: let go: co-op moves are back");
            }
        }

        // One line per kind of move per arrest, not one every tick it keeps being asked for.
        public static void Skipped(string what)
        {
            if (!Held || !_skipped.Add(what)) return;
            CoopScript.Log($"arrest: {what} skipped while arrested");
        }
    }
}
