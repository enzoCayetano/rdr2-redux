// Masks in the law overhaul: a masked crime is booked against an unknown suspect,
// and a description (outfit, horse, mask) is kept for the law to match later.
// The rules live in src/Net/Disguise.cs; this file is the game side.
using System;
using System.Collections.Generic;
using RDR2;
using RDR2.Native;
using RDR2Coop.Net;
using static RDR2Coop.Net.Disguise;

namespace RDR2Coop.Mod
{
    sealed class Disguise
    {
        internal sealed class Booking
        {
            public Suspect Seen;
            public Vec3 At;
            public uint Crime;
            public long AtMs;
            public long Cents;      // the bounty this crime was worth, so an unmask can put the name on it
            public bool GivenAway;
        }

        static readonly uint Masks = LawRules.Joaat("MASKS");
        const int LookMs = 2000;        // the look is read this often, so a mask toggle has a recent one to diff against
        const int LawReadMs = 250;      // the nearest lawman is measured this often; suspicion runs every tick on that
        const int KeepMs = 600000;      // a booked crime's description lives 10 minutes
        const int MaxBooked = 4;        // the last four, all regions together

        readonly List<Booking> _booked = new List<Booking>();
        readonly HashSet<uint> _maskDrawables = new HashSet<uint>();   // drawables the mask itself changes
        readonly MaskSuspicion _suspicion = new MaskSuspicion();
        Appearance _lastLook;
        int _masked = -1;
        bool _unmasked;                 // the last look went from masked to unmasked; the tick handles it
        bool _masksOff;                 // the tick has already forgotten everything for this masks-off stretch
        float _lawDist = float.PositiveInfinity;
        int _bountySeen = -1;           // the bounty we last saw (-1: not read yet), so a masked crime can be put back
        long _maskedCents, _revealedCents;   // unnamed heat the hunts read, and the part a witness named again
        long _lastLookMs = -60000, _lastNullLogMs = -60000, _lastLawMs = -60000, _lastDescLogMs = -60000, _lastDescCheckMs = -60000, _lastMaskedLogMs = -60000;
        int _diagMasked = -1;           // the mask state the last log line showed

        // The tick and the notice read the live descriptions; expired ones are dropped first.
        internal IReadOnlyList<Booking> Bookings(long now)
        {
            for (int i = _booked.Count - 1; i >= 0; i--)
                if (now - _booked[i].AtMs > KeepMs) _booked.RemoveAt(i);
            return _booked;
        }

        // A raised bandana or mask: the game's own component flags.
        // Called by hash: SHDN 2.2.0's PED wrapper has no _IS_META_PED_USING_COMPONENT (the net9 API port does).
        const ulong IsMetaPedUsingComponent = 0xFB4891BD7578CDC1;
        public static bool Masked(int ped)
        {
            if (Function.Call<bool>(IsMetaPedUsingComponent, ped, Masks)) return true;
            foreach (uint c in MaskComponents)
                if (Function.Call<bool>(IsMetaPedUsingComponent, ped, c)) return true;
            return false;
        }

        // Who the law would describe: outfit and horse, never the mask itself.
        public Suspect Describe(int ped)
        {
            var look = Observe(ped);
            int horse = PED.GET_VEHICLE_PED_IS_USING(ped);
            uint model = 0, coat = 0;
            if (horse != 0 && ENTITY.DOES_ENTITY_EXIST(horse))
            {
                model = ENTITY.GET_ENTITY_MODEL(horse);
                coat = Hash(0, Looks.Capture(horse).Tags, false);
            }
            return new Suspect
            {
                Outfit = Hash(look.Model, look.Tags, true),
                HorseModel = model,
                HorseCoat = coat,
                Masked = _masked == 1,
            };
        }

        // The notice asks only whether we are masked right now (R11). `GivesAway` is for
        // a witness seeing the mask come off at the scene, not this path.
        public bool BookingMasked()
        {
            if (!Sync.Masks) return false;
            int ped = PLAYER.PLAYER_PED_ID();
            if (ped == 0)
            {
                long now = Environment.TickCount;
                if (now - _lastNullLogMs > 60000)
                {
                    _lastNullLogMs = now;
                    CoopScript.Log("law: no player ped to read the mask from: booking the crime as masked");
                }
                return true;   // fail closed: an unreadable mask must not put a bounty on us
            }
            return Masked(ped);
        }

        public void Booked(long now, Suspect seen, uint crime, Vec3 at)
        {
            _booked.Add(new Booking { Seen = seen, Crime = crime, At = at, AtMs = now });
            for (int i = _booked.Count - 1; i >= 0; i--)
                if (now - _booked[i].AtMs > KeepMs) _booked.RemoveAt(i);
            while (_booked.Count > MaxBooked) _booked.RemoveAt(0);
        }

