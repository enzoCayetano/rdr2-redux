// One bodyguard in the world (the crew: src/Mod/BodyguardCrew.cs; its record and rules: src/Net/GuardRecord.cs,
// GuardRules.cs; the spec: .plans/2026-12-05-bodyguard-overhaul-spec.md). The game's own gang-member AI follows,
// shoots and takes cover; this file spawns the saved man, gives the orders, and gets out of the way when a partner
// joins. No inventory (trading is its own feature) and no bodyguard for guests: no network messages at all.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using RDR2;
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;
using Keys = System.Windows.Forms.Keys;

namespace RDR2Coop.Mod
{
    sealed class Bodyguard
    {
        public static readonly string[] Models =
        {
            // Armed male travellers: the game's own gunslingers, not a model made for this.
            "A_M_M_GriFancyTravellers_01", "A_M_M_ByNFancyTravellers_01", "A_M_M_HtlFancyTravellers_01", "A_M_M_RkrFancyTravellers_01",
        };
        public const string HorseModel = "A_C_Horse_KentuckySaddle_Black";

        const int TaskEveryMs = 500, SeatCheckMs = 1000;

        public readonly GuardRecord Record;
        public bool Dirty;                 // the crew saves on the next tick
        public bool WantsRelease;          // "Let go": the crew drops him and saves

        int _ped, _horse, _blip, _target, _slot;
        uint _sidearm, _longGun;
        bool _combatOn = true, _leaving;
        BodyguardRules.Threat _threat = BodyguardRules.Threat.Fists;   // what the enemy brings; he matches it
        bool _hasKnife, _hasSidearm, _hasLongGun;
        long _leftAt, _lastTask, _lastGuard, _lastSeat, _lastFight, _lastHealth = -1, _lastThreat;
        long _engagedUntil, _loggedFightAt = -10000, _mountingUntil, _dismountUntil, _lastMount = -1000, _lastWeapon;
        long _lastRagdoll = -1000;   // downed: the game stood him up and the ragdoll has to go back on
        long _lastAction = -1000;    // last time he was in a fight or an order: the holster clock runs from it
        long _rideInUntil, _lastRideIn = -10000, _lastRideTry = -1000;   // the ride-in window, its task clock, and the spawn retry
        bool _rideInRetry;   // the ride-in is waiting on a model; he must not pop in beside you meanwhile
        long _rideInRetryAt; // when that wait started; after 30 s the beside spawn is allowed again
        long _lastHorseTry, _horseDeadAt = -1;   // -1 = no horse died yet
        int _horseAttempt;                        // which of HorseSpot's three tries the next spawn uses
        bool _wasMounted;
        int _loggedFightTarget;
        long _now, _lastAimMs = -1, _lastBleedTick = -1;
        int _lastAim, _myTarget;
        NativePrompt _revivePrompt;
        BodyguardOrder _order = BodyguardOrder.Follow;
        readonly FightTracker _fights = new FightTracker();
        readonly HashSet<int> _killsSeen = new HashSet<int>();
        int _day, _dayMinutes;
        float _dayMeters;
        long _lastMinute = -1;
        Vector3 _lastPos;
        long _captureAt = -1;   // a fresh ped has no components yet: his look is read a second after he appears
        long _applyAt = -1;     // and the game dresses him on its own first, so the saved look goes on after that
        long _reviveAt = -1, _reviveLeftAt = -1;   // the hold in progress, and his walk-off after getting up
        long _lastVehicleTask, _vehicleSince = -1;
        int _vehicleTarget;
        bool _friendlyFire;
        bool _masked;            // his bandana is up, mirroring the player's
        bool _maskTold;          // the no-mask-piece log is once a mask, not every half second
        long _lastMask = -1000;
        bool _winter;                                   // it is freezing where the player stands
        readonly List<MetaTag> _winterKit = new List<MetaTag>();   // the player's own coat, hat and gloves
        bool _wantWinterKit;     // freeze seen while his saved look was still being captured: copy the kit after
        long _lastWinter = -1000;
        bool _confirmLetGo;
        HoldFire _hold = new HoldFire();

        public Bodyguard(GuardRecord rec) { Record = rec; }

        public string Name => Record.Name;
        public bool Spawned => Peds.Exists(_ped);
        public bool KilledByPlayer { get; private set; }   // read on the Died tick, before the ped is gone
        public int Handle => _ped;
        public int KilledByHandle { get; private set; }   // enRage's name for the killer comes from this

        public string StateText =>
            Spawned ? "riding with you" : Record.State == GuardState.OffDuty ? "off duty"
            : Record.State == GuardState.LaidUp ? "laid up" : Record.State == GuardState.Downed ? "down" : "away";

        /// <summary>One line for the menu: what he has done with you.</summary>
        public string RecordLine =>
            $"rode {Record.DaysRidden} day{(Record.DaysRidden == 1 ? "" : "s")}, survived {Record.FightsSurvived} fight{(Record.FightsSurvived == 1 ? "" : "s")}, {Record.Kills} kill{(Record.Kills == 1 ? "" : "s")}"
            + (Record.NemesesKilled > 0 ? $", {Record.NemesesKilled} nemesis killed" : "")
            + (Record.AmbushesBeaten > 0 ? $", {Record.AmbushesBeaten} ambush{(Record.AmbushesBeaten == 1 ? "" : "es")} beaten" : "");

        /// <summary>The line under his name on enRage's card.</summary>
        public string TitleLine =>
            $"rode {Record.DaysRidden} day{(Record.DaysRidden == 1 ? "" : "s")} - {Record.Kills} kill{(Record.Kills == 1 ? "" : "s")}";

        /// <summary>His page is asked for once a session; the backstory itself is kept for good.</summary>
        public bool AskedPage;

        public static bool AloneNow(ServerLink link) =>
            BodyguardRules.Alone(link != null, link != null && link.State == LinkState.Connected, link != null && link.IAmHost, link != null ? link.Roster.Count : 0);

        /// <summary>Spawns him near the player with his saved look and kit; false while the model streams. In open
        /// country he rides in from down the road instead of appearing at your elbow (asked for, 5 Dec).</summary>
        public bool TrySpawn(bool gateOpen, int slot, long now)
        {
            if (!gateOpen || PLAYER.PLAYER_PED_ID() == 0 || Record.State != GuardState.Active) return false;
            int myPed = PLAYER.PLAYER_PED_ID();

            if (CanRideIn(now))
            {
                int horse;
                bool retry;
                int riding = SpawnRiding(myPed, now, out horse, out retry);
                if (riding != 0)
                {
                    Adopt(riding, slot, now);
                    _horse = horse;
                    DressHorse(horse);
                    PED.SET_PED_ONTO_MOUNT(riding, horse, -1, true);
                    _rideInUntil = now + 60000;
                    _lastRideIn = -10000;
                    CoopScript.Say($"{Name} is riding in.");
                    CoopScript.Log($"bodyguard: riding in {riding} '{Name}' from {Peds.Position(riding).DistanceTo(Peds.Position(myPed)):0} m");
                    return true;
                }
                if (retry) { if (!_rideInRetry) { _rideInRetry = true; _rideInRetryAt = now; } return false; }   // the models are still streaming: never pop in at his elbow now
                _rideInRetry = false;                               // no road there: he appears beside you, as before
            }
            // A model that never streams must not lock him out for good: after 30 s the beside spawn is allowed.
            if (_rideInRetry && now - _rideInRetryAt > 30000) _rideInRetry = false;
            if (_rideInRetry) return false;   // waiting on the ride-in models; the next second tries again

            Vector3 at = ENTITY.GET_OFFSET_FROM_ENTITY_IN_WORLD_COORDS(myPed, slot * 1.5f, -3f, 0f);
            int ped = Peds.TrySpawn(Record.Model, at, ENTITY.GET_ENTITY_HEADING(myPed));
            if (ped == 0) return false;

            Adopt(ped, slot, now);
            TryHorse(now);
            CoopScript.Log($"bodyguard: spawned {ped} '{Name}' ({Record.Model:X8})");
            return true;
        }

