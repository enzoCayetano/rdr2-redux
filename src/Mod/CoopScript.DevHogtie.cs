// The dev bridge's hogtie probe (partner hogtie, testing only): does the NPC recipe (Peds.TieOnGround) hogtie our
// real player, what does the game report while it holds, and does Peds.FreeOnGround let go? POST /act/hogtie:
//   action=tie[&ms=6000]   hogtie our player, log once per 500 ms, release by itself after ms (2 s to 15 s)
//   action=free            release now (also what stop and a mod reload do)
// The release is the point: every path ends in FreeOnGround, then a second one 1.5 s later if the game still says tied.
// Nothing here ships a feature; it only answers a question.
using System;
using RDR2;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    public partial class CoopScript
    {
        sealed class HogtieProbe
        {
            public int Ped;
            public long StartMs, Until, NextLog, RetryAt;
            public bool Released;
        }
        HogtieProbe _hogtieProbe;

        static string HogtieReading(int ped)
        {
            return $"hogtied={(PED.IS_PED_HOGTIED(ped) ? 1 : 0)} carriable={ENTITY.GET_CARRIABLE_ENTITY_STATE(ped)} " +
                   $"incap={(PED.IS_PED_INCAPACITATED(ped) ? 1 : 0)} ragdoll={(PED.IS_PED_RAGDOLL(ped) ? 1 : 0)} health={ENTITY.GET_ENTITY_HEALTH(ped)} " +
                   $"speed={ENTITY.GET_ENTITY_SPEED(ped):0.0} tasks={(TASK.GET_IS_TASK_ACTIVE(ped, (int)TaskId.Hogtieable) ? "Hogtieable," : "")}" +
                   $"{(TASK.GET_IS_TASK_ACTIVE(ped, (int)TaskId.Hogtie) ? "Hogtie," : "")}{(TASK.GET_IS_TASK_ACTIVE(ped, (int)TaskId.Carriable) ? "Carriable," : "")}" +
                   $"{(TASK.GET_IS_TASK_ACTIVE(ped, (int)TaskId.KnockedOut) ? "KnockedOut," : "")}{(TASK.GET_IS_TASK_ACTIVE(ped, (int)TaskId.Incapacitated) ? "Incapacitated," : "")}";
        }

        void HogtieProbeTick(long now)
        {
            var p = _hogtieProbe;
            if (!Peds.Exists(p.Ped)) { _hogtieProbe = null; return; }
            if (!p.Released && now >= p.Until)
            {
                p.Released = true;
                Peds.FreeOnGround(p.Ped);
                p.RetryAt = now + 1500;
                Log($"hogtie probe: released: {HogtieReading(p.Ped)}");
            }
            else if (p.Released && p.RetryAt != 0 && now >= p.RetryAt)
            {
                p.RetryAt = 0;
                if (PED.IS_PED_HOGTIED(p.Ped) || ENTITY.GET_CARRIABLE_ENTITY_STATE(p.Ped) != 0)
                {
                    Peds.FreeOnGround(p.Ped);
                    Log($"hogtie probe: still held 1.5 s after release, freed again: {HogtieReading(p.Ped)}");
                }
                else { Log($"hogtie probe: free: {HogtieReading(p.Ped)}"); _hogtieProbe = null; }
                return;
            }
            if (!p.Released && now >= p.NextLog)
            {
                p.NextLog = now + 500;
                Log($"hogtie probe +{now - p.StartMs}ms: {HogtieReading(p.Ped)}");
            }
        }

        void HogtieProbeStop(string why)
        {
            var p = _hogtieProbe;
            if (p == null) return;
            _hogtieProbe = null;
            if (Peds.Exists(p.Ped)) { Peds.FreeOnGround(p.Ped); Log($"hogtie probe: {why}: {HogtieReading(p.Ped)}"); }
        }

        DevBridge.Answer ActHogtie(DevRequest q, Ped me)
        {
            string action = q.Q("action", "tie").ToLowerInvariant();
            if (action == "free") { HogtieProbeStop("freed"); return Done("freed", 1); }
            if (action != "tie") return Bad("action: tie | free");
            if (ENTITY.IS_ENTITY_DEAD(me.Handle) || PED.IS_PED_ON_MOUNT(me.Handle) || PED.IS_PED_IN_ANY_VEHICLE(me.Handle, false)) return Bad("on foot and alive only");
            HogtieProbeStop("replaced");
            int ms = Math.Max(2000, Math.Min(q.QInt("ms", 6000), 15000));
            long now = _clock.ElapsedMilliseconds;
            bool ok = Peds.TieOnGround(me.Handle);
            if (!ok) { Log("hogtie probe: the game gave no carry config for our player"); return Bad("no carry config for the player"); }
            _hogtieProbe = new HogtieProbe { Ped = me.Handle, StartMs = now, Until = now + ms, NextLog = now };
            Log($"hogtie probe: tied our player for {ms} ms: {HogtieReading(me.Handle)}");
            return Ok(new Json().Obj().Key("ok").Bool(true).Key("ms").Num(ms).Key("now").Str(HogtieReading(me.Handle)).End());
        }
    }
}
