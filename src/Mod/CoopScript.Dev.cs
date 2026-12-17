// The dev bridge's endpoints and the watchdog (testing only: see DevBridge.cs and Net/Watchdog.cs). Everything here
// runs on the main script tick. Endpoints that change the game are POST; reads are GET.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using RDR2;
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    public partial class CoopScript
    {
        static readonly string DevFlagPath = Path.Combine("scripts", "RDR2Coop.devbridge");
        const int DevCheckEveryMs = 2000, DevRetryMs = 30000, NoticeKeep = 20;

        DevBridge _dev;
        bool _devIni, _watchIni, _watchOff;
        int _devPort = DevHttp.DefaultPort;
        long _devCheckMs, _devRetryMs, _watchSampleMs;
        Watchdog _watch;
        internal static int TickErrors;   // errors in the tick since the mod started (the watchdog's tick_error)
        readonly Queue<string> _devNotices = new Queue<string>();
        float _lastGapMs;

        void DevInit(Ini ini)
        {
            _devIni = ini.Get("Testing", "DevBridge", "No").Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase);
            _watchIni = ini.Get("Testing", "Watchdog", "No").Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase);
            Echo.On = ini.Get("Testing", "SyncEcho", "No").Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase);
            MirrorWorld.TrainProbe = ini.Get("Testing", "TrainProbe", "No").Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase);
            MirrorWorld.CopyAiProbe = ini.Get("Testing", "CopyAiProbe", "No").Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase);
            int port = ini.Get("Testing", "DevBridgePort", DevHttp.DefaultPort);
            _devPort = port >= 1024 && port <= 65535 ? port : DevHttp.DefaultPort;
        }

        /// <summary>Every tick: starts or stops the bridge as the settings and the flag file say, runs its requests, samples the watchdog.</summary>
        void DevTick(long now, long gap)
        {
            _lastGapMs = gap;
            if (now >= _devCheckMs)
            {
                _devCheckMs = now + DevCheckEveryMs;
                bool want = _devIni || File.Exists(DevFlagPath);
                if (want && _dev == null && now >= _devRetryMs)
                {
                    _dev = DevBridge.TryStart(_devPort, out string error);
                    if (_dev != null) Log($"dev bridge: listening on 127.0.0.1:{_devPort} ({(_devIni ? "[Testing] DevBridge=Yes" : "scripts\\RDR2Coop.devbridge")})");
                    else { _devRetryMs = now + DevRetryMs; Log($"dev bridge: can't listen on 127.0.0.1:{_devPort} ({error}); trying again in 30 s"); }
                }
                else if (!want && _dev != null) { DevStop(); Log("dev bridge: off (flag file gone)"); }
            }
            _dev?.Drain(DevHandle);
            DevActionsTick(now);
            WatchTick(now);
        }

        void DevStop()
        {
            DevActionsStop();   // spawns gone, held controls let go, god mode off
            if (_dev == null) return;
            _dev.Dispose();
            _dev = null;
        }

        void DevNotice(byte from, NoticeMsg n)
        {
            if (_dev == null) return;
            string text = n.Text ?? "";
            if (text.Length > 80) text = text.Substring(0, 80) + "...";
            _devNotices.Enqueue($"{_clock.ElapsedMilliseconds} from {from} {n.Kind}: {text}");
            while (_devNotices.Count > NoticeKeep) _devNotices.Dequeue();
        }

        TestBridge.Snapshot BridgeSnapshot() => new TestBridge.Snapshot
        {
            Mission = _missionProbe.Running,
            DialogueRoot = _dialogue.ActiveRoot,
            DialogueLine = _dialogue.ActiveLine,
            Objectives = _objectives.ActiveGoals,
            ObjectiveText = _objectives.ActiveText,
            CutsceneActive = MissionProbe.InMissionScene || Cutscenes.Active,
            CutsceneName = Cutscenes.ActiveName,
            PlayerCount = Connected ? _link.Roster.Count : 0,
            Role = !Connected ? "offline" : _link.IAmHost ? "host" : "guest",
            HostWorldState = _hostWorld?.StateName ?? "Off",
            Companions = _companions,
            Support = _support,
            Jobs = _jobs,
            Owned = _owned,
            IsDown = _down.IsDown,
        };

        bool Connected => _link != null && _link.State == LinkState.Connected;

        // ---- watchdog ------------------------------------------------------------------------------------------

        bool WatchOn => !_watchOff && (_watchIni || _dev != null);

        void WatchTick(long now)
        {
            if (!WatchOn) { _watch = null; return; }
            if (now < _watchSampleMs) return;
            _watchSampleMs = now + 1000;
            if (_watch == null) { _watch = new Watchdog(); Log("watchdog: on"); }
            foreach (var v in _watch.Feed(WatchSampleNow(now))) Log("watchdog: " + v);
        }

        WatchSample WatchSampleNow(long now)
        {
            bool faded = CAM.IS_SCREEN_FADED_OUT() || CAM.IS_SCREEN_FADING_OUT();
            bool scene = MissionProbe.InMissionScene || Cutscenes.Active || HostWorld.Swapping || DLC.GET_IS_LOADING_SCREEN_ACTIVE()
                         || _down.IsDown || ENTITY.IS_ENTITY_DEAD(PLAYER.PLAYER_PED_ID());
            var puppets = new List<PuppetSample>();
            foreach (var kv in _remotes)
            {
                var r = kv.Value;
                if (r.Puppet == null || !r.Puppet.Exists || !r.HasLast || r.CutsceneHid) continue;
                puppets.Add(new PuppetSample { Id = kv.Key, Drift = Vec3.Distance(ToNet(r.Puppet.Position), r.Last.Position), HeardAgeMs = now - r.HeardMs });
            }
            bool guestInHost = Connected && !_link.IAmHost && _hostWorld != null && _hostWorld.StateName != "Off";
            return new WatchSample
            {
                NowMs = now,
                ScreenFaded = faded,
                SceneExpected = scene,
                Mirrors = MirrorTotal(m => m.MirrorCount),
                Hidden = MirrorTotal(m => m.HiddenCount),
                SaveGuardStuck = _hostWorld != null && _hostWorld.InHostStory && _hostWorld.StateName == "Off" && !guestInHost,
                TickErrors = TickErrors,
                Puppets = puppets,
            };
        }

        int MirrorTotal(Func<MirrorWorld, int> f)
        {
            int n = _mirror != null ? f(_mirror) : 0;
            foreach (var m in _bubbleMirrors.Values) n += f(m);
            return n;
        }

        // ---- endpoints -----------------------------------------------------------------------------------------

        DevBridge.Answer DevHandle(DevRequest q)
        {
            string key = q.Method + " " + q.Path;
            switch (key)
            {
                case "GET /": case "GET /ping": return Ok(new Json().Obj().Key("ok").Bool(true).Key("version").Str(BuildInfo.Version).Key("clockMs").Num(_clock.ElapsedMilliseconds).End());
                case "GET /state": return Ok(DevState());
                case "GET /nearby": return Ok(DevNearby(q.QFloat("radius", 60f), q.QInt("limit", 60)));
                case "GET /net": return Ok(DevNet());
                case "GET /pickup/scan": return Ok(DevPickupScan(q.QFloat("radius", 40f), q.QInt("limit", 20)));
                case "POST /mount/hit": return Ok(DevMountHit(q));
                case "POST /pickup/make": return Ok(DevPickupMake(q));
                case "GET /pickup/info": return Ok(DevPickupInfo(q.QInt("pickup", 0)));
                case "POST /pickup/remove": return Ok(DevPickupRemove(q.QInt("pickup", 0)));
                case "POST /world/kill": return Ok(DevKillSpawned(q.QInt("ped", 0)));
                case "POST /probe/loot": return Ok(DevLootProbe(q, true));
                case "GET /probe/loot": return Ok(DevLootProbe(q, false));
                case "GET /vehicle/look": return Ok(DevVehicleLookList(q.QFloat("radius", 25f), q.QInt("limit", 8)));
                case "POST /vehicle/look": return Ok(DevVehicleLookSet(q));
                case "GET /vehicle/damage": return Ok(DevVehicleDamageList(q.QFloat("radius", 25f), q.QInt("limit", 8)));
                case "POST /vehicle/damage": return Ok(DevVehicleDamageSet(q));
                case "GET /tasks": return Ok(DevTasks(q.QInt("from", 0), q.QInt("to", 740), q.QInt("ped", 0)));
                case "GET /watchdog": return Ok(DevWatchdog());
                case "GET /probe/train": return new DevBridge.Answer(200, _mirror != null ? _mirror.TrainDriftJson() : new TrainDrift().Json());
                case "GET /probe/copyai": return new DevBridge.Answer(200, _mirror != null ? _mirror.CopyFightsJson(_clock.ElapsedMilliseconds) : new CopyFights().Json(0));
                case "POST /probe/copyai":
                    MirrorWorld.CopyAiBlock = Math.Max(0, Math.Min(31, q.QInt("block", 0)));
                    return new DevBridge.Answer(200, _mirror != null ? _mirror.CopyFightsJson(_clock.ElapsedMilliseconds) : new CopyFights().Json(0));
                case "GET /hooks/damage": return new DevBridge.Answer(200, DamageHook.Query(q.QInt("max", 64)));
                case "GET /hooks/spawns": return new DevBridge.Answer(200, SpawnHook.Query(q.QInt("max", 64)));
                case "POST /hooks/spawnblock":
                {
                    var at = Peds.Position(PLAYER.PLAYER_PED_ID());
                    return new DevBridge.Answer(200, SpawnHook.SetBlock(q.QFloat("x", at.X), q.QFloat("y", at.Y), q.QFloat("z", at.Z), q.QFloat("radius", 0f),
                        q.Q("secs") == null ? (int?)null : q.QInt("secs", SpawnBlockArgs.DefaultSecs), q.Q("mask") == null ? (int?)null : q.QInt("mask", SpawnBlockArgs.DefaultMask)));
                }
                case "POST /watchdog":
                    _watchOff = q.Q("on", "1") == "0";
                    if (q.Q("reset") == "1" || _watchOff) _watch = null;
                    return Ok(DevWatchdog());
                case "GET /global": return DevGlobal(q);
                case "GET /log": return Ok(DevLog(q.QInt("after", 0), q.QInt("max", 100)));
                case "POST /anim": return Ok(DevAnim(q.Q("dict", ""), q.Q("clip", "base"), q.QInt("ms", 2000), q.QInt("flags", 0), q.QInt("ped", 0)));
                case "POST /brush": return Ok(DevBrush(q.QInt("ped", 0), q.QInt("target", 0), q.Q("type", "Interaction_Brush")));
                case "POST /cmd": return DevCmd(q.Body.Length > 0 ? q.Body : q.Q("line", ""));
            }
            return DevAction(q);   // CoopScript.DevActions.cs: /act, /world, /mission
        }

        static DevBridge.Answer Ok(Json j) => new DevBridge.Answer(200, j.ToString());

        Json DevState()
        {
            var j = new Json().Obj();
            j.Key("ok").Bool(true).Key("version").Str(BuildInfo.Version).Key("clockMs").Num(_clock.ElapsedMilliseconds).Key("lastFrameGapMs").Num(_lastGapMs);

            j.Key("session").Obj()
             .Key("role").Str(!Connected ? "offline" : _link.IAmHost ? "host" : "guest")
             .Key("myId").Num(_link?.MyId ?? 0).Key("hostId").Num(_link?.HostId ?? 0)
             .Key("players").Num(Connected ? _link.Roster.Count : 0)
             .Key("areaOwner").Num(_owner).Key("bubbles").Bool(_bubbleMode)
             .End();

            var me = Game.Player.Character;
            if (me != null && me.Exists())
            {
                int ped = me.Handle;
                int mount = PED.IS_PED_ON_MOUNT(ped) ? PED.GET_MOUNT(ped) : 0;
                j.Key("player").Obj()
                 .Key("handle").Num(ped)
                 .Key("pos").Vec(ToNet(me.Position)).Key("heading").Num(ENTITY.GET_ENTITY_HEADING(ped), "0.#")
                 .Key("health").Num(ENTITY.GET_ENTITY_HEALTH(ped)).Key("maxHealth").Num(ENTITY.GET_ENTITY_MAX_HEALTH(ped, false))
                 .Key("cores").Obj()
                    .Key("health").Num(ATTRIBUTE._GET_ATTRIBUTE_CORE_VALUE(ped, 0))
                    .Key("stamina").Num(ATTRIBUTE._GET_ATTRIBUTE_CORE_VALUE(ped, 1))
                    .Key("deadEye").Num(ATTRIBUTE._GET_ATTRIBUTE_CORE_VALUE(ped, 2)).End()
                 .Key("weapon").Hex(WeaponInHand(ped))   // what partners are told we hold
                 .Key("mount").Num(mount).Key("mountModel").Hex(mount != 0 ? ENTITY.GET_ENTITY_MODEL(mount) : 0)
                 .Key("vehicle").Num(Peds.VehicleOf(ped))
                 .Key("dead").Bool(ENTITY.IS_ENTITY_DEAD(ped)).Key("down").Bool(_down.IsDown)
                 .Key("wantedScore").Num(LAW.GET_WANTED_SCORE(PLAYER.PLAYER_ID())).Key("bounty").Num(LAW.GET_BOUNTY(PLAYER.PLAYER_ID()))
                 .Key("godmode").Bool(PLAYER.GET_PLAYER_INVINCIBLE(PLAYER.PLAYER_ID()))
                 .End();
            }
            else j.Key("player").Null();

            var goals = _objectives.ActiveGoals ?? new List<Vec3>();
            j.Key("mission").Obj()
             .Key("running").Str(_missionProbe.Running)
             .Key("story").Bool(MissionProbe.StoryMission)
             .Key("checkpoint").Num(MissionProbe.GlobalsOk ? MissionProbe.GInt(1572864 + 9) : -1)
             .Key("objectives").Arr();
            foreach (var g in goals) j.Vec(g);
            j.End()
             .Key("dialogue").Str(_dialogue.ActiveRoot).Key("dialogueLine").Num(_dialogue.ActiveRoot != null ? _dialogue.ActiveLine : -1)
             .End();

            j.Key("screen").Obj()
             .Key("fadedOut").Bool(CAM.IS_SCREEN_FADED_OUT()).Key("fadingOut").Bool(CAM.IS_SCREEN_FADING_OUT())
             .Key("fadingIn").Bool(CAM.IS_SCREEN_FADING_IN()).Key("loading").Bool(DLC.GET_IS_LOADING_SCREEN_ACTIVE())
             .Key("cutscene").Bool(MissionProbe.InMissionScene || Cutscenes.Active).Key("cutsceneName").Str(Cutscenes.ActiveName)
             .End();

            j.Key("hostWorld").Obj()
             .Key("state").Str(_hostWorld?.StateName ?? "Off").Key("inHostStory").Bool(_hostWorld?.InHostStory == true)
             .Key("swapping").Bool(HostWorld.Swapping)
             .End();

            j.Key("worlds").Obj()
             .Key("ownedCandidates").Num(_owned?.LastCandidates ?? 0).Key("ownedSentPeds").Num(_owned?.LastSentPeds ?? 0).Key("ownedSentVehicles").Num(_owned?.LastSentVehicles ?? 0)
             .Key("mirrors").Num(MirrorTotal(m => m.MirrorCount)).Key("mirrorVehicles").Num(MirrorTotal(m => m.VehicleCount))
             .Key("mirrorTrains").Num(MirrorTotal(m => m.TrainCount)).Key("hidden").Num(MirrorTotal(m => m.HiddenCount))
             .Key("bound").Num(MirrorTotal(m => m.BoundCount)).Key("bubbleMirrors").Num(_bubbleMirrors.Count)
             .Key("ourSpawns").Num(Peds.Ours.Count)
             .Key("puppets").Num(_remotes.Values.Count(r => r.Puppet != null && r.Puppet.Exists))
             .End();

            // The engine's pool lists (they sometimes come back empty for a while: EntityScan.cs).
            j.Key("pools").Obj()
             .Key("peds").Num(World.GetAllPeds().Length).Key("vehicles").Num(World.GetAllVehicles().Length).Key("objects").Num(World.GetAllObjects().Length)
             .End();

            j.Key("watchdog").Obj().Key("on").Bool(WatchOn).Key("violations").Num(_watch?.Total ?? 0).End();
            return j.End();
        }

        Json DevNearby(float radius, int limit)
        {
            radius = Math.Max(1f, Math.Min(radius, 500f));
            limit = Math.Max(1, Math.Min(limit, 300));
            var me = Game.Player.Character;
            var j = new Json().Obj().Key("ok").Bool(true).Key("radius").Num(radius);
            if (me == null || !me.Exists()) return j.Key("entities").Arr().End().End();
            Vector3 at = me.Position;
            int myPed = me.Handle;

            var mirrors = new Dictionary<int, (ushort id, int hpPct, bool vehicle)>();
            var mirrorOwner = new Dictionary<int, byte>();
            if (_mirror != null) { _mirror.Index(mirrors); foreach (var h in mirrors.Keys) mirrorOwner[h] = _owner; }
            foreach (var kv in _bubbleMirrors)
            {
                var one = new Dictionary<int, (ushort, int, bool)>();
                kv.Value.Index(one);
                foreach (var e in one) { mirrors[e.Key] = e.Value; mirrorOwner[e.Key] = kv.Key; }
            }
            var puppetOf = new Dictionary<int, (byte id, bool horse)>();
            foreach (var kv in _remotes)
            {
                var p = kv.Value.Puppet;
                if (p == null) continue;
                if (p.Handle != 0) puppetOf[p.Handle] = (kv.Key, false);
                if (p.HorseHandle != 0) puppetOf[p.HorseHandle] = (kv.Key, true);
            }
            bool hidden(int h) => (_mirror != null && _mirror.IsHidden(h)) || _bubbleMirrors.Values.Any(m => m.IsHidden(h));

            var found = new List<(float d, int h, bool veh)>();
            var points = new[] { at };
            foreach (int h in EntityScan.Peds(points, radius)) { float d = Peds.Position(h).DistanceTo(at); if (d <= radius) found.Add((d, h, false)); }
            foreach (int h in EntityScan.Vehicles(points, radius)) { float d = ENTITY.GET_ENTITY_COORDS(h, true, true).DistanceTo(at); if (d <= radius) found.Add((d, h, true)); }
            found.Sort((a, b) => a.d.CompareTo(b.d));
            j.Key("total").Num(found.Count).Key("entities").Arr();
            foreach (var f in found.Take(limit))
            {
                int h = f.h;
                uint model = ENTITY.GET_ENTITY_MODEL(h);
                string kind;
                if (h == myPed) kind = "me";
                else if (puppetOf.TryGetValue(h, out var pp)) kind = pp.horse ? "puppetHorse" : "puppet";
                else if (mirrors.TryGetValue(h, out var mi)) kind = mi.vehicle ? "mirrorVehicle" : "mirror";
                else if (f.veh) kind = "vehicle";
                else if (PED.IS_PED_A_PLAYER(h)) kind = "player";
                else if (PED._IS_THIS_MODEL_A_HORSE(model)) kind = "horse";
                else if (!PED.IS_PED_HUMAN(h)) kind = "animal";
                else kind = "ped";

                j.Obj().Key("handle").Num(h).Key("kind").Str(kind).Key("model").Hex(model).Key("dist").Num(f.d, "0.#")
                 .Key("pos").Vec(ToNet(ENTITY.GET_ENTITY_COORDS(h, true, true)));
                if (puppetOf.TryGetValue(h, out var pu)) j.Key("player").Num(pu.id);
                if (mirrors.TryGetValue(h, out var m))
                {
                    j.Key("netId").Num(m.id).Key("owner").Num(mirrorOwner.TryGetValue(h, out byte o) ? o : 0);
                    if (!m.vehicle) j.Key("ownerHpPct").Num(m.hpPct);
                }
                j.Key("health").Num(ENTITY.GET_ENTITY_HEALTH(h)).Key("dead").Bool(ENTITY.IS_ENTITY_DEAD(h));
                if (!f.veh)
                {
                    j.Key("combat").Bool(PED.IS_PED_IN_COMBAT(h, 0)).Key("ragdoll").Bool(PED.IS_PED_RAGDOLL(h))
                     .Key("hogtied").Bool(PED.IS_PED_HOGTIED(h)).Key("onMount").Bool(PED.IS_PED_ON_MOUNT(h));
                    if (hidden(h)) j.Key("hiddenByMirror").Bool(true);
                    if (Peds.Ours.Contains(h)) j.Key("ours").Bool(true);
                }
                j.End();
            }
            return j.End().End();
        }

        // Which of the game's tasks the player is running right now (partner actions, plan step 1): indices of
        // eTaskType, plus what an item interaction is and who it targets. Dev only: a full scan is 740 checks.
        Json DevTasks(int from, int to, int ped)
        {
            from = Math.Max(0, Math.Min(from, 740));
            to = Math.Max(from, Math.Min(to, 740));
            if (ped == 0 || !Peds.Exists(ped)) ped = PLAYER.PLAYER_PED_ID();
            var j = new Json().Obj().Key("ok").Bool(true).Key("from").Num(from).Key("to").Num(to).Key("active").Arr();
            for (int i = from; i < to; i++) if (TASK.GET_IS_TASK_ACTIVE(ped, i)) j.Num(i);
            j.End();
            j.Key("item").Obj()
             .Key("running").Bool(TASK.IS_PED_RUNNING_TASK_ITEM_INTERACTION(ped))
             .Key("item").Hex(TASK.GET_ITEM_INTERACTION_ITEM_ID(ped))
             .Key("state").Hex(TASK.GET_ITEM_INTERACTION_STATE(ped)).End();
            int lootTarget = PED.GET_LOOTING_PICKUP_TARGET_ENTITY(ped);
            j.Key("inspection").Bool(TASK.IS_PED_RUNNING_INSPECTION_TASK(ped))
             .Key("scenario").Bool(PED.IS_PED_USING_ANY_SCENARIO(ped))
             .Key("ransack").Num((long)TASK.GET_RANSACK_SCENARIO_POINT_PED_IS_USING(ped))
             .Key("lootTarget").Num(lootTarget)
             .Key("lootModel").Hex(lootTarget != 0 && ENTITY.DOES_ENTITY_EXIST(lootTarget) ? ENTITY.GET_ENTITY_MODEL(lootTarget) : 0)
             .Key("mount").Num(PED.IS_PED_ON_MOUNT(ped) ? PED.GET_MOUNT(ped) : 0);
            return j.End();
        }

        // Plays one animation on the player (or a ped) from the game's dictionaries, for testing a clip by eye.
        Json DevAnim(string dict, string clip, int ms, int flags, int ped)
        {
            if (ped == 0 || !Peds.Exists(ped)) ped = PLAYER.PLAYER_PED_ID();
            bool exists = dict.Length > 0 && STREAMING.DOES_ANIM_DICT_EXIST(dict);
            if (exists) STREAMING.REQUEST_ANIM_DICT(dict);
            bool loaded = exists && STREAMING.HAS_ANIM_DICT_LOADED(dict);
            if (loaded) TASK.TASK_PLAY_ANIM(ped, dict, clip, 8f, -8f, ms, flags, 0f, false, 0, false, "", false);
            return new Json().Obj().Key("ok").Bool(true).Key("ped").Num(ped).Key("exists").Bool(exists).Key("loaded").Bool(loaded).End();
        }

        // The game's own horse care on a ped and a horse, for testing the animation by eye.
        Json DevBrush(int ped, int target, string type)
        {
            if (ped == 0 || !Peds.Exists(ped)) ped = PLAYER.PLAYER_PED_ID();
            if (target == 0) target = PED.IS_PED_ON_MOUNT(ped) ? PED.GET_MOUNT(ped) : PED._GET_LAST_MOUNT(ped);
            if (target != 0) TASK.TASK_ANIMAL_INTERACTION(ped, target, MISC.GET_HASH_KEY(type), MISC.GET_HASH_KEY("p_brushHorse02x"), true);
            return new Json().Obj().Key("ok").Bool(target != 0).Key("ped").Num(ped).Key("target").Num(target).End();
        }

        Json DevNet()
        {
            long now = _clock.ElapsedMilliseconds;
            var j = new Json().Obj().Key("ok").Bool(true)
                .Key("state").Str(_link?.State.ToString() ?? "none")
                .Key("myId").Num(_link?.MyId ?? 0).Key("hostId").Num(_link?.HostId ?? 0)
                .Key("droppedBlocks").Num(StateExtrasCodec.DroppedBlocks);
            if (_link != null)
                j.Key("packets").Obj().Key("in").Num(_link.PacketsIn).Key("out").Num(_link.PacketsOut)
                 .Key("bytesIn").Num(_link.BytesIn).Key("bytesOut").Num(_link.BytesOut).End();
            j.Key("roster").Arr();
            if (_link != null)
                foreach (var e in _link.Roster)
                {
                    j.Obj().Key("id").Num(e.Id).Key("name").Str(e.Name).Key("role").Str(e.Role.ToString()).Key("build").Str(e.Build);
                    if (_remotes.TryGetValue(e.Id, out var r))
                    {
                        j.Key("heardAgeMs").Num(now - r.HeardMs).Key("hasState").Bool(r.HasLast);
                        if (r.HasLast) j.Key("pos").Vec(r.Last.Position).Key("following").Num(r.Last.Following).Key("health").Num(r.Last.Health)
                                        .Key("downed").Bool((r.Last.Flags & StateFlags.Downed) != 0).Key("flags").Str(r.Last.Flags.ToString());
                        bool has = r.Puppet != null && r.Puppet.Exists;
                        j.Key("puppet").Num(has ? r.Puppet.Handle : 0);
                        if (has && r.HasLast) j.Key("puppetDrift").Num(Vec3.Distance(ToNet(r.Puppet.Position), r.Last.Position), "0.##");
                        if (has)   // what the eye gets: a stand-in can exist and still be unseen (the beta.22 vanished guest)
                        {
                            int ph = r.Puppet.Handle;
                            var mePed = Game.Player.Character;
                            j.Key("puppetVisible").Bool(ENTITY.IS_ENTITY_VISIBLE(ph)).Key("puppetAlpha").Num(ENTITY.GET_ENTITY_ALPHA(ph))
                             .Key("puppetDead").Bool(ENTITY.IS_ENTITY_DEAD(ph));
                            if (mePed != null && mePed.Exists()) j.Key("puppetDist").Num(Vec3.Distance(ToNet(r.Puppet.Position), ToNet(mePed.Position)), "0.#");
                        }
                        j.Key("cutsceneHidden").Bool(r.CutsceneHid);
                        j.Key("parts").Num(r.PartCount).Key("events").Num(r.EventCount)
                         .Key("selfNetId").Num(r.Extras?.SelfId ?? 0)
                         .Key("bufferMs").Num(r.Interp.DelayMs).Key("jitterMs").Num(r.Jitter?.JitterMs ?? 0f, "0.#");
                    }
                    j.End();
                }
            j.End().Key("notices").Arr();
            foreach (var n in _devNotices) j.Str(n);
            j.End();
            if (Echo.On) EchoStats(j);
            j.Key("guestSweep").Obj().Key("sourceMask").Num(MirrorWorld.SourceMask).Key("lastMinutePeds").Num(_mirror.LastMinutePeds).End();
            if (NpcEcho.On)
            {
                j.Key("npcEcho").Obj().Key("copies").Num(_npcEcho.Copies).Key("sends").Num(_npcEcho.Sends).Key("arrivals").Num(_npcEcho.Arrivals)
                 .Key("inFlight").Num(_npcEcho.InFlight).Key("checks").Num(_npcEcho.Checks)
                 .Key("newIds").Num(_npcEcho.NewIds).Key("returned").Num(_npcEcho.Returned).Key("remade").Num(_npcEcho.Remade)
                 .Key("actionMismatch").Num(_npcEcho.ActionMismatch).Key("aimMismatch").Num(_npcEcho.AimMismatch).Key("fleeMismatch").Num(_npcEcho.FleeMismatch)
                 .Key("byAction").Obj();
                foreach (var kv in _npcEcho.MismatchByAction) j.Key(kv.Key.ToString()).Num(kv.Value);
                j.End().Key("scenarioNoSeat").Num(_npcEcho.ScenarioNoSeat).Key("scenarioInPlace").Num(_npcEcho.ScenarioInPlace).Key("inPlaceHashes").Obj();
                foreach (var kv in _npcEcho.InPlaceHashes.OrderByDescending(x => x.Value).Take(8)) j.Key(kv.Key.ToString("X8")).Num(kv.Value);
                j.End().End();
            }
            return j.End();
        }

        // Testing (plan step 3.1): what the echo copy shows against what we sent.
        void EchoStats(Json j)
        {
            j.Key("echo").Obj()
             .Key("on").Bool(true).Key("ped").Num(_echo.Ped)
             .Key("drift").Num(_echo.Drift, "0.##")
             .Key("driftMovingP95").Num(_echo.DriftMovingP95, "0.##").Key("driftMovingMax").Num(_echo.DriftMovingMax, "0.##")
             .Key("driftSettleWorst").Num(_echo.DriftSettleWorst, "0.##").Key("driftStillP95").Num(_echo.DriftStillP95, "0.##")
             .Key("driftSamples").Num(_echo.DriftSamples)
             .Key("horseDriftP95").Num(_echo.HorseDriftP95, "0.##").Key("horseDriftMax").Num(_echo.HorseDriftMax, "0.##")
             .Key("horseAlongP95").Num(_echo.HorseAlongP95, "0.##").Key("horseAcrossP95").Num(_echo.HorseAcrossP95, "0.##")
             .Key("horseAlongNow").Num(_echo.HorseAlongNow, "0.##").Key("horseAcrossNow").Num(_echo.HorseAcrossNow, "0.##").Key("horseSpeedNow").Num(_echo.HorseSpeedNow, "0.#")
             .Key("horseRideM").Num(_echo.HorseRideM, "0.##").Key("horseRate").Num(_echo.HorseRate, "0.##")
             .Key("horseGait").Num(_echo.HorseGait, "0.##")
             .Key("horsePaceGain").Num(Puppet.Pace.Gain, "0.##").Key("horsePaceMax").Num(Puppet.Pace.MaxRate, "0.##")
             .Key("horsePaceMin").Num(Puppet.Pace.MinRate, "0.##")
             .Key("horseGaitGain").Num(Puppet.Pace.GaitGain, "0.##").Key("horseLead").Num(Puppet.Pace.LeadSeconds, "0.##")
             .Key("horseAim").Num(Puppet.Pace.AimMetres, "0.##")
             .Key("horsePull").Num(Puppet.Pace.Pull, "0.##").Key("horseMaxPull").Num(Puppet.Pace.MaxPull, "0.##")
             .Key("mountedMs").Num(_echo.MountedMs, "0.##").Key("riderOffMs").Num(_echo.RiderOffMs, "0.##")
             .Key("aimEndToEndMedian").Num(_echo.AimMedianDeg, "0.##").Key("aimEndToEndOver5").Num(_echo.AimOver5Pct, "0.#")
             .Key("aimEndToEndMax").Num(_echo.AimErrorMaxDeg, "0.#")
             .Key("aimPlaybackMedian").Num(_echo.AimPlaybackMedianDeg, "0.##").Key("aimPlaybackOver5").Num(_echo.AimPlaybackOver5Pct, "0.#")
             .Key("aimSamples").Num(_echo.AimPlaybackSamples).Key("aiming").Bool(_echo.Aiming)
             .Key("shotsSent").Num(_echo.ShotsSent).Key("shotsShown").Num(_echo.ShotsShown)
             .Key("weaponChanges").Num(_echo.WeaponChanges)
             .Key("drawsSent").Num(_echo.DrawsSent).Key("drawsShown").Num(_echo.DrawsShown)
             .Key("holstersSent").Num(_echo.HolstersSent).Key("holstersShown").Num(_echo.HolstersShown)
             .Key("swapsShown").Num(_echo.SwapsShown).Key("weaponPlaysGivenUp").Num(_echo.WeaponPlaysGivenUp)
             .Key("weaponPlaysCancelled").Num(_echo.WeaponPlaysCancelled)
             .Key("hatOffSent").Num(_echo.HatOffSent).Key("hatOffShown").Num(_echo.HatOffShown)
             .Key("hatOnSent").Num(_echo.HatOnSent).Key("hatOnShown").Num(_echo.HatOnShown)
             .Key("hatMatch").Bool(_echo.HatMatch)
             .Key("punchesSent").Num(_echo.PunchesSent).Key("punchesArrived").Num(_echo.PunchesArrived)
             .Key("grappleEventsSent").Num(_echo.GrappleEventsSent)
             .Key("tackle").Obj().Key("grapplesStarted").Num(_tackle.GrapplesStarted).Key("grapplesEnded").Num(_tackle.GrapplesEnded)
                 .Key("grapplesFromPart").Num(_tackle.GrapplesFromPart).Key("regrabs").Num(_tackle.Regrabs).Key("punchesSent").Num(_tackle.PunchesSent)
                 .Key("punchesHeard").Num(_tackle.PunchesHeard).Key("punchesStale").Num(_tackle.PunchesStale).End()
             .Key("ropes").Obj().Key("started").Num(_ropes.Started).Key("ended").Num(_ropes.Ended)
                 .Key("taken").Num(_ropes.Taken).Key("refused").Num(_ropes.Refused).End()
             .Key("mounts").Obj().Key("sent").Num(_mounts.Sent).Key("taken").Num(_mounts.Taken)
                 .Key("refused").Num(_mounts.Refused).Key("downs").Num(_mounts.Downs).End()
             .Key("downedMs").Num(_echo.DownedMs).Key("downedHeldMs").Num(_echo.DownedHeldMs)
             .Key("bufferMs").Num(_echo.BufferMs)
             .Key("sends").Num(_echo.Sends).Key("arrivals").Num(_echo.Arrivals).Key("inFlight").Num(_echo.InFlight)
             .Key("parts").Num(_echo.PartCount).Key("events").Num(_echo.EventCount)
             .Key("lat").Num(_echo.LatencyMs).Key("jitter").Num(_echo.JitterMs).Key("loss").Num(_echo.LossPct)
             .End();
        }

        Json DevWatchdog()
        {
            var j = new Json().Obj().Key("ok").Bool(true).Key("on").Bool(WatchOn).Key("total").Num(_watch?.Total ?? 0);
            if (WatchOn)
            {
                var s = WatchSampleNow(_clock.ElapsedMilliseconds);
                j.Key("now").Obj().Key("screenFaded").Bool(s.ScreenFaded).Key("sceneExpected").Bool(s.SceneExpected)
                 .Key("mirrors").Num(s.Mirrors).Key("hidden").Num(s.Hidden).Key("saveGuardStuck").Bool(s.SaveGuardStuck)
                 .Key("tickErrors").Num(s.TickErrors)
                 .Key("blackForMs").Num(_watch?.BlackForMs ?? 0)
                 .Key("saveGuard").Obj().Key("locked").Bool(_hostWorld?.InHostStory == true).Key("hostWorldState").Str(_hostWorld?.StateName ?? "Off").End()
                 .End();
            }
            // Live, not from SampleWatchdog's fields: that sampler only runs with [Testing] Watchdog=Yes.
            int advertised = _mirror.AdvertisedCount + _bubbleMirrors.Values.Sum(m => m.AdvertisedCount);
            int shown = _mirror.Count + _bubbleMirrors.Values.Sum(m => m.Count);
            int hiddenNow = _mirror.HiddenCount + _bubbleMirrors.Values.Sum(m => m.HiddenCount) + _doubles.Hidden.Count();
            j.Key("advertised").Num(advertised).Key("shown").Num(shown).Key("missing").Num(NpcCoverage.Missing(advertised, shown, hiddenNow));
            j.Key("violations").Arr();
            if (_watch != null)
                foreach (var v in _watch.Recent)
                    j.Obj().Key("atMs").Num(v.AtMs).Key("rule").Str(v.Rule).Key("detail").Str(v.Detail).End();
            return j.End().End();
        }

        DevBridge.Answer DevGlobal(DevRequest q)
        {
            if (!MissionProbe.GlobalsOk) return new DevBridge.Answer(503, DevHttp.Error("global reads are off: this game build's globals don't match the decompiled ones"));
            int index = q.QInt("index", -1), count = q.QInt("count", 1);
            if (index < 0 || index > 4000000) return new DevBridge.Answer(400, DevHttp.Error("index must be 0..4000000"));
            count = Math.Max(1, Math.Min(count, 64));
            var j = new Json().Obj().Key("ok").Bool(true).Key("index").Num(index).Key("ints").Arr();
            for (int i = 0; i < count; i++) j.Num(MissionProbe.GInt(index + i));
            j.End().Key("floats").Arr();
            for (int i = 0; i < count; i++) j.Num(MissionProbe.GFloat(index + i), "0.####");
            return Ok(j.End().End());
        }

        static Json DevLog(int after, int max)
        {
            var j = new Json().Obj().Key("ok").Bool(true).Key("lines").Arr();
            foreach (var l in DevBridge.LogSince(after, Math.Max(1, Math.Min(max, 400)))) j.Str(l);
            return j.End().End();
        }

        DevBridge.Answer DevCmd(string text)
        {
            var lines = text.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#")).ToList();
            if (lines.Count == 0) return new DevBridge.Answer(400, DevHttp.Error("no command (send them as the body, one per line, or ?line=)"));
            var j = new Json().Obj().Key("ok").Bool(true).Key("ran").Arr();
            foreach (var l in lines)
            {
                if (EchoLine(l)) { j.Str(l); continue; }   // testing: echo and netsim are ours, not the game's
                TestBridge.RunCommand(l, BridgeSnapshot, m => { _goToMission = m; GoToMission(); }, TravelTo);
                j.Str(l);
            }
            return Ok(j.End().End());
        }

        // Testing (plan step 3.1): echo on|off|reset, netsim lat=150 jitter=30 loss=2.
        bool EchoLine(string line)
        {
            var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return false;
            string verb = parts[0].ToLowerInvariant();
            if (verb == "echo")
            {
                string what = parts.Length > 1 ? parts[1].ToLowerInvariant() : "";
                if (what == "on") { Echo.On = true; Log("echo: on"); return true; }
                if (what == "off") { _echo.Clear(); Echo.On = false; Log("echo: off"); return true; }
                if (what == "leak") { _echo.Leak(); return true; }
                if (what == "dropleak") { _echo.DropLeak(); return true; }
                if (what == "reset") { _echo.Reset(); return true; }
                if (what == "rec") { _echo.StartRecording(); return true; }
                if (what == "save") { _echo.SaveRecording(); return true; }
                if (what == "play") { _echo.StartReplay(_clock.ElapsedMilliseconds); return true; }
                return false;
            }
            // Testing (sync step 6): be a guest on a test server on this PC, and come back, without saving the settings
            // file (the browser's join and host write Server, Port and Password there). devjoin <port> | devhost.
            if (verb == "devjoin" && parts.Length > 1 && int.TryParse(parts[1], out int devPort) && ServerLink.ValidPort(devPort) == devPort)
            {
                Log($"dev: joining the test server at 127.0.0.1:{devPort} as a guest (settings file unchanged)");
                _link?.Dispose();
                ClearSession();
                _builtIn?.Dispose();
                _builtIn = null;
                _wantsHost = false;
                Connect("127.0.0.1", devPort, _hostPassword);
                return true;
            }
            if (verb == "devhost")
            {
                Log("dev: hosting our own game again (settings file unchanged)");
                _link?.Dispose();
                ClearSession();
                _builtIn?.Dispose();
                _password = _hostPassword;
                _wantsHost = true;
                _builtIn = StartOwnServer(_hostPassword);
                Connect("127.0.0.1", _hostPort, _hostPassword);
                return true;
            }
            // Testing (sync step 6): popsource <mask>: which source switches run while we're a guest (MirrorWorld.SourceMask).
            if (verb == "popsource" && parts.Length > 1 && int.TryParse(parts[1], out int mask) && mask >= 0 && mask <= 31)
            {
                MirrorWorld.SourceMask = mask;
                Log($"dev: guest world source switches set to {mask}");
                return true;
            }
            // Testing (sync step 5.0): npcecho on|off|reset.
            if (verb == "npcecho")
            {
                string what = parts.Length > 1 ? parts[1].ToLowerInvariant() : "";
                if (what == "on") { NpcEcho.On = true; return true; }
                if (what == "off") { NpcEcho.On = false; return true; }
                if (what == "reset") { _npcEcho.Reset(); Log("npc echo: counters reset"); return true; }
                return false;
            }
            // Testing (plan step 3.7): the copy's horse pace, horsepace gain=0.08 max=1.35 min=0.8 aim=6 pull=0 maxpull=10.
            if (verb == "horsepace")
            {
                float gain = Puppet.Pace.Gain, max = Puppet.Pace.MaxRate, min = Puppet.Pace.MinRate;
                float gaitGain = Puppet.Pace.GaitGain, lead = Puppet.Pace.LeadSeconds, aim = Puppet.Pace.AimMetres;
                float pull = Puppet.Pace.Pull, maxPull = Puppet.Pace.MaxPull;
                foreach (var p in parts)
                {
                    var kv = p.Split('=');
                    if (kv.Length != 2 || !float.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) continue;
                    if (kv[0].Equals("gain", StringComparison.OrdinalIgnoreCase)) gain = Math.Max(0f, Math.Min(v, 1f));
                    else if (kv[0].Equals("max", StringComparison.OrdinalIgnoreCase)) max = Math.Max(1f, Math.Min(v, 2f));
                    else if (kv[0].Equals("min", StringComparison.OrdinalIgnoreCase)) min = Math.Max(0.3f, Math.Min(v, 1f));
                    else if (kv[0].Equals("gaingait", StringComparison.OrdinalIgnoreCase)) gaitGain = Math.Max(0f, Math.Min(v, 2f));
                    else if (kv[0].Equals("lead", StringComparison.OrdinalIgnoreCase)) lead = Math.Max(0f, Math.Min(v, 1f));
                    else if (kv[0].Equals("aim", StringComparison.OrdinalIgnoreCase)) aim = Math.Max(2f, Math.Min(v, 60f));
                    else if (kv[0].Equals("pull", StringComparison.OrdinalIgnoreCase)) pull = Math.Max(0f, Math.Min(v, 10f));
                    else if (kv[0].Equals("maxpull", StringComparison.OrdinalIgnoreCase)) maxPull = Math.Max(0f, Math.Min(v, 15f));
                }
                Puppet.Pace.Gain = gain;
                Puppet.Pace.MaxRate = max;
                Puppet.Pace.MinRate = min;
                Puppet.Pace.GaitGain = gaitGain;
                Puppet.Pace.LeadSeconds = lead;
                Puppet.Pace.AimMetres = aim;
                Puppet.Pace.Pull = pull;
                Puppet.Pace.MaxPull = maxPull;
                Log($"echo: horse pace gain {gain.ToString("0.##", CultureInfo.InvariantCulture)}, max {max.ToString("0.##", CultureInfo.InvariantCulture)}, "
                    + $"min {min.ToString("0.##", CultureInfo.InvariantCulture)}, gait gain {gaitGain.ToString("0.##", CultureInfo.InvariantCulture)}, "
                    + $"lead {lead.ToString("0.##", CultureInfo.InvariantCulture)} s, aim {aim.ToString("0.##", CultureInfo.InvariantCulture)} m"
                    + $", pull {pull.ToString("0.##", CultureInfo.InvariantCulture)}, max pull {maxPull.ToString("0.##", CultureInfo.InvariantCulture)} m/s");
                return true;
            }
            if (verb != "netsim") return false;
            int lat = _echo.LatencyMs, jitter = _echo.JitterMs, loss = _echo.LossPct;
            foreach (var p in parts)
            {
                var kv = p.Split('=');
                if (kv.Length != 2 || !int.TryParse(kv[1], out int v)) continue;
                if (kv[0].Equals("lat", StringComparison.OrdinalIgnoreCase)) lat = Math.Max(0, Math.Min(v, 1000));
                else if (kv[0].Equals("jitter", StringComparison.OrdinalIgnoreCase)) jitter = Math.Max(0, Math.Min(v, 500));
                else if (kv[0].Equals("loss", StringComparison.OrdinalIgnoreCase)) loss = Math.Max(0, Math.Min(v, 100));
            }
            _echo.Sim(lat, jitter, loss);
            _npcEcho.Sim(lat, jitter, loss);
            Log($"echo: netsim lat {lat} ms, jitter {jitter} ms, loss {loss}%");
            return true;
        }
    }
}
