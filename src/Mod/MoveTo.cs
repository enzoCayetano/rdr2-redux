// A move the player asked for (fast travel, joining a partner at a mission marker): fade out, put the
// mover down, wait for the ground to load behind the fade, fade back in — all across ticks, so the
// network keeps being read while the screen is black (a busy loop of Script.Yield made the mod deaf
// for seconds on every travel).
using System;
using RDR2;
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class MoveTo
    {
        enum Phase { FadeOut, Land }

        static Phase _phase;
        static bool _busy;
        static int _mover;
        static Vector3 _target;
        static long _sinceMs, _landMs;
        static string _note;
        static Func<int, bool> _land;

        public static bool Busy => _busy;

        public static void Start(Vector3 at, string note, Func<int, bool> land = null)
        {
            if (_busy) return;
            if (Arrest.Held)
            {
                Arrest.Skipped("travel");
                return;
            }
            var me = Game.Player.Character;
            if (me == null || !me.Exists()) return;
            _mover = RideDouble.Mover(me);
            _target = at;
            _note = note;
            _land = land;
            _busy = true;
            _phase = Phase.FadeOut;
            _sinceMs = -1;
            CAM.DO_SCREEN_FADE_OUT(300);
        }

        public static void Abort()
        {
            if (!_busy) return;
            _busy = false;
            CAM.DO_SCREEN_FADE_IN(0);
        }

        public static void Tick(long now)
        {
            if (!_busy) return;
            if (_sinceMs < 0) _sinceMs = now;
            var me = Game.Player.Character;
            if (me == null || !me.Exists() || !Peds.Exists(_mover)) { Finish(); return; }
            if (_phase == Phase.FadeOut)
            {
                if (now - _sinceMs < 300 && !CAM.IS_SCREEN_FADED_OUT()) return;
                STREAMING.REQUEST_COLLISION_AT_COORD(_target);
                ENTITY.SET_ENTITY_COORDS(_mover, _target, false, false, false, false);
                _landMs = now;
                _phase = Phase.Land;
                return;
            }
            bool collision = ENTITY.HAS_COLLISION_LOADED_AROUND_ENTITY(_mover);
            Vector3? floor = collision ? HostMove.Ground(_target) : null;
            switch (LandingWait.Next(now - _landMs, collision, floor.HasValue))
            {
                case LandingStep.Land:
                    if (_land == null || !_land(_mover))
                        ENTITY.SET_ENTITY_COORDS(_mover, floor.Value + new Vector3(0f, 0f, 0.5f), false, false, false, false);
                    CoopScript.Log($"move: landed after {now - _landMs} ms");
                    Finish();
                    return;
                case LandingStep.GiveUp:
                    CoopScript.Log($"move: no clear floor after {now - _landMs} ms (collision {(collision ? "loaded" : "still missing")}): let go where we are");
                    Finish();
                    return;
            }
        }

        static void Finish()
        {
            _busy = false;
            _land = null;
            CAM.DO_SCREEN_FADE_IN(600);
            if (!string.IsNullOrEmpty(_note)) CoopScript.Say(_note);
            _note = null;
        }
    }
}