        void Adopt(int ped, int slot, long now)
        {
            _ped = ped; _slot = slot; _leaving = false;
            _rideInRetry = false;
            _friendlyFire = false;   // a fresh ped starts outside the PvP group: TickFriendlyFire puts it back on
            _horseAttempt = 0;
            _masked = false; _maskTold = false; _lastMask = -1000;
            _rideInUntil = 0; _lastRideIn = -10000;
            _horseDeadAt = -1;
            _captureAt = _applyAt = _reviveAt = _reviveLeftAt = -1;
            _winterKit.Clear(); _wantWinterKit = false;
            if (Record.Look.Tags == null || Record.Look.Tags.Count == 0)
            {
                // The meta outfit hash comes back 0 for these travellers, and a ped spawned this frame has no
                // components to read yet, so his whole look is captured a second later (Tick).
                _captureAt = now + 1000;
                _wantWinterKit = _winter;   // freezing on arrival: his frost kit follows once his own look is saved
            }
            else { Dress(); _applyAt = now + 1000; }   // again after the game has dressed him
            SetUp();
            _blip = MAP.BLIP_ADD_FOR_ENTITY(MISC.GET_HASH_KEY("BLIP_STYLE_FRIENDLY"), ped);
            if (_blip != 0) { MAP._SET_BLIP_NAME(_blip, $"{Name} (bodyguard)"); Blips.Note(_blip); }
            _lastTask = _lastGuard = _lastSeat = _lastFight = 0; _lastHealth = -1; _combatOn = true;
            Dirty = true;
        }

        // A ride-in needs open country, a player on foot and a road behind him; indoors or in a mission he still
        // appears next to you as before.
        bool CanRideIn(long now) =>
            !MissionProbe.StoryMission && Peds.VehicleOf(PLAYER.PLAYER_PED_ID()) == 0
            && INTERIOR.GET_INTERIOR_FROM_ENTITY(PLAYER.PLAYER_PED_ID()) == 0
            && now - _lastRideTry > 1000;

        // Finds the nearest road 120 m behind the player and spawns man and horse there, facing you. 0 when there is
        // no road there (retry false: he appears beside you) or the models are still streaming (retry true).
        unsafe int SpawnRiding(int myPed, long now, out int horse, out bool retry)
        {
            horse = 0;
            retry = false;
            _lastRideTry = now;
            double r = ENTITY.GET_ENTITY_HEADING(myPed) * Math.PI / 180.0;
            Vector3 behind = Peds.Position(myPed) + new Vector3((float)Math.Sin(r) * 120f, (float)-Math.Cos(r) * 120f, 0f);
            float* node = stackalloc float[6];   // the game writes a script vector: x, y and z in 8-byte slots
            if (!PATHFIND.GET_CLOSEST_VEHICLE_NODE(behind, (Vector3*)node, 1, 3f, 0f)) return 0;
            var at = new Vector3(node[0], node[2], node[4]);
            if (at.DistanceTo(behind) > 80f || at.DistanceTo(Peds.Position(myPed)) < 40f) return 0;
            float z = 0f;
            if (MISC.GET_GROUND_Z_FOR_3D_COORD(at.X, at.Y, at.Z + 50f, &z, false)) at.Z = z;
            int h = Peds.TrySpawn(Record.Horse, at, ENTITY.GET_ENTITY_HEADING(myPed));
            if (h == 0) { retry = true; return 0; }
            int ped = Peds.TrySpawn(Record.Model, at, ENTITY.GET_ENTITY_HEADING(myPed));
            if (ped == 0) { Peds.Delete(h); retry = true; return 0; }
            horse = h;
            return ped;
        }

        void DespawnPed()
        {
            _revivePrompt?.Hide();
            if (Peds.Exists(_ped)) Peds.Delete(_ped);
            DeleteHorse();
            Blips.Remove(ref _blip);
            _ped = 0; _leaving = false; _target = 0; _myTarget = 0; _wasMounted = false;
            _rideInRetry = false; _friendlyFire = false;
            _masked = false; _maskTold = false; _lastMask = -1000; _rideInUntil = 0;
            _mountingUntil = _dismountUntil = 0; _order = BodyguardOrder.Follow;
            _lastMinute = -1;   // the gap while he was away is not time rode with you
            _captureAt = _applyAt = _reviveAt = _reviveLeftAt = -1;
            _winterKit.Clear(); _wantWinterKit = false;
        }

        /// <summary>Dead: the body stays with the game, but his blip and horse are ours to clean up.</summary>
        public void DespawnAfterDeath()
        {
            _revivePrompt?.Hide();
            // A man the mod counted dead while the game still has him alive is put down on the spot, never
            // deleted: the body stays where he fell.
            if (!ENTITY.IS_ENTITY_DEAD(_ped) && !PED.IS_PED_DEAD_OR_DYING(_ped, true)) ENTITY.SET_ENTITY_HEALTH(_ped, 0, 0);
            DeleteHorse();
            Blips.Remove(ref _blip);
            _ped = 0;
            _lastMinute = -1;
        }

        public void Despawn() => DespawnPed();

        /// <summary>Called every tick while a partner is in the game: he walks off and is gone; the record stays
        /// Active, so he rides back once the player is alone again.</summary>
        public void StepAside(long now)
        {
            if (!Spawned) { _leaving = false; return; }
            if (!_leaving)
            {
                _leaving = true; _leftAt = now;
                PED.REMOVE_PED_FROM_GROUP(_ped);
                TASK.CLEAR_PED_TASKS_IMMEDIATELY(_ped, true, true);
                TASK.TASK_WANDER_STANDARD(_ped, 0f, 0);
                Blips.Remove(ref _blip);
                DeleteHorse();
                CoopScript.Say($"{Name} heads off.");
                CoopScript.Log("bodyguard: stepping aside while a partner is here");
                return;
            }
            if (now - _leftAt > BodyguardRules.WalkAwayMs) DespawnPed();
        }

        public GuardTick Tick(bool gateOpen, bool bleedPaused, long now)
        {
            _now = now;
            if (!Spawned) return GuardTick.None;
            if (Record.State == GuardState.Downed)
            {
                // A load or a cutscene keeps him down but freezes the clock here: the gap is never counted.
                if (!gateOpen || PLAYER.PLAYER_PED_ID() == 0) { _lastBleedTick = now; return GuardTick.None; }
                return TickDowned(bleedPaused, now);
            }
            if (!gateOpen) return GuardTick.None;
            if (PLAYER.PLAYER_PED_ID() == 0) return GuardTick.None;
            _leaving = false;
            if (ENTITY.IS_ENTITY_DEAD(_ped)) return DieNow();
            if (PED.IS_PED_DEAD_OR_DYING(_ped, true))
            {
                // The game calls a lethal hit "dying" a moment before it kills him. Unless it was a headshot,
                // that is the moment to put him down instead, so the player gets the revive chance.
                if (HitHead(_ped)) return DieNow();
                PED.REVIVE_INJURED_PED(_ped);
                EnterDowned(now);
                return GuardTick.WentDown;
            }
            if (Record.State == GuardState.Active)
            {
                var next = GuardRules.Hurt(Record.State, ENTITY.GET_ENTITY_HEALTH(_ped), false);
                if (next == GuardState.Downed) { EnterDowned(now); return GuardTick.WentDown; }
                if (next == GuardState.Dead) return DieNow();
            }

            int aimed = AimedAt();
            if (aimed != 0) { _lastAim = aimed; _lastAimMs = now; }
            if (_applyAt >= 0 && now >= _applyAt) { Dress(); _applyAt = -1; }
            if (_captureAt >= 0 && now >= _captureAt && !_masked)
            {
                var look = Looks.Capture(_ped);
                if (look.Tags != null && look.Tags.Count > 0) { Record.Look = look; Dirty = true; _captureAt = -1; }
                else _captureAt = now + 1000;   // not streamed in yet: ask again in a second
            }
            TickWinter(now);
            TickVehicle(now);
            TickFriendlyFire();
            TickMask(now);
            if (_rideInUntil > 0) { TickRideIn(now); return GuardTick.None; }   // the ride in owns him until he arrives
            if (Peds.Exists(_horse) && ENTITY.IS_ENTITY_DEAD(_horse)) { DeleteHorse(); _horseDeadAt = now; }   // a dead horse is no horse
            if (!Peds.Exists(_horse) && (_horseDeadAt < 0 || now - _horseDeadAt > 30000)) TryHorse(now);
            TickRide(PLAYER.PLAYER_PED_ID(), now);
            TickSeats(now);
            TickMission(now);
            TickOrder(now);
            return GuardTick.None;
        }

        bool IsDead() => ENTITY.IS_ENTITY_DEAD(_ped);

        static unsafe bool HitHead(int ped)
        {
            int bone = 0;
            return PED.GET_PED_LAST_DAMAGE_BONE(ped, &bone) && bone == Hit.HeadBone;
        }

