// Copies that brawl (0.9.0-beta.8.7, [Gameplay] Brawling). A copy of an NPC that fights a player
// in the owner's game fights that player (or their stand-in) in every game. So the same punch
// doesn't land twice — once from the copy here, once as a hit packet from the owner's game —
// our own character's melee defence drops to 0 while we show someone else's area: the copy's
// swings connect and look right, but only the owner's word hurts us. In our own area our NPCs'
// fists are real, so the defence stays whole; in bubbles both kinds are around us at once, and a
// brawl with a copy there is exactly what entity migration hands to our game.
//
// A partner's stand-in that grapples us (sync step 4) picks its own moves inside the hold; those must not hurt
// us either, so the defence also drops while one holds us (Shield).
using RDR2.Native;

namespace RDR2Coop.Mod
{
    static class Melee
    {
        static bool _lowered, _foreign, _shield;

        // foreignArea: we show another game's area (not bubbles, not our own).
        public static void Tick(bool foreignArea)
        {
            if (foreignArea != _foreign)
            {
                _foreign = foreignArea;
                CoopScript.Log(foreignArea ? "brawling: copies' fists land for show; the hurt comes from the owner's game"
                                           : "brawling: our own area, our NPCs' fists are real again");
            }
            Apply();
        }

        /// <summary>A partner's stand-in is grappling us: its blows are for show only.</summary>
        public static void Shield(bool on)
        {
            if (on == _shield) return;
            _shield = on;
            CoopScript.Log(on ? "grapple: a partner's stand-in holds us; its blows are for show" : "grapple: released, melee defence back");
            Apply();
        }

        static void Apply()
        {
            bool lower = _foreign || _shield;
            if (lower == _lowered) return;
            _lowered = lower;
            PLAYER._SET_PLAYER_DEFENSE_MODIFIER(PLAYER.PLAYER_ID(), 1f, lower ? 0f : 1f);
        }

        public static void Clear()
        {
            _shield = false;
            Tick(false);
        }
    }
}
