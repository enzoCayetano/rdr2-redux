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
        readonly DriftStats _horseDrift = new DriftStats();   // the copy's horse against the horse's own part (step 3.7)
        readonly List<byte[]> _arrived = new List<byte[]>();
        Puppet _puppet;
        Vec3 _offset;
        long _spawnMs, _lastTickMs, _downedMs, _downedHeldMs, _aimLogMs, _driftAt, _aimAt;
        int _shotsAt = -1, _copyShots;
        int _copyDraws, _copyHolsters, _copySwaps, _copyGivenUp, _copyCancelled;
        int _copyHatsOff, _copyHatsOn;
        uint _weaponAt, _appliedWeapon;
        uint _eventSeq, _latestWeapon;
        long _weaponTryMs;
        long _hatAt;   // when HatMatch was last read
        int _leaked;   // a copy leaked on purpose for `echo dropleak` (dev tooling)

        // The horse as its own entity (step 3.7): where the state's mount was last frame, when the copy was
        // told to mount, and the last horse pair that was told not to collide with each other.
        Vec3 _mountPrev;
        bool _mountPrevSet, _mountedSeen;
        long _mountedAt;
        int _noCollideHorse, _noCollideMine;
        public float HorseRideM, MountedMs, RiderOffMs;

        // The last 1024 aim samples, as a median and a share over 5 degrees; sampled at 20 Hz, so a
        // window covers 51 s and one read judges a whole hold and sweep, not the last half second.
        // Two of them: what the copy's gun does against our live gun (end to end), and against the
        // aim point it was given (playback only).
        sealed class AimWindow
        {
            readonly float[] _v = new float[1024];
            int _at, _count;
            public void Add(float deg) { _v[_at] = deg; _at = (_at + 1) % _v.Length; if (_count < _v.Length) _count++; }
            public void Clear() { _at = 0; _count = 0; }
            public int Count { get { return _count; } }
            public float Median()
            {
                if (_count == 0) return -1f;
                var copy = new float[_count];
                Array.Copy(_v, copy, _count);
                Array.Sort(copy);
                return copy[_count / 2];
            }
            public float Over5Pct()
            {
                if (_count == 0) return -1f;
                int over = 0;
                for (int i = 0; i < _count; i++) if (_v[i] > 5f) over++;
                return over * 100f / _count;
            }
        }

        readonly AimWindow _aimEndToEnd = new AimWindow(), _aimPlayback = new AimWindow();

        public int Sends, Arrivals, PartCount, EventCount;
        public float Drift;
        public float AimErrorDeg = -1f, AimErrorMaxDeg;
        public float AimPlaybackDeg = -1f;
        public int ShotsSent, ShotsShown, WeaponChanges;
        public int DrawsSent, HolstersSent, DrawsShown, HolstersShown, SwapsShown, WeaponPlaysGivenUp, WeaponPlaysCancelled;
        public int HatOffSent, HatOnSent, HatOffShown, HatOnShown;
        public int PunchesSent, PunchesArrived, GrappleEventsSent;   // sync step 4: punches reach the copy (no swing recipe yet)
        public bool HatMatch;   // the copy's head agrees with ours (read at most every 250 ms)
        public int BufferMs { get { return _interp.DelayMs; } }

        readonly EchoTape _tape = new EchoTape();
        bool _recording, _replaying, _recStarted;
        int _tapeAt, _tapeDue;
        long _recMs, _tapeStart;
        public const string TapePath = "scripts\\RDR2Coop.echotape";

        public void Push(PlayerState s, StateExtras extras, long now)
        {
            if (!On || _replaying) return;   // a replay drives the copy instead
            var moved = s;
            moved.Position = s.Position + _offset;
            moved.MountPosition = s.MountPosition + _offset;
            moved.AimAt = s.AimAt + _offset;   // the copy aims at the spot we aim at, not one a metre to the side
            byte[] bytes;
            if (extras != null)
            {
                // What went out, for the echo check: the receiver counts the same Draw and Holster events.
                // Only a drawn gun can animate (Puppet.CanAnimate): a knife, lasso, bow or throwable is equipped instantly.
                foreach (var blob in extras.Events)
                    if (SyncEventCodec.TryRead(blob.Payload, out var e))
                    {
                        if (e.Kind == SyncEventKind.Draw && WEAPON.IS_WEAPON_A_GUN(e.Weapon) && !WEAPON.IS_WEAPON_BOW(e.Weapon)) DrawsSent++;
                        else if (e.Kind == SyncEventKind.Holster) HolstersSent++;
                        else if (e.Kind == SyncEventKind.PropOff) HatOffSent++;
                        else if (e.Kind == SyncEventKind.PropOn) HatOnSent++;
                        else if (e.Kind == SyncEventKind.Punch) PunchesSent++;
                        else if (e.Kind == SyncEventKind.GrappleStart || e.Kind == SyncEventKind.GrappleEnd) GrappleEventsSent++;
                    }
                var origin = extras.Origin;
                try { extras.Origin = origin + _offset; bytes = Protocol.State(moved, extras); }
                finally { extras.Origin = origin; }   // the shared object is also what the real peers get
            }
            else bytes = Protocol.State(moved);
            if (_recording)
            {
                int dt = _recStarted ? (int)(now - _recMs) : 0;   // the first frame has no gap before it
                _recStarted = true;
                _recMs = now;
                _tape.Add(dt, bytes);
            }
            _net.Send(bytes, now);
            Sends++;
        }

        /// <summary>Starts recording every packet the echo sends, from now.</summary>
        public void StartRecording()
        {
            _tape.Clear();
            _recording = true;
            _replaying = false;
            _recStarted = false;
            _recMs = 0;
            CoopScript.Log("echo: recording every packet it sends; 'echo save' writes the walk");
        }

        public void SaveRecording()
        {
            if (_tape.Frames.Count == 0) { CoopScript.Log("echo: nothing recorded yet"); return; }
            if (_tape.Frames.Count > 10 && _tape.EndMs < 1000)
            {
                // The timestamps, not the packets, are what a replay needs: a tape of thousands of frames
                // that lasts no time at all cannot be replayed and must not be saved as if it could.
                CoopScript.LogError($"echo: {_tape.Frames.Count} packets recorded over {_tape.EndMs} ms: the timestamps are broken, nothing saved");
                return;
            }
            _recording = false;
            _tape.Save(TapePath);
            CoopScript.Log($"echo: recorded {_tape.Frames.Count} packets over {_tape.EndMs / 1000.0:0.0} s in {TapePath}");
        }

        /// <summary>Plays the recorded walk into the copy again. False when there is nothing to play.</summary>
        public bool StartReplay(long now)
        {
            var tape = EchoTape.Load(TapePath);
            if (tape.Frames.Count == 0) { CoopScript.Log($"echo: no recording at {TapePath}"); return false; }
            _tape.Clear();
            foreach (var f in tape.Frames) _tape.Add(f.DtMs, f.Packet);
            _recording = false;
            _replaying = true;
            _tapeAt = 0;
            _tapeDue = 0;
            _tapeStart = now;
            // The tape's sender times are older than the live packets already in the interpolator, so without
            // this most of the tape was rejected as out of order (1020 of 2421 accepted on the second replay).
            _interp.Clear();
            // Live packets still in the simulated link would land after the clear with today's newer sequence
            // numbers, and the interpolator would then refuse a tape recorded earlier in the same session.
            _net.Clear();
            _jitter.Reset();
            _latestWeapon = 0;
            _eventSeq = 0;
            _mountPrevSet = false;
            CoopScript.Log($"echo: replaying {_tape.Frames.Count} packets over {_tape.EndMs / 1000.0:0.0} s");
            return true;
        }

        public bool Recording { get { return _recording; } }
        public bool Replaying { get { return _replaying; } }
        public int TapeFrames { get { return _tape.Frames.Count; } }
        public int TapeEndMs { get { return _tape.EndMs; } }

        /// <summary>Every frame: deliver what arrived, then drive the stand-in from it.</summary>
        public void Tick(Ped me, long now)
        {
            if (!On || me == null || !me.Exists()) return;
            float dt = _lastTickMs == 0 ? 0f : now - _lastTickMs;
            _lastTickMs = now;

            if (_replaying)
            {
                // The recorded walk goes out through the same simulated link, so latency, jitter and loss
                // are the same as for a live run.
                while (_tapeAt < _tape.Frames.Count && _tapeDue <= now - _tapeStart)
                {
                    _net.Send(_tape.Frames[_tapeAt].Packet, now);
                    _tapeAt++;
                    if (_tapeAt < _tape.Frames.Count) _tapeDue += _tape.Frames[_tapeAt].DtMs;
                }
                if (_tapeAt >= _tape.Frames.Count) { _replaying = false; CoopScript.Log("echo: replay finished"); }
            }

            _net.Pump(now, _arrived);
            foreach (var bytes in _arrived)
            {
                var p = Protocol.Read(bytes, bytes.Length);
                if (p == null || p.Type != PacketType.State) continue;
                if (p.Extras != null) { PartCount += p.Extras.Parts.Count; EventCount += p.Extras.Events.Count; }
                var st = p.State;
                if (p.Extras != null) PartsOverlay.Apply(ref st, p.Extras);
                _jitter.Push(now, false);
                _interp.DelayMs = (int)_jitter.DelayMs;   // the same rules the real per-partner loop uses
                if (_interp.Push(st, now))
                {
                    Arrivals++;
                    _latestWeapon = st.Weapon;   // the newest state: the sample lags it by the buffer delay
                    RideM(st);
                }
                // Draw and holster once per sequence, as the real per-partner loop plays them.
                if (p.Extras != null)
                {
                    foreach (var blob in p.Extras.Events)
                    {
                        if (blob.Seq <= _eventSeq) continue;
                        _eventSeq = blob.Seq;
                        if (!SyncEventCodec.TryRead(blob.Payload, out var e)) continue;
                        if (e.Kind == SyncEventKind.Draw || e.Kind == SyncEventKind.Holster)
                            _puppet?.WeaponEvent(e.Kind == SyncEventKind.Draw, e.Weapon, now);
                        else if (e.Kind == SyncEventKind.PropOff || e.Kind == SyncEventKind.PropOn)
                            _puppet?.HatEvent(e.Kind == SyncEventKind.PropOff, now);
                        else if (e.Kind == SyncEventKind.Punch) PunchesArrived++;
                    }
                }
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
            // Like the partner path, it also gives the gun back when the game has dropped it: a copy that
            // lost its Lancaster stayed empty-handed while the state still named it, and aim was skipped.
            uint hand = Peds.CurrentWeapon(_puppet.Handle);
            bool disarmed = (WEAPON.IS_WEAPON_A_GUN(s.Weapon) || WEAPON.IS_WEAPON_BOW(s.Weapon)) && now - _weaponTryMs > 1000
                && !WEAPON.IS_WEAPON_A_GUN(hand) && !WEAPON.IS_WEAPON_BOW(hand);
            // The newest state, not the sample: the sample lags the event by the buffer delay and the
            // cue would read that as a lost holster.
            bool played = _puppet.PlayWeapon(_latestWeapon, now);
            if (_puppet.HatPutOnWanted)
            {
                _puppet.HatPutOnWanted = false;
                Hats.PutBackPreset(_puppet.Handle);   // the echo copy is never dressed from our look
            }
            _puppet.CheckHat(now);
            if (!played && (s.Weapon != _appliedWeapon || disarmed))
            {
                _weaponTryMs = now;
                if (_puppet.ShowWeapon(s.Weapon, now))
                {
                    _appliedWeapon = s.Weapon;
                    if (disarmed) CoopScript.Log($"echo: stand-in had lost {s.Weapon:X8} (held {hand:X8}); given again");
                }
            }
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
            _weaponTryMs = 0;
            _copyShots = 0;
            _latestWeapon = 0;
            _eventSeq = 0;
            _copyDraws = _copyHolsters = _copySwaps = _copyGivenUp = _copyCancelled = 0;
            _copyHatsOff = _copyHatsOn = 0;
            if (_puppet != null)
            {
                // Beside each other with no collision: a metre apart we would otherwise shove the copy while walking.
                ENTITY.SET_ENTITY_NO_COLLISION_ENTITY(_puppet.Handle, me.Handle, false);
                ENTITY.SET_ENTITY_NO_COLLISION_ENTITY(me.Handle, _puppet.Handle, false);
            }
            _interp.Clear();   // only states sent from the spawn place on: drift starts from a known offset
            _jitter.Reset();
            _mountPrevSet = _mountedSeen = false; _mountedAt = 0; _noCollideHorse = _noCollideMine = 0;   // the new puppet has a new horse
            if (_puppet != null) CoopScript.Log($"echo: stand-in at {at.X:0.#},{at.Y:0.#},{at.Z:0.#} (lat {_net.LatencyMs} ms, jitter {_net.JitterMs} ms, loss {_net.LossPct}%)");
        }

        void Measure(Ped me, PlayerState s, long now, float dt)
        {
            // Horizontal only: the offset is horizontal, so a slope's height difference is not drift.
            var target = CoopScript.ToGame(s.Position);
            float dx = _puppet.Position.X - target.X;
            float dy = _puppet.Position.Y - target.Y;
            Drift = (float)Math.Sqrt(dx * dx + dy * dy);

            // The copy's horse against the horse's own part (step 3.7). Horizontal like the walking drift, and
            // only while the state says mounted and its horse exists.
            int horse = _puppet.HorseHandle;
            bool horseThere = Peds.Exists(horse);
            float horseDrift = -1f, horseAlong = 0f, horseAcross = 0f;
            if (s.Mounted && horseThere)
            {
                var horseTarget = CoopScript.ToGame(s.MountPosition);
                var horseAt = Peds.Position(horse);
                float hx = horseAt.X - horseTarget.X;
                float hy = horseAt.Y - horseTarget.Y;
                horseDrift = (float)Math.Sqrt(hx * hx + hy * hy);
                // Split along their travel (behind or ahead) and across it (beside the line): the pace can only
                // fix the first.
                horseAlong = HorsePace.SignedGap(CoopScript.ToNet(horseAt), s.MountPosition, s.Velocity);
                horseAcross = (float)Math.Sqrt(Math.Max(0f, horseDrift * horseDrift - horseAlong * horseAlong));
                HorseAlongNow = horseAlong; HorseAcrossNow = horseAcross; HorseSpeedNow = s.Velocity.Length;
            }
            if (now - _driftAt >= 50)
            {
                _driftAt = now;
                _drift.Add(Drift, s.Velocity.Length, now);
                if (horseDrift >= 0f)
                {
                    _horseDrift.Add(horseDrift, s.Velocity.Length, now);   // 20 Hz, as the window assumes
                    _horseAlong.Add(Math.Abs(horseAlong), s.Velocity.Length, now);
                    _horseAcross.Add(horseAcross, s.Velocity.Length, now);
                }
            }

            // Ridden metres, and the time the state says mounted while the copy is not on its horse: the two
            // numbers step 3.7's 200 m ride is judged on. Three seconds of grace for the mount order itself.
            if (s.Mounted)
            {
                MountedMs += dt;
                if (!_mountedSeen) { _mountedSeen = true; _mountedAt = now; }
                bool onHorse = horseThere && PED.GET_MOUNT(_puppet.Handle) == horse;
                if (now - _mountedAt > 3000 && !onHorse) RiderOffMs += dt;
            }
            else _mountedSeen = false;

            // Their horse standing beside ours would shove either copy: pair them off again each time the
            // pair changes, same call Respawn uses for the two peds.
            int myHorse = PED.GET_MOUNT(me.Handle);
            if (myHorse == 0) myHorse = PED._GET_LAST_MOUNT(me.Handle);
            if (horseThere && Peds.Exists(myHorse) && (horse != _noCollideHorse || myHorse != _noCollideMine))
            {
                _noCollideHorse = horse;
                _noCollideMine = myHorse;
                NoCollide(horse, myHorse);
                NoCollide(horse, me.Handle);   // their horse and us; never a horse and its own rider
                NoCollide(myHorse, _puppet.Handle);
            }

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
            int draws = _puppet.DrawsShown - _copyDraws;
            if (draws > 0) { DrawsShown += draws; _copyDraws = _puppet.DrawsShown; }
            int holsters = _puppet.HolstersShown - _copyHolsters;
            if (holsters > 0) { HolstersShown += holsters; _copyHolsters = _puppet.HolstersShown; }
            int swaps = _puppet.SwapsShown - _copySwaps;
            if (swaps > 0) { SwapsShown += swaps; _copySwaps = _puppet.SwapsShown; }
            int givenUp = _puppet.WeaponPlaysGivenUp - _copyGivenUp;
            if (givenUp > 0) { WeaponPlaysGivenUp += givenUp; _copyGivenUp = _puppet.WeaponPlaysGivenUp; }
            int cancelled = _puppet.WeaponPlaysCancelled - _copyCancelled;
            if (cancelled > 0) { WeaponPlaysCancelled += cancelled; _copyCancelled = _puppet.WeaponPlaysCancelled; }
            int hatOff = _puppet.HatsOffShown - _copyHatsOff;
            if (hatOff > 0) { HatOffShown += hatOff; _copyHatsOff = _puppet.HatsOffShown; }
            int hatOn = _puppet.HatsOnShown - _copyHatsOn;
            if (hatOn > 0) { HatOnShown += hatOn; _copyHatsOn = _puppet.HatsOnShown; }
            if (now - _hatAt >= 250) { _hatAt = now; HatMatch = Hats.Wearing(me.Handle) == Hats.Wearing(ped); }

            if (s.Weapon != _weaponAt) { if (_weaponAt != 0) WeaponChanges++; _weaponAt = s.Weapon; }

            // Aim: the copy's gun against our live gun (transport lag included, for information) and against
            // the aim point it was actually given (playback only, the number step 3.4 is judged on). A rolling
            // window, so one draw transient, one recoil or one flicker of the aim flag cannot move it.
            AimErrorDeg = -1f;
            AimPlaybackDeg = -1f;
            Aiming = (s.Pose & PoseFlags.Aiming) != 0;
            if (Aiming && s.Weapon != 0 && Peds.Exists(ped)
                && CoopScript.GunRay(ped, out Vec3 theirs, out Vec3 tdir))
            {
                var aim = CoopScript.ToGame(s.AimAt);
                var to = new Vec3(aim.X - theirs.X, aim.Y - theirs.Y, aim.Z - theirs.Z);
                AimPlaybackDeg = Degrees(tdir, to);
                bool sampled = now - _aimAt >= 50;   // 20 Hz, as drift samples
                if (sampled) _aimAt = now;
                if (AimPlaybackDeg >= 0f && sampled) _aimPlayback.Add(AimPlaybackDeg);

                if (CoopScript.GunRay(me.Handle, out Vec3 mine, out Vec3 mdir))
                {
                    AimErrorDeg = Degrees(mdir, tdir);
                    if (AimErrorDeg >= 0f)
                    {
                        if (sampled) _aimEndToEnd.Add(AimErrorDeg);
                        if (AimErrorDeg > AimErrorMaxDeg) AimErrorMaxDeg = AimErrorDeg;
                        if (AimErrorDeg > 20f && now - _aimLogMs > 2000)
                        {
                            _aimLogMs = now;
                            CoopScript.Log($"echo: aim off by {AimErrorDeg:0.0} deg (ours {mdir}, theirs {tdir}, " +
                                $"guns {Peds.CurrentWeapon(me.Handle):X8}/{Peds.CurrentWeapon(ped):X8})");
                        }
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

        // The metres ridden, measured between accepted packets rather than on the sample: the sample is
        // extrapolated and snapped back around lost packets, which added metres that were never ridden.
        void RideM(PlayerState st)
        {
            if (!st.Mounted) { _mountPrevSet = false; return; }
            if (_mountPrevSet)
            {
                float dx = st.MountPosition.X - _mountPrev.X;
                float dy = st.MountPosition.Y - _mountPrev.Y;
                HorseRideM += (float)Math.Sqrt(dx * dx + dy * dy);
            }
            _mountPrev = st.MountPosition;
            _mountPrevSet = true;
        }

        static void NoCollide(int a, int b)
        {
            ENTITY.SET_ENTITY_NO_COLLISION_ENTITY(a, b, false);
            ENTITY.SET_ENTITY_NO_COLLISION_ENTITY(b, a, false);
        }

        // The angle between two directions in degrees, or -1 when either is too short to have one.
        static float Degrees(Vec3 a, Vec3 b)
        {
            float both = a.Length * b.Length;
            if (both < 0.0001f) return -1f;
            float dot = (a.X * b.X + a.Y * b.Y + a.Z * b.Z) / both;
            if (dot > 1f) dot = 1f;
            if (dot < -1f) dot = -1f;
            return (float)(Math.Acos(dot) * 180.0 / Math.PI);
        }

        // The barrel direction of the gun in a ped's hand, as its own weapon entity points.

        public long DownedMs { get { return _downedMs; } }
        public long DownedHeldMs { get { return _downedHeldMs; } }
        public bool Aiming;
        public float AimMedianDeg { get { return _aimEndToEnd.Median(); } }
        public float AimOver5Pct { get { return _aimEndToEnd.Over5Pct(); } }
        public int AimSamples { get { return _aimEndToEnd.Count; } }
        public float AimPlaybackMedianDeg { get { return _aimPlayback.Median(); } }
        public float AimPlaybackOver5Pct { get { return _aimPlayback.Over5Pct(); } }
        public int AimPlaybackSamples { get { return _aimPlayback.Count; } }
        public float DriftMovingP95 { get { return _drift.P95(DriftPhase.Moving); } }
        public float DriftMovingMax { get { return _drift.Max(DriftPhase.Moving); } }
        public float HorseDriftP95 { get { return _horseDrift.P95(DriftPhase.Moving); } }
        public float HorseDriftMax { get { return _horseDrift.Max(DriftPhase.Moving); } }
        public float HorseAlongNow, HorseAcrossNow, HorseSpeedNow;   // testing: the last sample, signed (+ behind)
        public float HorseAlongP95 { get { return _horseAlong.P95(DriftPhase.Moving); } }
        public float HorseAcrossP95 { get { return _horseAcross.P95(DriftPhase.Moving); } }
        readonly DriftStats _horseAlong = new DriftStats(), _horseAcross = new DriftStats();
        public float DriftSettleWorst { get { return _drift.SettleWorst; } }
        public float DriftStillP95 { get { return _drift.P95(DriftPhase.Still); } }
        public int DriftSamples { get { return _drift.Count(DriftPhase.Moving) + _drift.Count(DriftPhase.Settling) + _drift.Count(DriftPhase.Still); } }
        public int Ped { get { return _puppet != null && _puppet.Exists ? _puppet.Handle : 0; } }
        public float HorseRate { get { return _puppet != null ? _puppet.LastHorseRate : 1f; } }
        public float HorseGait { get { return _puppet != null ? _puppet.LastHorseGait : 0f; } }
        public int InFlight { get { return _net.InFlightCount; } }
        public int LatencyMs { get { return _net.LatencyMs; } }
        public int JitterMs { get { return _net.JitterMs; } }
        public int LossPct { get { return _net.LossPct; } }
        public void Sim(int lat, int jitter, int loss) { _net.LatencyMs = lat; _net.JitterMs = jitter; _net.LossPct = loss; }

        public void Reset()
        {
            _drift.Clear(); _driftAt = 0; AimErrorMaxDeg = 0f; ShotsSent = ShotsShown = 0; WeaponChanges = 0;
            _horseDrift.Clear(); _horseAlong.Clear(); _horseAcross.Clear(); HorseRideM = MountedMs = RiderOffMs = 0f;
            _mountPrevSet = _mountedSeen = false; _mountedAt = 0; _noCollideHorse = _noCollideMine = 0;
            DrawsSent = DrawsShown = HolstersSent = HolstersShown = SwapsShown = WeaponPlaysGivenUp = WeaponPlaysCancelled = 0;
            HatOffSent = HatOnSent = HatOffShown = HatOnShown = 0;
            PunchesSent = PunchesArrived = GrappleEventsSent = 0;
            _copyDraws = _puppet?.DrawsShown ?? 0;   // a reset counts from now, not from the copy's lifetime total
            _copyHolsters = _puppet?.HolstersShown ?? 0;
            _copySwaps = _puppet?.SwapsShown ?? 0;
            _copyGivenUp = _puppet?.WeaponPlaysGivenUp ?? 0;
            _copyCancelled = _puppet?.WeaponPlaysCancelled ?? 0;
            _copyHatsOff = _puppet?.HatsOffShown ?? 0;
            _copyHatsOn = _puppet?.HatsOnShown ?? 0;
            Sends = Arrivals = PartCount = EventCount = 0; _downedMs = _downedHeldMs = 0;
            _aimEndToEnd.Clear(); _aimPlayback.Clear(); _aimAt = 0;
            CoopScript.Log("echo: counters reset");
        }

        // Dev tooling, not a real path: forget the copy without deleting it, so the next reload sees a leftover of a
        // kind players reported. Its handle stays in the stand-in registry on purpose.
        public void Leak()
        {
            if (_puppet == null)
            {
                CoopScript.Log("echo: nothing to leak (no copy right now)");
                return;
            }
            _leaked = _puppet.Handle;
            _puppet = null;   // no Delete: the ped stays in the world
            CoopScript.Log($"echo: copy leaked on purpose (handle {_leaked})");
        }

        // Removes the leaked ped another way, without taking its handle out of the registry: the next reload finds a
        // stale entry, as it would after the game deleted one of the strays itself.
        public void DropLeak()
        {
            if (_leaked == 0)
            {
                CoopScript.Log("echo: nothing leaked to drop");
                return;
            }
            int h = _leaked;
            _leaked = 0;
            Peds.Delete(h);
            CoopScript.Log($"echo: leaked copy {h} deleted, its handle stays in the registry");
        }

        public void Clear()
        {
            _puppet?.Delete();
            _puppet = null;
            _net.Clear();
            _interp.Clear();
            _jitter.Reset();
            _drift.Clear();
            _horseDrift.Clear(); _horseAlong.Clear(); _horseAcross.Clear(); HorseRideM = MountedMs = RiderOffMs = 0f;
            _mountPrevSet = _mountedSeen = false; _mountedAt = 0; _noCollideHorse = _noCollideMine = 0;
            _shotsAt = -1;
            _weaponAt = 0;
            _appliedWeapon = 0;
            _weaponTryMs = 0;
            _copyShots = 0;
            _latestWeapon = 0;
            _eventSeq = 0;
            _copyDraws = _copyHolsters = _copySwaps = _copyGivenUp = _copyCancelled = 0;
            _copyHatsOff = _copyHatsOn = 0;
            _offset = new Vec3(0, 0, 0);
            PartCount = EventCount = 0;
        }
    }
}
