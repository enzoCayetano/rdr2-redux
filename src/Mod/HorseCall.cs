// The horse hears a whistle from far ([Comfort] HorseWhistleRange). Past about 120 m the game's whistle leaves your
// horse walking from wherever it was left, and behind a hill it never comes. So on your own whistle, a horse that far
// out is set down 60 m behind you, on the ground, and the game's own whistle (already issued this frame) brings it in.
// Nobody else's horse: a partner's is a stand-in, and their game owns it. Never while riding, down, in a scene, at a
// table or while the world is being rebuilt, and no more than once every 20 s.
using RDR2;
using RDR2.Math;
using RDR2.Native;

namespace RDR2Coop.Mod
{
    static class HorseCall
    {
        const float From = 120f;   // closer than this the game's own whistle is enough
        const float At = 60f;      // where it comes to: behind us, out of the camera's view
        const int CooldownMs = 20000;
        static long _calledMs = long.MinValue / 2, _saidMs;   // not 0: the clock starts at 0 when the mod loads

        public static void Tick(Ped me, long now, bool worldOpen)
        {
            if (!Comfort.HorseWhistle || !worldOpen || me.IsOnMount || DownState.MeDown) return;
            if (!PAD.IS_CONTROL_JUST_PRESSED(0, (uint)eInputType.Whistle)) return;
            var horse = Game.Player.ActiveHorse;
            int rider = horse != null && horse.Exists() ? PED._GET_RIDER_OF_MOUNT(horse.Handle, false) : 0;
            float dist = rider == 0 && horse != null && horse.Exists() ? horse.Position.DistanceTo(me.Position) : 0f;
            string no = now - _calledMs < CooldownMs ? "called a moment ago"
                : Cutscenes.Playing || SceneQuiet.Now || TableGames.Busy ? "in a scene"
                : horse == null || !horse.Exists() || horse.IsDead ? "no horse"
                : rider != 0 ? "someone is riding it"
                : dist <= From ? $"{dist:0} m away: the game's own whistle handles it"
                : null;
            if (no != null)
            {
                if (now - _saidMs > 4000) { _saidMs = now; CoopScript.Log($"comfort: whistle, horse not called ({no})"); }
                return;
            }
            var back = me.Position - Behind(me) * At;
            // shortcut: the ground under it decides the height; no road or navmesh check, so a horse set down on a
            // cliff face falls to the bottom rather than staying put (upgrade if anyone reports it)
            unsafe
            {
                float z = 0f;
                if (!MISC.GET_GROUND_Z_FOR_3D_COORD(back.X, back.Y, back.Z + 40f, &z, false)) return;
                if (System.Math.Abs(z - me.Position.Z) > 3f) return;   // a roof or a bridge over us: not where a horse goes
                back.Z = z + 0.2f;
            }
            ENTITY.SET_ENTITY_COORDS(horse.Handle, back, false, false, false, false);
            ENTITY.PLACE_ENTITY_ON_GROUND_PROPERLY(horse.Handle, true);
            _calledMs = now;
            CoopScript.Log($"comfort: horse called from {dist:0} m to {At:0} m behind us");
        }

        /// <summary>Behind the camera, not behind the body: standing still, the camera can face the player.</summary>
        static Vector3 Behind(Ped me)
        {
            var dir = GameplayCamera.ForwardVector;
            dir.Z = 0f;
            return dir.Length() > 0.05f ? dir : me.ForwardVector;
        }
    }
}