        GuardTick DieNow()
        {
            KilledByHandle = PED.GET_PED_SOURCE_OF_DEATH(_ped);
            KilledByPlayer = KilledByHandle == PLAYER.PLAYER_PED_ID();
            return GuardTick.Died;
        }

        // A hit to 40 or below: he goes down instead of dying, and the player has a minute to reach him.
        void EnterDowned(long now)
        {
            Record.State = GuardState.Downed;
            Record.BledMs = 0;
            Dirty = true;
            ENTITY.SET_ENTITY_HEALTH(_ped, GuardRules.DownedHealth, 0);
            PED.REMOVE_PED_FROM_GROUP(_ped);
            TASK.CLEAR_PED_TASKS_IMMEDIATELY(_ped, true, true);
            PED.SET_PED_TO_RAGDOLL(_ped, GuardRules.BleedOutMs, GuardRules.BleedOutMs, 0, false, false, null);
            // The game's own injured-on-ground behaviour is what stood him up and made him crawl (5-6 Dec);
            // our ragdoll loop owns that now.
            PED.DISABLE_PED_INJURED_ON_GROUND_BEHAVIOUR(_ped);
            if (_blip != 0) MAP._SET_BLIP_NAME(_blip, $"{Name} (down, revive him)");
            _lastBleedTick = now;
            _lastRagdoll = now;
            CoopScript.Say($"{Name} is down! Get to him and revive him.");
            CoopScript.Log("bodyguard: down: " + Name);
        }

        GuardTick TickDowned(bool paused, long now)
        {
            if (IsDead() || ENTITY.GET_ENTITY_HEALTH(_ped) < GuardRules.DownedHealth) return DieNow();

            // Kept limp the way DownState keeps the player down: the game stood him up a few seconds in
            // (5 Dec), because a 40-health man is "injured" to it and the ragdoll aborts. While limp the
            // timer is reset each tick instead of knocking him over again every second.
            if (PED.IS_PED_RAGDOLL(_ped)) PED.RESET_PED_RAGDOLL_TIMER(_ped);
            else if (now - _lastRagdoll > 500)
            {
                _lastRagdoll = now;
                PED.SET_PED_TO_RAGDOLL(_ped, 4000, 4000, 0, false, false, null);
            }

            if (_reviveAt >= 0)
            {
                if (Peds.Position(_ped).DistanceTo(Peds.Position(PLAYER.PLAYER_PED_ID())) > 2.5f)
                {
                    _reviveAt = -1;
                    CoopScript.Say($"Reviving {Name} was interrupted.");
                }
                else if (now >= _reviveAt) { Revive(); return GuardTick.None; }
                else
                {
                    float done = 1f - Math.Max(0, _reviveAt - now) / (float)SupportRules.ReviveMs;
                    Ui.Box(531, 620, 218 * Math.Min(1f, done), 3, Color.Wheat);
                }
            }

            if (!paused && _lastBleedTick >= 0)
            {
                int before = Record.BledMs;
                Record.BledMs = GuardRules.BleedAdvance(Record.BledMs, now - _lastBleedTick, paused);
                if (before / 1000 != Record.BledMs / 1000) Dirty = true;   // one save a second, not one a frame
            }
            _lastBleedTick = now;
            if (GuardRules.BledOut(Record.BledMs)) return DieNow();

            float near = Peds.Position(_ped).DistanceTo(Peds.Position(PLAYER.PLAYER_PED_ID()));
            if (near <= 2f && PadInput.InUse && !NativePrompt.Broken)
            {
                if (_revivePrompt == null) _revivePrompt = new NativePrompt((uint)eInputType.FrontendAccept, SupportRules.ReviveMs);
                PadInput.Quiet(eInputType.Sprint);
                PadInput.Quiet(eInputType.Jump);
                PadInput.Quiet(eInputType.Enter);
                if (_revivePrompt.Show($"Revive {Name}")) Revive();
            }
            else _revivePrompt?.Hide();
            return GuardTick.None;
        }

        /// <summary>Revived with his heart going: the first down puts him straight back in the fight; a second
        /// within a game day sends him off to recover, as before.</summary>
        public void Revive()
        {
            long now = BodyguardCrew.NowGameMinutes();
            Record.BledMs = 0;
            Record.Revives++;
            Dirty = true;
            _reviveAt = -1;
            if (GuardRules.Revive(Record.FirstDownAt, now) == ReviveFate.BackUp)
            {
                Record.FirstDownAt = now;
                Record.State = GuardState.Active;
                // Getting up, not just a health change: the game still has him fatally injured otherwise, and the
                // next tick put him back down (reported 6 Dec). Only a truly injured body is resurrected, since
                // RESURRECT_PED on a healthy one can drop it through the map.
                if (ENTITY.IS_ENTITY_DEAD(_ped) || PED.IS_PED_DEAD_OR_DYING(_ped, true) || PED.IS_PED_FATALLY_INJURED(_ped))
                    PED.RESURRECT_PED(_ped);
                PED.DISABLE_PED_INJURED_ON_GROUND_BEHAVIOUR(_ped);
                // Getting up can leave his hands empty: give the kit the current level asks for back.
                ClearKit();
                SyncKit();
                ENTITY.SET_ENTITY_HEALTH(_ped, GuardRules.MaxHealth / 2, 0);
                TASK.CLEAR_PED_TASKS_IMMEDIATELY(_ped, true, true);
                // With friend fire on he stays out of the group, or the player's fists could not reach him again.
                if (_friendlyFire) PED.REMOVE_PED_FROM_GROUP(_ped);
                else PED.SET_PED_AS_GROUP_MEMBER(_ped, PLAYER.GET_PLAYER_GROUP(PLAYER.PLAYER_ID()));
                if (_blip != 0) MAP._SET_BLIP_NAME(_blip, $"{Name} (bodyguard)");
                _combatOn = true;
                CoopScript.Say($"{Name} gets back on his feet. A second time down today and he's out till tomorrow.");
                CoopScript.Log("bodyguard: back on his feet: " + Name);
                return;
            }

            Record.FirstDownAt = 0;
            Record.State = GuardState.LaidUp;
            Record.LaidUpUntil = GuardRules.LaidUpUntil(now);
            TASK.CLEAR_PED_TASKS_IMMEDIATELY(_ped, true, true);
            PED.REMOVE_PED_FROM_GROUP(_ped);
            TASK.TASK_WANDER_STANDARD(_ped, 0f, 0);
            Blips.Remove(ref _blip);
            DeleteHorse();
            _reviveLeftAt = _now + 5000;   // he walks off, then the crew lets him go
            CoopScript.Say($"{Name} gets up, hurt, and heads off to recover.");
            CoopScript.Log("bodyguard: revived: " + Name);
        }

        /// <summary>The keyboard revive is a hold too: pressing the key starts it, moving away stops it.</summary>
        public void BeginRevive()
        {
            if (Record.State != GuardState.Downed || _reviveAt >= 0) return;
            _reviveAt = _now + SupportRules.ReviveMs;
            CoopScript.Log("bodyguard: reviving: " + Name);
        }

        /// <summary>A revived man walks off before the crew despawns him.</summary>
        public bool ShouldDespawn(long now) => _reviveLeftAt >= 0 && now >= _reviveLeftAt;

        /// <summary>A man down when his ped is gone (a cull, a load) counts as revived, never as dead.</summary>
        public void LostWhenDowned()
        {
            Record.State = GuardState.LaidUp;
            Record.LaidUpUntil = GuardRules.LaidUpUntil(BodyguardCrew.NowGameMinutes());
            Record.BledMs = 0;
            Record.FirstDownAt = 0;
            Dirty = true;
        }

        public bool NearPlayer(float meters) =>
            Spawned && Peds.Position(_ped).DistanceTo(Peds.Position(PLAYER.PLAYER_PED_ID())) <= meters;

        /// <summary>A fight for him: anyone fighting near the player; survived once it has been quiet and he is up.</summary>
        public void TrackFight(bool anyoneFighting, long now)
        {
            if (!Spawned) return;
            if (_fights.Update(anyoneFighting, Record.State == GuardState.Downed, now))
            {
                Record.FightsSurvived++;
                Dirty = true;
            }
        }

