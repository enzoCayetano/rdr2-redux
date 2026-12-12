// Partner lasso (slice 2). The thrower's game owns the rope: when our player lassoes a partner's stand-in we send
// RopeStart, and RopeEnd says how it ended. The victim's game plays its side from those: the thrower's stand-in
// throws the rope at our real player and the engine tether holds it (PhysicsTether, proven in the 10 Dec probe).
// Rules and the victim tracker: Net/RopeRules.cs. A hogtie is one RopeEnd(Hogtied): the victim's game ties their
// player, and either side lets go of it at once when the other says so.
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
        bool _tiedLead;               // the rope we lead hogtied its victim: held until cut free or the hogtie cap
        long _tiedAt;

        // Our side as the victim, one tracker per partner.
        readonly Dictionary<byte, RopeVictim> _victims = new Dictionary<byte, RopeVictim>();
        readonly Dictionary<byte, long> _since = new Dictionary<byte, long>();
        readonly Dictionary<byte, long> _heardMs = new Dictionary<byte, long>();
        byte _heldBy;                 // the partner whose rope holds us (0: none)
        int _heldActor;               // their stand-in's handle, for when nothing else can end the rope
        byte _tiedFrom;               // the partner whose hogtie holds us (0: none)
        byte _tiedSession;
        long _tiedSince, _tiedRetryAt;
        bool _tiedReleased;           // freed once already: the retries at _tiedRetryAt finish it
        int _tiedRetries;

        ushort _myNetId;

        /// <summary>Every frame, on both sides.</summary>
        public void Tick(ServerLink link, int me, Dictionary<byte, Puppet> puppets, ushort myNetId, Func<byte, ushort> netIdOf,
            bool blocked, long now)
        {
            _myNetId = myNetId;
            TickVictims(link, me, puppets, now);
            TickTied(link, me, puppets, now);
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
            bool exists = puppet != null && puppet.Exists;
            if (_tiedLead)
            {
                // The rope drops from a tied target, so its lasso target says nothing: only a cut-free or the cap ends this.
                if (!exists) EndLead(link, RopeOutcome.Abort, now);
                else if (ENTITY.IS_ENTITY_DEAD(me) || !PED.IS_PED_HOGTIED(puppet.Handle)
                    || RopeRules.HogtieExpired(now - _tiedAt)) EndLead(link, RopeOutcome.Release, now);
                return;
            }
            if (!exists)
            {
                EndLead(link, RopeOutcome.Abort, now);
                return;
            }
            if (PED.IS_PED_HOGTIED(puppet.Handle))
            {
                _tiedLead = true;
                _tiedAt = now;
                Outbox.Add(new SyncEvent
                {
                    Kind = SyncEventKind.RopeEnd, Entity = _myNetId, Session = _lead.Session, Rope = RopeOutcome.Hogtied, TimeMs = (int)now,
                });
                Ended++;
                CoopScript.Log($"rope: {link.NameOf(_lead.Victim)}'s stand-in is hogtied (rope {_lead.Session}): told their game");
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
            _tiedLead = false;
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
                // A hogtie ends in RopeEnd(Hogtied); any other end on that session cuts it short.
                if (_tiedFrom == from && _tiedSession == e.Session && e.Rope != RopeOutcome.Hogtied)
                {
                    if (_tiedReleased) return;   // the same end again: one release is enough
                    ReleaseTied(me, now);
                    CoopScript.Log($"rope: {link.NameOf(from)} ended our hogtie (rope {e.Session}: {e.Rope})");
                    return;
                }
                bool ending = _victims.TryGetValue(from, out var v) && v.OnEnd(e.Session, now) == GrappleAction.End;
                if (!ending)
                {
                    // Events carry no target: a hogtie with no rope on us could be for anyone. Ignore it.
                    if (e.Rope == RopeOutcome.Hogtied) CoopScript.Log($"rope: ignored {link.NameOf(from)}'s hogtie (rope {e.Session}): no rope on us");
                    return;
                }
                if (actor != null && actor.Exists) actor.EndLasso(me);
                _victims.Remove(from);
                _since.Remove(from);
                if (_heldBy == from) _heldBy = 0;
                _heldActor = 0;
                CoopScript.Log($"rope: {link.NameOf(from)}'s rope {e.Session} ended ({e.Rope})");
                if (e.Rope == RopeOutcome.Hogtied) TieUp(from, e.Session, link, me, blocked, now);
            }
        }

        /// <summary>They hogtied us: tie our player when we are free to be tied.</summary>
        void TieUp(byte from, byte session, ServerLink link, int me, bool blocked, long now)
        {
            bool downOrDead = ENTITY.IS_ENTITY_DEAD(me) || PED.IS_PED_INCAPACITATED(me) || PED.IS_PED_HOGTIED(me)
                || PED.IS_PED_RAGDOLL(me) || PED.GET_PED_IS_BEING_GRAPPLED(me);
            bool mountedOrVeh = PED.IS_PED_ON_MOUNT(me) || PED.IS_PED_IN_ANY_VEHICLE(me, false);
            if (downOrDead || mountedOrVeh || blocked || MissionProbe.InMissionScene || Cutscenes.Playing || !Sync.Lasso)
            {
                CoopScript.Log($"rope: {link.NameOf(from)}'s hogtie (rope {session}) not applied here");
                return;
            }
            if (!Peds.TieOnGround(me))
            {
                CoopScript.Log($"rope: {link.NameOf(from)}'s hogtie (rope {session}) failed: no carry config");
                return;
            }
            _tiedFrom = from;
            _tiedSession = session;
            _tiedSince = now;
            _tiedReleased = false;
            Taken++;
            CoopScript.Log($"rope: {link.NameOf(from)} hogtied us (rope {session})");
        }

        void ReleaseTied(int me, long now)
        {
            Peds.FreeOnGround(me);
            _tiedRetryAt = now + 1500;
            _tiedReleased = true;
        }

        /// <summary>Free ourselves even from a partner's carry: FreeOnGround skips while a carry is in progress.</summary>
        void ForceFree(int me)
        {
            Peds.FreeOnGround(me);
            if (!PED.IS_PED_HOGTIED(me)) return;
            TASK.CLEAR_PED_TASKS_IMMEDIATELY(me, false, true);
            TASK.UNHOGTIE_PED(me, 0, 0, null, null, 0f);
        }

        void ClearTied()
        {
            _tiedFrom = 0;
            _tiedSession = 0;
            _tiedReleased = false;
            _tiedRetries = 0;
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

        /// <summary>Our player is hogtied by a partner: it always ends after the cap, on death or when they leave.</summary>
        void TickTied(ServerLink link, int me, Dictionary<byte, Puppet> puppets, long now)
        {
            if (_tiedFrom == 0) return;
            if (_tiedReleased)
            {
                if (!PED.IS_PED_HOGTIED(me) || _tiedRetries >= 6) { ClearTied(); return; }
                if (now < _tiedRetryAt) return;
                _tiedRetries++;
                if (_tiedRetries >= 6) ForceFree(me);   // the last try ignores the carrier's hold
                else Peds.FreeOnGround(me);
                _tiedRetryAt = now + 1500;
                return;
            }
            string why = RopeRules.HogtieExpired(now - _tiedSince) ? "time"
                : ENTITY.IS_ENTITY_DEAD(me) ? "we died"
                : !puppets.ContainsKey(_tiedFrom) ? "their stand-in is gone"
                : null;
            if (why == null) return;
            ReleaseTied(me, now);
            CoopScript.Log($"rope: freed from {link.NameOf(_tiedFrom)}'s hogtie ({why})");
        }

        /// <summary>Partners who left: end and forget any rope aimed at them or held by them.</summary>
        public void OnRoster(IEnumerable<byte> ids)
        {
            var keep = new HashSet<byte>(ids);
            if (_tiedFrom != 0 && !keep.Contains(_tiedFrom)) { ForceFree(PLAYER.PLAYER_PED_ID()); ClearTied(); }
            if (_lead.Holding && !keep.Contains(_lead.Victim)) { _lead.Finish(); _tiedLead = false; }
            var gone = _victims.Keys.Concat(_since.Keys).Concat(_heardMs.Keys).Where(k => !keep.Contains(k)).Distinct().ToList();
            foreach (byte id in gone)
            {
                _victims.Remove(id);
                _since.Remove(id);
                _heardMs.Remove(id);
                if (_heldBy != id) continue;
                _heldBy = 0;
                if (_heldActor != 0 && Peds.Exists(_heldActor)) TASK.CLEAR_PED_TASKS(_heldActor, false, false);
                _heldActor = 0;
            }
        }

        public void Clear()
        {
            if (_tiedFrom != 0) ForceFree(PLAYER.PLAYER_PED_ID());
            ClearTied();
            _tiedLead = false;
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
