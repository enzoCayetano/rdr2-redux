// Testing only ([Testing] SyncEcho=Yes, plan step 3.1): our own player state goes out through a simulated
// link and is played back on a stand-in beside us, so drift, aim error and shots can be measured without a
// second player. The stand-in is ours alone: nothing here is sent to anyone.
//
// The bytes are a real State packet, so the same encode and decode run as for a peer.
using System;
using System.Collections.Generic;
using RDR2;
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    sealed class Echo
    {
        public static bool On;
        const int SpawnRetryMs = 500;

        readonly NetSim _net = new NetSim(11);
        readonly Interpolator _interp = new Interpolator(70);
        readonly JitterBuffer _jitter = new JitterBuffer();   // the real path drives the delay from this too
        readonly DriftStats _drift = new DriftStats();
        readonly List<byte[]> _arrived = new List<byte[]>();
        Puppet _puppet;
        Vec3 _offset;
        long _spawnMs, _lastTickMs, _downedMs, _downedHeldMs, _aimLogMs;
        int _shotsAt = -1, _copyShots;
        uint _weaponAt, _appliedWeapon;
        readonly float[] _aimWindow = new float[32];
        int _aimAt, _aimCount;

        // The last 32 aim errors, as a median and a share over 5 degrees.
        void AddAimSample(float deg)
        {
            _aimWindow[_aimAt] = deg;
            _aimAt = (_aimAt + 1) % _aimWindow.Length;
            if (_aimCount < _aimWindow.Length) _aimCount++;
        }

        float AimMedian()
        {
            if (_aimCount == 0) return -1f;
            var copy = new float[_aimCount];
            System.Array.Copy(_aimWindow, copy, _aimCount);
            System.Array.Sort(copy);
            return copy[_aimCount / 2];
        }

        float Over5()
        {
            if (_aimCount == 0) return -1f;
            int over = 0;
            for (int i = 0; i < _aimCount; i++) if (_aimWindow[i] > 5f) over++;
            return over * 100f / _aimCount;
        }

        public int Sends, Arrivals, PartCount, EventCount;
        public float Drift;
        public float AimErrorDeg = -1f, AimErrorMaxDeg;
        public float AimPlaybackDeg = -1f;
        public int ShotsSent, ShotsShown, WeaponChanges;
        public int BufferMs { get { return _interp.DelayMs; } }

        public void Push(PlayerState s, StateExtras extras, long now)
        {
            if (!On) return;
            var moved = s;
            moved.Position = s.Position + _offset;
            moved.MountPosition = s.MountPosition + _offset;
            moved.AimAt = s.AimAt + _offset;   // the copy aims at the spot we aim at, not one a metre to the side
            if (extras != null)
            {
                var origin = extras.Origin;
                try { extras.Origin = origin + _offset; _net.Send(Protocol.State(moved, extras), now); }
                finally { extras.Origin = origin; }   // the shared object is also what the real peers get
            }
            else _net.Send(Protocol.State(moved), now);
            Sends++;
        }

        /// <summary>Every frame: deliver what arrived, then drive the stand-in from it.</summary>
        public void Tick(Ped me, long now)
        {
            if (!On || me == null || !me.Exists()) return;
            float dt = _lastTickMs == 0 ? 0f : now - _lastTickMs;
            _lastTickMs = now;

            _net.Pump(now, _arrived);
            foreach (var bytes in _arrived)
            {
                var p = Protocol.Read(bytes, bytes.Length);
                if (p == null || p.Type != PacketType.State) continue;
                if (p.Extras != null) { PartCount += p.Extras.Parts.Count; EventCount += p.Extras.Events.Count; }
                _jitter.Push(now, false);
                _interp.DelayMs = (int)_jitter.DelayMs;   // the same rules the real per-partner loop uses
                if (_interp.Push(p.State, now)) Arrivals++;
            }

            if (_puppet == null || !_puppet.Exists || _puppet.PedModel != ENTITY.GET_ENTITY_MODEL(me.Handle))
            {
                if (now < _spawnMs) return;
                _spawnMs = now + SpawnRetryMs;
                _puppet?.Delete();
                Respawn(me, now);
                return;
            }
            if (!_interp.HasData) return;

            var s = _interp.Sample(now);
            // What the real path does before Follow: the gun in their hand, so it can aim and fire here.
            if (s.Weapon != _appliedWeapon && _puppet.ShowWeapon(s.Weapon, now)) _appliedWeapon = s.Weapon;
            _puppet.Follow(s, now, 0);
            Measure(me, s, now, dt);
        }

        void Respawn(Ped me, long now)
        {
            // A metre to our right: close enough that the old path takes it for standing still and holds the
            // aim order (it walks a copy further away toward us instead), and out of our own body.
            var here = CoopScript.ToNet(me.Position);
            var right = CoopScript.ToNet(me.RightVector);
            _offset = new Vec3(right.X * 1f, right.Y * 1f, 0f);
            var at = CoopScript.ToGame(here + _offset);
            _puppet = Puppet.Spawn(ENTITY.GET_ENTITY_MODEL(me.Handle), ENTITY.GET_ENTITY_MODEL(me.Handle), at, me.Heading, "echo");
            _appliedWeapon = 0;
            _copyShots = 0;
            if (_puppet != null)
            {
                // Beside each other with no collision: a metre apart we would otherwise shove the copy while walking.
                ENTITY.SET_ENTITY_NO_COLLISION_ENTITY(_puppet.Handle, me.Handle, false);
                ENTITY.SET_ENTITY_NO_COLLISION_ENTITY(me.Handle, _puppet.Handle, false);
            }
            _interp.Clear();   // only states sent from the spawn place on: drift starts from a known offset
            _jitter.Reset();
            if (_puppet != null) CoopScript.Log($"echo: stand-in at {at.X:0.#},{at.Y:0.#},{at.Z:0.#} (lat {_net.LatencyMs} ms, jitter {_net.JitterMs} ms, loss {_net.LossPct}%)");
        }

        void Measure(Ped me, PlayerState s, long now, float dt)
        {
            // Horizontal only: the offset is horizontal, so a slope's height difference is not drift.
            var target = CoopScript.ToGame(s.Position);
            float dx = _puppet.Position.X - target.X;
            float dy = _puppet.Position.Y - target.Y;
            Drift = (float)Math.Sqrt(dx * dx + dy * dy);
            _drift.Add(Drift, s.Velocity.Length, now);

            // Shots: what we counted against the bullets that left the copy's gun.
            if (_shotsAt < 0) _shotsAt = s.Shots;
            else
            {
                ShotsSent += Shots.NewShots(_shotsAt, s.Shots);
                _shotsAt = s.Shots;
            }
            int ped = _puppet.Handle;
            int fired = _puppet.ShotsShown - _copyShots;
            if (fired > 0) { ShotsShown += fired; _copyShots = _puppet.ShotsShown; }

            if (s.Weapon != _weaponAt) { if (_weaponAt != 0) WeaponChanges++; _weaponAt = s.Weapon; }

            // Aim: the two guns' own directions, over a rolling window so one draw transient, one recoil or
            // one flicker of the aim flag cannot move the number.
            AimErrorDeg = -1f;
            Aiming = (s.Pose & PoseFlags.Aiming) != 0;
            if (Aiming && s.Weapon != 0 && Peds.Exists(ped)
                && CoopScript.GunRay(me.Handle, out Vec3 mine, out Vec3 mdir)
                && CoopScript.GunRay(ped, out Vec3 theirs, out Vec3 tdir))
            {
                float both = mdir.Length * tdir.Length;
                if (both > 0.0001f)
                {
                    float dot = (mdir.X * tdir.X + mdir.Y * tdir.Y + mdir.Z * tdir.Z) / both;
                    if (dot > 1f) dot = 1f;
                    if (dot < -1f) dot = -1f;
                    AimErrorDeg = (float)(Math.Acos(dot) * 180.0 / Math.PI);
                    AddAimSample(AimErrorDeg);
                    if (AimErrorDeg > AimErrorMaxDeg) AimErrorMaxDeg = AimErrorDeg;
                    if (AimErrorDeg > 20f && now - _aimLogMs > 2000)
                    {
                        _aimLogMs = now;
                        CoopScript.Log($"echo: aim off by {AimErrorDeg:0.0} deg (ours {mdir}, theirs {tdir}, " +
                            $"guns {Peds.CurrentWeapon(me.Handle):X8}/{Peds.CurrentWeapon(ped):X8})");
                    }
                }
            }

            // Downed: whether the copy keeps the knocked-out pose for the whole spell.
            if ((s.Flags & StateFlags.Downed) != 0)
            {
                _downedMs += (long)dt;
                if (Peds.Exists(ped)
                    && (TASK.GET_SCRIPT_TASK_STATUS(ped, MISC.GET_HASH_KEY("SCRIPT_TASK_KNOCKED_OUT"), true) <= 1
                        || PED.IS_PED_RAGDOLL(ped)))
                    _downedHeldMs += (long)dt;
            }
            else _downedMs = _downedHeldMs = 0;
        }

        // The barrel direction of the gun in a ped's hand, as its own weapon entity points.

        public long DownedMs { get { return _downedMs; } }
        public long DownedHeldMs { get { return _downedHeldMs; } }
        public bool Aiming;
        public float AimMedianDeg { get { return AimMedian(); } }
        public float AimOver5Pct { get { return Over5(); } }
        public int AimSamples { get { return _aimCount; } }
        public float DriftMovingP95 { get { return _drift.P95(DriftPhase.Moving); } }
        public float DriftMovingMax { get { return _drift.Max(DriftPhase.Moving); } }
        public float DriftSettleWorst { get { return _drift.SettleWorst; } }
        public float DriftStillP95 { get { return _drift.P95(DriftPhase.Still); } }
        public int DriftSamples { get { return _drift.Count(DriftPhase.Moving) + _drift.Count(DriftPhase.Settling) + _drift.Count(DriftPhase.Still); } }
        public int Ped { get { return _puppet != null && _puppet.Exists ? _puppet.Handle : 0; } }
        public int InFlight { get { return _net.InFlightCount; } }
        public int LatencyMs { get { return _net.LatencyMs; } }
        public int JitterMs { get { return _net.JitterMs; } }
        public int LossPct { get { return _net.LossPct; } }
        public void Sim(int lat, int jitter, int loss) { _net.LatencyMs = lat; _net.JitterMs = jitter; _net.LossPct = loss; }

        public void Reset()
        {
            _drift.Clear(); AimErrorMaxDeg = 0f; ShotsSent = ShotsShown = 0; WeaponChanges = 0;
            Sends = Arrivals = PartCount = EventCount = 0; _downedMs = _downedHeldMs = 0;
            _aimAt = _aimCount = 0;
            CoopScript.Log("echo: counters reset");
        }

        public void Clear()
        {
            _puppet?.Delete();
            _puppet = null;
            _net.Clear();
            _interp.Clear();
            _jitter.Reset();
            _drift.Clear();
            _shotsAt = -1;
            _weaponAt = 0;
            _appliedWeapon = 0;
            _copyShots = 0;
            _offset = new Vec3(0, 0, 0);
            PartCount = EventCount = 0;
        }
    }
}