        /// <summary>Days he rode with you: out for 8 game hours and 500 m that day (GuardRules.CountsAsDay).</summary>
        public void TrackDay(long minute, Vector3 playerPos)
        {
            if (minute <= 0) return;
            int today = (int)(minute / GuardRules.LaidUpMinutes);
            if (_lastMinute < 0) { _lastMinute = minute; _day = today; _lastPos = playerPos; return; }
            if (today != _day)
            {
                if (GuardRules.CountsAsDay(_dayMinutes, _dayMeters))
                {
                    Record.DaysRidden++;
                    Record.LastRiddenDay = _day;
                    Dirty = true;
                }
                _dayMinutes = 0; _dayMeters = 0; _day = today;
            }
            _dayMinutes = Math.Min(GuardRules.LaidUpMinutes, _dayMinutes + (int)Math.Max(0, minute - _lastMinute));
            float moved = playerPos.DistanceTo(_lastPos);
            if (moved > 0 && moved < 100f) _dayMeters += moved;   // a fast travel or a teleport is not riding
            _lastPos = playerPos;
            _lastMinute = minute;
        }

        /// <summary>A man he killed, by the game's own source of death. Only his record: the player's scoreboard is the player's.</summary>
        public void CountKill(int ped, int source)
        {
            if (!Spawned || source != _ped) return;
            if (_killsSeen.Count > 200) _killsSeen.Clear();   // shortcut: handles come back around after the peds go
            if (_killsSeen.Add(ped)) { Record.Kills++; Dirty = true; }
        }

        public void Command(BodyguardOrder order) { if (Spawned && Record.State == GuardState.Active) Order(order); }
        public void AttackNow() { if (Spawned && Record.State == GuardState.Active) Attack(); }
        public void SendOffDuty()
        {
            if (Record.State != GuardState.Active) return;   // never from the ground: a downed man is laid up or dead
            Record.State = GuardState.OffDuty;
            Dirty = true;
            DespawnPed();
            CoopScript.Say($"{Name} heads off for a while.");
        }

        /// <summary>Laid-up men come back to the roster when their game day is up.</summary>
        public void Recover(long minute)
        {
            if (Record.State != GuardState.LaidUp) return;
            if (GuardRules.Recover(Record.State, Record.LaidUpUntil, minute) != GuardState.OffDuty) return;
            Record.State = GuardState.OffDuty;
            Record.FirstDownAt = 0;
            CoopScript.Say($"{Name} is fit to ride again.");
            CoopScript.Log("bodyguard: laid-up time over: " + Name);
            Dirty = true;
        }

        void SetUp()
        {
            int group = PLAYER.GET_PLAYER_GROUP(PLAYER.PLAYER_ID());
            PED.SET_PED_RELATIONSHIP_GROUP_HASH(_ped, MISC.GET_HASH_KEY("PLAYER"));
            PED.SET_PED_AS_GROUP_MEMBER(_ped, group);
            PED.SET_PED_CAN_BE_KNOCKED_OFF_VEHICLE(_ped, 1);
            PED.SET_PED_CONFIG_FLAG(_ped, 53, true);   // PCF_DontEnterVehiclesInPlayersGroup: no wagon, boat or train seat
            PED.SET_PED_ACCURACY(_ped, 35);
            PED.SET_PED_COMBAT_ATTRIBUTES(_ped, 5, true);   // CA_CAN_FIGHT_ARMED_PEDS_WHEN_NOT_ARMED
            PED.SET_PED_COMBAT_ATTRIBUTES(_ped, 46, true);  // CA_ALWAYS_FIGHT
            PED.SET_PED_KEEP_TASK(_ped, true);
            ENTITY.SET_ENTITY_MAX_HEALTH(_ped, GuardRules.MaxHealth);
            ENTITY.SET_ENTITY_HEALTH(_ped, GuardRules.MaxHealth, 0);
            WEAPON.SET_PED_DROPS_WEAPONS_WHEN_DEAD(_ped, false);
            // The kit follows [Gameplay] BodyguardWeapons: All keeps the long gun in his hands (he was reaching for
            // the revolver too often, the author, 4 Dec), Sidearm drops the long gun, Fists drops both.
            _sidearm = Record.Sidearm;
            _longGun = Record.LongGun;
            _threat = BodyguardRules.Threat.Fists;
            ClearKit();   // the spawn model may carry a gun of its own: a fist fight starts with none
            SyncKit();
            WEAPON.SET_CURRENT_PED_WEAPON(_ped, MISC.GET_HASH_KEY("WEAPON_UNARMED"), true, 0, false, false);
        }

        // He carries only what the threat allows (BodyguardRules.KitFor): a gun in his inventory is one the game's
        // own combat AI could draw in the middle of a fist fight, so the kit is the only lever that holds.
        void SyncKit()
        {
            var (knife, sidearm, longGun) = BodyguardRules.KitFor(Sync.BodyguardWeapons, _threat);
            ToggleWeapon(MISC.GET_HASH_KEY(BodyguardRules.Knife), ref _hasKnife, knife);
            ToggleWeapon(_sidearm, ref _hasSidearm, sidearm);
            ToggleWeapon(_longGun, ref _hasLongGun, longGun);
        }

        void ToggleWeapon(uint weapon, ref bool has, bool want)
        {
            if (weapon == 0 || want == has) return;
            has = want;
            if (want) Give(_ped, weapon);
            else WEAPON.REMOVE_WEAPON_FROM_PED(_ped, weapon, true, 0);
        }

        void ClearKit()
        {
            RemoveWeapon(MISC.GET_HASH_KEY(BodyguardRules.Knife));
            RemoveWeapon(_sidearm);
            RemoveWeapon(_longGun);
            _hasKnife = _hasSidearm = _hasLongGun = false;
        }

        void RemoveWeapon(uint weapon)
        {
            if (weapon != 0) WEAPON.REMOVE_WEAPON_FROM_PED(_ped, weapon, true, 0);
        }

        // The weapon in his hands follows BodyguardRules.WantedWeapon: fists against fists and holstered when nothing
        // is happening, the knife against a blade, the long gun on foot or the sidearm in the saddle against a gun.
        // Checked every couple of seconds so a deliberate switch is not fought every frame.
        void KeepWeapon(long now)
        {
            if (now - _lastWeapon < 2000) return;
            SyncKit();   // the setting may have changed under him: no-op when the kit already matches
            bool fighting = PED.IS_PED_IN_COMBAT(_ped, 0) || PED.IS_PED_SHOOTING(_ped) || _order == BodyguardOrder.Attack
                || now < _engagedUntil;
            if (fighting) _lastAction = now;
            var want = BodyguardRules.WantedWeapon(Sync.BodyguardWeapons, _threat, fighting, PED.IS_PED_ON_MOUNT(_ped), now - _lastAction);
            uint weapon = want == BodyguardRules.HeldWeapon.Sidearm ? _sidearm
                : want == BodyguardRules.HeldWeapon.LongGun ? _longGun
                : want == BodyguardRules.HeldWeapon.Knife ? MISC.GET_HASH_KEY(BodyguardRules.Knife)
                : MISC.GET_HASH_KEY("WEAPON_UNARMED");
            if (weapon == 0 || Peds.CurrentWeapon(_ped) == weapon) return;
            _lastWeapon = now;
            WEAPON.SET_CURRENT_PED_WEAPON(_ped, weapon, true, 0, false, false);
        }

        static void Give(int ped, uint weapon)
        {
            WEAPON.GIVE_WEAPON_TO_PED(ped, weapon, 100, true, false, 0, false, 0.5f, 1f, 0, true, 0f, false);
            WEAPON.SET_PED_INFINITE_AMMO(ped, true, weapon);
        }

        // His horse is brought from behind him, not out of his back pocket: a spawn 3 m away could land on the
        // player while he walked (reported 5 Dec). A spot with no ground (water, a roof) moves on to the next try.
        unsafe void TryHorse(long now)
        {
            if (now - _lastHorseTry < 500) return;
            _lastHorseTry = now;
            int myPed = PLAYER.PLAYER_PED_ID();
            var (ox, oy) = GuardRules.HorseSpot(_slot, _horseAttempt);
            Vector3 at = ENTITY.GET_OFFSET_FROM_ENTITY_IN_WORLD_COORDS(Behind(myPed), ox, oy, 0f);
            float z = 0f;
            if (!MISC.GET_GROUND_Z_FOR_3D_COORD(at.X, at.Y, at.Z + 50f, &z, false))
            {
                _horseAttempt = (_horseAttempt + 1) % 3;   // no ground there: try the mirror side, then straight behind
                return;
            }
            at.Z = z;
            if (Peds.Position(myPed).DistanceTo(at) < GuardRules.HorseMinAway) { _horseAttempt = (_horseAttempt + 1) % 3; return; }
            int horse = Peds.TrySpawn(Record.Horse, at, ENTITY.GET_ENTITY_HEADING(myPed));
            if (horse == 0) return;   // the model is still streaming: the same spot next time
            _horseAttempt = 0;
            _horse = horse;
            DressHorse(horse);
            CoopScript.Log($"bodyguard: horse {horse}: tack applied");
        }

