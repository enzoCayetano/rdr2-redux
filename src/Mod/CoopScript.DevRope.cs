// The dev bridge's rope probe (partner lasso, slice 2.0, testing only): can the engine's two-entity rope tether
// the real player ped, which PhysicsTether.Eligible refuses today? POST /act/rope:
//   action=tether&ped=nearest|standin|<handle>[&ms=20000][&hold=1]   rope from that ped's hand to our player;
//                                                                    hold=1 freezes the holder, so walking away pulls
//   action=stop                                                      delete the rope, unfreeze the holder
// Logs "rope probe:" once a second: whether the rope exists and is attached at both ends, whether the game calls us
// lassoed, who the lassoer is, the gap and our speed. Nothing here ships a feature; it only answers a question.
using System;
using RDR2;
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    public partial class CoopScript
    {
        sealed class RopeProbe
        {
            public int Holder, Target, Rope;
            public long StartMs, Until, NextLog;
            public bool Froze;
        }
        RopeProbe _ropeProbe;

        string RopeReading(RopeProbe p)
        {
            bool exists = p.Rope != 0 && PHYSICS.DOES_ROPE_EXIST(p.Rope);
            bool broken = exists && PHYSICS._IS_ROPE_BROKEN(p.Rope);
            bool onHolder = exists && PHYSICS._IS_ROPE_ATTACHED_TO_ENTITY(p.Rope, p.Holder);
            bool onTarget = exists && PHYSICS._IS_ROPE_ATTACHED_TO_ENTITY(p.Rope, p.Target);
            float gap = Peds.Position(p.Holder).DistanceTo(Peds.Position(p.Target));
            return $"rope={(exists ? 1 : 0)} broken={(broken ? 1 : 0)} onHolder={(onHolder ? 1 : 0)} onMe={(onTarget ? 1 : 0)} " +
                   $"lassoed={(PED.IS_PED_LASSOED(p.Target) ? 1 : 0)} lassoer={PED._GET_LASSOER_OF_PED(p.Target)} " +
                   $"gap={gap:0.0} mySpeed={ENTITY.GET_ENTITY_SPEED(p.Target):0.0} hogtied={(PED.IS_PED_HOGTIED(p.Target) ? 1 : 0)}";
        }

        void RopeProbeTick(long now)
        {
            var p = _ropeProbe;
            if (now > p.Until || !Peds.Exists(p.Holder) || !Peds.Exists(p.Target)) { RopeProbeStop("ended"); return; }
            if (now < p.NextLog) return;
            p.NextLog = now + 1000;
            Log($"rope probe +{now - p.StartMs}ms: {RopeReading(p)}");
        }

        void RopeProbeStop(string why)
        {
            var p = _ropeProbe;
            if (p == null) return;
            _ropeProbe = null;
            try
            {
                if (p.Rope != 0 && PHYSICS.DOES_ROPE_EXIST(p.Rope))
                {
                    if (Peds.Exists(p.Holder) && PHYSICS._IS_ROPE_ATTACHED_TO_ENTITY(p.Rope, p.Holder)) PHYSICS.DETACH_ROPE_FROM_ENTITY(p.Rope, p.Holder);
                    if (Peds.Exists(p.Target) && PHYSICS._IS_ROPE_ATTACHED_TO_ENTITY(p.Rope, p.Target)) PHYSICS.DETACH_ROPE_FROM_ENTITY(p.Rope, p.Target);
                    int h = p.Rope;
                    unsafe { PHYSICS.DELETE_ROPE(&h); }
                }
            }
            finally
            {
                if (p.Froze && Peds.Exists(p.Holder)) ENTITY.FREEZE_ENTITY_POSITION(p.Holder, false);
                Log($"rope probe: {why}");
            }
        }

        DevBridge.Answer ActRope(DevRequest q, Ped me)
        {
            string action = q.Q("action", "tether").ToLowerInvariant();
            if (action == "stop") { RopeProbeStop("stopped"); return Done("stopped", 1); }
            if (action != "tether") return Bad("action: tether | stop");
            RopeProbeStop("replaced");
            int holder = MeleePed(q, "ped", me, "nearest");
            if (holder == 0 || holder == me.Handle) return Bad("no holder (ped=nearest | standin | <handle>)");
            var hp = Peds.Position(holder);
            float gap = hp.DistanceTo(me.Position);
            int rope = PHYSICS._ADD_ROPE_2(hp, Vector3.Zero, Math.Max(1.5f, gap + 0.25f), 4, false, -1, -1f);
            if (rope == 0 || !PHYSICS.DOES_ROPE_EXIST(rope)) return Bad("the game made no rope");
            string hand = ENTITY.GET_ENTITY_BONE_INDEX_BY_NAME(holder, "SKEL_R_Hand") >= 0 ? "SKEL_R_Hand" : null;
            string body = ENTITY.GET_ENTITY_BONE_INDEX_BY_NAME(me.Handle, "SKEL_Spine3") >= 0 ? "SKEL_Spine3" : null;
            PHYSICS._ATTACH_ENTITIES_TO_ROPE_2(rope, holder, me.Handle, 0f, 0f, 0f, 0f, 0f, 0f, hand, body);
            long now = _clock.ElapsedMilliseconds;
            int ms = Math.Max(2000, Math.Min(q.QInt("ms", 20000), 120000));
            var p = new RopeProbe { Holder = holder, Target = me.Handle, Rope = rope, StartMs = now, Until = now + ms, NextLog = now };
            if (q.Q("hold") == "1") { ENTITY.FREEZE_ENTITY_POSITION(holder, true); p.Froze = true; }
            _ropeProbe = p;
            Log($"rope probe: tethered holder {holder} to our player for {ms} ms, hold={(p.Froze ? 1 : 0)}: {RopeReading(p)}");
            return Ok(new Json().Obj().Key("ok").Bool(true).Key("holder").Num(holder).Key("ms").Num(ms).Key("now").Str(RopeReading(p)).End());
        }
    }
}
