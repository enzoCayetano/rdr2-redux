// The posse's wanted posters on the wall at a sheriff's office (.plans/2026-12-06-wanted-posters):
// a real poster prop goes up while anyone in the posse is wanted, and holding the read button opens the
// wanted board, which draws the words over the sepia likeness. The game cannot paint our text onto a
// prop, so the paper on the wall carries no writing of ours: the reading view does.
using System;
using System.Collections.Generic;
using RDR2;
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    sealed class WantedPosters
    {
        const int EntriesEveryMs = 1000;

        readonly NativePrompt _read = new NativePrompt((uint)eInputType.FrontendAccept, 500);
        readonly NativePrompt _tear = new NativePrompt((uint)eInputType.FrontendY, 1000);

        List<BoardEntry> _entries = new List<BoardEntry>();
        long _entriesAtMs;
        int _prop;
        uint _hash;
        string _propAt;

        public void Clear()
        {
            DeleteProp();
            _read.Hide();
            _tear.Hide();
            _entries.Clear();
            _entriesAtMs = 0;
        }

        public void Tick(WantedBoards boards, BountyHunts hunts, ServerLink link, byte myId,
                         Func<byte, Puppet> puppetOf, bool blocked, long now)
        {
            if (!Sync.WantedBoards || link == null || link.State != LinkState.Connected)
            {
                Clear();
                return;
            }
            var me = Game.Player.Character;
            if (me == null || !me.Exists() || me.IsDead) { Clear(); return; }

            var here = CoopScript.ToNet(me.Position);
            var spot = WantedPosterSites.Nearest(here);
            float dist = Vec3.Distance(spot.At, here);

            // Only an office's worth of walking asks who is wanted: the entries cost a bounty read and a
            // look capture, and a posse member 500 m away cannot see this poster anyway.
            if (!PosterRules.InRange(_prop != 0, dist))
            {
                _read.Hide();
                _tear.Hide();
                return;
            }
            if (now - _entriesAtMs >= EntriesEveryMs)
            {
                _entries = boards.Entries(hunts, link, myId, now);
                _entriesAtMs = now;
            }

            bool torn = !hunts.CanTear(now);
            bool up = PosterRules.Wanted(_prop != 0, dist, _entries.Count, torn);
            if (up) EnsureProp(spot);
            else DeleteProp();

            // Nothing of ours over a cutscene, the pause menu, our own menus, or a body being carried.
            if (blocked || boards.Showing || !up) { _read.Hide(); _tear.Hide(); return; }

            if (PosterRules.CanRead(dist) && _read.Show("Read wanted poster"))
                boards.Open(hunts, link, myId, puppetOf, now);

            bool mine = false;
            foreach (var e in _entries) if (e.Id == myId) { mine = true; break; }
            if (mine && !torn)
            {
                if (PosterRules.CanRead(dist) && _tear.Show("Tear down your poster"))
                {
                    hunts.Tear(now);
                    DeleteProp();
                    CoopScript.Say("Co-op: your poster is down. The hunters lose your trail for a while.");
                }
            }
            else _tear.Hide();
        }

        void EnsureProp(WantedPosterSites.Spot spot)
        {
            if (_prop != 0 && _propAt == spot.Name && ENTITY.DOES_ENTITY_EXIST(_prop)) return;
            DeleteProp();
            if (_hash == 0) _hash = MISC.GET_HASH_KEY(WantedPosterSites.Model);
            if (!STREAMING.HAS_MODEL_LOADED(_hash))
            {
                STREAMING.REQUEST_MODEL(_hash, false);
                return;
            }
            var at = CoopScript.ToGame(spot.At);
            int obj = OBJECT.CREATE_OBJECT(_hash, at, false, false, true, false, true);
            STREAMING.SET_MODEL_AS_NO_LONGER_NEEDED(_hash);
            if (obj == 0) return;
            ENTITY.SET_ENTITY_AS_MISSION_ENTITY(obj, false, true);
            ENTITY.SET_ENTITY_HEADING(obj, spot.Heading);
            ENTITY.FREEZE_ENTITY_POSITION(obj, true);
            ENTITY.SET_ENTITY_COLLISION(obj, false, false);
            _prop = obj;
            _propAt = spot.Name;
            CoopScript.Log($"wanted poster: up at {spot.Name} (handle {obj})");
        }

        void DeleteProp()
        {
            int obj = _prop;
            _prop = 0;
            _propAt = null;
            if (obj == 0 || !ENTITY.DOES_ENTITY_EXIST(obj)) return;
            unsafe { OBJECT.DELETE_OBJECT(&obj); }
            CoopScript.Log("wanted poster: taken down");
        }
    }
}