        // The mod turned off: forget every booking and the learnt mask positions.
        public void Disable()
        {
            _maskDrawables.Clear();
            _lastLook = default;
            Reset();
        }

        // A story mission runs its own law: forget the bookings and clocks, but keep the
        // learnt mask positions and the last look so the outfit hash stays mask-free.
        void Reset()
        {
            _booked.Clear();
            _masked = -1;
            _unmasked = false;
            _lawDist = float.PositiveInfinity;
            _suspicion.Step(0, float.NaN);
            _bountySeen = LAW.GET_BOUNTY(PLAYER.PLAYER_ID());
            _maskedCents = _revealedCents = 0;
            _lastLookMs = _lastNullLogMs = _lastLawMs = _lastDescLogMs = _lastDescCheckMs = -60000;
        }

        // Every tick with masks on: keep a recent look for the mask-toggle diff, turn a
        // witnessed unmask into the crime, warn a masked player near a lawman, and note
        // when a wanted player no longer looks like the booked suspect.
        public void Tick(long now)
        {
            if (!Sync.Masks)
            {
                if (_masksOff) return;
                _masksOff = true;
                Disable();
                return;
            }
            _masksOff = false;
            bool mission = MissionProbe.StoryMission;
            int ped = PLAYER.PLAYER_PED_ID();
            bool live = ped != 0 && ENTITY.DOES_ENTITY_EXIST(ped);
            bool maskedNow = live && Masked(ped);
            if ((maskedNow ? 1 : 0) != _diagMasked)
            {
                _diagMasked = maskedNow ? 1 : 0;
                CoopScript.Log($"law: masks on, wearing {(maskedNow ? "mask" : "no mask")}, mission {(mission ? "yes" : "no")}, wanted {PLAYER.GET_PLAYER_WANTED_LEVEL(PLAYER.PLAYER_ID())}, bounty {LAW.GET_BOUNTY(PLAYER.PLAYER_ID())}");
            }
            if (mission)
            {
                Reset();
                return;
            }
            if (!live) return;
            if (now - _lastLookMs >= LookMs)
            {
                _lastLookMs = now;
                Observe(ped);
            }
            if (_unmasked)
            {
                _unmasked = false;
                Witnessed(ped, now);
            }
            bool masked = Masked(ped);
            if (masked && now - _lastLawMs >= LawReadMs)
            {
                _lastLawMs = now;
                _lawDist = NearestLawman(ped);
            }
            int player = PLAYER.PLAYER_ID();
            int bounty = LAW.GET_BOUNTY(player);
            if (_bountySeen < 0) _bountySeen = bounty;   // a bounty already there at startup is not a masked rise
            // Solo, our own game books the crime: put a rise back and keep the description,
            // as a partner's LawNotice would have.
            if (masked && bounty > _bountySeen)
            {
                int cleared = bounty - _bountySeen;
                LAW.SET_BOUNTY(player, _bountySeen);
                if (now - _lastMaskedLogMs >= 1000)
                {
                    _lastMaskedLogMs = now;
                    CoopScript.Log($"law: masked crime: bounty cleared ({bounty} -> {_bountySeen}), booked as an unknown suspect");
                }
                Book(now, ped, cleared);
                bounty = LAW.GET_BOUNTY(player);
            }
            _bountySeen = bounty;   // a legitimate decrease (paying it off) is the new baseline
            bool wanted = bounty > 0;   // a bounty is what makes the law hunt you
            if (MaskSuspicion.ShouldStart(masked, wanted, _lawDist, 0))
            {
                if (_suspicion.Step(now, _lawDist) && _suspicion.Line != null) Say(_suspicion.Line);
            }
            else _suspicion.Step(now, float.NaN);
            if (wanted) DescriptionCheck(now, ped);
        }

        // A masked crime's rise, put back. Its money goes on the crime the law booked a moment ago (a
        // partner's report), or on a fresh unnamed booking: exactly one booking carries it, so an
        // unmask converts it once. The hunts read it as heat with no name on it, at half weight.
        void Book(long now, int ped, long cents)
        {
            _maskedCents += cents;
            for (int i = _booked.Count - 1; i >= 0; i--)
            {
                var b = _booked[i];
                if (b.Crime != 0 && !b.GivenAway && now - b.AtMs <= 5000) { b.Cents += cents; return; }
            }
            Booked(now, Describe(ped), 0, CoopScript.ToNet(Peds.Position(ped)));
            _booked[_booked.Count - 1].Cents = cents;
        }

        // The hunt side reads these once a tick; reading is what empties them.
        public long TakeMasked() { long cents = _maskedCents; _maskedCents = 0; return cents; }
        public long TakeRevealed() { long cents = _revealedCents; _revealedCents = 0; return cents; }

