// Our own state as parts and events (plan step 3.2): the owner side of the new sync core. The parts go
// behind the fixed PlayerState fields of the same State packet, so nothing new has to be recognised by the
// relay and an older reader simply stops before them.
using System;
using System.Collections.Generic;
using RDR2;
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    public partial class CoopScript
    {
        readonly NetEntities _entities = new NetEntities();   // net ids we own
        readonly PartCache _parts = new PartCache();          // what was last sent, part by part
        ushort _myNetId, _myHorseNetId;
        uint _eventSeq;
        uint _partsOutfit;                                    // our look's signature, from the look block
        readonly HatWatch _hatWatch = new HatWatch();         // our hat, off or back on, once per change
        int _countedHat;                                      // the dropped hat already counted as knocked off
        bool _netIdWarned;

        StateExtras CaptureParts(Ped me, PlayerState s, long now)
        {
            if (_link == null) return null;
            if (_myNetId == 0)
            {
                _myNetId = _entities.Add(_link.MyId, EntityKind.Ped, now);
                if (_myNetId == 0 && !_netIdWarned)
                {
                    _netIdWarned = true;
                    Log($"parts: no net id for player {_link.MyId} (a session id above {NetEntities.MaxOwners} has no room in one)");
                }
            }
            if (_myNetId == 0) return null;

            var x = new StateExtras { SelfId = _myNetId, Origin = s.Position };
            AddTransform(x, _myNetId, s.Position, s.Velocity, s.Heading, (byte)(s.Mounted ? 1 : 0), now);
            AddAim(x, me, s, now);
            AddHealth(x, me, s, now);
            AddWeapon(x, me, s, now);
            ScanHat(x, me, now);
            AddLooks(x, s, now);
            AddRide(x, s, now);
            AddTask(x, now);
            AddEvents(x, me, s, now);
            _owned?.AddVehicleLooks(x);
            _owned?.AddVehicleDamage(x);
            return x;
        }

        ushort NetIdOfPlayer(byte id) => _netIdOfPlayer.TryGetValue(id, out ushort n) ? n : (ushort)0;

        bool TackleBlocked => _down.IsDown || Activities.Busy || MissionProbe.InMissionScene || Cutscenes.Playing;

        // The grapple we hold, if any (sync step 4): the victim's game starts or ends its side from this when an
        // event is lost. Sent on change and every second like any Task part.
        void AddTask(StateExtras x, long now)
        {
            var p = _tackle.LeadTask(NetIdOfPlayer);
            var body = new byte[PartCodec.Size(PartKind.Task)];
            PartCodec.Write(body, 0, PartKind.Task, ref p);
            Add(x, _myNetId, PartKind.Task, body, now);
        }

        void AddTransform(StateExtras x, ushort entity, Vec3 at, Vec3 velocity, float heading, byte state, long now)
        {
            var p = TransformPart.From(at.X, at.Y, at.Z, velocity.X, velocity.Y, velocity.Z, heading, state);
            var body = new byte[PartCodec.Size(PartKind.Transform)];
            PartCodec.Write(body, 0, PartKind.Transform, ref p, x.Origin);
            Add(x, entity, PartKind.Transform, body, now);
        }

        void AddAim(StateExtras x, Ped me, PlayerState s, long now)
        {
            // The aim point is what we aim at or along the camera; the part keeps it as angles from our heading.
            var eye = EyeAt(me, s);
            AimMath.Angles(eye, s.AimAt, s.Heading, out float yaw, out float pitch);
            var p = AimPart.From(yaw, pitch, TargetId(s.AimAt), (s.Pose & PoseFlags.Aiming) != 0, s.Weapon != 0);
            var body = new byte[PartCodec.Size(PartKind.Aim)];
            PartCodec.Write(body, 0, PartKind.Aim, ref p);
            Add(x, _myNetId, PartKind.Aim, body, now);
        }

        // Where the aim starts: the head bone, or a little above the body when the bone can't be read. Taking
        // it from the body itself tilts the pitch by several degrees for anything not right at eye level.
        Vec3 EyeAt(Ped me, PlayerState s)
        {
            if (Peds.Exists(me.Handle))
            {
                int bone = ENTITY.GET_ENTITY_BONE_INDEX_BY_NAME(me.Handle, "SKEL_Head");
                if (bone >= 0)
                {
                    var at = ToNet(ENTITY.GET_WORLD_POSITION_OF_ENTITY_BONE(me.Handle, bone));
                    if (at.Length > 0.01f) return at;
                }
            }
            return s.Position + new Vec3(0f, 0f, 0.6f);
        }

        // A target is only a net id for another player; anything else (an NPC, a spot on the ground) is
        // angles alone until NPCs have ids in step 5.
        readonly Dictionary<byte, ushort> _netIdOfPlayer = new Dictionary<byte, ushort>();   // from each peer's block

        ushort TargetId(Vec3 aimAt)
        {
            int target = AimSender.LastTarget;
            if (target == 0) return 0;
            foreach (var kv in _remotes)
                if (kv.Value.Puppet != null && kv.Value.Puppet.Exists && kv.Value.Puppet.Handle == target
                    && _netIdOfPlayer.TryGetValue(kv.Key, out ushort id)) return id;
            return 0;
        }

        void AddHealth(StateExtras x, Ped me, PlayerState s, long now)
        {
            int percent = s.Health * 100 / 255;
            bool downed = (s.Flags & StateFlags.Downed) != 0;
            bool dead = (s.Flags & StateFlags.Dead) != 0;
            bool ragdoll = Peds.Exists(me.Handle) && PED.IS_PED_RAGDOLL(me.Handle);
            var p = HealthPart.From(percent, downed, dead, ragdoll, downed);
            var body = new byte[PartCodec.Size(PartKind.Health)];
            PartCodec.Write(body, 0, PartKind.Health, ref p);
            Add(x, _myNetId, PartKind.Health, body, now);
        }

        void AddWeapon(StateExtras x, Ped me, PlayerState s, long now)
        {
            // Read per attach point with GET_CURRENT_PED_WEAPON, never GET_PED_WEAPON_GUID_AT_ATTACH_POINT
            // (it writes a 32-byte guid). A stand-in that isn't here yet carries nothing.
            uint slots = Peds.Exists(me.Handle)
                ? WeaponPart.SlotMask(pt => AtPoint(me.Handle, pt), pt => WEAPON.GET_CURRENT_PED_WEAPON_ENTITY_INDEX(me.Handle, pt) != 0)
                : 0;
            var p = WeaponPart.From(s.Weapon, slots, (s.Pose & PoseFlags.Reloading) != 0);
            var body = new byte[PartCodec.Size(PartKind.Weapon)];
            PartCodec.Write(body, 0, PartKind.Weapon, ref p);
            Add(x, _myNetId, PartKind.Weapon, body, now);
        }

        static unsafe uint AtPoint(int ped, int point)
        {
            uint h = 0;
            return WEAPON.GET_CURRENT_PED_WEAPON(ped, &h, false, point, false) ? h : 0u;
        }

        void AddLooks(StateExtras x, PlayerState s, long now)
        {
            if (_partsOutfit == 0) return;   // the look block hasn't read our clothes yet
            var p = LooksPart.From(s.PedModel, _partsOutfit, _hatWatch.HatOn, false, _hatWatch.KnockedOff);
            var body = new byte[PartCodec.Size(PartKind.Looks)];
            PartCodec.Write(body, 0, PartKind.Looks, ref p);
            Add(x, _myNetId, PartKind.Looks, body, now);
        }

        void AddRide(StateExtras x, PlayerState s, long now)
        {
            if (!s.Mounted || s.MountModel == 0)
            {
                if (_myHorseNetId != 0)
                {
                    _entities.Remove(_myHorseNetId);
                    _parts.Forget(_myHorseNetId);
                    _myHorseNetId = 0;
                }
                var none = RidePart.From(0, 0);
                var empty = new byte[PartCodec.Size(PartKind.Ride)];
                PartCodec.Write(empty, 0, PartKind.Ride, ref none);
                Add(x, _myNetId, PartKind.Ride, empty, now);
                return;
            }
            if (_myHorseNetId == 0) _myHorseNetId = _entities.Add(_link.MyId, EntityKind.Horse, now);
            if (_myHorseNetId == 0) return;
            // The horse is its own entity with its own place; the part only says who is on it and where.
            AddTransform(x, _myHorseNetId, s.MountPosition, s.Velocity, s.MountHeading, 1, now);
            var p = RidePart.From(_myHorseNetId, 0);
            var body = new byte[PartCodec.Size(PartKind.Ride)];
            PartCodec.Write(body, 0, PartKind.Ride, ref p);
            Add(x, _myNetId, PartKind.Ride, body, now);
        }

        // Our hat, read four times a second: a hat gone from the head with its dropped object nearby was knocked
        // off (the look also changes, so it is re-dressed on the stand-in); a wardrobe change is left to the look.
        void ScanHat(StateExtras x, Ped me, long now)
        {
            if (!_hatWatch.Due(now) || !Peds.Exists(me.Handle)) return;
            bool wearing = Hats.Wearing(me.Handle);
            int hat = Hats.Dropped(me.Handle);
            // An old hat still lying near us must not make a wardrobe change look like a knock-off: only a
            // dropped hat we haven't counted yet counts.
            bool droppedNear = hat != 0 && hat != _countedHat && Peds.Position(hat).DistanceTo(me.Position) <= 3f;
            var change = _hatWatch.Scan(wearing, droppedNear, now);
            if (change == HatChange.None) return;
            if (change == HatChange.Off) _countedHat = hat;
            AddEvent(x, new SyncEvent { Kind = change == HatChange.Off ? SyncEventKind.PropOff : SyncEventKind.PropOn, Entity = _myNetId, TimeMs = (int)now });
        }

        // Shots and the weapon in the hand: what a frame-by-frame comparison can't tell from the state alone.
        int _lastShotsSent = -1;
        uint _lastWeaponSent;
        bool _weaponPrimed;

        void AddEvents(StateExtras x, Ped me, PlayerState s, long now)
        {
            if (_lastShotsSent < 0) _lastShotsSent = s.Shots;
            int shots = Shots.NewShots(_lastShotsSent, s.Shots);
            _lastShotsSent = s.Shots;
            for (int i = 0; i < shots && i < 8; i++)
            {
                GunRay(me.Handle, out Vec3 from, out Vec3 dir);
                if (dir.Length < 0.01f)
                {
                    var eye = EyeAt(me, s);
                    var to = new Vec3(s.AimAt.X - eye.X, s.AimAt.Y - eye.Y, s.AimAt.Z - eye.Z);
                    float len = to.Length;
                    dir = len < 0.01f ? new Vec3(0f, 1f, 0f) : new Vec3(to.X / len, to.Y / len, to.Z / len);
                }
                AddEvent(x, new SyncEvent { Kind = SyncEventKind.Shot, Entity = _myNetId, Weapon = s.Weapon, Origin = from, Direction = dir, TimeMs = (int)now });
            }
            if (!_weaponPrimed)
            {
                // Joining with a gun already out is not a draw: only a later change is one.
                _weaponPrimed = true;
                _lastWeaponSent = s.Weapon;
            }
            else if (s.Weapon != _lastWeaponSent)
            {
                var kind = s.Weapon == 0 ? SyncEventKind.Holster : SyncEventKind.Draw;
                AddEvent(x, new SyncEvent { Kind = kind, Entity = _myNetId, Weapon = s.Weapon, TimeMs = (int)now });
                _lastWeaponSent = s.Weapon;
            }
            AddTackleEvents(x);
        }

        void AddTackleEvents(StateExtras x)
        {
            foreach (var e in _tackle.Outbox) AddEvent(x, e);
            _tackle.Outbox.Clear();
            foreach (var e in _ropes.Outbox) AddEvent(x, e);
            _ropes.Outbox.Clear();
            foreach (var e in _mounts.Outbox) AddEvent(x, e);
            _mounts.Outbox.Clear();
        }

        void AddEvent(StateExtras x, SyncEvent e) => x.Events.Add(new EventBlob { Seq = ++_eventSeq, Payload = SyncEventCodec.Write(e) });

        void Add(StateExtras x, ushort entity, PartKind kind, byte[] body, long now)
        {
            if (_parts.Due(entity, kind, body, now)) x.Parts.Add(new PartBlob { Entity = entity, Kind = kind, Body = body });
        }

        // The barrel of the gun in a ped's hand: where it points and where the bullet leaves.
        //
        // The direction is the weapon entity's forward axis, read from its matrix.
        // ENTITY.GET_ENTITY_FORWARD_VECTOR on a weapon returns that entity's right axis instead, which
        // sits a quarter turn from the barrel of an aimed gun: a copy aiming square to its body read 90
        // degrees off its own aim point while the matrix forward sat 4-5 degrees from it (probe
        // [DEBUG-b7c1], 09 Dec; it matched the matrix's first axis to a tenth of a degree on three
        // lines). Verified on two handguns; a long gun or bow is still to be measured.
        internal static unsafe bool GunRay(int ped, out Vec3 from, out Vec3 dir)
        {
            from = new Vec3(0, 0, 0); dir = new Vec3(0, 0, 0);
            if (!Peds.Exists(ped)) return false;
            int gun = WEAPON.GET_CURRENT_PED_WEAPON_ENTITY_INDEX(ped, 0);
            if (!Peds.Exists(gun)) return false;
            Vector3 right, fwd, up, at;
            ENTITY.GET_ENTITY_MATRIX(gun, &right, &fwd, &up, &at);
            if (fwd.Length() < 0.1f) return false;
            dir = ToNet(fwd);
            int muzzle = ENTITY.GET_ENTITY_BONE_INDEX_BY_NAME(gun, "Gun_Muzzle");
            from = muzzle >= 0 ? ToNet(ENTITY.GET_WORLD_POSITION_OF_ENTITY_BONE(gun, muzzle)) : ToNet(Peds.Position(ped));
            return true;
        }

        void ResetParts()
        {
            _entities.Clear();
            _parts.Clear();
            _myNetId = _myHorseNetId = 0;
            _eventSeq = 0;
            _lastShotsSent = -1;
            _lastWeaponSent = 0;
            _weaponPrimed = false;
            _netIdOfPlayer.Clear();
        }
    }
}
