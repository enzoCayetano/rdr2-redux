// The dev bridge's melee probe (sync step 4.0, testing only): what the game says about a ped while it punches and
// grapples, and which calls make a stand-in swing or grapple on cue. POST /act/melee:
//   action=probe&ped=me|standin|nearest|<handle>&ms=10000   log every change in the melee and grapple readings
//   action=swing&ped=..&target=..&recipe=1|2|3&style=<hash>  1 TASK_MELEE, 2 TASK_PUT_PED_DIRECTLY_INTO_MELEE, 3 _SET_PED_GRAPPLE_ACTION
//   action=grapple&ped=..&target=..&style=<hash>&direct=0|1  TASK_GRAPPLE, or TASK_PUT_PED_DIRECTLY_INTO_GRAPPLE
//   action=flag&ped=..&flag=<n>&on=0|1                       _SET_PED_GRAPPLE_FLAG
//   action=stop                                              end the probe, clear the ped's tasks
using System;
using System.Linq;
using System.Text;
using RDR2;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    public partial class CoopScript
    {
        sealed class MeleeProbe
        {
            public int Ped;
            public long StartMs, Until;
            public string Last;
            public int Lines;
        }
        MeleeProbe _meleeProbe;

        static readonly TaskId[] ProbeTasks =
        {
            TaskId.Melee, TaskId.MoveMelee, TaskId.MeleeResult, TaskId.MeleeUpperBody,
            TaskId.Grapple, TaskId.Grappled, TaskId.MoveGrapple, TaskId.RagdollFrame, TaskId.KnockedOut,
        };

        void MeleeProbeTick(long now)
        {
            var p = _meleeProbe;
            if (now > p.Until || !ENTITY.DOES_ENTITY_EXIST(p.Ped))
            {
                Log($"melee probe: ended after {p.Lines} changes");
                _meleeProbe = null;
                return;
            }
            string line = MeleeReading(p.Ped);
            if (line == p.Last) return;
            p.Last = line;
            p.Lines++;
            Log($"melee probe +{now - p.StartMs}ms: {line}");
        }

        static string MeleeReading(int ped)
        {
            var sb = new StringBuilder();
            sb.Append("act=").Append(PED.IS_PED_PERFORMING_MELEE_ACTION(ped, 0, 0) ? 1 : 0);
            // The phase runs 0..1 through each move: quartered so the log shows the moves, not every frame.
            sb.Append(" phase=").Append((Math.Floor(PED._GET_PED_MELEE_ACTION_PHASE(ped) * 4f) / 4f).ToString("0.00"));
            sb.Append(" target=").Append(PED.GET_MELEE_TARGET_FOR_PED(ped));
            sb.Append(" inMelee=").Append(PED.IS_PED_IN_MELEE_COMBAT(ped) ? 1 : 0);
            sb.Append(" grapState=").Append(PED.GET_PED_GRAPPLE_STATE(ped));
            sb.Append(" style=").Append(PED._GET_PED_GRAPPLE_STYLE(ped).ToString("X8"));
            sb.Append(" flag=").Append(PED._GET_PED_GRAPPLE_FLAG(ped).ToString("X"));
            sb.Append(" grappled=").Append(PED.GET_PED_IS_BEING_GRAPPLED(ped) ? 1 : 0);
            sb.Append(" grappler=").Append(PED._GET_PED_GRAPPLER(ped));
            sb.Append(" tasks=").Append(string.Join(",", ProbeTasks.Where(t => TASK.GET_IS_TASK_ACTIVE(ped, (int)t)).Select(t => t.ToString())));
            return sb.ToString();
        }

        /// <summary>A ped from ?ped= (or ?target=): "me", "standin" (the first partner's), "nearest", or a handle.</summary>
        int MeleePed(DevRequest q, string key, Ped me, string fallback)
        {
            string t = q.Q(key, fallback);
            if (t.Equals("me", StringComparison.OrdinalIgnoreCase)) return me.Handle;
            if (t.Equals("standin", StringComparison.OrdinalIgnoreCase))
                return _remotes.Values.Select(r => r.Puppet).Where(pp => pp != null && pp.Exists).Select(pp => pp.Handle).FirstOrDefault();
            if (int.TryParse(t, out int h)) return ENTITY.DOES_ENTITY_EXIST(h) ? h : 0;
            var pos = me.Position;
            return EntityScan.Peds(new[] { pos }, 60f).Where(x => x != me.Handle && !ENTITY.IS_ENTITY_DEAD(x))
                .OrderBy(x => Peds.Position(x).DistanceTo(pos)).FirstOrDefault();
        }

        DevBridge.Answer ActMelee(DevRequest q, Ped me)
        {
            string action = q.Q("action", "probe").ToLowerInvariant();
            if (action == "stop")
            {
                if (_meleeProbe != null) Log($"melee probe: stopped after {_meleeProbe.Lines} changes");
                _meleeProbe = null;
                int s = MeleePed(q, "ped", me, "me");
                if (s != 0 && s != me.Handle) TASK.CLEAR_PED_TASKS(s, true, false);
                return Done("stopped", 1);
            }
            int ped = MeleePed(q, "ped", me, action == "probe" ? "me" : "standin");
            if (ped == 0) return Bad("no ped (ped=me | standin | nearest | <handle>)");
            int target = action == "probe" || action == "flag" ? 0 : MeleePed(q, "target", me, "me");
            // A stand-in's own playback retasks it every frame: hold it, as a real grapple does.
            if (action == "swing" || action == "grapple")
                foreach (var r in _remotes.Values)
                    if (r.Puppet != null && r.Puppet.Exists && r.Puppet.Handle == ped) r.Puppet.HoldForGrapple(Math.Max(500, Math.Min(q.QInt("hold", 5000), 20000)));
            uint style = HashOf(q.Q("style", ""));
            switch (action)
            {
                case "probe":
                    int ms = Math.Max(1000, Math.Min(q.QInt("ms", 10000), 120000));
                    long now = _clock.ElapsedMilliseconds;
                    _meleeProbe = new MeleeProbe { Ped = ped, StartMs = now, Until = now + ms };
                    Log($"melee probe: watching {ped} for {ms} ms");
                    return Ok(new Json().Obj().Key("ok").Bool(true).Key("ped").Num(ped).Key("ms").Num(ms).Key("now").Str(MeleeReading(ped)).End());
                case "swing":
                    if (target == 0) return Bad("no target");
                    int recipe = q.QInt("recipe", 1);
                    if (recipe == 1) TASK.TASK_MELEE(ped, target, style, 0UL, 0UL, 0f, 0UL, 0f);
                    else if (recipe == 2) TASK.TASK_PUT_PED_DIRECTLY_INTO_MELEE(ped, target, style, 0f, 0f, false, 0);
                    else if (recipe == 3) PED._SET_PED_GRAPPLE_ACTION(ped, style);
                    else return Bad("recipe: 1 | 2 | 3");
                    Log($"melee probe: swing recipe {recipe} {ped} -> {target} style {style:X8}");
                    break;
                case "grapple":
                    if (target == 0) return Bad("no target");
                    bool direct = q.Q("direct") == "1";
                    if (q.Q("snap") == "1")
                    {
                        // In position first, as the attacker's GrappleStart will say: 0.8 m in front of the target, facing it.
                        var tp = Peds.Position(target);
                        float th = ENTITY.GET_ENTITY_HEADING(target);
                        double rad = th * Math.PI / 180.0;
                        var at = tp + new RDR2.Math.Vector3((float)-Math.Sin(rad) * 0.8f, (float)Math.Cos(rad) * 0.8f, 0f);
                        ENTITY.SET_ENTITY_COORDS(ped, at.X, at.Y, at.Z - 1f, false, false, false, false);
                        ENTITY.SET_ENTITY_HEADING(ped, th + 180f);
                    }
                    bool started = true;
                    if (direct) TASK.TASK_PUT_PED_DIRECTLY_INTO_GRAPPLE(ped, target, style, 0f, 0f, false, 0);
                    else started = TASK.TASK_GRAPPLE(ped, target, style, 0, 0f, 0, 0);
                    Log($"melee probe: grapple {(direct ? "direct" : "task")} {ped} -> {target} style {style:X8}: {(started ? "started" : "refused")}");
                    break;
                case "flag":
                    PED._SET_PED_GRAPPLE_FLAG(ped, q.QInt("flag", 0), q.Q("on", "1") == "1");
                    Log($"melee probe: grapple flag {q.QInt("flag", 0)} {(q.Q("on", "1") == "1" ? "on" : "off")} on {ped}");
                    break;
                default: return Bad("action: probe | swing | grapple | flag | stop");
            }
            return Ok(new Json().Obj().Key("ok").Bool(true).Key("action").Str(action).Key("ped").Num(ped).Key("target").Num(target)
                .Key("style").Hex(style).Key("now").Str(MeleeReading(ped)).End());
        }
    }
}