        // The ground under a spot, for a horse the game could otherwise drop into water or onto a roof.
        static unsafe Vector3 OnGround(Vector3 at)
        {
            float z = 0f;
            return MISC.GET_GROUND_Z_FOR_3D_COORD(at.X, at.Y, at.Z + 50f, &z, false) ? new Vector3(at.X, at.Y, z) : at;
        }

        // Tack is a shop item, not an outfit: dress the horse directly. The player's saddle pointers stay untouched.
        // Hashes are single-player items from rdr3_discoveries clothes/cloth_hash_names.lua (saddle, blanket,
        // stirrups, saddlebag, bedroll).
        void DressHorse(int horse)
        {
            uint[] tack = { 0x20359E53, 0x508B80B9, 0x67AF7302, 0xF0C30271, 0x12F0DF9F };
            foreach (uint item in tack) PED._APPLY_SHOP_ITEM_TO_PED(horse, item, true, false, false);
            PED._UPDATE_PED_VARIATION(horse, true, true, true, true, true);
        }

        void DeleteHorse()
        {
            if (Peds.Exists(_horse)) Peds.Delete(_horse);
            _horse = 0;
        }

        // Masks mirror the player's (asked for, 5 Dec): bandana up when his is up, his own saved look back when it
        // comes down. The mask is never captured into Record.Look, so hiring him while masked cannot save it.
        // Wears his own clothes, with the player's coat, hat and gloves over them in freezing weather (asked
        // for: winter clothes and the same face). The saved look keeps only the man himself, never the winter kit.
        void Dress()
        {
            if (_ped == 0) return;
            var tags = new List<MetaTag>((Record.Look.Tags) ?? new List<MetaTag>());
            // Winter pieces go last: a piece of the same category replaces what he had on under it.
            if (_winter) tags.AddRange(_winterKit);
            Looks.Apply(_ped, new Appearance { Tags = tags });
        }

        // Freezing where the player stands, not where he stands: the whole crew dresses together. Checked every few
        // seconds; a new coat the player puts on in the cold is taken once his own is on.
        void TickWinter(long now)
        {
            if (now - _lastWinter < 5000) return;
            _lastWinter = now;
            int myPed = PLAYER.PLAYER_PED_ID();
            if (myPed == 0) return;
            var at = Peds.Position(myPed);
            float celsius = MISC._GET_TEMPERATURE_AT_COORDS(at.X, at.Y, at.Z);
            bool want = BodyguardRules.WantsWinter(_winter, celsius);
            if (!want) { if (_winter) { _winter = false; Dress(); CoopScript.Log("bodyguard: winter clothes off"); } return; }

            if (_captureAt >= 0) { _wantWinterKit = true; return; }   // his own look is saved in a second; the kit after it
            var fresh = Looks.WinterPieces(myPed);
            if (!fresh.Any()) { _wantWinterKit = false; return; }       // nothing warm on the player to copy (yet)
            bool haveLook = Record.Look.Tags != null && Record.Look.Tags.Count > 0;
            if (!haveLook) { _wantWinterKit = true; return; }           // never dress the kit over a man not captured yet

            _winterKit.Clear(); _winterKit.AddRange(fresh);             // cold this long: the player's coat is taken again if it changed
            _wantWinterKit = false;
            if (!_winter) { _winter = true; CoopScript.Log($"bodyguard: winter clothes on: {fresh.Count} piece(s) from {myPed}"); }
            Dress();
            if (_masked) ApplyMask();
        }

        void TickMask(long now)
        {
            if (now - _lastMask < 500) return;
            _lastMask = now;
            if (PLAYER.PLAYER_PED_ID() == 0) return;
            bool mine = Disguise.Masked(PLAYER.PLAYER_PED_ID());
            if (mine == _masked) return;
            if (mine)
            {
                if (!ApplyMask()) return;   // nothing on the player looks like a mask yet: try again next half second
                _masked = true;
                CoopScript.Log("bodyguard: bandana up with yours");
                return;
            }
            _masked = false;
            _maskTold = false;
            if (Record.Look.Tags != null && Record.Look.Tags.Count > 0) Dress();
            else RemoveMask();
            CoopScript.Log("bodyguard: bandana down");
        }

        // Copies only the player's mask pieces onto him, leaving his own clothes alone.
        bool ApplyMask()
        {
            var look = Looks.Capture(PLAYER.PLAYER_PED_ID());
            if (look.Tags == null) return false;
            bool any = false;
            foreach (var t in look.Tags)
            {
                if (!RDR2Coop.Net.Disguise.IsMaskComponent(t.Drawable)) continue;
                PED._SET_META_PED_TAG(_ped, t.Drawable, t.Albedo, t.Normal, t.Material, t.Palette, t.Tint0, t.Tint1, t.Tint2);
                any = true;
            }
            if (!any) { if (!_maskTold) { _maskTold = true; CoopScript.Log("bodyguard: no mask piece found on the player to copy"); } return false; }
            PED._UPDATE_PED_VARIATION(_ped, false, true, true, true, false);
            return true;
        }

        void RemoveMask()
        {
            foreach (uint c in RDR2Coop.Net.Disguise.MaskComponents) PED.REMOVE_TAG_FROM_META_PED(_ped, c, 0);
            PED._UPDATE_PED_VARIATION(_ped, false, true, true, true, false);
        }

        /// <summary>[Gameplay] FriendlyFire also lets the player's shots reach his own man; off, they pass through
        /// him as before. The enmity is what makes the game apply player damage at all (as partner puppets use).</summary>
        void TickFriendlyFire()
        {
            bool on = Sync.FriendlyFire;
            if (on == _friendlyFire) return;
            _friendlyFire = on;
            PED.SET_PED_RELATIONSHIP_GROUP_HASH(_ped, on ? PvpGroup() : MISC.GET_HASH_KEY("PLAYER"));
            PED.SET_PED_CAN_BE_TARGETTED(_ped, on);
            PED.SET_PED_CONFIG_FLAG(_ped, 233, on);   // PCF_PedIsEnemyToPlayer
            // Fists on a companion are the game's call, not the relationship group's: without these two it
            // lets the man block every punch while guns still hurt him (reported 5 Dec).
            PED.SET_PED_CONFIG_FLAG(_ped, 569, on);   // PCF_CanBeAttackedByFriendlyPed
            PED.SET_PED_CONFIG_FLAG(_ped, 187, on);   // PCF_ForceMeleeDamage
            // The player cannot fire on his own group members at all, whatever their relationship group.
            if (on) PED.REMOVE_PED_FROM_GROUP(_ped);
            else PED.SET_PED_AS_GROUP_MEMBER(_ped, PLAYER.GET_PLAYER_GROUP(PLAYER.PLAYER_ID()));
            // The enmity is only for the player's bullets: he must not start a fight with his own employer.
            PED.SET_PED_COMBAT_ATTRIBUTES(_ped, 46, !on);   // CA_ALWAYS_FIGHT
            PED.SET_PED_COMBAT_ATTRIBUTES(_ped, 5, !on);    // CA_CAN_FIGHT_ARMED_PEDS_WHEN_NOT_ARMED
            CoopScript.Log(on ? "bodyguard: friendly fire on, fists land as well as lead" : "bodyguard: friendly fire off, shots pass through");
        }

        static uint _pvpGroup;

        // The same temporary group partner puppets use: red reticle and real player damage (src/Mod/Puppet.cs).
        static unsafe uint PvpGroup()
        {
            if (_pvpGroup != 0) return _pvpGroup;
            uint g = 0;
            PED.ADD_RELATIONSHIP_GROUP("COOP_PVP", &g);
            uint player = MISC.GET_HASH_KEY("PLAYER");
            PED.SET_RELATIONSHIP_BETWEEN_GROUPS(6, g, player);
            PED.SET_RELATIONSHIP_BETWEEN_GROUPS(6, player, g);
            return _pvpGroup = g;
        }

