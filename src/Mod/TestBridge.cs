// File-driven command bridge for automated in-game testing: inactive unless scripts\RDR2Coop.cmd exists
// (a single throttled File.Exists check every 500 ms for normal play). Reads newline-separated commands,
// deletes the command file, and executes them safely on the main script tick.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RDR2;
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    sealed class TestBridge
    {
        const int PollEveryMs = 500;
        const int StageCheckpointGlobal = 1572864 + 9;
        static readonly string CmdPath = Path.Combine("scripts", "RDR2Coop.cmd");
        static readonly string StatusPath = Path.Combine("scripts", "RDR2Coop.status.json");

        long _nextPollMs;
        static string _postfx;   // the screen effect the postfx command started
        DevHttpBridge _http;

        public void Configure(bool enable)
        {
            Close();
            if (!enable) return;
            try { _http = DevHttpBridge.Start(); }
            catch (Exception e) { CoopScript.Log("dev bridge: listener could not start: " + e.Message); }
        }

        public void Close()
        {
            if (_postfx != null) { GRAPHICS.ANIMPOSTFX_STOP(_postfx); _postfx = null; }   // a test effect must not outlive the mod
            DeleteProbe();
            _http?.Dispose();
            _http = null;
            DevActions.Close();
        }

        /// <summary>bump: hurts the copies of the owner's people a little, with no one to blame (a knock, a short
        /// fall), as the local game does in a fight. Set by CoopScript; returns a line for the log.</summary>
        public static Func<int, string> BumpCopies;
        /// <summary>down: puts our player down as a hit would (set by CoopScript).</summary>
        public static Action<string> GoDown;
        /// <summary>fakemission &lt;name|off&gt;: MissionProbe reports this story mission as running (it does not really
        /// run, so a guest's attempts to end it are seen to fail: the 3-tries cap). fakemission done: the script
        /// stops and the save is taken to have finished it, as a mission complete card needs.</summary>
        public static string FakeMission;
        public static string FakeDone;

        public sealed class Snapshot
        {
            public string Mission;
            public string DialogueRoot;
            public int DialogueLine;
            public IList<Vec3> Objectives;
            public string ObjectiveText;
            public bool CutsceneActive;
            public string CutsceneName;
            public int PlayerCount;
            public string Role;
            public string HostWorldState;
            public MissionCompanion Companions;
            public TeamSupport Support;
            public PosseJobs Jobs;
            public OwnedWorld Owned;
            public bool IsDown;
        }

        public void Tick(long now, Func<Snapshot> getSnapshot, Action<string> goToMission, Action<Vector3, string> travelTo,
                         Func<DevHttpRequest, DevHttpReply> developerQuery)
        {
            _http?.Pump(request => request.Path == "/state" ? new DevHttpReply(200, FormatStatus(getSnapshot(), true)) : developerQuery(request));
            if (now < _nextPollMs) return;
            _nextPollMs = now + PollEveryMs;
            if (!File.Exists(CmdPath)) return;

            string[] lines;
            try
            {
                lines = File.ReadAllLines(CmdPath);
                File.Delete(CmdPath);
            }
            catch (Exception)
            {
                return;   // writer may still hold the file; retry next poll
            }

            foreach (string raw in lines)
            {
                string line = raw?.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;
                try { RunCommand(line, getSnapshot, goToMission, travelTo); }
                catch (Exception e) { CoopScript.Log($"test bridge: '{line}' failed: {e.Message}"); }
            }
        }

        internal static void RunCommand(string line, Func<Snapshot> getSnapshot, Action<string> goToMission, Action<Vector3, string> travelTo)
        {
            var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return;
            string verb = parts[0].ToLowerInvariant();
            switch (verb)
            {
                case "status":
                    WriteStatus(getSnapshot());
                    break;
                case "goto":
                    if (parts.Length >= 2)
                    {
                        CoopScript.Log($"test bridge: goto {parts[1]}");
                        goToMission(parts[1]);
                    }
                    break;
                case "tp":
                    if (parts.Length >= 4
                        && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                        && float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)
                        && float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
                    {
                        CoopScript.Log($"test bridge: tp {x:0.##} {y:0.##} {z:0.##}");
                        travelTo(new Vector3(x, y, z), $"{x:0},{y:0},{z:0}");
                    }
                    break;
                case "heal":
                    Heal();
                    break;
                case "bounty":   // bounty [cents]: the player's own bounty, set when a number is given
                    {
                        int player = PLAYER.PLAYER_ID();
                        if (parts.Length >= 2 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int cents))
                            LAW.SET_BOUNTY(player, cents);
                        CoopScript.Log($"test bridge: bounty {LAW.GET_BOUNTY(player)} cents");
                    }
                    break;
                case "bump":   // bump [damage]: each live copy of the owner's people takes this much, from nobody
                    {
                        int dmg = 50;
                        if (parts.Length >= 2) int.TryParse(parts[1], out dmg);
                        CoopScript.Log($"test bridge: bump {dmg}: " + (BumpCopies?.Invoke(dmg) ?? "no copies here"));
                    }
                    break;
                case "ride":   // ride: the RideDouble key (behind a partner on their horse, into their wagon, or off again)
                    RideDouble.TestPress = true;
                    CoopScript.Log("test bridge: ride");
                    break;
                case "out":   // out: out of any vehicle or off any horse at once, on foot where we are
                    {
                        int me = PLAYER.PLAYER_PED_ID();
                        TASK.CLEAR_PED_TASKS_IMMEDIATELY(me, false, true);
                        CoopScript.Log($"test bridge: out (in a vehicle {PED.IS_PED_IN_ANY_VEHICLE(me, false)}, on a mount {PED.IS_PED_ON_MOUNT(me)})");
                    }
                    break;
                case "vehicle":   // vehicle <model>: one parked 7 m ahead of us (a wagon for the partner bot's "driver" mode)
                    if (parts.Length >= 2) SpawnVehicle(parts[1]);
                    break;
                case "poster":   // poster [<model>|here|at|scn|off]: a wanted-poster prop, to find the model and a wall spot
                    Poster(parts);
                    break;
                case "face":   // face <heading>: turn our player on the spot, so a screenshot shows what is in front
                    if (parts.Length >= 2 && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float face))
                    {
                        int meH = PLAYER.PLAYER_PED_ID();
                        if (ENTITY.DOES_ENTITY_EXIST(meH)) ENTITY.SET_ENTITY_HEADING(meH, face);
                        CAM.SET_GAMEPLAY_CAM_RELATIVE_HEADING(0f, 2f);
                        CAM.SET_GAMEPLAY_CAM_RELATIVE_PITCH(-6f, 2f);
                        CoopScript.Log($"test bridge: face {face:0.0} (heading now {ENTITY.GET_ENTITY_HEADING(meH):0.0})");
                    }
                    break;
                case "down":   // down: our player goes down (a partner can revive; up when no fight is near for 10 s)
                    CoopScript.Log("test bridge: down");
                    GoDown?.Invoke("test bridge");
                    break;
                case "postfx":   // postfx <effect|off> [strength]: one of the game's screen effects, for trying them by hand
                    {
                        if (_postfx != null) { GRAPHICS.ANIMPOSTFX_STOP(_postfx); _postfx = null; }
                        if (parts.Length >= 2 && !parts[1].Equals("off", StringComparison.OrdinalIgnoreCase))
                        {
                            float strength = 1f;
                            if (parts.Length >= 3) float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out strength);
                            _postfx = parts[1];
                            GRAPHICS.ANIMPOSTFX_PLAY(_postfx);
                            GRAPHICS._ANIMPOSTFX_SET_STRENGTH(_postfx, strength);
                        }
                        CoopScript.Log($"test bridge: postfx {_postfx ?? "off"} (strength {(parts.Length >= 3 ? parts[2] : "1")}, running {_postfx != null && GRAPHICS.ANIMPOSTFX_IS_RUNNING(_postfx)})");
                    }
                    break;
                case "fakemission":   // fakemission <script name|done|off>: running here, or finished
                    if (parts.Length >= 2 && parts[1].Equals("done", StringComparison.OrdinalIgnoreCase)) { FakeDone = FakeMission; FakeMission = null; }
                    else if (parts.Length >= 2 && !parts[1].Equals("off", StringComparison.OrdinalIgnoreCase)) { FakeMission = parts[1]; FakeDone = null; }
                    else { FakeMission = null; FakeDone = null; }
                    CoopScript.Log($"test bridge: fakemission {(FakeMission != null ? FakeMission : FakeDone != null ? "done " + FakeDone : "off")}");
                    break;
                case "menu":   // menu <label start>: what Enter on that co-op menu row does
                    {
                        string want = line.Substring(parts[0].Length).Trim();
                        foreach (var row in ServerBrowser.Extras)
                        {
                            string label = null;
                            try { label = row.Label(); } catch (Exception) { }
                            if (label == null || want.Length == 0 || !label.StartsWith(want, StringComparison.OrdinalIgnoreCase)) continue;
                            CoopScript.Log($"test bridge: menu '{label}'");
                            row.Act();
                            return;
                        }
                        CoopScript.Log($"test bridge: no menu row starts with '{want}'");
                    }
                    break;
                default:
                    CoopScript.Log($"test bridge: unknown command '{verb}'");
                    break;
            }
        }

        static int _probePoster;   // the wanted-poster prop the poster command last made
        static readonly string[] PosterModels = { "P_CS_WANTEDALIVE01X", "P_CS_WANTED_BOUNTY_2FOLD", "P_WANTEDPOSTER01X", "P_CS_WANTEDPOSTER01X" };

        // poster [<model>|here|off]: the wanted-poster model by name, listed and spawned a metre ahead with its
        // handle, or the last one put at the spot we face (its coordinates go into WantedPosterSites). A spotted
        // prop is frozen where it is; its handle is only made to delete it, so nothing wraps an entity per command.
        static void Poster(string[] parts)
        {
            if (parts.Length < 2) parts = new[] { parts[0], "here" };
            string what = parts[1].ToLowerInvariant();
            // poster record [height]: hang the paper where the player is looking: 0.75 m ahead of their feet,
            // `height` above them (1.35 m by default). Logs the table line to paste into WantedPosterSites.
            if (what == "record")
            {
                if (_probePoster == 0 || !ENTITY.DOES_ENTITY_EXIST(_probePoster))
                {
                    uint recModel = MISC.GET_HASH_KEY(WantedPosterSites.Model);
                    if (!STREAMING.HAS_MODEL_LOADED(recModel)) { STREAMING.REQUEST_MODEL(recModel, false); for (int i = 0; i < 20 && !STREAMING.HAS_MODEL_LOADED(recModel); i++) Script.Yield(); }
                    _probePoster = OBJECT.CREATE_OBJECT(recModel, Game.Player.Character.Position, false, false, true, false, true);
                    if (_probePoster == 0) { CoopScript.Log("poster record: the poster prop won't spawn"); return; }
                    ENTITY.FREEZE_ENTITY_POSITION(_probePoster, true);
                }
                int who = PLAYER.PLAYER_PED_ID();
                // A ray under the crosshair, not a guessed distance: the paper lands on the wall, board or door
                // the person is aiming at, flush against it, facing back at them.
                var cam = CAM.GET_GAMEPLAY_CAM_COORD();
                var rot = CAM.GET_GAMEPLAY_CAM_ROT(2);
                float yaw = rot.Z * (float)Math.PI / 180f, pitch = rot.X * (float)Math.PI / 180f;
                var dir = new Vector3((float)(-Math.Sin(yaw) * Math.Cos(pitch)), (float)(Math.Cos(yaw) * Math.Cos(pitch)), (float)Math.Sin(pitch));
                var from = new Vector3(cam.X, cam.Y, cam.Z);
                var to = from + dir * 12f;
                bool hit = false;
                var place = to;
                var wall = new Vector3(0f, 0f, 1f);
                int probe = SHAPETEST.START_SHAPE_TEST_LOS_PROBE(from, to, 511, 0, 0);
                if (probe != 0)
                {
                    for (int i = 0; i < 8 && !hit; i++)
                    {
                        Script.Yield();
                        Vector3 end = default, normal = default;
                        int ent = 0;
                        unsafe { if (SHAPETEST.GET_SHAPE_TEST_RESULT(probe, &hit, &end, &normal, &ent) < 2) hit = false; else { place = end; wall = normal; } }
                    }
                }
                Vector3 spot;
                float heading;
                if (hit)
                {
                    // The wall's own normal, turned to face whoever is looking: that is the only heading a
                    // poster can hang at without leaning off the surface.
                    var toCam = new Vector3(cam.X - place.X, cam.Y - place.Y, cam.Z - place.Z);
                    if (wall.X * toCam.X + wall.Y * toCam.Y + wall.Z * toCam.Z < 0f) wall = wall * -1f;
                    float len = Math.Max(0.01f, toCam.Length());
                    spot = new Vector3(place.X + wall.X * 0.03f, place.Y + wall.Y * 0.03f, place.Z + wall.Z * 0.03f);
                    heading = (float)(Math.Atan2(wall.X, wall.Y) * 180.0 / Math.PI);
                }
                else
                {
                    spot = new Vector3(cam.X + (float)Math.Sin(yaw) * 1.6f, cam.Y + (float)Math.Cos(yaw) * 1.6f, cam.Z - 0.1f);
                    heading = rot.Z + 180f;
                }
                ENTITY.SET_ENTITY_COORDS(_probePoster, spot.X, spot.Y, spot.Z, false, false, false, false);
                ENTITY.SET_ENTITY_HEADING(_probePoster, heading);
                var p = ENTITY.GET_ENTITY_COORDS(who, true, true);
                string town = PosseJobSites.Drop(CoopScript.ToNet(p)).Name;
                CoopScript.Log($"poster record: hit {hit} {posInfo(cam)} {spot}, new Spot(\"{town}\", {spot.X:0.00}f, {spot.Y:0.00}f, {spot.Z:0.00}f, {heading:0.0}f),");
                return;
            }
            // poster look: stand 3 m in front of the probe paper, facing it, so a screenshot frames it and its wall
            if (what == "look")
            {
                if (_probePoster == 0 || !ENTITY.DOES_ENTITY_EXIST(_probePoster)) { CoopScript.Log("poster: nothing to look at"); return; }
                var pp = ENTITY.GET_ENTITY_COORDS(_probePoster, true, true);
                float ph = ENTITY.GET_ENTITY_HEADING(_probePoster);
                float rad = ph * (float)Math.PI / 180f;
                var eye = new Vector3(pp.X + (float)Math.Sin(rad) * 3f, pp.Y + (float)Math.Cos(rad) * 3f, pp.Z + 0.2f);
                int who = PLAYER.PLAYER_PED_ID();
                ENTITY.SET_ENTITY_COORDS(who, eye.X, eye.Y, eye.Z, false, false, false, false);
                ENTITY.SET_ENTITY_HEADING(who, ph + 180f);
                CAM.SET_GAMEPLAY_CAM_RELATIVE_HEADING(0f, 2f);   // the camera keeps its old facing otherwise
                CAM.SET_GAMEPLAY_CAM_RELATIVE_PITCH(-8f, 2f);
                CoopScript.Log($"poster look: from {eye.X:0.00} {eye.Y:0.00} {eye.Z:0.00} facing {ph + 180f:0.0} at paper {pp.X:0.00} {pp.Y:0.00} {pp.Z:0.00} heading {ph:0.0}");
                return;
            }
            // poster scn <x> <y> <z> <heading>: the game's own poster scenario point (its PrimaryItem is the
            // paper), to see where a town really hangs a poster without guessing a wall offset.
            if (what == "scn" && parts.Length >= 6
                && float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float sx)
                && float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float sy)
                && float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float sz)
                && float.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out float sh))
            {
                DeleteProbe();
                uint sc = MISC.GET_HASH_KEY("WORLD_PLAYER_INSPECT_POSTER_144CM_W32_2_H48_2_FOLD_VH_P_CS_WANTEDALIVE01X");
                STREAMING._REQUEST_SCENARIO_TYPE(sc, 15, 0, 0);
                int pt = TASK.CREATE_SCENARIO_POINT_HASH(sc, new Vector3(sx, sy, sz), sh, 0, 0, true);
                CoopScript.Log($"poster scn: point {pt} at {sx:0.00} {sy:0.00} {sz:0.00} heading {sh:0.0}");
                for (int i = 0; i < 30 && _probePoster == 0; i++)
                {
                    Script.Yield();
                    int paper = TASK.GET_PROP_FOR_SCENARIO_POINT(pt, "PrimaryItem");
                    if (paper == 0 || !ENTITY.DOES_ENTITY_EXIST(paper)) continue;
                    TASK._DISASSOCIATE_PROP_FROM_SCENARIO(pt, "PrimaryItem");
                    ENTITY.SET_ENTITY_AS_MISSION_ENTITY(paper, false, true);
                    var pc = ENTITY.GET_ENTITY_COORDS(paper, true, true);
                    var rot = ENTITY.GET_ENTITY_ROTATION(paper, 0);
                    _probePoster = paper;
                    CoopScript.Log($"poster scn: paper {paper} at {pc.X:0.00} {pc.Y:0.00} {pc.Z:0.00} rot {rot.X:0.0} {rot.Y:0.0} {rot.Z:0.0}");
                }
                TASK._DELETE_SCENARIO_POINT(pt);
                if (_probePoster != 0 && !ENTITY.DOES_ENTITY_EXIST(_probePoster)) CoopScript.Log("poster scn: the point took the paper with it");
                return;
            }
            if (what == "off")
            {
                DeleteProbe();
                CoopScript.Log("poster: probe removed");
                return;
            }
            // poster at <x> <y> <z> <heading>: the paper by hand, to find the wall offset before the spot is fixed
            if (what == "at" && parts.Length >= 6
                && float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float ax)
                && float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float ay)
                && float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float az)
                && float.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out float ah))
            {
                if (_probePoster == 0 || !ENTITY.DOES_ENTITY_EXIST(_probePoster)) { CoopScript.Log("poster: no model yet; poster <model> first"); return; }
                ENTITY.SET_ENTITY_COORDS(_probePoster, ax, ay, az, false, false, false, false);
                ENTITY.SET_ENTITY_HEADING(_probePoster, ah);
                CoopScript.Log($"poster at: {ax:0.00} {ay:0.00} {az:0.00} heading {ah:0.0} {Where(_probePoster)}");
                return;
            }
            var me = Game.Player.Character;
            if (me == null || !me.Exists()) return;
            if (what == "here")
            {
                if (_probePoster == 0 || !ENTITY.DOES_ENTITY_EXIST(_probePoster)) { CoopScript.Log("poster: no model yet; poster <model> first"); return; }
                var spot = me.Position + me.ForwardVector * 0.35f;
                spot.Z += 0.6f;
                ENTITY.SET_ENTITY_COORDS(_probePoster, spot.X, spot.Y, spot.Z, false, false, false, false);
                ENTITY.SET_ENTITY_HEADING(_probePoster, me.Heading + 180f);
                CoopScript.Log($"poster spot: {spot.X:0.00} {spot.Y:0.00} {spot.Z:0.00} heading {me.Heading + 180f:0.0} (at {me.Position.X:0.0} {me.Position.Y:0.0} {me.Position.Z:0.0})");
                return;
            }
            if (what == "list")
            {
                foreach (string candidate in PosterModels)
                {
                    uint hash = MISC.GET_HASH_KEY(candidate);
                    CoopScript.Log($"poster list: {candidate} 0x{hash:X8} valid {STREAMING.IS_MODEL_VALID(hash)} in cdimage {STREAMING.IS_MODEL_IN_CDIMAGE(hash)}");
                }
                return;
            }
            uint model = MISC.GET_HASH_KEY(parts[1]);
            CoopScript.Log($"poster: {parts[1]} 0x{model:X8} valid {STREAMING.IS_MODEL_VALID(model)}");
            if (!STREAMING.IS_MODEL_VALID(model)) return;
            DeleteProbe();
            // Peds.Load is for peds and vehicles; a prop asks streaming itself.
            if (!STREAMING.HAS_MODEL_LOADED(model))
            {
                STREAMING.REQUEST_MODEL(model, false);
                for (int i = 0; i < 20 && !STREAMING.HAS_MODEL_LOADED(model); i++) Script.Yield();
            }
            if (!STREAMING.HAS_MODEL_LOADED(model)) { CoopScript.Log($"poster: {parts[1]} won't load"); return; }
            var at = me.Position + me.ForwardVector * 1.2f;
            at.Z += 0.6f;
            int obj = OBJECT.CREATE_OBJECT(model, at, false, false, true, false, true);
            STREAMING.SET_MODEL_AS_NO_LONGER_NEEDED(model);
            if (obj == 0) { CoopScript.Log($"poster: {parts[1]} refused to spawn"); return; }
            ENTITY.SET_ENTITY_AS_MISSION_ENTITY(obj, false, true);
            ENTITY.FREEZE_ENTITY_POSITION(obj, true);
            _probePoster = obj;
            CoopScript.Log($"poster: {parts[1]} spawned as {obj} ahead of us");
        }

        // Where the probe paper sits on screen: on-screen or not, its screen point (0-1) and the distance
        // from our eye, so a spot can be checked without guessing from a dark screenshot.
        static string Where(int obj)
        {
            if (!ENTITY.DOES_ENTITY_EXIST(obj)) return "(gone)";
            var me = PLAYER.PLAYER_PED_ID();
            var p = ENTITY.GET_ENTITY_COORDS(obj, true, true);
            float d = me != 0 ? p.DistanceTo(ENTITY.GET_ENTITY_COORDS(me, true, true)) : -1f;
            float sx = 0f, sy = 0f;
            bool on = false;
            if (me != 0) unsafe { on = GRAPHICS.GET_SCREEN_COORD_FROM_WORLD_COORD(p.X, p.Y, p.Z, &sx, &sy); }
            return $"onscreen {on} at {sx:0.00} {sy:0.00}, {d:0.0} m away, heading {ENTITY.GET_ENTITY_HEADING(obj):0}";
        }

        static string posInfo(Vector3 c) => $"cam {c.X:0.00} {c.Y:0.00} {c.Z:0.00}";

        static void DeleteProbe()
        {
            int obj = _probePoster;
            _probePoster = 0;
            if (obj == 0 || !ENTITY.DOES_ENTITY_EXIST(obj)) return;
            unsafe { OBJECT.DELETE_OBJECT(&obj); }
        }

        static void SpawnVehicle(string name)
        {
            var me = Game.Player.Character;
            if (me == null || !me.Exists()) return;
            uint model = MISC.GET_HASH_KEY(name);
            if (!STREAMING.IS_MODEL_A_VEHICLE(model)) { CoopScript.Log($"test bridge: vehicle '{name}' is no vehicle model"); return; }
            if (!Peds.Load(model)) { CoopScript.Log($"test bridge: vehicle {name} won't load"); return; }
            var at = me.Position + me.ForwardVector * 7f;
            int veh = VEHICLE.CREATE_VEHICLE(model, at, me.Heading + 90f, false, false, false, false);
            STREAMING.SET_MODEL_AS_NO_LONGER_NEEDED(model);
            CoopScript.Log($"test bridge: vehicle {name} -> {veh}");
        }

        static void Heal() => Cheats.Heal();

        static string FormatStatus(Snapshot s, bool developer = false)
        {
            var me = Game.Player.Character;
            bool hasMe = me != null && me.Exists();
            Vector3 pos = hasMe ? me.Position : Vector3.Zero;
            int checkpoint = MissionProbe.GlobalsOk ? MissionProbe.GInt(StageCheckpointGlobal) : -1;
            var goals = s.Objectives ?? Array.Empty<Vec3>();

            var sb = new StringBuilder(512);
            sb.Append("{\n");
            sb.Append("  \"utc\": ").Append(JsonStr(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture))).Append(",\n");
            sb.Append("  \"mission\": ").Append(JsonStr(s.Mission)).Append(",\n");
            sb.Append("  \"checkpoint\": ").Append(checkpoint.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"isStoryMission\": ").Append(MissionProbe.StoryMission ? "true" : "false").Append(",\n");
            sb.Append("  \"dialogue\": { \"root\": ").Append(JsonStr(s.DialogueRoot)).Append(", \"line\": ")
              .Append((s.DialogueRoot != null ? s.DialogueLine : -1).ToString(CultureInfo.InvariantCulture)).Append(" },\n");
            sb.Append("  \"objectives\": { \"count\": ").Append(goals.Count.ToString(CultureInfo.InvariantCulture)).Append(", \"coords\": [");
            for (int i = 0; i < goals.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('[')
                  .Append(goals[i].X.ToString("0.###", CultureInfo.InvariantCulture)).Append(", ")
                  .Append(goals[i].Y.ToString("0.###", CultureInfo.InvariantCulture)).Append(", ")
                  .Append(goals[i].Z.ToString("0.###", CultureInfo.InvariantCulture)).Append(']');
            }
            sb.Append("] },\n");
            if (developer) sb.Append("  \"objectiveText\": ").Append(JsonStr(s.ObjectiveText ?? "")).Append(",\n");
            if (developer && s.Support != null)
            {
                sb.Append("  \"support\": {\"phase\":").Append(JsonStr(s.Support.Phase))
                    .Append(",\"partner\":").Append(s.Support.PartnerId)
                    .Append(",\"elapsedMs\":").Append(s.Support.ElapsedMs)
                    .Append(",\"animating\":").Append(s.Support.Animating ? "true" : "false")
                    .Append(",\"tonics\":").Append(hasMe ? SupportInventory.Count(SupportItem.Tonic).ToString(CultureInfo.InvariantCulture) : "null")
                    .Append(",\"revolverAmmo\":").Append(hasMe ? SupportInventory.Count(SupportItem.Ammo).ToString(CultureInfo.InvariantCulture) : "null")
                    .Append(",\"lastCompletedMs\":").Append(s.Support.LastCompletedMs).Append("},\n");
            }
            if (developer && s.Jobs != null) AppendJob(sb, s.Jobs, s.Owned);
            if (developer && s.Companions != null)
            {
                var role = s.Companions;
                sb.Append("  \"appearance\": {\"state\":").Append(JsonStr(role.GuestAppearanceStatus))
                    .Append(",\"player\":").Append(hasMe ? me.Handle : 0)
                    .Append(",\"playerModel\":").Append(hasMe ? ENTITY.GET_ENTITY_MODEL(me.Handle) : 0u)
                    .Append(",\"health\":").Append(hasMe ? ENTITY.GET_ENTITY_HEALTH(me.Handle) : 0)
                    .Append(",\"weapon\":").Append(hasMe ? Peds.CurrentWeapon(me.Handle) : 0u)
                    .Append(",\"roleModel\":").Append(role.GuestAppearanceModel)
                    .Append(",\"head\":").Append(role.GuestAppearanceHead)
                    .Append(",\"sourceHead\":").Append(role.GuestAppearanceSourceHead)
                    .Append(",\"originalHead\":").Append(role.GuestAppearanceOriginalHead)
                    .Append(",\"originalLook\":").Append(role.GuestAppearanceOriginalLook)
                    .Append(",\"look\":").Append(role.GuestAppearanceLook).Append("},\n");
            }
            sb.Append("  \"cutscene\": { \"active\": ").Append(s.CutsceneActive ? "true" : "false")
              .Append(", \"name\": ").Append(JsonStr(s.CutsceneName)).Append(" },\n");
            sb.Append("  \"playerCount\": ").Append(s.PlayerCount.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"role\": ").Append(JsonStr(s.Role)).Append(",\n");
            sb.Append("  \"hostWorld\": ").Append(JsonStr(s.HostWorldState)).Append(",\n");
            sb.Append("  \"down\": ").Append(s.IsDown ? "true" : "false").Append(",\n");
            sb.Append("  \"bounty\": ").Append(LAW.GET_BOUNTY(PLAYER.PLAYER_ID()).ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"pos\": ");
            if (hasMe)
            {
                sb.Append('[')
                  .Append(pos.X.ToString("0.###", CultureInfo.InvariantCulture)).Append(", ")
                  .Append(pos.Y.ToString("0.###", CultureInfo.InvariantCulture)).Append(", ")
                  .Append(pos.Z.ToString("0.###", CultureInfo.InvariantCulture)).Append("]\n");
            }
            else sb.Append("null\n");
            sb.Append("}\n");
            return sb.ToString();
        }

        static void AppendJob(StringBuilder sb, PosseJobs jobs, OwnedWorld owned)
        {
            var job = jobs.Book;
            sb.Append("  \"job\": {\"id\":").Append(job.Id)
                .Append(",\"stage\":").Append(JsonStr(job.Stage.ToString()))
                .Append(",\"kind\":").Append(JsonStr(job.Kind.ToString()))
                .Append(",\"campName\":").Append(JsonStr(jobs.CampName))
                .Append(",\"dropName\":").Append(JsonStr(jobs.DropName))
                .Append(",\"camp\":").Append(Point(job.Camp)).Append(",\"drop\":").Append(Point(job.Drop))
                .Append(",\"total\":").Append(job.Total).Append(",\"remaining\":").Append(job.Remaining)
                .Append(",\"target\":").Append(jobs.TargetHandle).Append(",\"targetNetId\":").Append(jobs.TargetNetId)
                .Append(",\"rewardCount\":").Append(jobs.RewardCount).Append(",\"rewardTotalCents\":").Append(jobs.RewardTotalCents)
                .Append(",\"actors\":[");
            bool first = true;
            foreach (int actor in jobs.Actors)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"handle\":").Append(actor).Append(",\"netId\":").Append(owned?.IdOf(actor) ?? 0).Append('}');
            }
            sb.Append("]},\n");
        }

        static string Point(Vec3 v) => FormattableString.Invariant($"[{v.X:0.###},{v.Y:0.###},{v.Z:0.###}]");

        static void WriteStatus(Snapshot s)
        {
            string tmp = StatusPath + ".tmp";
            File.WriteAllText(tmp, FormatStatus(s), new UTF8Encoding(false));
            File.Copy(tmp, StatusPath, true);
            try { File.Delete(tmp); } catch (Exception) { }
        }

        internal static string JsonStr(string v)
        {
            if (v == null) return "null";
            var sb = new StringBuilder(v.Length + 2);
            sb.Append('"');
            foreach (char c in v)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }
}
