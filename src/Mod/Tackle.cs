// Tackles, grapples and punches between players (sync step 4; #21 before it). The attacker's game owns a
// grapple: when our player tackles or grabs a partner's stand-in, we send GrappleStart, our Task part names the
// victim while we hold them, and GrappleEnd says how it ended. The victim's game plays its side from those: the
// attacker's stand-in is put in place and straight into the hold (TASK_PUT_PED_DIRECTLY_INTO_GRAPPLE with the
// face-up mount, the one recipe that engaged in the 10 Dec probe). Inside the hold the stand-in picks its own
// moves (accepted for now), so its blows are made harmless (Melee.Shield): only the attacker's game hurts us.
// The victim may break free; the attacker's game then lets go. Rules: Net/GrappleRules.cs.
//
// NPC copies keep ActionKind.Tackle (MirrorWorld/OwnedWorld) until step 5; StartGrapple and KnockDown serve them.
using System;
using System.Collections.Generic;
using System.Linq;
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    sealed class TackleSync
    {
        const float SprintTackleRange = 2.5f;
        const int GrappleGraceMs = 1500;   // a grapple that hasn't engaged by then won't
        const int ShieldTailMs = 2000;     // the stand-in's last swing can land just after the release
        static uint _meleeInput, _grappleInput, _tackleStyle, _directStyle;

        static uint MeleeInput => _meleeInput != 0 ? _meleeInput : (_meleeInput = MISC.GET_HASH_KEY("INPUT_MELEE_ATTACK"));
        static uint GrappleInput => _grappleInput != 0 ? _grappleInput : (_grappleInput = MISC.GET_HASH_KEY("INPUT_MELEE_GRAPPLE"));
        static uint TackleStyle => _tackleStyle != 0 ? _tackleStyle : (_tackleStyle = MISC.GET_HASH_KEY("AR_GRAPPLE_MOUNT_STANDING_FROM_FRONT"));
        static uint DirectStyle => _directStyle != 0 ? _directStyle : (_directStyle = MISC.GET_HASH_KEY("AR_GRAPPLE_MOUNT_FACEUP_FROM_FRONT"));

        /// <summary>Events for our next State packet (CoopScript.Parts drains it).</summary>
        public readonly List<SyncEvent> Outbox = new List<SyncEvent>();
        public int GrapplesStarted, GrapplesEnded, GrapplesFromPart, PunchesSent, PunchesHeard, PunchesStale;

        // Our side as the attacker.
        readonly GrappleLead _lead = new GrappleLead();
        bool _leadEngaged;
        long _leadFreeSince;
        const int LeadFreeMs = 500;
        uint _leadStyle;
        readonly Dictionary<byte, long> _sentAt = new Dictionary<byte, long>();
        readonly PunchCue _punch = new PunchCue();

        // Our side as the victim, one tracker per partner.
        readonly Dictionary<byte, GrappleVictim> _victims = new Dictionary<byte, GrappleVictim>();
        readonly Dictionary<byte, TaskPart> _task = new Dictionary<byte, TaskPart>();
        readonly Dictionary<byte, long> _heardMs = new Dictionary<byte, long>();
        byte _heldBy;                 // the partner whose stand-in holds us (0: none)
        long _heldAt, _shieldUntil, _freeSince;
        const int BreakoutMs = 500;        // out of the hold this long in our game: we broke free
        const int StruggleMs = 1500;       // ... if we pressed a melee or grapple control this recently
        long _struggleMs = long.MinValue / 2;
        public int Regrabs;
        static uint[] _struggle;
        static uint[] StruggleInputs => _struggle ?? (_struggle = new[]
        {
            MISC.GET_HASH_KEY("INPUT_MELEE_GRAPPLE_BREAKOUT"), MISC.GET_HASH_KEY("INPUT_MELEE_GRAPPLE_REVERSAL"),
            MISC.GET_HASH_KEY("INPUT_MELEE_GRAPPLE"), MISC.GET_HASH_KEY("INPUT_MELEE_ATTACK"),
        });
        bool _engaged, _fellBack;
        long _lastTakenMs = -TackleRules.CooldownMs;

        ushort _myNetId;

        internal static void StartGrapple(int attacker, int target)
        {
            if (!TASK.TASK_GRAPPLE(attacker, target, TackleStyle, 0, 0f, 0, 0))
                TASK.TASK_PUT_PED_DIRECTLY_INTO_GRAPPLE(attacker, target, DirectStyle, 0f, 0f, false, 0);
        }

        /// <summary>Every frame.</summary>
        public void Tick(ServerLink link, int me, Dictionary<byte, Puppet> puppets, ushort myNetId, Func<byte, ushort> netIdOf,
            bool blocked, long now)
        {
            _myNetId = myNetId;
            TickPunch(me, puppets, netIdOf, now);
            TickVictims(link, me, puppets, blocked, now);
            if (_shieldUntil != 0 && _heldBy == 0 && now >= _shieldUntil) { _shieldUntil = 0; Melee.Shield(false); }
            if (_lead.Holding) TickLead(link, me, puppets, now);
            if (link.Roster.Count < 2 || MissionProbe.InMissionScene || Cutscenes.Playing || _lead.Holding || _heldBy != 0) return;

            bool press = PAD.IS_CONTROL_JUST_PRESSED(0, MeleeInput) || PAD.IS_CONTROL_JUST_PRESSED(0, GrappleInput);
            bool sprintMelee = press && !PED.IS_PED_ON_MOUNT(me) && !PED.IS_PED_IN_ANY_VEHICLE(me, false)
                && !PED.GET_PED_IS_BEING_GRAPPLED(me) && (TASK.IS_PED_SPRINTING(me) || TASK.IS_PED_RUNNING(me));
            var myPos = sprintMelee ? Peds.Position(me) : default(Vector3);

            foreach (var kv in puppets)
            {
                byte id = kv.Key;
                var puppet = kv.Value;
                if (!puppet.Exists) continue;
                if (PED.GET_PED_IS_BEING_GRAPPLED(puppet.Handle) && PED._GET_PED_GRAPPLER(puppet.Handle) == me)
                {
                    // We grabbed their stand-in with the game's own grapple.
                    BeginLead(link, me, id, netIdOf(id), now, "grabbed");
                    return;
                }
                if (sprintMelee && !PED.IS_PED_RAGDOLL(puppet.Handle) && !PED.IS_PED_ON_MOUNT(puppet.Handle)
                    && !PED.IS_PED_IN_ANY_VEHICLE(puppet.Handle, false)
                    && puppet.Position.DistanceTo(myPos) <= SprintTackleRange
                    && !(_sentAt.TryGetValue(id, out long last) && now - last < TackleRules.CooldownMs))
                {
                    StartGrapple(me, puppet.Handle);
                    BeginLead(link, me, id, netIdOf(id), now, "tackled");
                    return;
                }
            }
        }

        void BeginLead(ServerLink link, int me, byte id, ushort victimNetId, long now, string verb)
        {
            if (victimNetId == 0 || _myNetId == 0) return;   // their parts haven't named them yet
            _sentAt[id] = now;
            byte session = _lead.Begin(id, now);
            _leadEngaged = false;
            _leadFreeSince = 0;
            uint style = PED._GET_PED_GRAPPLE_STYLE(me);
            _leadStyle = style != 0 ? style : TackleStyle;
            Outbox.Add(new SyncEvent
            {
                Kind = SyncEventKind.GrappleStart, Entity = _myNetId, Target = victimNetId, Session = session, Style = _leadStyle,
                Origin = CoopScript.ToNet(Peds.Position(me)), Heading = ENTITY.GET_ENTITY_HEADING(me), TimeMs = (int)now,
            });
            GrapplesStarted++;
            CoopScript.Log($"tackle: {verb} {link.NameOf(id)}'s stand-in (grapple {session}): told their game");
        }

        void TickLead(ServerLink link, int me, Dictionary<byte, Puppet> puppets, long now)
        {
            puppets.TryGetValue(_lead.Victim, out var puppet);
            // Our readings blink off between grapple moves (11 Dec: one 40 s hold went out as three grapples), so the
            // hold counts until both sides have read "free" for LeadFreeMs.
            bool inGrapple = PED.GET_PED_GRAPPLE_STATE(me) > 0 || TASK.GET_IS_TASK_ACTIVE(me, (int)TaskId.Grapple)
                || (puppet != null && puppet.Exists && PED.GET_PED_IS_BEING_GRAPPLED(puppet.Handle) && PED._GET_PED_GRAPPLER(puppet.Handle) == me);
            if (inGrapple) { _leadEngaged = true; _leadFreeSince = 0; }
            else if (_leadEngaged && _leadFreeSince == 0) _leadFreeSince = now;
            GrappleOutcome outcome;
            if (puppet == null || !puppet.Exists) outcome = GrappleOutcome.Abort;
            else if (_leadEngaged && !inGrapple && now - _leadFreeSince >= LeadFreeMs) outcome = PED.IS_PED_RAGDOLL(puppet.Handle) ? GrappleOutcome.Throw : GrappleOutcome.Release;
            else if (!_leadEngaged && now - _lead.StartedMs > GrappleGraceMs) outcome = GrappleOutcome.Abort;
            else return;
            EndLead(link, outcome, now);
        }

        void EndLead(ServerLink link, GrappleOutcome outcome, long now)
        {
            byte victim = _lead.Victim;
            byte session = _lead.Finish();
            if (session == 0) return;
            Outbox.Add(new SyncEvent { Kind = SyncEventKind.GrappleEnd, Entity = _myNetId, Session = session, Outcome = outcome, TimeMs = (int)now });
            GrapplesEnded++;
            CoopScript.Log($"tackle: grapple {session} on {link.NameOf(victim)} ended ({outcome})");
        }

        /// <summary>Our Task part: the grapple we hold and on whom, or nothing.</summary>
        public TaskPart LeadTask(Func<byte, ushort> netIdOf)
            => _lead.Holding ? TaskPart.From(TaskId.Grapple, netIdOf(_lead.Victim), _leadStyle) : TaskPart.From(TaskId.None, 0, 0);

        void TickPunch(int me, Dictionary<byte, Puppet> puppets, Func<byte, ushort> netIdOf, long now)
        {
            if (_myNetId == 0 || !Peds.Exists(me)) return;
            bool inMelee = TASK.GET_IS_TASK_ACTIVE(me, (int)TaskId.Melee);
            if (!_punch.Scan(inMelee, PED._GET_PED_MELEE_ACTION_PHASE(me), now)) return;
            int target = PED.GET_MELEE_TARGET_FOR_PED(me);
            ushort targetId = 0;
            if (target != 0)
                foreach (var kv in puppets)
                    if (kv.Value.Exists && kv.Value.Handle == target) { targetId = netIdOf(kv.Key); break; }
            Outbox.Add(new SyncEvent { Kind = SyncEventKind.Punch, Entity = _myNetId, Target = targetId, TimeMs = (int)now });
            PunchesSent++;
        }

        /// <summary>A partner's Task part, as it arrives.</summary>
        public void OnTaskPart(byte from, TaskPart p) => _task[from] = p;

        /// <summary>Anything from a partner: when we last heard them.</summary>
        public void OnHeard(byte from, long now) => _heardMs[from] = now;

        GrappleVictim VictimOf(byte from)
        {
            if (!_victims.TryGetValue(from, out var v)) _victims[from] = v = new GrappleVictim();
            return v;
        }

        /// <summary>A grapple or punch event from a partner, in sequence. senderNowMs: their state's clock in the same packet.</summary>
        public void OnEvent(byte from, SyncEvent e, int senderNowMs, ServerLink link, Puppet actor, int me, bool blocked, long now)
        {
            switch (e.Kind)
            {
                case SyncEventKind.GrappleStart:
                {
                    if (e.Target == 0 || e.Target != _myNetId) return;   // someone else's grapple
                    if (_lead.Holding && _lead.Victim == from)
                    {
                        // We tackled each other: one contest, the lower id attacks.
                        if (GrappleRules.KeepLead(link.MyId, from, _lead.StartedMs, now)) return;
                        if (actor != null && actor.Exists) TASK.CLEAR_PED_TASKS(actor.Handle, true, false);
                        EndLead(link, GrappleOutcome.Abort, now);
                    }
                    var v = VictimOf(from);
                    if (v.OnStart(e.Session, e.TimeMs, senderNowMs, now) != GrappleAction.Start) return;
                    if (!Accept(link, from, actor, me, blocked, now))
                    {
                        v.Breakout(now);
                        SendEnd(v.Session, GrappleOutcome.Abort, now);
                        return;
                    }
                    PlayVictim(link, from, actor, me, CoopScript.ToGame(e.Origin), e.Heading, now);
                    return;
                }
                case SyncEventKind.GrappleEnd:
                {
                    if (_lead.Holding && _lead.OnEnd(from, e.Session))
                    {
                        // They broke free in their game: let their stand-in (the one we hold) go here.
                        if (actor != null && actor.Exists) TASK.CLEAR_PED_TASKS(actor.Handle, true, false);
                        _lead.Finish();
                        GrapplesEnded++;
                        CoopScript.Log($"tackle: {link.NameOf(from)} broke free of grapple {e.Session}");
                        return;
                    }
                    if (VictimOf(from).OnEnd(e.Session, now) == GrappleAction.End) StopVictim(link, from, actor, me, e.Outcome, now);
                    return;
                }
                case SyncEventKind.Punch:
                    PunchesHeard++;
                    if (PunchCue.Stale(e.TimeMs, senderNowMs)) PunchesStale++;
                    // Playback waits for a swing recipe that plays once on cue (none found in the 10 Dec probe).
                    return;
            }
        }

        bool Accept(ServerLink link, byte from, Puppet actor, int me, bool blocked, long now)
        {
            if (actor == null || !actor.Exists) return false;
            bool downOrDead = ENTITY.IS_ENTITY_DEAD(me) || PED.IS_PED_INCAPACITATED(me) || PED.IS_PED_HOGTIED(me)
                || PED.IS_PED_RAGDOLL(me) || PED.GET_PED_IS_BEING_GRAPPLED(me);
            bool mountedOrVeh = PED.IS_PED_ON_MOUNT(me) || PED.IS_PED_IN_ANY_VEHICLE(me, false);
            if (_heldBy != 0 && _heldBy != from) downOrDead = true;   // one hold at a time
            if (!TackleRules.CanAccept(downOrDead, mountedOrVeh, blocked, CoopScript.ToNet(actor.Position),
                    CoopScript.ToNet(Peds.Position(me)), _lastTakenMs, now))
            {
                CoopScript.Log($"tackle: ignored a grapple from {link.NameOf(from)} (blocked or out of range)");
                return false;
            }
            return true;
        }

        void PlayVictim(ServerLink link, byte from, Puppet actor, int me, Vector3 at, float heading, long now)
        {
            _lastTakenMs = now;
            _heldBy = from;
            _heldAt = now;
            _engaged = false;
            _fellBack = false;
            _freeSince = 0;
            Melee.Shield(true);
            actor.HoldForGrapple(GrappleGraceMs);
            ENTITY._SET_ENTITY_COORDS_AND_HEADING(actor.Handle, at, heading, false, false, false);
            TASK.TASK_PUT_PED_DIRECTLY_INTO_GRAPPLE(actor.Handle, me, DirectStyle, 0f, 0f, false, 0);
            CoopScript.Say($"Co-op: {link.NameOf(from)} grabbed you");
            CoopScript.Log($"tackle: {link.NameOf(from)}'s grapple {VictimOf(from).Session} plays here");
        }

        void StopVictim(ServerLink link, byte from, Puppet actor, int me, GrappleOutcome outcome, long now)
        {
            if (_heldBy != from) return;
            _heldBy = 0;
            _shieldUntil = now + ShieldTailMs;
            if (actor != null && actor.Exists)
            {
                TASK.CLEAR_PED_TASKS(actor.Handle, true, false);   // ends the hold and its own fight
                if (outcome == GrappleOutcome.Throw && !PED.IS_PED_RAGDOLL(me)) KnockDown(me, actor.Position);
            }
            CoopScript.Log($"tackle: {link.NameOf(from)}'s grapple ended ({outcome})");
        }

        void SendEnd(byte session, GrappleOutcome outcome, long now)
        {
            if (session == 0 || _myNetId == 0) return;
            Outbox.Add(new SyncEvent { Kind = SyncEventKind.GrappleEnd, Entity = _myNetId, Session = session, Outcome = outcome, TimeMs = (int)now });
        }

        void TickVictims(ServerLink link, int me, Dictionary<byte, Puppet> puppets, bool blocked, long now)
        {
            foreach (var kv in puppets)
            {
                byte from = kv.Key;
                var actor = kv.Value;
                var v = VictimOf(from);
                bool names = _task.TryGetValue(from, out var t) && t.Task == (ushort)TaskId.Grapple && t.Target != 0 && t.Target == _myNetId;
                long heard = _heardMs.TryGetValue(from, out long h) ? h : now;
                var act = v.Tick(names, heard, now);
                if (act == GrappleAction.Start)
                {
                    // The start event was lost: the attacker's part says they hold us.
                    GrapplesFromPart++;
                    if (Accept(link, from, actor, me, blocked, now)) PlayVictim(link, from, actor, me, actor.Position, ENTITY.GET_ENTITY_HEADING(actor.Handle), now);
                    else { v.Breakout(now); }
                }
                else if (act == GrappleAction.End) StopVictim(link, from, actor, me, GrappleOutcome.Abort, now);
            }

            if (_heldBy == 0) return;
            var held = VictimOf(_heldBy);
            puppets.TryGetValue(_heldBy, out var by);
            // The attacker's stand-in is ours to pose for the whole hold, not its playback's: a 1.5 s hold let the
            // playback end the grapple about a second later (10 Dec, four grapples in a row).
            if (by != null && by.Exists) by.HoldForGrapple(500);
            foreach (uint input in StruggleInputs)
                if (PAD.IS_CONTROL_JUST_PRESSED(0, input) || PAD.IS_DISABLED_CONTROL_JUST_PRESSED(0, input)) { _struggleMs = now; break; }
            // The stand-in's own grapple is the truth: ours reads "not grappled" for a moment between its moves
            // (10 Dec: false at ~2 s while the stand-in still held us at state 5), and taking that for a breakout
            // cleared the stand-in and ended every hold.
            bool grappled = PED.GET_PED_IS_BEING_GRAPPLED(me)
                || (by != null && by.Exists && (PED.GET_PED_GRAPPLE_STATE(by.Handle) > 0 || TASK.GET_IS_TASK_ACTIVE(by.Handle, (int)TaskId.Grapple)));
            if (grappled) { _engaged = true; _freeSince = 0; }
            else if (_engaged && _freeSince == 0) _freeSince = now;
            if (!_engaged && !_fellBack && now - _heldAt >= GrappleGraceMs)
            {
                // The hold never engaged here (slope, a wall): fall down as the old tackle did; the attacker's end still ends it.
                _fellBack = true;
                if (by != null && by.Exists) KnockDown(me, by.Position);
                CoopScript.Log("tackle: the grapple didn't engage here (ragdoll fallback)");
            }
            else if (_engaged && !grappled && now - _freeSince >= BreakoutMs && now - _struggleMs > StruggleMs)
            {
                // Out of the hold with no struggle from us: the stand-in's own fight AI let go (it finishes a hold in
                // about 3.5 s, 10 Dec), while the attacker's game still holds us. Back into the hold.
                if (by != null && by.Exists)
                {
                    TASK.TASK_PUT_PED_DIRECTLY_INTO_GRAPPLE(by.Handle, me, DirectStyle, 0f, 0f, false, 0);
                    Regrabs++;
                }
                _engaged = false;
                _heldAt = now;
                _freeSince = 0;
            }
            else if (_engaged && !grappled && now - _freeSince >= BreakoutMs && held.Breakout(now))
            {
                // We broke free in our game: the attacker's game lets go of our stand-in.
                SendEnd(held.Session, GrappleOutcome.Breakout, now);
                byte from = _heldBy;
                StopVictim(link, from, by, me, GrappleOutcome.Breakout, now);
                CoopScript.Log($"tackle: broke free of {link.NameOf(from)}'s grapple");
            }
        }

        internal static unsafe void KnockDown(int target, Vector3 fromPos)
        {
            PED.SET_PED_TO_RAGDOLL(target, 2000, 2000, 0, false, false, null);
            var dir = Peds.Position(target) - fromPos;
            dir.Z = 0f;
            float len = dir.Length();
            if (len > 0.05f)
            {
                dir = dir * (1f / len);
                ENTITY.APPLY_FORCE_TO_ENTITY(target, 1, dir.X * 6f, dir.Y * 6f, 1.5f, 0f, 0f, 0f, 0, false, true, true, false, true);
            }
        }

        public void OnRoster(HashSet<byte> ids)
        {
            foreach (byte id in _victims.Keys.Concat(_sentAt.Keys).Concat(_task.Keys).Where(k => !ids.Contains(k)).Distinct().ToList())
            {
                _victims.Remove(id);
                _sentAt.Remove(id);
                _task.Remove(id);
                _heardMs.Remove(id);
                if (_heldBy == id) { _heldBy = 0; Melee.Shield(false); }
                if (_lead.Holding && _lead.Victim == id) _lead.Finish();
            }
        }

        public void Clear()
        {
            _victims.Clear();
            _sentAt.Clear();
            _task.Clear();
            _heardMs.Clear();
            Outbox.Clear();
            _lead.Finish();
            if (_heldBy != 0 || _shieldUntil != 0) Melee.Shield(false);
            _heldBy = 0;
            _shieldUntil = 0;
        }
    }
}
