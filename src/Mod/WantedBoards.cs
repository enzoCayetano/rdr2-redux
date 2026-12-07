using System;
using System.Collections.Generic;
using System.Linq;
using RDR2;
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    // The wanted board at a sheriff's office (spec Part 4): the posse's rewards, what witnesses saw,
    // a sepia portrait of each of them, and the choice to tear your own poster down.
    sealed class WantedBoards
    {
        const float ReadMetres = 3f, LawmanWatchingMetres = 30f;
        const string Sepia = "MP_DeathTransition";
        static readonly System.Drawing.Color
            Paper = System.Drawing.Color.FromArgb(226, 232, 219, 186),
            Ink = System.Drawing.Color.FromArgb(255, 38, 27, 17);

        int _double, _cam;
        long _untilMs;
        byte _myId;
        BoardEntry _shown;
        Func<byte, Puppet> _puppetOf;
        public bool Showing { get; private set; }

        public void Clear() => End();

        public void Tick(long now)
        {
            if (!Showing) return;
            var me = Game.Player.Character;
            if (me == null || !me.Exists() || me.IsDead || now > _untilMs) End();
        }

        public bool AtBoard()
        {
            int me = PLAYER.PLAYER_PED_ID();
            if (me == 0 || !Peds.Exists(me)) return false;
            var here = CoopScript.ToNet(Peds.Position(me));
            return Vec3.Distance(PosseJobSites.Drop(here).At, here) <= ReadMetres;
        }

        // Us, and each partner whose game sent a board line (their bounty and what witnesses saw).
        public List<BoardEntry> Entries(BountyHunts hunts, ServerLink link, byte myId, long now)
        {
            var list = new List<BoardEntry>();
            int me = PLAYER.PLAYER_PED_ID();
            long mine = LAW.GET_BOUNTY(PLAYER.PLAYER_ID());
            if (mine > 0)
            {
                uint sig = Looks.Capture(me).Signature();
                list.Add(new BoardEntry
                {
                    Id = myId, Name = link?.NameOf(myId) ?? "You", BountyCents = mine,
                    Masked = Disguise.Masked(me), Outfit = sig, LookSig = sig,
                });
            }
            else if (hunts.Pressure.MaskedCents > 0)
            {
                // Heat with no name on it: masked crimes the law booked but never pinned on us.
                list.Add(new BoardEntry
                {
                    Id = myId, Name = link?.NameOf(myId) ?? "You", BountyCents = hunts.Pressure.MaskedCents,
                    Masked = true, Outfit = Looks.Capture(me).Signature(),
                });
            }
            foreach (var (id, name, bounty) in hunts.Sellable(link, myId, now))
            {
                var b = hunts.Board(id, now);
                list.Add(new BoardEntry
                {
                    Id = id, Name = name, BountyCents = bounty,
                    Masked = b.HasValue && b.Value.Masked,
                    Outfit = b.HasValue ? b.Value.Outfit : 0,
                    HorseModel = b.HasValue ? b.Value.HorseModel : 0,
                    HorseCoat = b.HasValue ? b.Value.HorseCoat : 0,
                    LookSig = b.HasValue ? b.Value.LookSig : 0,
                    FromHearsay = true,   // the look shown is the one we can see now, not the one at the crime
                });
            }
            return list;
        }

        public void Open(BountyHunts hunts, ServerLink link, byte myId, Func<byte, Puppet> puppetOf, long now)
        {
            _myId = myId;
            _puppetOf = puppetOf;
            var entries = Entries(hunts, link, myId, now);
            if (entries.Count == 0) { CoopScript.Say("Co-op: the board has nothing on the posse."); return; }
            var rows = new List<(string, Action)>();
            foreach (var e in entries)
            {
                var entry = e;
                rows.Add((HuntBoardRules.Headline(entry), () => Show(entry, now)));
            }
            var mine = entries.FirstOrDefault(e => e != null && e.Id == myId);
            if (mine != null && hunts.CanTear(now))
                rows.Add(("Tear down your poster", () => { hunts.Tear(now); CoopScript.Say("Co-op: your poster is down. The hunters lose your trail for a while."); }));
            PickList.Open("WANTED", rows, null, string.Join(" | ", HuntBoardRules.Lines(entries)));
        }

        // No photograph is made or sent: a double of the player is spawned out of sight and filmed by
        // a script camera, in the look witnesses put on the poster.
        void Show(BoardEntry e, long now)
        {
            End();
            CoopScript.Say(HuntBoardRules.Headline(e));
            var me = Game.Player.Character;
            if (me == null || !me.Exists()) return;
            var look = e.Id == _myId || _puppetOf == null || _puppetOf(e.Id) == null || !_puppetOf(e.Id).Exists
                ? Looks.Capture(me.Handle) : Looks.Capture(_puppetOf(e.Id).Handle);
            if (look.Tags == null || look.Tags.Count == 0) return;

            var far = new Vector3(me.Position.X, me.Position.Y, me.Position.Z - 30f);
            _double = Peds.TrySpawn(look.Model, far, 0f);
            if (_double == 0) return;
            Looks.Apply(_double, look);
            ENTITY.FREEZE_ENTITY_POSITION(_double, true);
            PED.SET_BLOCKING_OF_NON_TEMPORARY_EVENTS(_double, true);
            ENTITY.SET_ENTITY_COLLISION(_double, false, false);
            ENTITY.SET_ENTITY_INVINCIBLE(_double, true);

            _cam = CAM.CREATE_CAM("DEFAULT_SCRIPTED_CAMERA", false);
            if (!CAM.DOES_CAM_EXIST(_cam)) { _cam = 0; End(); return; }
            CAM.ATTACH_CAM_TO_ENTITY(_cam, _double, 0.9f, 0.9f, 0.15f, true);
            CAM.POINT_CAM_AT_ENTITY(_cam, _double, 0f, 0f, 0.66f, true);
            CAM.SET_CAM_FOV(_cam, 35f);
            CAM.SET_CAM_ACTIVE(_cam, true);
            CAM.RENDER_SCRIPT_CAMS(true, false, 600, true, false, 0);
            GRAPHICS.ANIMPOSTFX_PLAY(Sepia);
            Showing = true;
            _shown = e;
            _untilMs = now + 8000;
            CoopScript.Log($"wanted board: portrait of {e.Name}, look 0x{e.LookSig:X8}{(e.FromHearsay ? " from hearsay" : "")}");
        }

        // The words on the poster, over the likeness: the game has no way to put them on the prop itself.
        public void Draw()
        {
            if (!Showing || _shown == null) return;
            // The game's own overlays win: no poster text over a cutscene or the pause menu.
            if (HUD.IS_PAUSE_MENU_ACTIVE() || Cutscenes.Playing || MissionProbe.InMissionScene) return;
            var t = HuntBoardRules.PosterLines(_shown);
            float y = 92f;
            Ui.Centered(true);
            try
            {
                Ui.Box(390f, y - 6f, 500f, 96f, Paper);
                Ui.TextAt(t.Title, 640f, y, 0.62f, Ink, Ui.TitleFont, TextSide.Centre);
                Ui.TextAt(t.Name, 640f, y + 34f, 0.42f, Ink, Ui.BodyFont, TextSide.Centre);
                Ui.TextAt(t.Reward, 640f, y + 62f, 0.62f, Ink, Ui.TitleFont, TextSide.Centre);
                float d = y + 112f;
                if (t.Details.Count > 0) Ui.Box(390f, d - 8f, 500f, t.Details.Count * 22f + 14f, Paper);
                foreach (string line in t.Details)
                {
                    Ui.TextAt(line, 640f, d, 0.30f, Ink, Ui.BodyFont, TextSide.Centre);
                    d += 22f;
                }
            }
            finally { Ui.Centered(false); }
        }

        public void End()
        {
            if (_cam != 0) { CAM.SET_CAM_ACTIVE(_cam, false); CAM.RENDER_SCRIPT_CAMS(false, false, 0, true, false, 0); CAM.DESTROY_CAM(_cam, false); _cam = 0; }
            GRAPHICS.ANIMPOSTFX_STOP(Sepia);
            _shown = null;
            if (_double != 0)
            {
                int ped = _double;
                _double = 0;
                if (Peds.Exists(ped)) { ENTITY.SET_ENTITY_AS_MISSION_ENTITY(ped, false, true); unsafe { ENTITY.DELETE_ENTITY(&ped); } }
            }
            Showing = false;
        }
    }
}