        /// <summary>Rides with the player in a wagon or carriage (outside story missions, where a seat can be
        /// scripted): walks to a free passenger seat, never the driver's, and gets out when the player does.</summary>
        void TickVehicle(long now)
        {
            int myVehicle = Peds.VehicleOf(PLAYER.PLAYER_PED_ID());
            int his = Peds.VehicleOf(_ped);
            bool mission = MissionProbe.StoryMission;
            PED.SET_PED_CONFIG_FLAG(_ped, 53, mission);   // PCF_DontEnterVehiclesInPlayersGroup: missions only

            if (mission || myVehicle == 0)
            {
                _vehicleTarget = 0;
                _vehicleSince = -1;
                if (his != 0 && now - _lastVehicleTask > 1500)
                {
                    _lastVehicleTask = now;
                    TASK.TASK_LEAVE_VEHICLE(_ped, his, 0, 0);
                }
                return;
            }
            if (his == myVehicle) { _vehicleTarget = 0; _vehicleSince = -1; return; }
            if (PED.IS_PED_GETTING_INTO_A_VEHICLE(_ped)) return;

            if (_vehicleTarget != myVehicle) { _vehicleTarget = myVehicle; _vehicleSince = now; _lastVehicleTask = 0; }
            int seat = FreeSeat(myVehicle);
            if (seat == int.MinValue) { _vehicleTarget = 0; return; }   // a one-seat wagon: nowhere for him
            if (now - _vehicleSince > 6000) { Peds.SitIn(_ped, myVehicle, seat); _vehicleSince = now; return; }
            if (now - _lastVehicleTask < 2000) return;
            _lastVehicleTask = now;
            TASK.TASK_ENTER_VEHICLE(_ped, myVehicle, -1, seat, 2f, 0, 0);
        }

        static int FreeSeat(int vehicle)
        {
            int max = VEHICLE.GET_VEHICLE_MAX_NUMBER_OF_PASSENGERS(vehicle);
            for (int seat = 0; seat < max; seat++)
                if (VEHICLE.IS_VEHICLE_SEAT_FREE(vehicle, seat)) return seat;
            return int.MinValue;
        }

        // From a seat he cannot follow or take cover, but he can still shoot: the same targets as on foot.
        void TickShootFromSeat(long now)
        {
            if (!_hold.MayEngage || now - _lastFight < TaskEveryMs) return;
            _lastFight = now;
            int myPed = PLAYER.PLAYER_PED_ID();
            int target = PlayerTarget();
            bool attacking = PED.IS_PED_SHOOTING(myPed) || PED.IS_PED_IN_MELEE_COMBAT(myPed);
            if (!attacking || target == 0 || target == _ped || !Peds.Exists(target) || ENTITY.IS_ENTITY_DEAD(target)
                || !PED.IS_PED_HUMAN(target) || !MayTarget(target) || Peds.Ours.Contains(target))
            {
                target = 0;
                foreach (int h in EntityScan.Peds(new[] { Peds.Position(myPed) }, 40f))
                {
                    if (h == myPed || h == _ped || !Peds.Exists(h) || ENTITY.IS_ENTITY_DEAD(h) || !PED.IS_PED_HUMAN(h)) continue;
                    if (PED.GET_CURRENT_TARGET_FOR_PED(h) != myPed && !PED.IS_PED_IN_COMBAT(h, myPed)) continue;
                    if (Peds.Ours.Contains(h) || !MayTarget(h)) continue;
                    target = h;
                    break;
                }
            }
            if (target != 0) TASK.TASK_VEHICLE_SHOOT_AT_PED(_ped, target, 0.5f);
        }

        // The enemy sets the level he answers (asked for, 6 Dec): whoever fights the player or him, plus the men he
        // was told to fight. A level once raised stays until the fight has been quiet for HolsterAfterMs.
        void TickThreat(long now)
        {
            if (now - _lastThreat < TaskEveryMs) return;
            _lastThreat = now;
            // In a mission he stays unarmed until the player has started the fight: a mission ally's gun must not
            // put a rifle in his hands during a scripted standoff.
            if (!_hold.MayEngage) return;
            int myPed = PLAYER.PLAYER_PED_ID();
            var seen = BodyguardRules.Threat.Fists;
            foreach (int h in EntityScan.Peds(new[] { Peds.Position(myPed) }, 40f))
            {
                if (seen == BodyguardRules.Threat.Gun) break;
                if (Hostile(h, myPed)) seen = BodyguardRules.Raise(seen, ThreatOf(h));
            }
            foreach (int h in new[] { _target, _myTarget, PED.GET_CURRENT_TARGET_FOR_PED(_ped) })
                if (Hostile(h, myPed)) seen = BodyguardRules.Raise(seen, ThreatOf(h));

            bool fighting = PED.IS_PED_IN_COMBAT(_ped, 0) || PED.IS_PED_SHOOTING(_ped) || _order == BodyguardOrder.Attack
                || now < _engagedUntil;
            var next = BodyguardRules.ThreatStep(_threat, seen, fighting, now - _lastAction);
            if (next == _threat) return;
            CoopScript.Log($"bodyguard: threat {_threat} -> {next}");
            _threat = next;
            SyncKit();
            _lastWeapon = 0;   // the new weapon goes into his hands this tick, not two seconds on
        }

        bool Hostile(int h, int myPed) =>
            h != 0 && h != myPed && h != _ped && Peds.Exists(h) && !ENTITY.IS_ENTITY_DEAD(h) && PED.IS_PED_HUMAN(h)
            && (h == _target && _order == BodyguardOrder.Attack
                || PED.GET_CURRENT_TARGET_FOR_PED(h) == myPed || PED.IS_PED_IN_COMBAT(h, myPed)
                || PED.GET_CURRENT_TARGET_FOR_PED(h) == _ped || PED.IS_PED_IN_COMBAT(h, _ped))
            && !Peds.Ours.Contains(h) && MayTarget(h);

        BodyguardRules.Threat ThreatOf(int h)
        {
            uint w = Peds.CurrentWeapon(h);
            return BodyguardRules.ThreatOf(PED.IS_PED_SHOOTING(h),
                WEAPON.IS_WEAPON_A_GUN(w) || WEAPON.IS_WEAPON_BOW(w),
                w != 0 && w != MISC.GET_HASH_KEY("WEAPON_UNARMED")
                && (WEAPON.IS_WEAPON_MELEE_WEAPON(w) || WEAPON._IS_WEAPON_KNIFE(w)));
        }

        void TickOrder(long now)
        {
            TickThreat(now);
            // Shot by the player: never shoot back, go back to following. Not while he is in a fist fight or a
            // grapple with the player: clearing his tasks there cancels the pair mid-animation (reported 6 Dec).
            int myPed = PLAYER.PLAYER_PED_ID();
            bool melee = PED.IS_PED_IN_MELEE_COMBAT(myPed) || PED.GET_PED_IS_BEING_GRAPPLED(_ped);
            if (_friendlyFire && !melee
                && (PED.IS_PED_IN_COMBAT(_ped, myPed) || PED.GET_CURRENT_TARGET_FOR_PED(_ped) == myPed))
            {
                TASK.CLEAR_PED_TASKS_IMMEDIATELY(_ped, true, true);
                _order = BodyguardOrder.Follow;
                _lastTask = 0;
            }
            if (Peds.VehicleOf(_ped) != 0) { TickShootFromSeat(now); return; }   // in the player's wagon
            if (_vehicleTarget != 0) return;   // walking to the player's wagon
            int group = PLAYER.GET_PLAYER_GROUP(PLAYER.PLAYER_ID());
            if (!_friendlyFire && _order != BodyguardOrder.Hold && !PED.IS_PED_ON_MOUNT(_ped)
                && !PED.IS_PED_GROUP_MEMBER(_ped, group, false))
                PED.SET_PED_AS_GROUP_MEMBER(_ped, group);   // the game's follow and combat data live in the group

            bool fighting = TickAttackMine(now) || TickFight(now);
            bool behindWagon = Peds.VehicleOf(myPed) != 0;
            KeepWeapon(now);
            switch (_order)
            {
                case BodyguardOrder.Mount:
                    if (!Peds.Exists(_horse)) { CoopScript.Say("Your bodyguard has no horse."); Order(BodyguardOrder.Follow); return; }
                    if (!PED.IS_PED_ON_MOUNT(_ped) && now - _lastMount > 1500)
                    {
                        _lastMount = now;
                        TASK.TASK_MOUNT_ANIMAL(_ped, _horse, -1, -1, 2f, 0, 0, 0);
                    }
                    if (!fighting) Follow(BodyguardRules.FollowGap(BodyguardOrder.Follow, _slot, behindWagon), now);
                    break;
                case BodyguardOrder.Hold:
                    if (!fighting && !PED.IS_PED_IN_COMBAT(_ped, 0) && now - _lastGuard > 5000)
                    {
                        _lastGuard = now;
                        TASK.TASK_GUARD_CURRENT_POSITION(_ped, 4f, 8f, false);
                    }
                    break;
                case BodyguardOrder.Attack:
                    if (!Peds.Exists(_target) || ENTITY.IS_ENTITY_DEAD(_target)) { Order(BodyguardOrder.Follow); return; }
                    if (now >= _dismountUntil && !PED.IS_PED_IN_COMBAT(_ped, _target)) TASK.TASK_COMBAT_PED(_ped, _target, 0, 16);
                    break;
                default:
                    if (!fighting) Follow(BodyguardRules.FollowGap(_order, _slot, behindWagon), now);
                    break;
            }
        }

