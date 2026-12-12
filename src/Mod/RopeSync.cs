// Partner lasso (slice 2). The thrower's game owns the rope: when our player lassoes a partner's stand-in we send
// RopeStart, and RopeEnd says how it ended. The victim's game plays its side from those: the thrower's stand-in
// throws the rope at our real player and the engine tether holds it (PhysicsTether, proven in the 10 Dec probe).
// Rules and the victim tracker: Net/RopeRules.cs. Hogtie is not synced here.
using System;
using System.Collections.Generic;
using System.Linq;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    sealed class RopeSync
    {
        /// <summary>Events for our next State packet (CoopScript.Parts drains it).</summary>
        public readonly List<SyncEvent> Outbox = new List<SyncEvent>();
        public int Started, Ended, Taken, Refused;

        // Our side as the thrower.
        readonly GrappleLead _lead = new GrappleLead();

        // Our side as the victim, one tracker per partner.
        readonly Dictionary<byte, RopeVictim> _victims = new Dictionary<byte, RopeVictim>();
        readonly Dictionary<byte, long> _since = new Dictionary<byte, long>();
        readonly Dictionary<byte, long> _heardMs = new Dictionary<byte, long>();
        byte _heldBy;                 // the partner whose rope holds us (0: none)
        int _heldActor;               // their stand-in's handle, for when nothing else can end the rope

        ushort _myNetId;

        /// <summary>Every frame, on both sides.</summary>
        public void Tick(ServerLink link, int me, Dictionary<byte, Puppet> puppets, ushort myNetId, Func<byte, ushort> netIdOf,
            bool blocked, long now)
        {
            _myNetId = myNetId;
            TickVictims(link, me, puppets, now);
            if (_lead.Holding) TickLead(link, me, puppets, now);
            if (!Sync.Lasso || link.Roster.Count < 2 || myNetId == 0 || MissionProbe.InMissionScene || Cutscenes.Playing || _lead.Holding) return;

            int held = PED._GET_LASSO_TARGET(me);
            if (held == 0) return;
            foreach (var kv in puppets)
            {
                if (!kv.Value.Exists || kv.Value.Handle != held) continue;
                if (_lead.Holding && _lead.Victim == kv.Key) return;   // already leading this one
                if (_lead.Holding) EndLead(link, RopeOutcome.Release, now);
                BeginLead(link, kv.Key, netIdOf(kv.Key), now);
                return;
            }
        }

        void BeginLead(ServerLink link, byte id, ushort victimNetId, long now)
        {
            if (victimNetId == 0 || _myNetId == 0) return;   // their parts haven't named them yet
            byte session = _lead.Begin(id, now);
            Outbox.Add(new SyncEvent
            {
                Kind = SyncEventKind.RopeStart, Entity = _myNetId, Target = victimNetId, Session = session, TimeMs = (int)now,
            });
            Started++;
            CoopScript.Log($"rope: lassoed {link.NameOf(id)}'s stand-in (rope {session}): told their game");
        }

        void TickLead(ServerLink link, int me, Dictionary<byte, Puppet> puppets, long now)
        {
            puppets.TryGetValue(_lead.Victim, out var puppet);
            if (puppet == null || !puppet.Exists)
            {
                EndLead(link, RopeOutcome.Abort, now);
                return;
            }
            if (PED._GET_LASSO_TARGET(me) != puppet.Handle)
            {
                EndLead(link, RopeOutcome.Release, now);
                return;
            }
            float gap = Peds.Position(me).DistanceTo(puppet.Position);
            if (RopeRules.Expired(gap, now - _lead.StartedMs)) EndLead(link, RopeOutcome.Release, now);
        }

        void EndLead(ServerLink link, RopeOutcome outcome, long now)
        {
            byte victim = _lead.Victim;
            byte session = _lead.Finish();
            if (session == 0) return;
            Outbox.Add(new SyncEvent { Kind = SyncEventKind.RopeEnd, Entity = _myNetId, Session = session, Rope = outcome, TimeMs = (int)now });
            Ended++;
            CoopScript.Log($"rope: rope {session} on {link.NameOf(victim)} ended ({outcome})");
        }

        RopeVictim VictimOf(byte from)
        {
            if (!_victims.TryGetValue(from, out var v)) _victims[from] = v = new RopeVictim();
            return v;
        }

        /// <summary>Anything from a partner: when we last heard them.</summary>
        public void OnHeard(byte from, long now) => _heardMs[from] = now;

        /// <summary>A rope start or end from a partner.</summary>
        public void OnEvent(byte from, SyncEvent e, int senderNowMs, ServerLink link, Puppet actor, int me, bool blocked, long now)
        {
            if (e.Kind == SyncEventKind.RopeStart)
            {
                if (e.Target == 0 || e.Target != _myNetId) return;   // someone else's rope
                var v = VictimOf(from);
                if (v.OnStart(e.Session, e.TimeMs, senderNowMs, now) != GrappleAction.Start) return;
                bool downOrDead = ENTITY.IS_ENTITY_DEAD(me) || PED.IS_PED_INCAPACITATED(me) || PED.IS_PED_HOGTIED(me)
                    || PED.IS_PED_RAGDOLL(me) || PED.GET_PED_IS_BEING_GRAPPLED(me);
                bool mountedOrVeh = PED.IS_PED_ON_MOUNT(me) || PED.IS_PED_IN_ANY_VEHICLE(me, false);
                float gap = actor != null && actor.Exists ? actor.Position.DistanceTo(Peds.Position(me)) : float.PositiveInfinity;
                if (actor == null || !actor.Exists || (_heldBy != 0 && _heldBy != from)
                    || !RopeRules.CanAccept(downOrDead, mountedOrVeh, blocked, gap))
                {
                    byte session = v.Session;
                    v.Breakout(now);
                    SendEnd(session, RopeOutcome.Abort, now);
                    Refused++;
                    CoopScript.Log($"rope: refused {link.NameOf(from)}'s lasso (rope {session})");
                    return;
                }
                actor.BeginLasso(me, now);
                _heldBy = from;
                _heldActor = actor.Handle;
                _since[from] = now;
                Taken++;
                CoopScript.Log($"rope: {link.NameOf(from)} lassoed us (rope {v.Session})");
                return;
            }
            if (e.Kind == SyncEventKind.RopeEnd)
            {
                if (!_victims.TryGetValue(from, out var v) || v.OnEnd(e.Session, now) != GrappleAction.End) return;
                if (actor != null && actor.Exists) actor.EndLasso(me);
                _victims.Remove(from);
                _since.Remove(from);
                if (_heldBy == from) _heldBy = 0;
                _heldActor = 0;
                CoopScript.Log($"rope: {link.NameOf(from)}'s rope {e.Session} ended ({e.Rope})");
            }
        }

        void SendEnd(byte session, RopeOutcome outcome, long now)
        {
            if (session == 0 || _myNetId == 0) return;
            Outbox.Add(new SyncEvent { Kind = SyncEventKind.RopeEnd, Entity = _myNetId, Session = session, Rope = outcome, TimeMs = (int)now });
        }

        void TickVictims(ServerLink link, int me, Dictionary<byte, Puppet> puppets, long now)
        {
            if (_heldBy == 0) return;
            byte from = _heldBy;
            if (!_victims.TryGetValue(from, out var v) || !v.Held) { _heldBy = 0; _heldActor = 0; _since.Remove(from); return; }
            puppets.TryGetValue(from, out var actor);
            long heard = _heardMs.TryGetValue(from, out long h) ? h : now;
            long since = _since.TryGetValue(from, out long s) ? s : now;
            float gap = actor != null && actor.Exists ? actor.Position.DistanceTo(Peds.Position(me)) : float.PositiveInfinity;
            bool end = ENTITY.IS_ENTITY_DEAD(me) || actor == null || !actor.Exists
                || RopeRules.Expired(gap, now - since) || v.Tick(true, heard, now) == GrappleAction.End;
            if (!end) return;
            byte session = v.Session;
            if (actor != null && actor.Exists) actor.EndLasso(me);
            else if (_heldActor != 0 && Peds.Exists(_heldActor)) TASK.CLEAR_PED_TASKS(_heldActor, false, false);
            v.Breakout(now);
            SendEnd(session, RopeOutcome.Breakout, now);
            _since.Remove(from);
            _heldActor = 0;
            _heldBy = 0;
            CoopScript.Log($"rope: broke free of {link.NameOf(from)}'s rope {session}");
        }

        /// <summary>Partners who left: end and forget any rope aimed at them or held by them.</summary>
        public void OnRoster(IEnumerable<byte> ids)
        {
            var keep = new HashSet<byte>(ids);
            var gone = _victims.Keys.Concat(_since.Keys).Concat(_heardMs.Keys).Where(k => !keep.Contains(k)).Distinct().ToList();
            foreach (byte id in gone)
            {
                _victims.Remove(id);
                _since.Remove(id);
                _heardMs.Remove(id);
                if (_lead.Holding && _lead.Victim == id) _lead.Finish();
                if (_heldBy != id) continue;
                _heldBy = 0;
                if (_heldActor != 0 && Peds.Exists(_heldActor)) TASK.CLEAR_PED_TASKS(_heldActor, false, false);
                _heldActor = 0;
            }
        }

        public void Clear()
        {
            _victims.Clear();
            _since.Clear();
            _heardMs.Clear();
            Outbox.Clear();
            _lead.Finish();
            if (_heldActor != 0 && Peds.Exists(_heldActor)) TASK.CLEAR_PED_TASKS(_heldActor, false, false);
            _heldActor = 0;
            _heldBy = 0;
        }
    }
}
