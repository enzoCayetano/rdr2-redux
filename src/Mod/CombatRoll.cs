// Rolls that matter ([Comfort] CombatRolls; the windows are src/Net/RollRules.cs). The game's dodge roll is nearly
// free, so it never pays for itself: a roll now shrugs off hits for 350 ms (the game's own damage, and the hits the
// mod applies to us from a partner's game) and spoils the aim of the men fighting us for a second. A roll closer
// than 1.2 s to the last one that did this gives nothing, so rolling in a circle isn't a shield. On our own feet,
// in our own world's open air only: never down, on horseback, in a cutscene or while the world is being rebuilt.
using System.Collections.Generic;
using RDR2;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class CombatRoll
    {
        static long _lastMs;
        static bool _rolling, _immune, _slow;
        static readonly Dictionary<int, int> _aim = new Dictionary<int, int>();   // enemy -> the accuracy it had

        /// <summary>True while a roll is shrugging hits off: the mod's own hit on us is dropped (CoopScript.OnHit).</summary>
        public static bool Blocks => _immune;

        public static void Tick(Ped me, long now, bool worldOpen)
        {
            bool rolling = worldOpen && PED.GET_PED_IS_DOING_COMBAT_ROLL(me.Handle);
            if (rolling && !_rolling && Comfort.Rolls
                && RollRules.CanRoll(now, _lastMs, DownState.MeDown, me.IsOnMount, Cutscenes.Playing, SceneQuiet.Now))
            {
                _lastMs = now;
                CoopScript.Log($"comfort: roll shrugs off hits for {RollRules.ImmuneMs} ms, enemies aim at {RollRules.AimScale:P0} for {RollRules.AimDebuffMs} ms");
            }
            _rolling = rolling;

            // The watchdog: whatever else happens, the player is only invincible while the window says so.
            bool immune = Comfort.Rolls && worldOpen && RollRules.Immune(now, _lastMs);
            if (immune != _immune)
            {
                _immune = immune;
                PLAYER.SET_PLAYER_INVINCIBLE(PLAYER.PLAYER_ID(), immune || Cheats.God || DownState.MeDown);
            }

            bool slow = Comfort.Rolls && worldOpen && RollRules.Rolling(now, _lastMs);
            if (slow) Spoil(me);
            else if (_slow) Restore();
            _slow = slow;
        }

        static void Spoil(Ped me)
        {
            var at = Peds.Position(me.Handle);
            foreach (int h in EntityScan.Peds(new[] { at }, 60f))
            {
                if (h == me.Handle || _aim.ContainsKey(h) || !Peds.Exists(h) || PED.IS_PED_DEAD_OR_DYING(h, true)) continue;
                if (Peds.Position(h).DistanceTo(at) > 60f) continue;   // only the men on top of us
                if (!PED.IS_PED_IN_COMBAT(h, me.Handle)) continue;   // only the men actually shooting at us
                int accuracy = PED.GET_PED_ACCURACY(h);
                if (accuracy <= RollRules.AimAfter(accuracy)) continue;
                _aim[h] = accuracy;
                PED.SET_PED_ACCURACY(h, RollRules.AimAfter(accuracy));
            }
        }

        static void Restore()
        {
            foreach (var kv in _aim)
                if (Peds.Exists(kv.Key) && !ENTITY.IS_ENTITY_DEAD(kv.Key)
                    && PED.GET_PED_ACCURACY(kv.Key) == RollRules.AimAfter(kv.Value))   // unless someone else set a newer one
                    PED.SET_PED_ACCURACY(kv.Key, kv.Value);
            _aim.Clear();
        }

        /// <summary>A tick that threw leaves nothing half-on: the game's own invincibility, and its aim, come back.</summary>
        public static void Reset()
        {
            bool wasImmune = _immune;
            _rolling = _slow = _immune = false;
            _lastMs = 0;
            if (wasImmune) PLAYER.SET_PLAYER_INVINCIBLE(PLAYER.PLAYER_ID(), Cheats.God || DownState.MeDown);
            Restore();
        }
    }
}
