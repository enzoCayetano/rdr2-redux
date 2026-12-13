// Another player as seen in our world: a ped we spawn and steer, plus a horse
// when they ride. While our game runs the area they are in, it also catches
// hits from our NPCs so their own character can take them.
using System.Collections.Generic;
using RDR2;
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    sealed class Puppet
    {
        public uint PedModel { get; private set; }
        public int Handle => _ped;

        /// <summary>
        /// How the copy's horse catches up by pace (`horsepace` on the dev bridge). Shared, so one setting
        /// serves every stand-in, as the echo check tunes it in game.
        /// </summary>
        public static readonly HorsePace Pace = new HorsePace();
        public float LastHorseRate = 1f;   // what the last rate override was, for the echo check
        public float LastHorseGait;        // what the last gait blend was, for the echo check
        public int HorseHandle => _horse;
        public bool HasWaitingHorse => !_wasMounted && Peds.Exists(_horse);   // their horse stands where they got off
        public uint HorseModel => _horseModel;
        int _ped;
        int _horse;
        uint _horseModel;
        int _blip;
        int _threatBlip;
        string _name;
        static uint _pvpGroup;
        long _lastTaskMs;
        bool _standing, _horseStanding;
        // Our player sitting behind this stand-in (ride double): the game threw them off within a second or two when
        // the horse itself was given orders (29 Oct, both ways round). [Testing] RideDoubleSteer picks how the horse
        // is moved then: "rider" orders the stand-in in the saddle (as the game does with a gang member and a passenger),
        // "horse" the old way, "none" not at all. RideDoubleGroup=Yes also puts the stand-in in our group meanwhile.
        public static string CarrySteer = "rider";
        public static bool CarryGroup;
        bool _carrying;
        bool _paced;   // the horse's move rate is overridden: put it back to 1 when the plain steering ends
        bool _wasMounted;
        bool _catchHits;
        bool _friendlyFire;
        bool _horseHurtable;   // our player's hits reach their stand-in's horse (both players' friendly fire on)
        bool _horseArmed;      // the horse carries the damage trap instead of being invincible; set from the spawn path too
        readonly PuppetAim _aim = new PuppetAim();   // their aim and shots (AimShots.cs)
        public readonly Carrying Carried = new Carrying();   // what they carry (Carrying.cs)

        public bool Exists => Peds.Exists(_ped);
        public Vector3 Position => Peds.Position(_ped);

        public static Puppet Spawn(uint model, uint fallbackModel, Vector3 at, float heading, string name)
        {
            uint requested = model;   // compared next tick: the fallback must not look like a change
            uint spawnModel = model;
            if (!Peds.CanLoad(spawnModel) || !STREAMING.IS_MODEL_A_PED(spawnModel))
            {
                if (model == fallbackModel) return null;
                CoopScript.Log($"model {model:X8} not available, using {fallbackModel:X8}");
                spawnModel = fallbackModel;
            }
            // Non-blocking: request the model and retry on a later tick instead of stalling OnTick.
            int ped = Peds.TrySpawn(spawnModel, at, heading);
            if (ped == 0) return null;
            StandInRegistry.Record(ped, spawnModel);

            ENTITY.SET_ENTITY_INVINCIBLE(ped, true);
            PED.SET_PED_CAN_BE_KNOCKED_OFF_VEHICLE(ped, 1);   // never: on or off a horse is their game's call (it threw riders off at speed)
            ENTITY.SET_ENTITY_CAN_BE_DAMAGED(ped, false);
            PED.SET_PED_CAN_BE_TARGETTED(ped, false);
            // BigCheese 0.9.1-beta.8, #103: running into a partner knocked their stand-in down in our game only; their real
            // falls still come over the wire (Stance, SET_PED_TO_RAGDOLL), which this doesn't block.
            PED.SET_PED_CAN_RAGDOLL_FROM_PLAYER_IMPACT(ped, false);
            PED.SET_PED_CONFIG_FLAG(ped, 249, true);   // PCF_BlockWeaponSwitching: taking a hit must not disarm the stand-in
            WEAPON.SET_PED_DROPS_WEAPONS_WHEN_DEAD(ped, false);
            PED.SET_PED_RELATIONSHIP_GROUP_HASH(ped, MISC.GET_HASH_KEY("PLAYER"));

            int blip = MAP.BLIP_ADD_FOR_ENTITY(MISC.GET_HASH_KEY("BLIP_STYLE_FRIENDLY"), ped);
            if (blip != 0) MAP._SET_BLIP_NAME(blip, name);
            Blips.Note(blip);

            return new Puppet { PedModel = requested, _ped = ped, _blip = blip, _name = name };
        }

        // The weapon in their hand (0 or unarmed: empty hands). Given with no ammo:
        // it's for show, and the stand-in ignores threats anyway (Peds.Spawn).
        // False while the weapon's model is still loading or the stand-in is still drawing it.
        //
        // Their weapon cycled on our screen (report of 3 Dec: "the host's character constantly cycles through
        // weapons, only on the guest's screen"; issue #7). The players' logs showed the stand-in's hand flipping
        // between two weapons, or between empty and unarmed, several times a second while theirs stayed the same:
        //  - it was given with unlocks honoured, so a weapon our own save hasn't unlocked (double-action, Schofield,
        //    a unique cattleman...) never arrived and the stand-in drew some other gun it had instead;
        //  - its hand was checked right after the equip order, before the draw finished, so every try counted as a
        //    miss, and every third miss took the weapon away and gave it again: the hand emptied and refilled forever.
        // Now: given once per weapon with unlocks ignored, like every other ped weapon in the mod; checked after the
        // draw has had time; and a gun of the same kind the game hands out instead (a base model for a variant) counts.
        public bool ShowWeapon(uint weapon, long now)
        {
            uint unarmed = MISC.GET_HASH_KEY("WEAPON_UNARMED");
            if (weapon == 0 || weapon == unarmed || !WEAPON.IS_WEAPON_VALID(weapon))
            {
                _equipFor = 0;
                WEAPON.SET_CURRENT_PED_WEAPON(_ped, unarmed, true, 0, false, false);
                return true;
            }
            if (!WEAPON._HAS_WEAPON_ASSET_LOADED(weapon)) { WEAPON._REQUEST_WEAPON_ASSET(weapon, 31, false); return false; }
            uint held = Peds.CurrentWeapon(_ped);
            if (held == weapon || (held != 0 && _equipFor == weapon && SameKind(held, weapon))) { _equipFor = weapon; return true; }
            if (_equipFor == weapon && now - _equipAskedMs < EquipSettleMs) return false;   // still drawing it: no new order
            if (!WEAPON.HAS_PED_GOT_WEAPON(_ped, weapon, 0, false))
                WEAPON.GIVE_WEAPON_TO_PED(_ped, weapon, 100, true, false, 0, false, 0.5f, 1f, 0, true, 0f, false);
            WEAPON.SET_PED_INFINITE_AMMO(_ped, true, weapon);   // its shots are real bullets at 0 damage, so a long session would empty the gun without this
            WEAPON.SET_CURRENT_PED_WEAPON(_ped, weapon, true, 0, false, false);
            _equipFor = weapon;
            _equipAskedMs = now;
            return Peds.CurrentWeapon(_ped) == weapon;
        }
        uint _equipFor;        // the weapon the last equip order was for
        long _equipAskedMs;    // when it was given
        const int EquipSettleMs = 1500;   // a long gun's draw off the back takes about a second

        /// <summary>A Draw (draw true) or Holster event from their game. Those two carry no send time on
        /// the wire, so the arrival time stands in for it; the cue only refuses one older than StaleMs.</summary>
        public void WeaponEvent(bool draw, uint weapon, long now) => _cue.Event(draw, weapon, (int)now, now);

        // Their draw or holster, played by the stand-in (step 3.5): the weapon is requested softly and the
        // game's own swap animation runs it. True while it owns the weapon this tick, so the caller skips
        // its instant ShowWeapon path; false means the caller equips as it did before.
        public bool PlayWeapon(uint latestInHand, long now)
        {
            _cue.State(latestInHand, now);
            if (_play.Playing)
            {
                var step = _play.Tick(now, TASK.GET_IS_TASK_ACTIVE(_ped, TaskSwapWeapon), Peds.CurrentWeapon(_ped));
                if (step == PlayStep.Wait && !CanAnimate(_play.Target))
                {
                    _play.Cancel();
                    if (!PED.IS_PED_RAGDOLL(_ped) && _koAt == 0) TASK.CLEAR_PED_TASKS(_ped, false, false);   // drop the 4000 ms aim kick; a falling or downed body keeps its own tasks
                    _lastTaskMs = 0;
                    WeaponPlaysCancelled++;
                    ShowWeapon(latestInHand, now);   // the newest state, so a change during the play isn't undone for a tick
                    CoopScript.Log($"weapon play: {_name} {_play.Order} to {_play.Target:X8} cancelled; equipped {latestInHand:X8} at once");
                    return false;
                }
                // The aim raised the copy's gun for half a second after the draw: drop it once the swap task
                // has run and the weapon is in hand, and let the task finish alone. A falling or downed body
                // keeps its own tasks.
                if (step == PlayStep.Wait && _play.Arrived && _play.Seen && !_kickCleared
                    && !PED.IS_PED_RAGDOLL(_ped) && _koAt == 0)
                {
                    TASK.CLEAR_PED_TASKS(_ped, false, false);
                    _kickCleared = true;
                }
                if (step == PlayStep.Done)
                {
                    if (!_kickCleared) TASK.CLEAR_PED_TASKS(_ped, false, false);   // the swap is over: the gun stays in hand
                    _lastTaskMs = 0;
                    _equipFor = _play.Target;
                    if (_play.Shown)
                    {
                        if (_play.Order == WeaponOrder.Draw) DrawsShown++;
                        else if (_play.Order == WeaponOrder.Holster) HolstersShown++;
                        else if (_play.Order == WeaponOrder.Swap) { SwapsShown++; DrawsShown++; }   // a swap is one Draw event on the wire
                    }
                    CoopScript.Log($"weapon play: {_name} {_play.Order} to {_play.Target:X8} took {_play.TookMs} ms, {(_play.Shown ? "shown" : "not shown")}");
                    return true;
                }
                if (step == PlayStep.GaveUp)
                {
                    WeaponPlaysGivenUp++;
                    if (!_kickCleared) TASK.CLEAR_PED_TASKS(_ped, false, false);
                    _lastTaskMs = 0;
                    uint heldThen = Peds.CurrentWeapon(_ped);
                    ShowWeapon(latestInHand, now);   // never arrived: the newest state is equipped instead
                    CoopScript.Log($"weapon play: {_name} {_play.Order} to {_play.Target:X8} gave up after {WeaponPlay.TimeoutMs} ms; equipped instantly, held {heldThen:X8}");
                    return true;
                }
                return true;   // Wait: the caller's instant path runs again next tick, once the hand agrees
            }

            if (_deferredTarget != 0)
            {
                uint deferred = _deferredTarget;
                var deferredOrder = _deferredOrder;
                _deferredOrder = WeaponOrder.None;
                _deferredTarget = 0;
                if (!CanAnimate(deferred))
                {
                    ShowWeapon(latestInHand, now);
                    return false;
                }
                return StartPlay(deferredOrder, deferred, now);
            }

            var order = _cue.Next(Peds.CurrentWeapon(_ped), now, out uint target);
            if (order == WeaponOrder.None) return false;
            if (!CanAnimate(target))
            {
                ShowWeapon(target, now);
                return false;
            }
            uint unarmed = MISC.GET_HASH_KEY("WEAPON_UNARMED");
            if (target != 0 && target != unarmed)
            {
                if (!WEAPON.HAS_PED_GOT_WEAPON(_ped, target, 0, false))
                {
                    uint heldBefore = Peds.CurrentWeapon(_ped);
                    WEAPON.GIVE_WEAPON_TO_PED(_ped, target, 100, true, false, 0, false, 0.5f, 1f, 0, true, 0f, false);
                    WEAPON.SET_PED_INFINITE_AMMO(_ped, true, target);
                    // A gun the stand-in never held ignores the soft request; given in hand and put away in
                    // the same frame it sits on the belt or back, and the soft draw then plays (probe, 09 Dec).
                    WEAPON.SET_CURRENT_PED_WEAPON(_ped, heldBefore != 0 ? heldBefore : unarmed, true, 0, false, false);
                    _deferredOrder = order;
                    _deferredTarget = target;
                    return true;
                }
                WEAPON.SET_PED_INFINITE_AMMO(_ped, true, target);
            }
            return StartPlay(order, target, now);
        }

        // The soft request and the aim kick that makes the game run the swap animation, then watch it.
        // A soft request alone only asks for the weapon; the aim at a point 10 m ahead runs the swap.
        bool StartPlay(WeaponOrder order, uint target, long now)
        {
            uint unarmed = MISC.GET_HASH_KEY("WEAPON_UNARMED");
            WEAPON.SET_CURRENT_PED_WEAPON(_ped, target != 0 ? target : unarmed, false, 0, false, false);
            var ahead = ENTITY.GET_ENTITY_COORDS(_ped, true, true) + ENTITY.GET_ENTITY_FORWARD_VECTOR(_ped) * 10f;
            TASK.TASK_AIM_GUN_AT_COORD(_ped, ahead.X, ahead.Y, ahead.Z, 4000, false, false);
            _play.Start(order, target, now);
            _kickCleared = false;
            _lastTaskMs = 0;
            return true;
        }

        // Whether the stand-in can run the swap animation at all. A bow never takes the aim task (a
        // recorded limit), so its order is instant like the rest of the list.
        bool CanAnimate(uint target)
        {
            if (!Exists || !PED.IS_PED_HUMAN(_ped) || PED.IS_PED_RAGDOLL(_ped) || PED.IS_PED_IN_ANY_VEHICLE(_ped, false)
                || PED.IS_PED_ON_MOUNT(_ped) || _koAt != 0 || Cutscenes.Playing || MissionProbe.InMissionScene || _rope.Target != 0)
                return false;
            if (target == 0 || target == MISC.GET_HASH_KEY("WEAPON_UNARMED")) return true;
            if (!WEAPON.IS_WEAPON_VALID(target) || !WEAPON.IS_WEAPON_A_GUN(target) || WEAPON.IS_WEAPON_BOW(target)) return false;
            if (!WEAPON._HAS_WEAPON_ASSET_LOADED(target))
            {
                WEAPON._REQUEST_WEAPON_ASSET(target, 31, false);
                return false;
            }
            return true;
        }

        // Their weapon wouldn't show at all (the LeMat in the weapons test: given, asset loaded, never equipped).
        // The stand-in then holds the base gun of the same kind (a Cattleman for a revolver, a Carbine for a
        // repeater...), or empty hands, instead of whatever it held before. Returns what it now holds (0: empty hands).
        public uint ShowStandInFor(uint weapon)
        {
            uint g = WEAPON.GET_WEAPONTYPE_GROUP(weapon);
            if (g != 0 && (WEAPON.IS_WEAPON_A_GUN(weapon) || WEAPON.IS_WEAPON_BOW(weapon)))
                foreach (var name in BaseGuns)
                {
                    uint b = MISC.GET_HASH_KEY(name);
                    if (b == weapon || WEAPON.GET_WEAPONTYPE_GROUP(b) != g) continue;
                    if (!WEAPON._HAS_WEAPON_ASSET_LOADED(b)) { WEAPON._REQUEST_WEAPON_ASSET(b, 31, false); break; }
                    if (!WEAPON.HAS_PED_GOT_WEAPON(_ped, b, 0, false))
                        WEAPON.GIVE_WEAPON_TO_PED(_ped, b, 100, true, false, 0, false, 0.5f, 1f, 0, true, 0f, false);
                    WEAPON.SET_CURRENT_PED_WEAPON(_ped, b, true, 0, false, false);
                    _equipFor = weapon;   // ShowWeapon now takes this same-kind gun as theirs
                    _equipAskedMs = 0;
                    return b;
                }
            WEAPON.SET_CURRENT_PED_WEAPON(_ped, MISC.GET_HASH_KEY("WEAPON_UNARMED"), true, 0, false, false);
            return 0;
        }
        static readonly string[] BaseGuns =
        {
            "WEAPON_REVOLVER_CATTLEMAN", "WEAPON_PISTOL_VOLCANIC", "WEAPON_REPEATER_CARBINE", "WEAPON_RIFLE_SPRINGFIELD",
            "WEAPON_SNIPERRIFLE_ROLLINGBLOCK", "WEAPON_SHOTGUN_PUMP", "WEAPON_BOW",
        };

        // A gun the game equipped in place of the one asked for, of the same kind (a revolver for a revolver...).
        static bool SameKind(uint held, uint wanted)
        {
            if (!(WEAPON.IS_WEAPON_A_GUN(held) || WEAPON.IS_WEAPON_BOW(held))) return false;
            uint g = WEAPON.GET_WEAPONTYPE_GROUP(wanted);
            return g != 0 && g == WEAPON.GET_WEAPONTYPE_GROUP(held);
        }

        // On while our game runs the area this player is in: our NPCs' hits on
        // the puppet are caught and sent to them. Off: invincible stand-in.
        public void SetCatchHits(bool on)
        {
            if (on == _catchHits || !Exists) return;
            _catchHits = on;
            if (on) Peds.ArmTrap(_ped);
            else
            {
                ENTITY.SET_ENTITY_INVINCIBLE(_ped, true);
                ENTITY.SET_ENTITY_CAN_BE_DAMAGED(_ped, false);
            }
        }

        long _lastRagdollMs, _grappleHoldUntil;
        long _koAt;      // when the downed stand-in was given the knocked-out pose (0: it isn't down)
        readonly KnockoutWatch _ko = new KnockoutWatch();   // checks the pose once a second, falls back when refused
        bool _koOk = true, _koLogged;   // the pose took; the log line has been written
        readonly RopeThrow _rope = new RopeThrow();
        PhysicsTether _tether;
        long _nextLassoEquip;
        uint _lassoModel;
        public int RopeTarget => _rope.Target;

        public void BeginLasso(int target, long now)
        {
            if (_rope.Target == target || !Peds.Exists(target) || !Exists) return;
            EndLasso(_rope.Target);
            _lassoModel = ENTITY.GET_ENTITY_MODEL(target);
            _nextLassoEquip = 0;
            _rope.Begin(target, now);
        }

        public void EndLasso(int target, bool clearTask = true)
        {
            if (target == 0 || target != _rope.Target) return;
            _tether?.Delete(); _tether = null;
            if (clearTask && Exists && (_rope.Phase == RopePhase.Throw || _rope.Phase == RopePhase.Attached))
            {
                int held = PED._GET_LASSO_TARGET(_ped);
                if (held == 0 || held == target) TASK.CLEAR_PED_TASKS(_ped, false, false);
            }
            _rope.End();
            _lastTaskMs = 0;
        }

        bool FollowLasso(PlayerState s, long now)
        {
            int target = _rope.Target;
            if (!Sync.Lasso || (s.Flags & StateFlags.Downed) != 0 || s.VehicleId != 0 || Cutscenes.Playing || MissionProbe.InMissionScene
                || !Peds.Exists(target) || ENTITY.GET_ENTITY_MODEL(target) != _lassoModel || ENTITY.IS_ENTITY_DEAD(target)
                || ENTITY.IS_ENTITY_DEAD(_ped) || PED.IS_PED_HOGTIED(target) || Cutscenes.IsSceneEntity(target))
            { EndLasso(target); return false; }
            bool roped = PED.IS_PED_LASSOED(target);
            bool ours = roped && PED._GET_LASSOER_OF_PED(target) == _ped;
            if (roped && !ours) { EndLasso(target); return false; }
            if (_tether != null && (ours || !PhysicsTether.Eligible(_ped, target)))
            {
                _tether.Delete(); _tether = null;
                if (!ours) { EndLasso(target); return false; }
            }
            var before = _rope.Phase;
            bool ready = false;
            if (before == RopePhase.Equip && !ours && now >= _nextLassoEquip)
            {
                _nextLassoEquip = now + 150;
                ready = WEAPON._IS_WEAPON_LASSO(Peds.CurrentWeapon(_ped)) || ShowWeapon(MISC.GET_HASH_KEY("WEAPON_LASSO"), now);
                if (ready && Position.DistanceTo(Peds.Position(target)) > Restraints.RopeReach) { EndLasso(target); return false; }
            }
            if (!ours && _rope.ThrowExpired(now))
            {
                TASK.CLEAR_PED_TASKS(_ped, false, false);
                _tether = PhysicsTether.Create(_ped, target);
            }
            var phase = _rope.Tick(ready, ours, now, _tether != null, _tether?.Attached == true);
            if (phase == RopePhase.Idle)
            {
                _tether?.Delete(); _tether = null;
                if (before != RopePhase.Attached && before != RopePhase.Tethered)
                    CoopScript.Log($"lasso: {_name} {before} timed out, hand {Peds.CurrentWeapon(_ped):X8}, distance {Position.DistanceTo(Peds.Position(target)):0.0} m, target allows lasso {PED._GET_PED_LASSO_HOGTIE_FLAG(target, 0)}");
                _lastTaskMs = 0;
                return false;
            }
            if (phase == RopePhase.Throw && before == RopePhase.Equip)
            {
                TASK.TASK_LASSO_PED(_ped, target);
                CoopScript.Log($"lasso: {_name} threw at {target} with {Peds.CurrentWeapon(_ped):X8}");
            }
            else if (phase == RopePhase.Attached && before != RopePhase.Attached)
                CoopScript.Log($"lasso: {_name} attached to {target}");
            else if (phase == RopePhase.Tethered && before != RopePhase.Tethered)
                CoopScript.Log($"lasso: {_name} physics rope attached at both ends to {target}");
            // Stand, turn, aim and navigation are primary tasks and would replace the native throw/hold.
            // A confirmed physics rope is independent of those tasks; the holder can walk and drag it.
            return phase != RopePhase.Tethered;
        }
        readonly Stance _stance = new Stance();   // their crouch, jumps, climbs and falls ([Visuals] Stance)
        readonly Emotes.Act _act = new Emotes.Act();   // the scenario it plays for its player
        readonly ReloadCue _reload = new ReloadCue();   // their reload, once per reload (src/Net/ReloadCue.cs)
        readonly WeaponCue _cue = new WeaponCue();      // their draw or holster, once per change (src/Net/WeaponCue.cs)
        readonly WeaponPlay _play = new WeaponPlay();   // the stand-in's animated draw or holster (src/Net/WeaponPlay.cs)
        bool _kickCleared;                             // the aim kick was dropped once the weapon arrived; the swap task ends alone
        WeaponOrder _deferredOrder;                    // a gun just given waits one tick before its play is started
        uint _deferredTarget;
        long _hatOffAt, _hatOnAt;                      // when a knock-off / put-on was ordered (0: none pending)
        long _hatKnockWantedAt;                        // a knock-off arrived before the stand-in wore the hat (0: none)
        public bool HatPutOnWanted;                    // a hat was put back on: the caller re-dresses the stand-in
        /// <summary>Testing (the in-game echo check): hat orders that showed, counted once each.</summary>
        public int HatsOffShown, HatsOnShown;

        // Their hat knocked off or put back on (step 3.6). Off plays only on a human on foot; anything else is
        // left to the look re-dress. On has no animation: drop their fallen hat and let the caller re-dress.
        public void HatEvent(bool off, long now)
        {
            if (!Exists) return;
            if (off)
            {
                if (!CanKnockHat())
                {
                    CoopScript.Log($"hat: {_name} knock-off skipped (ragdoll/vehicle/mount/downed)");
                    return;
                }
                if (!Hats.Wearing(_ped))
                {
                    // Their look can bring the hat a moment later than the event: knock it off once it is on.
                    _hatKnockWantedAt = now;
                    return;
                }
                Hats.KnockOff(_ped);
                _hatOffAt = now;
            }
            else
            {
                Hats.DeleteDropped(_ped);
                if (!Hats.Wearing(_ped)) _hatOnAt = now;   // a hat that never left is not a put-on to show
                HatPutOnWanted = true;
                _hatKnockWantedAt = 0;   // the hat is back on anyway
            }
        }

        bool CanKnockHat() => PED.IS_PED_HUMAN(_ped) && !PED.IS_PED_RAGDOLL(_ped) && !PED.IS_PED_IN_ANY_VEHICLE(_ped, false)
            && !PED.IS_PED_ON_MOUNT(_ped) && _koAt == 0;

        // Whether a pending hat order showed. The scan is ~80 native calls, so only while one is pending.
        public void CheckHat(long now)
        {
            if (_hatOffAt == 0 && _hatOnAt == 0 && _hatKnockWantedAt == 0) return;
            if (_hatKnockWantedAt != 0)
            {
                if (CanKnockHat() && Hats.Wearing(_ped))
                {
                    Hats.KnockOff(_ped);
                    _hatOffAt = now;
                    _hatKnockWantedAt = 0;
                }
                else if (now - _hatKnockWantedAt > 2000)
                {
                    _hatKnockWantedAt = 0;
                    CoopScript.Log($"hat: {_name} knock-off dropped, no hat on after 2 s");
                }
            }
            if (_hatOffAt != 0)
            {
                if (!Hats.Wearing(_ped)) { HatsOffShown++; _hatOffAt = 0; }
                else if (now - _hatOffAt > 1500) _hatOffAt = 0;   // the knock-off never took: no count
            }
            if (_hatOnAt != 0)
            {
                if (Hats.Wearing(_ped)) { HatsOnShown++; _hatOnAt = 0; }
                else if (now - _hatOnAt > 6000) _hatOnAt = 0;   // the look never brought it back: no count
            }
        }
        /// <summary>Testing (the in-game echo check): how the stand-in's weapon plays really ended.</summary>
        public int DrawsShown, HolstersShown, SwapsShown, WeaponPlaysGivenUp, WeaponPlaysCancelled;
        uint _actItem, _actState;   // the item use it last started (src/Mod/PartnerActions.cs)
        uint _reloadSaid;   // the weapon its reload was last logged for
        uint _reloadWeapon;    // the gun in its hand when this reload started
        long _reloadAt;        // when its gun was ordered up
        long _emptiedAt;       // when its clip was emptied (0: the gun isn't up yet)
        bool _reloadSeen;      // the game has started the reload
        const int TaskAimingGun = 357;   // active once the gun is up, on foot and in the saddle (seen in game, 1491.50)
        const int TaskSwapWeapon = 76;   // active while the game runs the draw/holster animation (probe, 09 Dec)

        // Keeps Follow from overwriting a TASK_GRAPPLE lunge with Peds.Steer before contact.
        public void HoldForGrapple(int ms) { _grappleHoldUntil = System.DateTime.UtcNow.Ticks + ms * System.TimeSpan.TicksPerMillisecond; _lastTaskMs = 0; }

        // Seated behind a rider (ride double): no orders, only the flash and bang of their shots.
        public void ShowShots(PlayerState s, long now)
        {
            if (!Exists) return;
            if (_aim.ShowShots(_ped, s, now))
            {
                ShotsShown++;   // a bullet left the gun here (testing: the echo counts these)
                if (_friendlyFire) MaybeFlashThreat(s);
            }
        }

        /// <summary>Bullets fired from this stand-in's gun, for the in-game echo check.</summary>
        public int ShotsShown;

        void MaybeFlashThreat(PlayerState s)
        {
            int me = PLAYER.PLAYER_PED_ID();
            if (!Peds.Exists(me)) return;
            var mePos = Peds.Position(me);
            bool aimedNear = (s.Pose & PoseFlags.Aiming) != 0 && Vec3.Distance(s.AimAt, CoopScript.ToNet(mePos)) < 5f;
            bool closeHip = (s.Pose & PoseFlags.Aiming) == 0 && Position.DistanceTo(mePos) < 40f;
            if (aimedNear || closeHip) FlashThreat(mePos);
        }

        // Flashes RDR2's red directional threat arc on the minimap edge pointing toward this stand-in.
        // BLIP_STYLE_ENEMY_PASSIVE_THREAT has BLIP_NULL sprite (no dot) and fades out over 3 s; placed at
        // 80 m along the attacker's direction so the rim activates even when they are inside radar range.
        public void FlashThreat(Vector3 mePos)
        {
            if (!Exists) return;
            var dir = Position - mePos;
            dir.Z = 0f;
            float len = dir.Length();
            if (len < 0.1f) return;
            Blips.Remove(ref _threatBlip);
            var edge = mePos + dir * (80f / len);
            _threatBlip = MAP.BLIP_ADD_FOR_COORDS(MISC.GET_HASH_KEY("BLIP_STYLE_ENEMY_PASSIVE_THREAT"), edge);
            if (_threatBlip != 0) Blips.Mine.Add(_threatBlip);
        }

        // Their emote (EmoteMenu.cs; the animation is loaded), as a secondary upper-body task: following, walking and
        // riding carry on under it, so Follow needn't know. Not while it lies down or sits in a vehicle, and never on an
        // animal stand-in ([Coop] AppearAs= can be any ped model): the gestures are for a human skeleton.
        public void PlayEmote(string dict, string clip, int ms)
        {
            if (!Exists || !PED.IS_PED_HUMAN(_ped) || PED.IS_PED_RAGDOLL(_ped) || PED.IS_PED_IN_ANY_VEHICLE(_ped, false)) return;
            TASK.TASK_PLAY_ANIM(_ped, dict, clip, 8f, -8f, ms, EmoteList.Flags, 0f, false, 0, false, "", false);
        }

        // vehicle: the local vehicle (real or copy) they sit in, 0 = none.
        public void Follow(PlayerState s, long now, int vehicle)
        {
            if (!Exists || Cutscenes.Scripted.Contains(_ped)) return;   // playing the host in a cutscene here
            if (_rope.Target != 0 && FollowLasso(s, now)) return;
            if (System.DateTime.UtcNow.Ticks < _grappleHoldUntil || PED.GET_PED_IS_BEING_GRAPPLED(_ped) || PED.GET_PED_GRAPPLE_STATE(_ped) > 0) { _lastTaskMs = 0; return; }
            if (WaitingHorses.TimeUp(_horse)) DeleteHorse();   // their horse waited ten minutes unridden
            ShowShots(s, now);
            if ((s.Flags & StateFlags.Downed) != 0)
            {
                // Down in their game: lie where they are, in the game's own knocked-out pose (the way
                // beat_duel_winner drops the loser). One order holds for the whole downed spell; a
                // ragdoll re-issued every 1.5 s stood them up and flopped them over again.
                if (Position.DistanceTo(CoopScript.ToGame(s.Position)) > 3f)
                {
                    ENTITY.SET_ENTITY_COORDS(_ped, CoopScript.ToGame(s.Position), false, false, false, false);
                    _koAt = 0;   // moved: give the pose again there
                }
                if (_koAt == 0)
                {
                    _koAt = now;
                    _koOk = true;
                    _koLogged = false;
                    _ko.Start(now);
                    TASK.TASK_KNOCKED_OUT(_ped, 60f, true);
                }
                else if (_ko.Due(now))
                {
                    // Checked every second for the whole spell: the game ends the pose by itself after a while,
                    // and a pose it dropped left them sitting up in the middle of being down. A model that never
                    // takes it (an animal AppearAs=) goes to the ragdoll below instead of being jerked every second.
                    int status = TASK.GET_SCRIPT_TASK_STATUS(_ped, MISC.GET_HASH_KEY("SCRIPT_TASK_KNOCKED_OUT"), true);
                    bool ragdoll = PED.IS_PED_RAGDOLL(_ped);
                    bool held = ragdoll || status <= 1;
                    var act = _ko.Check(now, held);
                    if (act == KoAction.Reissue) TASK.TASK_KNOCKED_OUT(_ped, 60f, true);
                    else if (act == KoAction.Fallback)
                    {
                        _koOk = false;
                        CoopScript.Log($"downed stand-in: knocked-out pose didn't take after {KnockoutWatch.MaxTries} tries (task {status}, ragdoll {ragdoll}); using ragdoll");
                    }
                    if (!_koLogged && now - _koAt > 1000)
                    {
                        // One line per downed spell: whether the pose took, for the log's readers.
                        _koLogged = true;
                        if (held) _koOk = true;
                        CoopScript.Log($"downed stand-in: knocked-out pose {(ragdoll ? "held" : status <= 1 ? "running" : "didn't take")} (task {status}, ragdoll {ragdoll}, given again {_ko.Reissues}x)");
                    }
                }
                if (!_koOk && now - _lastRagdollMs > 1500)
                {
                    _lastRagdollMs = now;
                    PED.SET_PED_TO_RAGDOLL(_ped, 2000, 2000, 0, false, false, null);
                }
                return;
            }
            if (_koAt != 0)
            {
                // Up again in their game: off the ground and following as usual. Immediate: a knocked-out
                // task that only got cleared would leave them lying, and Follow skips a ragdoll.
                _koAt = 0;
                _koOk = true;
                TASK.CLEAR_PED_TASKS_IMMEDIATELY(_ped, false, true);
                _lastTaskMs = 0;
            }
            if (vehicle != 0)
            {
                if (_wasMounted) Dismount();
                Peds.SitIn(_ped, vehicle, s.Seat);
                return;
            }
            if (PED.IS_PED_IN_ANY_VEHICLE(_ped, false))
            {
                TASK.CLEAR_PED_TASKS_IMMEDIATELY(_ped, false, true);
                _lastTaskMs = 0;
            }
            if (s.Mounted) { FollowMounted(s, now); return; }
            if (_wasMounted) Dismount();
            // A steer or aim order now would replace the swap kick and cut the animation short.
            if (_play.Playing) { _lastTaskMs = 0; return; }
            // One order at a time on foot: their scenario (they stand still by it), else a move that has
            // started, else their aim, else plain following. Skipping stance and aim meanwhile is safe: both reset after a pause.
            if (Visuals.Actions && PartnerActions.Play(_ped, s, ref _actItem, ref _actState)) { _lastTaskMs = 0; return; }   // eating, drinking: the game's own animation
            if (Visuals.Emotes && Emotes.Play(_ped, s, now, _act)) { _lastTaskMs = 0; return; }   // sitting, leaning...: not steered meanwhile
            if (Carried.PickingUp) { _lastTaskMs = 0; return; }   // let TASK_CARRIABLE attach a shoulder load before steering overrides it
            bool stance = _stance.Show(_ped, s, now);   // a move plays: Steer only snaps it if it falls far behind
            if (stance) { _lastTaskMs = now; _standing = false; }
            bool reloading = ShowReload(s, now, !stance, false);
            // The reload plays where they are: steering or the aim order would cancel it. A stand-in that
            // has fallen far behind is steered instead (walking and reloading cannot be one order anyway).
            if (reloading && Position.DistanceTo(CoopScript.ToGame(s.Position)) < Peds.TeleportDistance) { _lastTaskMs = 0; return; }
            if (!stance && _aim.OnFoot(_ped, s, now, ref _lastTaskMs)) return;   // aiming: its order walks it (a move that started plays out first)
            if (PED.IS_PED_RAGDOLL(_ped)) { _lastTaskMs = 0; return; }
            _lastTaskMs = Peds.Steer(_ped, s.Position, s.Velocity, s.Heading, false, true, _lastTaskMs, ref _standing, now);
        }

        // Their reload, on this screen: the gun comes up, its clip is emptied, and the game's own aim task loads it
        // round by round. TASK_RELOAD_WEAPON is no use for this: it drops the gun, waits 3 s with no animation and fills
        // the clip, while IS_PED_RELOADING says true all along. The clip is emptied only once the gun is up: in the
        // saddle an empty gun that is still down gets that same reload without an animation.
        // True while it plays, so the caller gives no other order. canStart: false while a stance move plays.
        bool ShowReload(PlayerState s, long now, bool canStart, bool mounted)
        {
            if (MissionProbe.InMissionScene || Cutscenes.Playing) return _reload.Playing;   // the scene takes no new native
            uint held = Peds.CurrentWeapon(_ped);
            bool ready = canStart && Visuals.Aiming && WEAPON.IS_WEAPON_A_GUN(held);
            bool done = _reload.Playing && ReloadDone(held, now);
            if (_reload.Update((s.Pose & PoseFlags.Reloading) != 0, ready, now, done))
            {
                _reloadWeapon = held;
                _reloadAt = now;
                _emptiedAt = 0;
                _reloadSeen = false;
                _aim.RaiseForReload(_ped, s, mounted);
            }
            else if (_reload.Playing && _emptiedAt == 0 && now - _reloadAt > 250   // the order has had time to start
                     && (TASK.GET_IS_TASK_ACTIVE(_ped, TaskAimingGun) || now - _reloadAt > 1500))
            {
                _emptiedAt = now;
                WEAPON.SET_AMMO_IN_CLIP(_ped, held, 0);
            }
            return _reload.Playing;
        }

        // The stand-in's own reload is over, never started, or its gun was swapped. Logged once per weapon: rounds going
        // in one after another are the proof that the animation plays (IS_PED_RELOADING is not).
        bool ReloadDone(uint held, long now)
        {
            if (held != _reloadWeapon) return true;
            if (_emptiedAt == 0) return false;
            if (PED.IS_PED_RELOADING(_ped))
            {
                _reloadSeen = true;
                int clip = ClipOf(held);
                if (clip > 0 && _reloadSaid != held)
                {
                    _reloadSaid = held;
                    CoopScript.Log($"reload shown for weapon {held:X8}: {clip} in the clip {now - _emptiedAt} ms after it was emptied, still loading");
                }
                return false;
            }
            return _reloadSeen || now - _emptiedAt > 500;
        }

        unsafe int ClipOf(uint weapon)
        {
            int ammo = -1;
            WEAPON.GET_AMMO_IN_CLIP(_ped, &ammo, weapon);
            return ammo;
        }

        static unsafe uint PvpGroup()
        {
            if (_pvpGroup != 0) return _pvpGroup;
            uint g = 0;
            PED.ADD_RELATIONSHIP_GROUP("COOP_PVP", &g);
            uint player = MISC.GET_HASH_KEY("PLAYER");
            PED.SET_RELATIONSHIP_BETWEEN_GROUPS(6, g, player);   // Hate both ways: red reticle, enemy threat and hit direction
            PED.SET_RELATIONSHIP_BETWEEN_GROUPS(6, player, g);
            return _pvpGroup = g;
        }

        public void SetFriendlyFire(bool on)
        {
            if (on == _friendlyFire || !Exists) return;
            _friendlyFire = on;
            _aim.AtPlayer = on;
            PED.SET_PED_CAN_BE_TARGETTED(_ped, on);
            PED.SET_PED_CONFIG_FLAG(_ped, 233, on);   // PCF_PedIsEnemyToPlayer
            PED.SET_PED_RELATIONSHIP_GROUP_HASH(_ped, on ? PvpGroup() : MISC.GET_HASH_KEY("PLAYER"));
            if (!on) Blips.Remove(ref _threatBlip);
            Blips.Remove(ref _blip);
            _blip = MAP.BLIP_ADD_FOR_ENTITY(MISC.GET_HASH_KEY(on ? "BLIP_STYLE_ENEMY" : "BLIP_STYLE_FRIENDLY"), _ped);
            if (_blip != 0) { if (!string.IsNullOrEmpty(_name)) MAP._SET_BLIP_NAME(_blip, _name); Blips.Note(_blip); }
        }

        // Damage our NPCs did to the puppet since the last call (our own shots
        // don't count), for that player to take.
        public int TakeHits(int myPed, out int bone, ICollection<int> ignoreAlso = null)
        {
            bone = 0;
            return _catchHits && Exists ? Peds.TakeTrapped(_ped, 0, myPed, out bone, ignoreAlso) : 0;
        }

        public void TakeHitsSplit(int myPed, out int npcDamage, out int myDamage, out int bone, ICollection<int> ignoreAlso = null)
        {
            npcDamage = 0; myDamage = 0; bone = 0;
            if (_catchHits && Exists) Peds.TakeTrappedSplit(_ped, myPed, out npcDamage, out myDamage, out bone, ignoreAlso);
        }

        // Arms or disarms the damage trap on their stand-in's horse, so our player's shots at it can be read back
        // with TakeHorseHits. Off, the horse is invincible as before. A horse spawned later takes the current state.
        public void SetHorseHurtable(bool on)
        {
            _horseHurtable = on;
            if (!Peds.Exists(_horse) || ENTITY.IS_ENTITY_DEAD(_horse)) return;   // a dead horse is never re-armed (FollowMounted spawns a new one)
            if (on == _horseArmed) return;
            if (on) Peds.ArmTrap(_horse);
            else
            {
                ENTITY.SET_ENTITY_INVINCIBLE(_horse, true);
                ENTITY.SET_ENTITY_CAN_BE_DAMAGED(_horse, false);
            }
            _horseArmed = on;
        }

        // Health our player took off their stand-in's horse since the last call (0 if none), for their game to take.
        // NPC damage is ignored: their horse here only mirrors what our player does to it.
        public int TakeHorseHits(int myPed, out int bone)
        {
            bone = 0;
            if (!_horseHurtable || !Peds.Exists(_horse) || ENTITY.IS_ENTITY_DEAD(_horse)) return 0;
            Peds.TakeTrappedSplit(_horse, myPed, out _, out int mine, out bone);
            return mine;
        }

        // Their game says the horse died: the trap would keep it up here, so let it die (FollowMounted respawns it).
        public bool KillHorse()
        {
            if (!Peds.Exists(_horse) || ENTITY.IS_ENTITY_DEAD(_horse)) return false;
            ENTITY.SET_ENTITY_INVINCIBLE(_horse, false);
            ENTITY.SET_ENTITY_CAN_BE_DAMAGED(_horse, true);
            ENTITY.SET_ENTITY_HEALTH(_horse, 0, 0);
            _horseArmed = false;
            return true;
        }

        void FollowMounted(PlayerState s, long now)
        {
            if (!Peds.Exists(_horse) || ENTITY.IS_ENTITY_DEAD(_horse) || _horseModel != s.MountModel || !WaitingHorses.CanCarry(_horse, s.MountPosition))
            {
                if (!Peds.TryLoad(s.MountModel)) return;   // non-blocking: wait for mount model to stream in
                DeleteHorse();
                _horse = Peds.TrySpawn(s.MountModel, CoopScript.ToGame(s.MountPosition), s.MountHeading);
                if (_horse == 0) return;
                StandInRegistry.Record(_horse, s.MountModel);
                _horseModel = s.MountModel;
                _horseArmed = false;
                if (_horseHurtable)
                {
                    Peds.ArmTrap(_horse);
                    _horseArmed = true;
                }
                else
                {
                    ENTITY.SET_ENTITY_INVINCIBLE(_horse, true);
                    ENTITY.SET_ENTITY_CAN_BE_DAMAGED(_horse, false);
                }
                _lastTaskMs = 0;
            }

            if (!_wasMounted || !PED.IS_PED_ON_MOUNT(_ped))
            {
                if (WaitingHorses.Take(_horse)) _lastTaskMs = 0;   // back on the horse that waited: steer it afresh
                PED.SET_PED_ONTO_MOUNT(_ped, _horse, -1, true);
                _wasMounted = true;
            }
            int me = PLAYER.PLAYER_PED_ID();
            bool carrying = PED.IS_PED_ON_MOUNT(me) && PED.GET_MOUNT(me) == _horse;
            if (carrying != _carrying)
            {
                _carrying = carrying;
                _lastTaskMs = 0;
                if (CarryGroup)
                {
                    if (carrying) PED.SET_PED_AS_GROUP_MEMBER(_ped, PLAYER.GET_PLAYER_GROUP(PLAYER.PLAYER_ID()));
                    else PED.REMOVE_PED_FROM_GROUP(_ped);
                }
                CoopScript.Log($"ride double: our player {(carrying ? "sits behind" : "left")} a partner's stand-in (steer {CarrySteer}{(CarryGroup ? ", in our group" : "")})");
            }
            if (carrying && CarrySteer == "none") { Unpace(); return; }
            if (carrying && CarrySteer == "rider")
            {
                Unpace();
                _aim.StopMounted(_ped);
                if (CatchUpCarried(me, s, now)) { _lastTaskMs = 0; return; }
                _lastTaskMs = Peds.SteerRider(_ped, s.MountPosition, s.Velocity, s.MountHeading, _lastTaskMs, ref _horseStanding, now);
                return;
            }
            _lastTaskMs = Peds.Steer(_horse, s.MountPosition, s.Velocity, s.MountHeading, true, true, _lastTaskMs, ref _horseStanding, now);
            // The gait barely steers a ridden horse: their speed and gap still pick it, while the task keeps the legs
            // going. The velocity nudge onto their position is off by default (pull 0): over three replays it did not
            // beat no nudge. Still available as `horsepace pull=`.
            if (!_paced)
            {
                PED.SET_PED_MOVE_RATE_OVERRIDE(_horse, 1f);   // clear any rate left from the first approach
                LastHorseRate = 1f;
                _paced = true;
            }
            float gap = HorsePace.SignedGap(CoopScript.ToNet(Peds.Position(_horse)), s.MountPosition, s.Velocity);
            LastHorseGait = Pace.Gait(s.Velocity.Length, gap);
            TASK.SET_PED_DESIRED_MOVE_BLEND_RATIO(_horse, LastHorseGait);
            if (!_carrying && Pace.Nudge(CoopScript.ToNet(Peds.Position(_horse)), s.MountPosition, s.Velocity, out var want))
            {
                var cur = ENTITY.GET_ENTITY_VELOCITY(_horse, 0);
                ENTITY.SET_ENTITY_VELOCITY(_horse, new Vector3(want.X, want.Y, cur.Z));
            }
            ShowReload(s, now, true, true);   // in the saddle too: the horse is steered, the rider is free to reload
            if (!_reload.Playing) _aim.Mounted(_ped, s, now);
        }

        long _carryFarSince = -1, _lastCarryCatchUp;

        // Our player sits behind them (ride double) and their horse here has fallen behind theirs (its rider's order
        // stalled on a fence, a rock, a wall): put it where theirs is, with us back in the seat behind. Moving a horse
        // by coordinates can leave a passenger behind: then we're sat on again.
        bool CatchUpCarried(int me, PlayerState s, long now)
        {
            var target = CoopScript.ToGame(s.MountPosition);
            float gap = Peds.Position(_horse).DistanceTo(target);
            if (!Riding.CatchUp(gap, ref _carryFarSince, _lastCarryCatchUp, now)) return false;
            _lastCarryCatchUp = now;
            RideDouble.CaughtUpAt = now;   // if the move throws us off anyway, the ride puts us back for a moment rather than ending
            ENTITY._SET_ENTITY_COORDS_AND_HEADING(_horse, target, s.MountHeading, false, false, false);
            if (!PED.IS_PED_ON_MOUNT(_ped) || PED.GET_MOUNT(_ped) != _horse) PED.SET_PED_ONTO_MOUNT(_ped, _horse, -1, true);
            if (PED.GET_MOUNT(me) != _horse) PED.SET_PED_ONTO_MOUNT(me, _horse, RideDouble.Seat, true);
            _horseStanding = false;
            CoopScript.Log($"ride double: their horse here was {gap:0.0} m behind theirs: caught up (we're {(PED.GET_MOUNT(me) == _horse ? "still" : "NOT")} behind them)");
            return true;
        }

        // The rate override only fits a horse being steered: a horse left standing or steered by the rider branch
        // moves at its normal pace again, once.
        void Unpace()
        {
            if (!_paced) return;
            _paced = false;
            LastHorseRate = 1f;
            if (Peds.Exists(_horse)) PED.SET_PED_MOVE_RATE_OVERRIDE(_horse, 1f);
        }

        void Dismount()
        {
            _wasMounted = false;
            Unpace();
            _aim.StopMounted(_ped);
            bool waits = Visuals.Horses && Peds.Exists(_horse);   // their horse stays where they left it
            if (waits) WaitingHorses.Leave(_ped, _horse);
            TASK.CLEAR_PED_TASKS_IMMEDIATELY(_ped, false, true);
            if (!waits) DeleteHorse();
            _lastTaskMs = 0;
        }

        void DeleteHorse()
        {
            Unpace();
            WaitingHorses.Take(_horse);
            RideDouble.LetGo(_horse);   // never with our player still sitting on it
            StandInRegistry.Remove(_horse);
            Peds.Delete(_horse);
            _horse = 0;
            _horseModel = 0;
        }

        public void Delete()
        {
            EndLasso(_rope.Target);
            Carried.Delete();
            Blips.Remove(ref _threatBlip);
            Blips.Remove(ref _blip);
            DeleteHorse();
            StandInRegistry.Remove(_ped);
            Peds.Delete(_ped);
            _ped = 0;
        }
    }
}