        // The ride in: he heads for you from down the road and hands back to the normal orders once he is close.
        void TickRideIn(long now)
        {
            if (!Peds.Exists(_ped)) { _rideInUntil = 0; return; }
            float near = Peds.Position(_ped).DistanceTo(Peds.Position(PLAYER.PLAYER_PED_ID()));
            if (near <= 12f || now >= _rideInUntil)
            {
                _rideInUntil = 0;
                _lastTask = 0;
                // He rode in mounted: if you are on foot, step him down (TickRide only dismounts on a change).
                if (!PED.IS_PED_ON_MOUNT(PLAYER.PLAYER_PED_ID()) && PED.IS_PED_ON_MOUNT(_ped))
                {
                    _dismountUntil = now + 8000;
                    _lastMount = 0;
                }
                CoopScript.Log(near <= 12f ? "bodyguard: rode in" : "bodyguard: the ride in took too long, he follows from there");
                return;
            }
            if (now - _lastRideIn > 3000)
            {
                _lastRideIn = now;
                TASK.TASK_GO_TO_ENTITY(_ped, PLAYER.PLAYER_PED_ID(), -1, 8f, 2f, 0, 0);
            }
        }

        // He rides when we ride, and steps down when we do (asked for by the author, 4 Dec). A task walks him onto
        // the horse, so he doesn't blink into the saddle; the horse is brought to him first if it wandered.
        // Getting off takes a window: a fight order issued in the same tick replaces the dismount task and leaves him
        // in the saddle, so the dismount is re-asked until he is down (the author, 5 Dec).
        // A wagon or carriage in a story mission counts as riding (asked for, 6 Dec): missions script the seats, so
        // he keeps his own horse and rides behind instead of running after it. A boat or a train is not that.
        static bool Riding(int myPed)
        {
            if (PED.IS_PED_ON_MOUNT(myPed)) return true;
            if (!MissionProbe.StoryMission) return false;
            int vehicle = Peds.VehicleOf(myPed);
            if (vehicle == 0) return false;
            uint model = ENTITY.GET_ENTITY_MODEL(vehicle);
            return !VEHICLE.IS_THIS_MODEL_A_BOAT(model) && !VEHICLE.IS_THIS_MODEL_A_TRAIN(model);
        }

        // The horse is brought behind the wagon the player is in, never inside it.
        int Behind(int myPed)
        {
            int vehicle = Peds.VehicleOf(myPed);
            return vehicle != 0 ? vehicle : myPed;
        }

        // Brings his horse from behind the player (or the wagon) if it wandered off, then opens the window the mount
        // below runs in. No horse yet: the next tick after TryHorse brings one tries again.
        void StartMount(long now)
        {
            if (!Peds.Exists(_horse) || _order == BodyguardOrder.Hold) return;
            if (Peds.Position(_horse).DistanceTo(Peds.Position(_ped)) > 6f)
            {
                var (ox, oy) = GuardRules.HorseSpot(_slot, 0);
                ENTITY.SET_ENTITY_COORDS(_horse,
                    OnGround(ENTITY.GET_OFFSET_FROM_ENTITY_IN_WORLD_COORDS(Behind(PLAYER.PLAYER_PED_ID()), ox, oy, 0f)),
                    false, false, false, true);
            }
            _mountingUntil = now + 8000;
            _lastMount = 0;
        }

        void TickRide(int myPed, long now)
        {
            if (Peds.VehicleOf(_ped) != 0) return;   // in a wagon: the seat owns him until the player steps out
            bool meOn = Riding(myPed);
            bool himOn = PED.IS_PED_ON_MOUNT(_ped);
            if (himOn) _mountingUntil = 0; else _dismountUntil = 0;
            if (meOn) _dismountUntil = 0;   // back in the saddle: the mount path owns him again
            if (meOn != _wasMounted)
            {
                _wasMounted = meOn;
                if (meOn) StartMount(now);
                else if (himOn)
                {
                    _dismountUntil = now + 8000;
                    _lastMount = 0;
                }
            }
            else if (meOn && !himOn && _order != BodyguardOrder.Hold && now >= _mountingUntil)
                StartMount(now);   // his horse streamed in late, or the last mount window ran out
            if (meOn && !himOn && _order != BodyguardOrder.Hold && Peds.Exists(_horse) && now < _mountingUntil
                && !PED.IS_PED_IN_COMBAT(_ped, 0) && now >= _engagedUntil)
            {
                if (now - _lastMount > 1500)   // re-issued while he walks up, not every frame
                {
                    _lastMount = now;
                    TASK.TASK_MOUNT_ANIMAL(_ped, _horse, -1, -1, 2f, 0, 0, 0);
                }
                return;
            }
            if (!meOn && himOn && now < _dismountUntil && now - _lastMount > 1500)
            {
                _lastMount = now;
                TASK.TASK_DISMOUNT_ANIMAL(_ped, 0, 0, 0, 0, 0);
            }
        }

        // The man we shoot is his too, without an order: aimed at or locked on, then fired on.
        bool TickAttackMine(long now)
        {
            if (!_hold.MayEngage || now < _dismountUntil) return false;   // let him get off the horse first
            int myPed = PLAYER.PLAYER_PED_ID();
            bool attacking = PED.IS_PED_SHOOTING(myPed) || PED.IS_PED_IN_MELEE_COMBAT(myPed);
            int target = PlayerTarget();
            if (!attacking || target == 0 || target == _ped || !Peds.Exists(target)
                || ENTITY.IS_ENTITY_DEAD(target) || !PED.IS_PED_HUMAN(target))
            {
                if (target == 0 || !Peds.Exists(target) || ENTITY.IS_ENTITY_DEAD(target)) _myTarget = 0;
                return false;
            }
            if (target == _myTarget || !MayTarget(target)) return false;
            _myTarget = target;
            TASK.TASK_COMBAT_PED(_ped, target, 0, 16);
            _engagedUntil = now + 3000;
            CoopScript.Log($"bodyguard: joining in against {target}");
            return true;
        }

        static unsafe int PlayerTarget()
        {
            int entity = 0;
            if (PLAYER.GET_PLAYER_TARGET_ENTITY(PLAYER.PLAYER_ID(), &entity) && entity != 0) return entity;
            return AimedAt();
        }

        // The group alone doesn't make him defend us (seen in game, 4 Dec: it stood by while we were shot), so:
        // anyone near who fights us or aims at us is his fight. Attack orders pick their own man.
        bool TickFight(long now)
        {
            if (_order == BodyguardOrder.Attack || !_hold.MayEngage || PED.IS_PED_IN_COMBAT(_ped, 0) || now < _dismountUntil) return false;
            if (now - _lastFight < TaskEveryMs) return false;
            _lastFight = now;

            int myPed = PLAYER.PLAYER_PED_ID();
            foreach (int h in EntityScan.Peds(new[] { Peds.Position(myPed) }, 40f))
            {
                if (h == myPed || h == _ped || !Peds.Exists(h) || ENTITY.IS_ENTITY_DEAD(h) || !PED.IS_PED_HUMAN(h)) continue;
                if (!FightingPlayer(h, myPed)) continue;
                if (Peds.Ours.Contains(h) || !MayTarget(h)) continue;
                TASK.TASK_COMBAT_PED(_ped, h, 0, 16);
                _engagedUntil = now + 3000;   // the follow order waits: issued in the same tick, it would cancel this
                if (h != _loggedFightTarget || now - _loggedFightAt > 10000)
                {
                    _loggedFightTarget = h; _loggedFightAt = now;
                    CoopScript.Log($"bodyguard: engaging {h}, who is fighting the player");
                }
                return true;
            }
            return false;
        }