        // A witness at the scene saw the mask come off: the booked crime is ours after all.
        // The booking itself is the witness; the scene and the minute are the guards.
        void Witnessed(int ped, long now)
        {
            var at = Peds.Position(ped);
            bool said = false;
            foreach (var b in Bookings(now))
            {
                if (b.GivenAway || !b.Seen.Masked) continue;
                // The booking is a witness's report: unmasking within 50 m and 60 s at that scene is that witness seeing it.
                if (!GivesAway(at.DistanceTo(CoopScript.ToGame(b.At)), now - b.AtMs, true)) continue;
                b.GivenAway = true;
                _revealedCents += b.Cents;
                if (b.Crime == 0)
                {
                    // Our own game had the rise put back; a witness now puts the name on it.
                    int player = PLAYER.PLAYER_ID();
                    LAW.SET_BOUNTY(player, LAW.GET_BOUNTY(player) + (int)Math.Min(int.MaxValue, b.Cents));
                    CoopScript.Log($"law: the witness saw you take the mask off: the ${b.Cents / 100} crime is yours");
                    said = true;
                    continue;
                }
                LAW._REPORT_CRIME(PLAYER.PLAYER_ID(), b.Crime, 0, 0, true);
                CoopScript.Log($"law: the witness saw you take the mask off: {LawRules.Name(b.Crime)} is yours");
                said = true;
            }
            if (said) Say("Co-op: a witness saw you without the mask: the bounty is yours");
        }

        // The nearest living lawman within the suspicion range; further (or none) is out of range.
        float NearestLawman(int me)
        {
            var at = Peds.Position(me);
            float best = float.PositiveInfinity;
            foreach (int h in EntityScan.Peds(new[] { at }, MaskSuspicion.Range))
            {
                if (h == me || !Peds.Exists(h) || ENTITY.IS_ENTITY_DEAD(h) || !LawSync.IsLawman(h)) continue;
                float d = at.DistanceTo(Peds.Position(h));
                if (d < best) best = d;
            }
            return best;
        }

        // No native controls a lawman's challenge, so a changed description is only observable.
        void DescriptionCheck(long now, int ped)
        {
            if (now - _lastDescCheckMs < LookMs) return;
            _lastDescCheckMs = now;
            if (now - _lastDescLogMs < 10000) return;
            var bookings = Bookings(now);
            if (bookings.Count == 0) return;
            var look = Describe(ped);
            foreach (var b in bookings) if (Matches(b.Seen, look)) return;
            _lastDescLogMs = now;
            CoopScript.Log("law: you no longer match the description");
        }

        // Capture the look; on a mask toggle, remember which tag positions the mask
        // changes so the outfit hash can leave them out.
        Appearance Observe(int ped)
        {
            var look = Looks.Capture(ped);
            int masked = Masked(ped) ? 1 : 0;
            if (_masked >= 0 && masked != _masked)
            {
                if (masked == 0)
                {
                    _unmasked = true;
                    _lastLawMs = -60000;   // the tick reports the witnessed unmask
                }
                if (_lastLook.Tags != null && look.Tags != null)
                {
                    // By drawable, not by position: the game's tag order is not stable.
                    _maskDrawables.Clear();
                    var before = new HashSet<uint>();
                    var after = new HashSet<uint>();
                    foreach (var t in _lastLook.Tags) before.Add(t.Drawable);
                    foreach (var t in look.Tags) after.Add(t.Drawable);
                    foreach (uint d in before) if (!after.Contains(d)) _maskDrawables.Add(d);
                    foreach (uint d in after) if (!before.Contains(d)) _maskDrawables.Add(d);
                }
            }
            _masked = masked;
            _lastLook = look;
            return look;
        }

        // Hash of the given tags, skipping the mask positions for an outfit. Each piece
        // is hashed on its own and added, as Appearance.Signature does, so order is free.
        uint Hash(uint model, List<MetaTag> tags, bool skipMask)
        {
            uint h = 2166136261u ^ model;
            if (tags == null) return h;
            for (int i = 0; i < tags.Count; i++)
            {
                if (skipMask && _maskDrawables.Contains(tags[i].Drawable)) continue;
                var t = tags[i];
                uint p = 2166136261u;
                foreach (uint v in new[] { t.Drawable, t.Albedo, t.Normal, t.Material, t.Palette, (uint)(t.Tint0 | t.Tint1 << 8 | t.Tint2 << 16) })
                    p = (p ^ v) * 16777619u;
                h += p;
            }
            return h;
        }

        static void Say(string text)
        {
            if (TableGames.Hold(text)) Feed.Say(text);   // waits while we play at a card table
        }
    }
}
