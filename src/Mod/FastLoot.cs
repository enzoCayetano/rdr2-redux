// Looting and skinning at speed ([Comfort] FastLoot). The game's search and skin tasks run at whatever pace they feel
// like; while one of them is on us, our ped's move rate is raised so the clip plays at nearly twice the speed and the
// loot or pelt arrives as usual. A partner never saw an animation of ours either way (src/Mod/PartnerActions.cs);
// what they see is the looting start and stop, sooner than before, and a very short search can fall between their
// status updates. Nobody's move rate but ours is touched.
using RDR2;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class FastLoot
    {
        const float Speed = 1.8f;   // shortcut: the move rate is the one lever the game gives a task's clip; if a
                                    // clip ignores it, this needs SET_ENTITY_ANIM_SPEED on the dict it plays

        static bool _fast;

        public static void Tick(Ped me, bool worldOpen)
        {
            bool loot = Comfort.FastLoot && worldOpen && !me.IsOnMount && Looting(me.Handle);
            if (loot == _fast) return;
            _fast = loot;
            PED.SET_PED_MOVE_RATE_OVERRIDE(me.Handle, loot ? Speed : 1f);
            if (loot) CoopScript.Log($"comfort: searching or skinning at x{Speed:0.0}");
        }

        static bool Looting(int ped)
        {
            foreach (int task in PartnerAction.LootTasks)
                if (TASK.GET_IS_TASK_ACTIVE(ped, task)) return true;
            return false;
        }
    }
}