        void Follow(float offset, long now)
        {
            if (now < _mountingUntil) return;   // walking up to his horse: a follow order would call him off
            if (now < _dismountUntil) return;   // getting off: a follow order would leave him in the saddle
            if (now < _engagedUntil) return;   // a combat order was just given: follow would cancel it
            if (PED.IS_PED_IN_COMBAT(_ped, 0)) return;   // mid-fight: don't reset the combat task
            if (now - _lastTask < TaskEveryMs) return;
            _lastTask = now;
            TASK.TASK_FOLLOW_TO_OFFSET_OF_ENTITY(_ped, PLAYER.PLAYER_PED_ID(), new Vector3(0f, -offset, 0f), 2f, -1, 1.5f, true, false, false, true, false, false);
        }

        void TickSeats(long now)
        {
            if (!MissionProbe.StoryMission) return;   // outside one he may ride in the player's wagon
            if (now - _lastSeat < SeatCheckMs) return;
            _lastSeat = now;
            int vehicle = Peds.VehicleOf(_ped);
            if (vehicle == 0 || PED.IS_PED_ON_MOUNT(_ped)) return;
            Vector3 at = ENTITY.GET_OFFSET_FROM_ENTITY_IN_WORLD_COORDS(vehicle, 2.5f, 0f, 0f);
            ENTITY.SET_ENTITY_COORDS(_ped, at, false, false, false, true);
            CoopScript.Log("bodyguard: pulled out of a seat");
        }

        // Story missions: no opening fire until the player does, and never at a mission ally (its own fire only; a
        // cutscene or a load is left to the game). net48 has no mission map, so only the friendly guess applies there.
        void TickMission(long now)
        {
            int myPed = PLAYER.PLAYER_PED_ID();
            int health = ENTITY.GET_ENTITY_HEALTH(myPed);
            bool hurt = _lastHealth >= 0 && health < _lastHealth;
            _lastHealth = health;
            bool inMission = MissionProbe.StoryMission;
            _hold.Update(inMission, PED.IS_PED_SHOOTING(myPed) || hurt || PED.IS_PED_IN_COMBAT(myPed, 0));

            bool mayFight = _hold.MayEngage;
            if (mayFight != _combatOn)
            {
                _combatOn = mayFight;
                PED.SET_PED_COMBAT_ATTRIBUTES(_ped, 5, mayFight);
                PED.SET_PED_COMBAT_ATTRIBUTES(_ped, 46, mayFight);   // CA_ALWAYS_FIGHT: off = it won't start ones
                CoopScript.Log($"bodyguard: {(mayFight ? "free to open fire" : "holding fire until you start the fight")}");
            }
            if (!inMission) return;

            int target = _order == BodyguardOrder.Attack ? _target : PED.GET_CURRENT_TARGET_FOR_PED(_ped);
            if (target != 0 && Peds.Exists(target) && !MayTarget(target))
            {
                TASK.CLEAR_PED_TASKS(_ped, false, true);
                Order(BodyguardOrder.Follow);
                CoopScript.Log($"bodyguard: stopped firing on {target}: a mission ally");
                return;
            }
            if (!mayFight && PED.IS_PED_IN_COMBAT(_ped, 0))
            {
                TASK.CLEAR_PED_TASKS(_ped, false, true);
                Order(_order);
            }
        }

        // The friendly guess only guards a story mission's people. Outside one, whoever you point at is fair game:
        // a lawman or a stranger is your call, not the mod's. Anyone fighting us is fair game inside one too: a
        // scripted brawler is often mapped as an ally, and standing by while he punches us was wrong (6 Dec).
        bool MayTarget(int ped) =>
            BodyguardRules.MayTarget(MissionRoles.Side(ped), MissionProbe.StoryMission
                && OwnedWorld.MissionAlly(ped, PLAYER.PLAYER_PED_ID(), FightingPlayer(ped, PLAYER.PLAYER_PED_ID()), out _),
                FightingPlayer(ped, PLAYER.PLAYER_PED_ID()));

        // A man's target can be set on you through a scripted standoff; only a man actually swinging, shooting or
        // in the fight with you counts, or a mission ally could be shot before he ever touches you.
        static bool FightingPlayer(int ped, int myPed) =>
            PED.IS_PED_IN_COMBAT(ped, myPed) || PED.IS_PED_SHOOTING(ped) || PED.IS_PED_IN_MELEE_COMBAT(ped);

        void Order(BodyguardOrder order)
        {
            _order = order;
            if (order != BodyguardOrder.Attack) _target = 0;   // an Attack re-asserted in a mission keeps its man
            _lastTask = 0; _lastGuard = 0;
            if (order == BodyguardOrder.Hold)
            {
                TASK.CLEAR_PED_TASKS(_ped, false, true);
                TASK.TASK_GUARD_CURRENT_POSITION(_ped, 4f, 8f, false);
            }
        }

        // His tag over his head, drawn like a partner's (src/Mod/NameTags.cs), never in a cutscene or at a card table.
        // With enRage patch 0.7.0 enRage draws his name card and this one steps aside (enrageCard).
        public void Draw(bool menusOpen, bool enrageCard)
        {
            if (enrageCard || !Visuals.Names || TableGames.Busy || Cutscenes.Playing || !Spawned) return;
            if (PLAYER.PLAYER_PED_ID() == 0) return;
            NameTags.DrawExtra(_ped, Name, Peds.Position(PLAYER.PLAYER_PED_ID()), menusOpen, Record.State == GuardState.Downed);
        }

        // The commands list (src/Mod/PickList.cs): one row per order, his record, and the two ways to part.
        // canCommand false (a partner is in the game) leaves the record and the confirm read-only.
        public void Open(bool canCommand)
        {
            var rows = new List<(string, Action)>();
            if (_confirmLetGo)
            {
                rows.Add(($"Yes, let {Name} go for good", () => { WantsRelease = true; Dirty = true; }));
                rows.Add(("No, keep him", () => { _confirmLetGo = false; Open(canCommand); }));
                PickList.Open("BODYGUARD", rows, null, "He won't come back.");
                return;
            }

            rows.Add((RecordLine, () => { }));
            if (!string.IsNullOrEmpty(Record.Bio))
                rows.Add(("His story", () => PickList.Open("HIS STORY",
                    Record.Bio.Split('\n').Where(l => l.Length > 0).Select(l => (l, (Action)(() => { }))).ToList(), null, $"{Name}: where he came from.")));
            if (canCommand && Spawned && Record.State == GuardState.Active)
            {
                rows.Add(("Follow me", () => Order(BodyguardOrder.Follow)));
                rows.Add(("Hold this spot", () => Order(BodyguardOrder.Hold)));
                rows.Add(("Attack my target", Attack));
                rows.Add(("Stay close", () => Order(BodyguardOrder.Close)));
                rows.Add(("Keep your distance", () => Order(BodyguardOrder.Far)));
                rows.Add((PED.IS_PED_ON_MOUNT(_ped) ? "Get down" : "Mount up", () => Order(BodyguardOrder.Mount)));
                rows.Add(("Send off duty", SendOffDuty));
            }
            if (canCommand && Record.State == GuardState.OffDuty)
                rows.Add(("Call him up", () => { Record.State = GuardState.Active; Dirty = true; }));
            if (canCommand) rows.Add(($"Let go...", () => { _confirmLetGo = true; Open(canCommand); }));
            PickList.Open("BODYGUARD", rows, null, canCommand
                ? $"{Name}: aim at someone, then pick Attack my target (up to 20 s after you aim)."
                : $"{Name} is waiting until you ride alone.");
        }

        void Attack()
        {
            int target = AimedAt();
            if (target == 0 && _now - _lastAimMs <= 20000 && Peds.Exists(_lastAim)
                && Peds.Position(_lastAim).DistanceTo(Peds.Position(PLAYER.PLAYER_PED_ID())) <= 80f)
                target = _lastAim;   // aimed at before the menu opened
            if (target == 0 || !Peds.Exists(target) || ENTITY.IS_ENTITY_DEAD(target)) { CoopScript.Say("Aim at someone first, then pick this."); return; }
            if (!MayTarget(target)) { CoopScript.Say("Your bodyguard won't shoot them."); return; }
            Order(BodyguardOrder.Attack);
            _target = target;
            TASK.TASK_COMBAT_PED(_ped, _target, 0, 16);
        }

        static unsafe int AimedAt()
        {
            int entity = 0;
            return PLAYER.GET_ENTITY_PLAYER_IS_FREE_AIMING_AT(PLAYER.PLAYER_ID(), &entity) ? entity : 0;
        }
    }

    enum GuardTick { None, WentDown, Died }
}
