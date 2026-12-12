// The dev bridge's actions (testing only, see DevBridge.cs): our player moves, fights and presses controls; people,
// animals and wagons appear on cue; the clock, weather and god mode change; story missions are listed and travelled to.
// All POST, all on the main script tick. What the bridge made goes again when it stops or the mod reloads.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RDR2;
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    public partial class CoopScript
    {
        readonly Dictionary<uint, long> _devHolds = new Dictionary<uint, long>();   // control -> held until (clock ms)

        sealed class DevFire
        {
            public int Target;          // one target, or
            public bool Hostiles;       // the bridge's live hostile spawns in turn
            public long Until, NextMs;
            public int Damage, Shots;
            public uint Weapon;
        }
        DevFire _devFire;
        const int DevFireEveryMs = 350;

        void DevActionsTick(long now)
        {
            if (_devFire != null) DevFireTick(now);
            if (_replay != null) ReplayTick(now);
            if (_meleeProbe != null) MeleeProbeTick(now);
            if (_ropeProbe != null) RopeProbeTick(now);
            if (_hogtieProbe != null) HogtieProbeTick(now);
            if (_devHolds.Count == 0) return;
            foreach (var kv in _devHolds.ToList())
            {
                if (now >= kv.Value) { _devHolds.Remove(kv.Key); continue; }
                PAD.SET_CONTROL_VALUE_NEXT_FRAME(0, kv.Key, 1f);
            }
        }

        void DevFireTick(long now)
        {
            var f = _devFire;
            if (now < f.NextMs) return;
            f.NextMs = now + DevFireEveryMs;
            int me = PLAYER.PLAYER_PED_ID();
            int target = f.Target;
            if (f.Hostiles)
            {
                var pos = Peds.Position(me);
                target = Cheats.Hostiles.OrderBy(p => Peds.Position(p).DistanceTo(pos)).FirstOrDefault();
            }
            if (now > f.Until || target == 0 || !ENTITY.DOES_ENTITY_EXIST(target) || ENTITY.IS_ENTITY_DEAD(target) || ENTITY.IS_ENTITY_DEAD(me))
            {
                Log($"dev bridge: stopped firing after {f.Shots} shots" + (target != 0 && ENTITY.IS_ENTITY_DEAD(target) ? " (target down)" : ""));
                _devFire = null;
                return;
            }
            var from = Peds.Position(me);
            var to = ENTITY.GET_ENTITY_COORDS(target, true, true) + new Vector3(0f, 0f, 0.4f);   // chest height
            var dir = to - from;
            float len = dir.Length();
            if (len < 0.5f) return;
            dir = dir * (1f / len);
            ENTITY.SET_ENTITY_HEADING(me, (float)(Math.Atan2(dir.Y, dir.X) * 180.0 / Math.PI) - 90f);   // face it
            var muzzle = from + new Vector3(0f, 0f, 0.5f) + dir * 0.9f;
            uint weapon = f.Weapon != 0 && WEAPON.IS_WEAPON_VALID(f.Weapon) ? f.Weapon : MISC.GET_HASH_KEY("WEAPON_REVOLVER_CATTLEMAN");
            MISC.SHOOT_SINGLE_BULLET_BETWEEN_COORDS(muzzle, to, f.Damage, true, weapon, me, true, false, -1f, false);
            f.Shots++;
        }

        void DevActionsStop()
        {
            _devFire = null;
            _meleeProbe = null;
            RopeProbeStop("dev actions stopped");
            HogtieProbeStop("dev actions stopped");
            _devHolds.Clear();
            Cheats.Stop();   // spawns gone, god mode off
        }

        DevBridge.Answer DevAction(DevRequest q)
        {
            bool action = q.Path.StartsWith("/act/") || q.Path.StartsWith("/world/") || q.Path.StartsWith("/mission/")
                || q.Path.StartsWith("/bodyguard/");
            if (!action) return null;
            if (q.Method != "POST" && q.Path != "/mission/list" && q.Path != "/mission/story") return Bad("actions are POST");
            var me = Game.Player.Character;
            if (me == null || !me.Exists()) return new DevBridge.Answer(503, DevHttp.Error("no player (loading screen?)"));
            switch (q.Path)
            {
                case "/act/move": return ActMove(q, me);
                case "/act/combat": return ActCombat(q, me);
                case "/act/prompt": return ActPrompt(q);
                case "/act/interact": return ActInteract(q, me);
                case "/act/melee": return ActMelee(q, me);
                case "/act/rope": return ActRope(q, me);
                case "/act/hogtie": return ActHogtie(q, me);
                case "/world/spawn": return WorldSpawn(q, me);
                case "/world/clear": { int n = Cheats.Spawned; DevActionsStop(); return Done("removed", n); }
                case "/world/env": return WorldEnv(q, me);
                case "/bodyguard/record":   // testing aid: set the first living man's record, so a slot can unlock
                    {
                        int fights = int.TryParse(q.Q("fights"), out var f) ? f : 0;
                        int days = int.TryParse(q.Q("days"), out var d) ? d : 0;
                        _crew.DevSetRecord(fights, days);
                        Log($"dev bridge: bodyguard record {fights} fights, {days} days");
                        return Done("fights", fights);
                    }
                case "/bodyguard/looks":   // testing aid: what the player (or ?ped=) is wearing, category by category
                    {
                        int who = int.TryParse(q.Q("ped", ""), out var p) ? p : PLAYER.PLAYER_PED_ID();
                        int n = Looks.LogComponents(who);
                        return Done("pieces", n);
                    }
                case "/bodyguard/hire":   // testing aid: hire a man, or let them all go
                    {
                        if (q.Q("letgo", "0") == "1") { _crew.DevLetGo(); Log("dev bridge: bodyguard let go"); return Done("letgo", 1); }
                        _crew.DevHire(_clock.ElapsedMilliseconds);
                        Log("dev bridge: bodyguard hired");
                        return Done("hired", 1);
                    }
                case "/world/hide-standins":   // test aid: hide every partner's stand-in as a cutscene could (ShowStandIn brings them back)
                    {
                        int n = 0;
                        foreach (var r in _remotes.Values)
                            if (r.Puppet != null && r.Puppet.Exists) { ENTITY.SET_ENTITY_VISIBLE(r.Puppet.Handle, false); n++; }
                        Log($"dev bridge: hid {n} stand-in(s)");
                        return Done("hidden", n);
                    }
                case "/world/say":   // a test tool's word to the player at the keyboard (the mod's own feed line)
                    {
                        string text = (q.Body != null && q.Body.Length > 0 ? q.Body : q.Q("text", "")).Trim();
                        if (text.Length == 0) return Bad("text is empty");
                        if (text.Length > 200) text = text.Substring(0, 200);
                        Say(text);
                        return Done("said", text.Length);
                    }
                case "/world/fade":   // test aid: the screen black (out=1) or back (out=0), as a mission's scene change does
                    {
                        bool fadeOut = q.Q("out", "1") != "0";
                        if (fadeOut) CAM.DO_SCREEN_FADE_OUT(300); else CAM.DO_SCREEN_FADE_IN(300);
                        Log($"dev bridge: screen fade {(fadeOut ? "out" : "in")}");
                        return Done("fade", fadeOut ? 1 : 0);
                    }
                case "/mission/list": return MissionList(null);
                case "/mission/launch": return MissionList(q.Q("name", ""));
                case "/mission/story": return MissionStory();
                case "/mission/replay": return MissionReplay(q);
                case "/mission/cancel":
                    if (!MissionProbe.GlobalsOk) return new DevBridge.Answer(503, DevHttp.Error("the script globals don't match this game"));
                    {
                        string why = CancelFailScreen();
                        return why != null ? new DevBridge.Answer(409, DevHttp.Error(why))
                            : Ok(new Json().Obj().Key("ok").Bool(true).Key("cancelled").Str(_missionProbe.Running).End());
                    }
                case "/act/support":   // TestBridge's handler (CoopDiagnostics.DeveloperQuery), same arguments as there
                    {
                        var r = DeveloperQuery(new DevHttpRequest("POST", q.Path, q.Body ?? "", new Dictionary<string, string>(q.Query, StringComparer.Ordinal)));
                        return new DevBridge.Answer(r.Status, r.Json);
                    }
                case "/mission/fail":   // a stuck mission: our player dies (god mode off), so the game's own fail screen comes up
                    {
                        string why = FailMission();
                        return why != null ? new DevBridge.Answer(409, DevHttp.Error(why))
                            : Ok(new Json().Obj().Key("ok").Bool(true).Key("failing").Str(_missionProbe.Running).End());
                    }
                case "/mission/skip-checkpoint":
                    return new DevBridge.Answer(501, DevHttp.Error("not built yet: the retail game has no debug skip; the safe way (the game's own " +
                        "'skip checkpoint' after repeated fails) still needs mapping from the decompiled mission scripts"));
            }
            return null;
        }

        static DevBridge.Answer Done(string key, long n) => Ok(new Json().Obj().Key("ok").Bool(true).Key(key).Num(n).End());
        static DevBridge.Answer Bad(string why) => new DevBridge.Answer(400, DevHttp.Error(why));

        static bool TryPoint(DevRequest q, out Vector3 at)
        {
            at = Vector3.Zero;
            float x = q.QFloat("x", float.NaN), y = q.QFloat("y", float.NaN), z = q.QFloat("z", float.NaN);
            if (float.IsNaN(x) || float.IsNaN(y)) return false;
            if (float.IsNaN(z)) { z = 0f; unsafe { float gz = 0f; if (MISC.GET_GROUND_Z_FOR_3D_COORD(x, y, 1000f, &gz, false)) z = gz; } }
            at = new Vector3(x, y, z);
            return true;
        }

        static uint HashOf(string nameOrHex) => Cheats.HashOf(nameOrHex);

        /// <summary>A handle from ?target=: a number, "nearest" (any person), or "hostile" (the nearest of the bridge's hostile spawns alive).</summary>
        int Target(DevRequest q, Ped me)
        {
            string t = q.Q("target", "hostile");
            if (int.TryParse(t, out int h)) return ENTITY.DOES_ENTITY_EXIST(h) ? h : 0;
            var pos = me.Position;
            IEnumerable<int> pool = t.Equals("hostile", StringComparison.OrdinalIgnoreCase)
                ? Cheats.Hostiles
                : EntityScan.Peds(new[] { pos }, 60f).Where(p => p != me.Handle && !ENTITY.IS_ENTITY_DEAD(p));
            return pool.OrderBy(p => Peds.Position(p).DistanceTo(pos)).FirstOrDefault();
        }

        DevBridge.Answer ActMove(DevRequest q, Ped me)
        {
            int ped = me.Handle;
            if (q.Q("stop") == "1") { TASK.CLEAR_PED_TASKS(ped, true, false); return Done("stopped", 1); }
            if (!TryPoint(q, out var at)) return Bad("x and y needed (z optional: ground height)");
            float speed = Math.Max(0.5f, Math.Min(q.QFloat("speed", 2f), 3f));   // 1 walk, 2 run, 3 sprint
            if (PED.IS_PED_ON_MOUNT(ped) || PED.IS_PED_IN_ANY_VEHICLE(ped, false))
                TASK.TASK_GO_TO_COORD_ANY_MEANS(ped, at, speed, 0, false, 0, -1f);
            else
                TASK.TASK_FOLLOW_NAV_MESH_TO_COORD(ped, at, speed, -1, q.QFloat("stopRange", 1f), 0, 40000f);
            Log($"dev bridge: move to {at.X:0.#},{at.Y:0.#},{at.Z:0.#} at speed {speed:0.#}");
            return Ok(new Json().Obj().Key("ok").Bool(true).Key("to").Vec(ToNet(at)).Key("dist").Num(me.Position.DistanceTo(at), "0.#").End());
        }

        DevBridge.Answer ActCombat(DevRequest q, Ped me)
        {
            int ped = me.Handle;
            string action = q.Q("action", "fight").ToLowerInvariant();
            uint weapon = HashOf(q.Q("weapon", action == "equip" || action == "shoot" || action == "aim" || action == "fight" || action == "hostiles" ? "WEAPON_REVOLVER_CATTLEMAN" : null));
            if (weapon != 0 && action != "stop")
            {
                if (!WEAPON.IS_WEAPON_VALID(weapon)) return Bad("not a weapon: " + q.Q("weapon"));
                if (Peds.CurrentWeapon(ped) != weapon)
                {
                    WEAPON.GIVE_WEAPON_TO_PED(ped, weapon, 200, true, false, 0, false, 0.5f, 1f, 0, true, 0f, false);
                    WEAPON.SET_CURRENT_PED_WEAPON(ped, weapon, true, 0, false, false);
                }
            }
            int ms = Math.Max(250, Math.Min(q.QInt("ms", 3000), 60000));
            int target = 0;
            switch (action)
            {
                case "equip": break;
                case "stop": TASK.CLEAR_PED_TASKS(ped, true, false); _devFire = null; break;
                case "hostiles":   // our player fires at the bridge's live hostile spawns, nearest first, until none are left or ms runs out
                    _devFire = new DevFire { Hostiles = true, Until = _clock.ElapsedMilliseconds + Math.Max(ms, q.QInt("ms", 30000)),
                                             Damage = Math.Max(1, Math.Min(q.QInt("damage", 60), 1000)), Weapon = weapon != 0 ? weapon : Peds.CurrentWeapon(ped) };
                    break;
                case "aim":
                case "shoot":
                case "fight":
                    if (q.Q("x") != null && action != "fight")
                    {
                        if (!TryPoint(q, out var at)) return Bad("bad x/y/z");
                        TASK.TASK_SHOOT_AT_COORD(ped, at, ms, MISC.GET_HASH_KEY("FIRING_PATTERN_FULL_AUTO"), 0UL);
                        break;
                    }
                    target = Target(q, me);
                    if (target == 0) return Bad("no target (target=<handle> | nearest | hostile)");
                    if (action == "aim") TASK.TASK_AIM_GUN_AT_ENTITY(ped, target, ms, false, 0);
                    // The game won't run AI shooting tasks on the player while it has control (seen in game): real bullets
                    // from our gun, credited to us, a few a second, the same as pulling the trigger.
                    else if (action == "shoot") _devFire = new DevFire { Target = target, Until = _clock.ElapsedMilliseconds + ms,
                                                                         Damage = Math.Max(1, Math.Min(q.QInt("damage", 60), 1000)), Weapon = weapon != 0 ? weapon : Peds.CurrentWeapon(ped) };
                    else TASK.TASK_COMBAT_PED(ped, target, 0, 16);
                    break;
                case "down":   // our own health to the edge: the co-op down state takes over from the next hit
                    ENTITY.SET_ENTITY_HEALTH(ped, 1, 0);
                    break;
                case "heal":
                    TestBridge.RunCommand("heal", BridgeSnapshot, m => { }, (a, b) => { });
                    break;
                default: return Bad("action: equip | aim | shoot | fight | hostiles | stop | down | heal");
            }
            Log($"dev bridge: combat {action}" + (target != 0 ? $" at {target}" : "") + (weapon != 0 ? $" with {weapon:X8}" : ""));
            return Ok(new Json().Obj().Key("ok").Bool(true).Key("action").Str(action).Key("target").Num(target).Key("weapon").Hex(weapon).End());
        }

        DevBridge.Answer ActPrompt(DevRequest q)
        {
            uint control = HashOf(q.Q("control"));
            if (control == 0) return Bad("control=<INPUT_... name or 0x hash> needed");
            int ms = Math.Max(16, Math.Min(q.QInt("ms", 150), 10000));
            _devHolds[control] = _clock.ElapsedMilliseconds + ms;
            Log($"dev bridge: hold control {control:X8} for {ms} ms");
            return Ok(new Json().Obj().Key("ok").Bool(true).Key("control").Hex(control).Key("ms").Num(ms).End());
        }

        DevBridge.Answer ActInteract(DevRequest q, Ped me)
        {
            int ped = me.Handle;
            string action = q.Q("action", "").ToLowerInvariant();
            var pos = me.Position;
            int pick(Func<int, bool> ok, float r, bool vehicles) =>
                (vehicles ? EntityScan.Vehicles(new[] { pos }, r) : EntityScan.Peds(new[] { pos }, r))
                .Where(ok).OrderBy(h => ENTITY.GET_ENTITY_COORDS(h, true, true).DistanceTo(pos)).FirstOrDefault();
            int target = int.TryParse(q.Q("target", ""), out int t) ? t : 0;
            switch (action)
            {
                case "mount":
                    if (target == 0) target = pick(h => h != ped && PED._IS_THIS_MODEL_A_HORSE(ENTITY.GET_ENTITY_MODEL(h)) && !ENTITY.IS_ENTITY_DEAD(h), 15f, false);
                    if (target == 0) return Bad("no horse within 15 m");
                    if (q.Q("instant") == "1") PED.SET_PED_ONTO_MOUNT(ped, target, -1, true);
                    else TASK.TASK_MOUNT_ANIMAL(ped, target, -1, -1, 2f, 1, 0UL, 0UL);
                    break;
                case "dismount": TASK.TASK_DISMOUNT_ANIMAL(ped, 0, 0UL, 0UL, 0UL, 0); break;
                case "enter":
                    if (target == 0) target = pick(h => true, 15f, true);
                    if (target == 0) return Bad("no vehicle within 15 m");
                    PED.SET_PED_INTO_VEHICLE(ped, target, q.QInt("seat", -1));
                    break;
                case "exit":
                    if (PED.IS_PED_IN_ANY_VEHICLE(ped, false)) TASK.TASK_LEAVE_VEHICLE(ped, PED.GET_VEHICLE_PED_IS_IN(ped, false), 0, 0);
                    break;
                case "hatoff":   // testing: knock our own hat off for the 3.6 echo run
                    PED.KNOCK_OFF_PED_PROP(ped, false, true, false, false);
                    break;
                case "menu":   // a co-op menu row (F10), as the file bridge's menu command
                    TestBridge.RunCommand("menu " + q.Q("label", ""), BridgeSnapshot, m => { }, (a, b) => { });
                    break;
                default: return Bad("action: mount | dismount | enter | exit | hatoff | menu");
            }
            Log($"dev bridge: interact {action}" + (target != 0 ? $" {target}" : ""));
            return Ok(new Json().Obj().Key("ok").Bool(true).Key("action").Str(action).Key("target").Num(target).End());
        }

        unsafe DevBridge.Answer WorldSpawn(DevRequest q, Ped me)
        {
            string kind = q.Q("kind", "lawman");
            int count = Math.Max(1, Math.Min(q.QInt("count", 1), 8));
            if (!CheatRules.CanSpawn(Cheats.Spawned, count)) return Bad($"at most {CheatRules.MaxSpawns} spawns at once: POST /world/clear first");
            float dist = Math.Max(2f, Math.Min(q.QFloat("dist", 15f), 150f));
            // Where: ?x&y[&z], else dist metres ahead of us (spread sideways when there are several).
            Vector3 centre;
            if (!TryPoint(q, out centre)) centre = me.Position + me.ForwardVector * dist;
            float heading = me.Heading + 180f;   // facing us

            var preset = CheatRules.Spawn(kind);
            string vehicle = q.Q("vehicle"), modelArg = q.Q("model");
            bool vehicles = vehicle != null || preset != null && preset.Vehicle;
            uint model = HashOf(modelArg ?? preset?.Model);
            if (vehicles)
            {
                uint vm = HashOf(vehicle ?? preset?.Model);
                if (!Peds.Load(vm) || !STREAMING.IS_MODEL_A_VEHICLE(vm)) return new DevBridge.Answer(503, DevHttp.Error("vehicle model not loaded (yet?): retry, or check the name"));
                var madeVehicles = new List<int>();
                Cheats.Spawn(kind, count, centre, heading, "0x" + vm.ToString("X8"), null, 0, 0, false, false, madeVehicles, vehicle: true);
                var j = new Json().Obj().Key("ok").Bool(true).Key("kind").Str(kind).Key("spawned").Arr();
                foreach (int v in madeVehicles) j.Num(v);
                Log($"dev bridge: spawned {count} x {kind}");
                return Ok(j.End().End());
            }

            if (model == 0) return Bad("kind: " + string.Join(" | ", CheatRules.Spawns.Select(s => s.Key)) + ", or model=<ped model>");
            if (!STREAMING.IS_MODEL_A_PED(model)) return Bad("not a ped model: " + (modelArg ?? preset?.Model ?? ""));
            bool? hostile = q.Q("hostile") != null ? q.Q("hostile") == "1" : (bool?)null;
            var made = new List<int>();
            int n = Cheats.Spawn(kind, count, centre, heading, modelArg ?? preset?.Model, q.Q("weapon"),
                                 q.QInt("health", 0), q.QInt("accuracy", 20), hostile, q.Q("attack", "1") == "1", made);
            if (n == 0) return new DevBridge.Answer(503, DevHttp.Error("model not loaded (yet?): retry once or twice"));
            Log($"dev bridge: spawned {n} x {kind} ({model:X8})" + ((hostile ?? preset?.Hostile) == true ? ", hostile" : ""));
            var jp = new Json().Obj().Key("ok").Bool(true).Key("kind").Str(kind).Key("spawned").Arr();
            foreach (int ped in made) jp.Num(ped);
            return Ok(jp.End().End());
        }

        DevBridge.Answer WorldEnv(DevRequest q, Ped me)
        {
            var j = new Json().Obj().Key("ok").Bool(true);
            int hour = q.QInt("hour", -1);
            if (hour >= 0 && hour <= 23) { CLOCK.SET_CLOCK_TIME(hour, q.QInt("minute", 0), 0); j.Key("hour").Num(hour); }
            string weather = q.Q("weather");
            if (!string.IsNullOrEmpty(weather)) { MISC.SET_WEATHER_TYPE(HashOf(weather), true, true, false, 0f, false); j.Key("weather").Str(weather); }
            string pilot = q.Q("autopilot");   // the mod's own mission autopilot (vehicles): gets on the marked wagon, drives to the marker
            if (pilot != null) { MissionObjectives.Autopilot = pilot == "1"; j.Key("autopilot").Bool(MissionObjectives.Autopilot); }
            string god = q.Q("godmode");
            if (god != null) { Cheats.SetGod(god == "1"); j.Key("godmode").Bool(Cheats.God); }
            float clear = q.QFloat("clear", 0f);
            if (clear > 0f) { MISC.CLEAR_AREA(me.Position, Math.Min(clear, 200f), 0); j.Key("cleared").Num(Math.Min(clear, 200f)); }
            if (q.Q("clearWanted") == "1") { Cheats.ClearWanted(); j.Key("wantedCleared").Bool(true); }
            if (q.Q("heal") == "1") { Cheats.Heal(); j.Key("healed").Bool(true); }
            Log("dev bridge: env " + string.Join(" ", q.Query.Select(kv => kv.Key + "=" + kv.Value)));
            return Ok(j.End());
        }

        DevBridge.Answer MissionList(string launch)
        {
            if (!MissionProbe.GlobalsOk) return new DevBridge.Answer(503, DevHttp.Error("the script globals don't match this game: no mission list"));
            var offered = MissionProbe.Offered(out int done, out int count);
            var me = Peds.Position(PLAYER.PLAYER_PED_ID());
            var j = new Json().Obj().Key("ok").Bool(true).Key("running").Str(_missionProbe.Running)
                .Key("finished").Num(done).Key("of").Num(count).Key("offered").Arr();
            foreach (var o in offered)
                j.Obj().Key("name").Str(o.name).Key("at").Vec(ToNet(o.at)).Key("dist").Num((o.at - me).Length(), "0").End();
            j.End();
            if (!string.IsNullOrEmpty(launch))
            {
                var pick = offered.FirstOrDefault(o => o.name.Equals(launch, StringComparison.OrdinalIgnoreCase));
                if (pick.name == null) return new DevBridge.Answer(404, DevHttp.Error(launch + " is not offered in this save (see /mission/list)"));
                Log($"dev bridge: travelling to {pick.name}'s start");
                TravelTo(pick.at, pick.name);   // its own start trigger runs once we're there
                j.Key("travelledTo").Str(pick.name);
            }
            return Ok(j.End());
        }
            // ---- Mission replays: the game's own "Replay Mission" (pause menu > Progress), asked for the way the menu does. ----
        // The menu puts the mission's flow record in Global_43890; short_update then starts pause_menu_replay_launcher with
        // it (stack 6006) and sets it back to -1 (decompiled 1491.50 short_update func_291). The launcher backs the story up,
        // fades out, puts Arthur at the start and runs the mission. Cancel Mission on the fail screen brings the story back.
        const string ReplayScript = "pause_menu_replay_launcher";
        const int ReplayRequest = 43890;
        // The death/fail screen (short_update func_2309/func_2313): Global_1935630.f_3 its sticky feed message (0: none),
        // Global_1347343.f_11 the flags its buttons set: 4 = Cancel Mission (refused while 64 is set), 1<<10 = waiting.
        const int FailScreen = 1935630 + 3, FailFlags = 1347343 + 11;
        sealed class Replay { public string Name; public int Record; public long Since; public string State = "queued", Error; }
        Replay _replay, _lastReplay;

        DevBridge.Answer MissionStory()
        {
            if (!MissionProbe.GlobalsOk) return new DevBridge.Answer(503, DevHttp.Error("the script globals don't match this game: no mission list"));
            var story = MissionProbe.Story();
            var j = new Json().Obj().Key("ok").Bool(true).Key("running").Str(_missionProbe.Running)
                .Key("finished").Num(story.Count(m => MissionProbe.Finished(m.state))).Key("of").Num(story.Count)
                .Key("failScreen").Bool(MissionProbe.GInt(FailScreen) != 0).Key("missions").Arr();
            foreach (var m in story)
                j.Obj().Key("name").Str(m.name).Key("record").Num(m.record).Key("state").Num(m.state).Key("done").Bool(MissionProbe.Finished(m.state))
                 .Key("replayable").Bool(m.kind == 1 && MissionProbe.Finished(m.state)).Key("offered").Bool(m.offered).End();
            j.End();
            var r = _replay ?? _lastReplay;
            if (r != null)
                j.Key("replay").Obj().Key("name").Str(r.Name).Key("record").Num(r.Record).Key("state").Str(r.State)
                 .Key("error").Str(r.Error).Key("launcherRunning").Bool(LauncherRunning()).End();
            return Ok(j.End());
        }

        static bool LauncherRunning() => SCRIPTS.GET_NUMBER_OF_THREADS_RUNNING_THE_SCRIPT_WITH_THIS_HASH(MISC.GET_HASH_KEY(ReplayScript)) > 0;

        DevBridge.Answer MissionReplay(DevRequest q)
        {
            if (!MissionProbe.GlobalsOk) return new DevBridge.Answer(503, DevHttp.Error("the script globals don't match this game"));
            if (_missionProbe.Running != null) return new DevBridge.Answer(409, DevHttp.Error("a story mission is running: " + _missionProbe.Running));
            if (_replay != null || LauncherRunning() || MissionProbe.GInt(ReplayRequest) > 0) return new DevBridge.Answer(409, DevHttp.Error("a replay is already starting"));
            if (HostWorld.Swapping || _hostWorld?.InHostStory == true) return new DevBridge.Answer(409, DevHttp.Error("in (or swapping to) the host's world"));
            string name = q.Q("name", "");
            var m = MissionProbe.Story().FirstOrDefault(x => x.name.Equals(name, StringComparison.OrdinalIgnoreCase)
                                                           || x.record.ToString(CultureInfo.InvariantCulture) == q.Q("record", "-"));
            if (m.name == null) return new DevBridge.Answer(404, DevHttp.Error("no such story mission (see /mission/story): " + name));
            if (m.kind != 1) return new DevBridge.Answer(409, DevHttp.Error(m.name + " is not a mission the replay launcher takes"));
            if (!MissionProbe.Finished(m.state)) return new DevBridge.Answer(409, DevHttp.Error(m.name + " isn't finished in this save: only finished missions can be replayed"));
            SetGlobal(ReplayRequest, m.record);
            _replay = new Replay { Name = m.name, Record = m.record, Since = Environment.TickCount };
            Log($"dev bridge: replay of {m.name} asked for (flow record {m.record}, as the pause menu does)");
            return Ok(new Json().Obj().Key("ok").Bool(true).Key("replaying").Str(m.name).Key("record").Num(m.record).End());
        }

        void ReplayTick(long now)
        {
            var r = _replay;
            int age = Environment.TickCount - (int)r.Since;
            if (r.State == "queued")
            {
                if (MissionProbe.GInt(ReplayRequest) > 0)
                {
                    if (age > 15000) { SetGlobal(ReplayRequest, -1); EndReplay("short_update didn't take the request in 15 s (taken back)"); }
                    return;
                }
                r.State = "started"; r.Since = Environment.TickCount;
                Log($"dev bridge: replay launcher taken up for {r.Name}");
                return;
            }
            if (_missionProbe.Running != null) { r.State = "running"; Log($"dev bridge: replay of {r.Name}: mission script {_missionProbe.Running} running"); EndReplay(null); }
            else if (!LauncherRunning() && age > 5000) EndReplay("the launcher ended without starting the mission");
            else if (age > 90000) EndReplay("no mission script 90 s after the launcher started");
        }

        void EndReplay(string error)
        {
            if (error != null) { _replay.State = "failed"; _replay.Error = error; Log("dev bridge: replay of " + _replay.Name + " failed: " + error); }
            _lastReplay = _replay;
            _replay = null;
        }

        // Cancel Mission on the death/fail screen, as its button does (short_update func_3368 + func_3371): what a stuck
        // replay needs, since synthetic keys don't reach that screen. Returns why it couldn't, or null.
        internal string CancelFailScreen()
        {
            if (!MissionProbe.GlobalsOk) return "the script globals don't match this game";
            int msg = MissionProbe.GInt(FailScreen), flags = MissionProbe.GInt(FailFlags);
            if (msg == 0) return "no fail screen up";
            if ((flags & 64) != 0) return "this fail screen offers no Cancel Mission";
            SetGlobal(FailFlags, (flags | 4) & ~(1 << 10));
            CAM.DO_SCREEN_FADE_OUT(0);
            UISTICKYFEED._UI_STICKY_FEED_CLEAR_MESSAGE(msg);
            SetGlobal(FailScreen, 0);
            Log($"dev bridge: fail screen: Cancel Mission (flags {flags:X} -> {MissionProbe.GInt(FailFlags):X})");
            return null;
        }

        // Fail the running mission by killing the player (the game's own fail screen then comes up). Returns why it
        // couldn't, or null.
        internal string FailMission()
        {
            if (_missionProbe.Running == null) return "no story mission running";
            if (MissionProbe.InMissionScene || Cutscenes.Active) return "a cutscene is playing: a death is ignored there";
            int ped = PLAYER.PLAYER_PED_ID();
            if (ped == 0) return "no player yet (loading?)";
            Cheats.SetGod(false);
            PLAYER.SET_PLAYER_INVINCIBLE(PLAYER.PLAYER_ID(), false);   // a downed player's hold must not survive the kill
            ENTITY.SET_ENTITY_HEALTH(ped, 0, 0);
            Log($"dev bridge: failing {_missionProbe.Running} (player killed)");
            return null;
        }

        static unsafe void SetGlobal(int global, int value)
        {
            var p = (int*)Game.GetGlobalPtr(global).MemoryAddress;
            if (p != null) *p = value;
        }
    }
}
