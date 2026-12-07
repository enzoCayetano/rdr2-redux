using System;
using System.Collections.Generic;
using RDR2;
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    // Bounty hunts. A player's bounty builds hunt pressure (src/Net/HuntPressure.cs); when it is
    // high enough riders come for them and for whoever is riding with them, and killing them cools
    // it. The game that runs the area spawns; the wanted player's own game decides when
    // (src/Net/HuntRules.cs, .plans/2026-12-06-bounty-hunts.md).
    sealed class BountyHunts
    {
        sealed class Man
        {
            public int Ped;
            public uint Model;
            public bool Dead;
            public int Blip;
        }

        sealed class Hunt
        {
            public int Id;
            public byte Wanted;                       // 0: one of the owner's partner's players
            public byte Owner;
            public int Riders;
            public long SinceMs;
            public bool Arrived;
            public byte Betrayer;
            public long PayCents;
            public readonly List<byte> Targets = new List<byte>();
            public readonly List<Man> Men = new List<Man>();
        }

        // A tip we sold, waiting for the riders to reach them (that is when the law pays).
        sealed class Tip
        {
            public byte Target;
            public long PayCents;
        }

        // A tip someone sold on us, held in silence until we are out of anything that must not be
        // interrupted (spec Part 3: the target's game owns this because only it can see those).
        sealed class Queued
        {
            public int HuntId;
            public byte Betrayer;
            public long PayCents;
            public long UntilMs;
        }

        // The base game's bounty hunter faces if they stream; the posse job guards otherwise.
        static readonly string[] FaceModels = { "G_M_M_UniBountyHunters_01", "G_M_M_UniBountyHunters_02", "G_M_M_BountyHunters_01" };
        static readonly uint[] GuardModels = { 0x14B7F44D, 0x5B44EF58, 0x19486791 };
        static readonly string[] Weapons = { "WEAPON_REPEATER_CARBINE", "WEAPON_REVOLVER_CATTLEMAN", "WEAPON_REPEATER_CARBINE", "WEAPON_SHOTGUN_DOUBLEBARREL" };

        readonly HuntPressure _pressure = new HuntPressure();
        readonly Disguise _disguise;
        public BountyHunts(Disguise disguise) { _disguise = disguise; }
        readonly Dictionary<byte, long> _lastNearMs = new Dictionary<byte, long>();
        // Board lines are live for 90 s: a partner who turns hunts off stops sending and drops out.
        Dictionary<byte, BoardMsg> _boards = new Dictionary<byte, BoardMsg>();
        Dictionary<byte, long> _boardAt = new Dictionary<byte, long>();
        readonly List<Man> _men = new List<Man>();
        Hunt _hunt;
        HuntRequestMsg? _pending;                 // the owner took a partner's request, spawns on its tick
        readonly Dictionary<int, Tip> _myTips = new Dictionary<int, Tip>();
        Queued _queuedTip;
        byte _areaOwner;
        ServerLink _link;
        int _nextId = 1;
        uint _group;
        int _faceTry;
        long _lastPollMs, _lastSpawnMs, _retryMs;
        long _lastSaveMs;
        bool _loaded;

        public bool ActiveFor(byte id) => _hunt != null && (id == _hunt.Wanted || _hunt.Targets.Contains(id));
        public HuntPressure Pressure => _pressure;

        public void Clear()
        {
            Despawn();
            _lastNearMs.Clear();
            _boards.Clear();
        }

        public void Drop(byte peer)
        {
            _lastNearMs.Remove(peer);
            _boards.Remove(peer);
            _boardAt.Remove(peer);
            if (_hunt != null) HuntRules.DropTarget(_hunt.Targets, peer);
        }

        // Every tick, in every game.
        public void Tick(ServerLink link, byte myId, byte owner, bool blocked,
                         IDictionary<byte, Puppet> followers, Func<byte, PlayerState?> peer, long now)
        {
            // A masked crime's heat and a witnessed unmask, read before the gates: with hunts off the
            // pile must not wait for them to come back.
            long masked = _disguise.TakeMasked();
            long revealed = _disguise.TakeRevealed();
            if (!Sync.Hunts || !Sync.Law || link == null || link.State != LinkState.Connected)
            {
                if (_hunt != null) Despawn();
                return;
            }
            if (MissionProbe.StoryMission || MissionProbe.InMissionScene || Cutscenes.Playing)
            {
                if (_hunt != null) Despawn();
                return;
            }

            int me = PLAYER.PLAYER_PED_ID();
            if (me == 0 || !Peds.Exists(me)) return;
            _areaOwner = owner;
            _link = link;

            // Pressure survives a reload: the same player is still the same wanted man.
            if (!_loaded)
            {
                _loaded = true;
                var saved = HuntsSave.Load();
                if (saved != null)
                {
                    _pressure.Restore(saved.Pressure, saved.BountyCents, saved.MaskedCents, now + saved.QuietRemainingMs, saved.FirstHuntDone, now);
                    // The torn-poster day is saved as what is left of it, so a relaunch cannot tear twice.
                    _tornAtMs = saved.TornRemainingMs > 0 ? now - (DayMs - saved.TornRemainingMs) : long.MinValue;
                }
            }
            if (now - _lastSaveMs >= 30000)
            {
                _lastSaveMs = now;
                HuntsSave.Save(new HuntSave
                {
                    Version = HuntFile.CurrentVersion, Pressure = _pressure.Value, BountyCents = _pressure.BountyCents,
                    MaskedCents = _pressure.MaskedCents,
                    QuietRemainingMs = Math.Max(0, _pressure.QuietUntilMs - now), TornRemainingMs = Math.Max(0, DayMs - (now - _tornAtMs)),
                    FirstHuntDone = _pressure.FirstHuntDone,
                });
            }

            if (revealed > 0) _pressure.Reveal(revealed, now);
            if (masked > 0) _pressure.ObserveMasked(masked, now);

            // The bounty, once a second: a rise is what builds pressure.
            if (now - _lastPollMs >= 1000)
            {
                _lastPollMs = now;
                _pressure.Observe(LAW.GET_BOUNTY(PLAYER.PLAYER_ID()), now);
            }
            _pressure.Decay(now);
            TickBoard(link, myId, now);
            TickQueuedTip(link, myId, blocked, now);

            // Seen together: remember when a partner was close enough to be in on it.
            var peers = Peers(link, myId, peer, now);
            var mine = CoopScript.ToNet(Peds.Position(me));
            foreach (var p in peers)
                if (p.HasBoard && Vec3.Distance(p.Pos, mine) <= HuntRules.SeenTogetherMetres) _lastNearMs[p.Id] = now;

            if (owner == myId)
            {
                if (_pending.HasValue) { Start(_pending.Value, _pendingFrom, myId, now); _pending = null; }
                if (_hunt == null && !blocked && !InTown(mine) && _pressure.WantsHunt(now) && now >= _retryMs)
                {
                    if (FightGoingOn(me)) _retryMs = now + 120000;
                    else BeginHere(link, myId, peers, now);
                }
                if (_hunt != null) Fight(link, myId, followers, now);
                return;
            }

            // A follower: its own game decides, then asks the owner to spawn.
            if (_hunt == null && !blocked && !InTown(mine) && _pressure.WantsHunt(now) && now >= _retryMs)
            {
                if (FightGoingOn(me)) { _retryMs = now + 120000; return; }
                int riders = HuntRules.Riders(_pressure.HeatCents);
                int id = (_nextId++ << 8) | myId;   // unique per game, so another game's ids never collide
                var targets = HuntRules.Targets(myId, mine, peers, now);
                _pressure.BeginHunt(now);
                _hunt = new Hunt { Id = id, Wanted = myId, Owner = owner, Riders = riders, SinceMs = now };
                _hunt.Targets.AddRange(targets);
                link.SendNotice(owner, NoticeKind.Hunt, HuntMessage.Request(new HuntRequestMsg { HuntId = id, Riders = riders, Targets = targets.ToArray() }));
                CoopScript.Log($"hunt {id}: asked {link.NameOf(owner)} for {riders} riders, targets {string.Join(",", targets)}");
            }
        }

        List<HuntPeer> Peers(ServerLink link, byte myId, Func<byte, PlayerState?> peer, long now)
        {
            var list = new List<HuntPeer>();
            foreach (var p in link.Roster)
            {
                if (p.Id == myId) continue;
                var st = peer(p.Id);
                list.Add(new HuntPeer
                {
                    Id = p.Id,
                    // A partner whose game we cannot place right now (another area, out of range)
                    // must never read as standing next to us: the origin is a real place.
                    Pos = st.HasValue ? st.Value.Position : new Vec3(999999f, 0, 0),
                    LastNearMs = _lastNearMs.TryGetValue(p.Id, out long near) ? near : -1,
                    HasBoard = Board(p.Id, now).HasValue,
                });
            }
            return list;
        }

        // Our own game runs the area: the hunt starts here and so do the riders.
        void BeginHere(ServerLink link, byte myId, List<HuntPeer> peers, long now)
        {
            int riders = HuntRules.Riders(_pressure.HeatCents);
            int id = (_nextId++ << 8) | myId;
            var targets = HuntRules.Targets(myId, CoopScript.ToNet(Peds.Position(PLAYER.PLAYER_PED_ID())), peers, now);
            _pressure.BeginHunt(now);
            _hunt = new Hunt { Id = id, Wanted = myId, Owner = myId, Riders = riders, SinceMs = now };
            _hunt.Targets.AddRange(targets);
            CoopScript.Log($"hunt {id}: {riders} riders for a ${_pressure.HeatCents / 100} bounty, targets {string.Join(",", targets)}");
        }

        // The owner's answer to a partner's request.
        byte _pendingFrom;

        void Start(HuntRequestMsg req, byte from, byte myId, long now)
        {
            if (_hunt != null) return;
            _hunt = new Hunt { Id = req.HuntId, Wanted = 0, Owner = myId, Riders = req.Riders, SinceMs = now,
                               Betrayer = req.Tip ?? 0, PayCents = req.PayCents };
            _hunt.Targets.AddRange(req.Targets);
            _lastSpawnMs = 0;
            CoopScript.Log($"hunt {req.HuntId}: {req.Riders} riders for {from}'s targets {string.Join(",", req.Targets)}"
                           + (req.Tip.HasValue ? ", sold out by a partner" : ""));
        }

        // One rider per tick while the model streams, as posse jobs spawn theirs.
        void Spawn(byte myId, IDictionary<byte, Puppet> followers, long now)
        {
            if (_hunt.Men.Count >= _hunt.Riders || now - _lastSpawnMs < 30) return;
            _lastSpawnMs = now;
            if (_hunt.Targets.Count == 0) { End("everyone it was sent for is gone", now, myId, _link); return; }
            int target = TargetHandle(_hunt.Targets[_hunt.Men.Count % _hunt.Targets.Count], myId, followers);
            if (target == 0) { End("everyone it was sent for is gone", now, myId, _link); return; }
            if (!Spot(Peds.Position(target), out var at)) { LogSpawn("no ground for the riders"); return; }
            uint model = _faceTry < FaceModels.Length ? MISC.GET_HASH_KEY(FaceModels[_faceTry]) : GuardModels[(_faceTry - FaceModels.Length) % GuardModels.Length];
            int ped = Peds.TrySpawn(model, at, 0f);
            if (ped == 0)
            {
                // The game streams a model a tick or two after the request, so the first tries are
                // normal; a model that never arrives moves on to the next one (the posse job guards
                // are known to load), instead of the hunt dying with no riders at all.
                LogSpawn($"model 0x{model:X8} not ready");
                if (_hunt.Men.Count == 0 && _faceTry < FaceModels.Length + GuardModels.Length) _faceTry++;
                return;
            }
            var man = new Man { Ped = ped, Model = model };
            _hunt.Men.Add(man);
            _men.Add(man);
            if (_group == 0) { uint g = 0; unsafe { PED.ADD_RELATIONSHIP_GROUP("COOP_HUNT_RIDERS", &g); } _group = g; }
            if (_group != 0) PED.SET_PED_RELATIONSHIP_GROUP_HASH(ped, _group);
            PED.SET_BLOCKING_OF_NON_TEMPORARY_EVENTS(ped, false);
            Give(ped);
            TASK.TASK_COMBAT_PED(ped, target, 0, 16);
            Blips.Sync(ref man.Blip, ped, true, "BLIP_STYLE_ENEMY");
            if (_hunt.Men.Count == _hunt.Riders)
                CoopScript.Log($"hunt {_hunt.Id}: riders present at {at.X:0},{at.Y:0},{at.Z:0}, handles {string.Join(",", _hunt.Men.ConvertAll(m => m.Ped))}");
        }

        // Why no rider yet, once per hunt rather than every 30 ms.
        int _spawnLoggedHunt;

        void LogSpawn(string why)
        {
            if (_hunt == null || _spawnLoggedHunt == _hunt.Id) return;
            _spawnLoggedHunt = _hunt.Id;
            CoopScript.Log($"hunt {_hunt.Id}: {why}");
        }

        static void Give(int ped)        {
            uint gun = MISC.GET_HASH_KEY(Weapons[0]);
            WEAPON.GIVE_WEAPON_TO_PED(ped, gun, 60, true, false, 0, false, 0.5f, 1f, 0, true, 0f, false);
            WEAPON.SET_PED_INFINITE_AMMO(ped, true, gun);
        }

        // Where riders appear: on ground, out past the near edge of a hunt, behind the target.
        static bool Spot(Vector3 from, out Vector3 at)
        {
            at = from;
            for (int i = 0; i < 8; i++)
            {
                float angle = i * 45f * (float)Math.PI / 180f;
                float dist = HuntRules.NearTargetMetres + 20f;
                var tryAt = new Vector3(from.X + (float)Math.Cos(angle) * dist, from.Y + (float)Math.Sin(angle) * dist, from.Z);
                if (!Ground(tryAt, out tryAt)) continue;
                at = tryAt;
                return true;
            }
            return false;
        }

        static unsafe bool Ground(Vector3 at, out Vector3 onGround)
        {
            float z = 0f;
            bool ok = MISC.GET_GROUND_Z_FOR_3D_COORD(at.X, at.Y, at.Z + 40f, &z, false);
            onGround = new Vector3(at.X, at.Y, z + 0.4f);
            return ok;
        }

        void Fight(ServerLink link, byte myId, IDictionary<byte, Puppet> followers, long now)
        {
            if (_hunt.Men.Count < _hunt.Riders) Spawn(myId, followers, now);
            int killed = 0;
            foreach (var man in _hunt.Men)
            {
                if (man.Dead) { killed++; continue; }
                if (Peds.Exists(man.Ped) && ENTITY.IS_ENTITY_DEAD(man.Ped))
                {
                    // Checked before the model: a rider despawned in the same tick it died is still
                    // a kill, and its killer still deserves the credit (review).
                    man.Dead = true;
                }
                else if (!Peds.Exists(man.Ped) || ENTITY.GET_ENTITY_MODEL(man.Ped) != man.Model) { man.Dead = true; killed++; continue; }
                if (!man.Dead) continue;
                killed++;
                if (man.Blip != 0) Blips.Remove(ref man.Blip);
                byte by = Killer(man.Ped, myId, followers);
                if (by == myId)
                {
                    // The owner may be fighting for a partner's bounty: that kill cools the wanted
                    // player's pressure, not ours (review).
                    if (_hunt.Wanted == myId) _pressure.OnKill(now);
                    else if (_hunt.Wanted != 0) link.SendNotice(_hunt.Wanted, NoticeKind.Hunt, HuntMessage.Kill(_hunt.Id, by));
                }
                else if (by != 0) link.SendNotice(by, NoticeKind.Hunt, HuntMessage.Kill(_hunt.Id, by));
                CoopScript.Log($"hunt {_hunt.Id}: rider down by {(by == 0 ? "someone" : link.NameOf(by))}");
            }
            if (!_hunt.Arrived && NearTarget())
            {
                _hunt.Arrived = true;
                string soldBy = _hunt.Betrayer != 0 ? link.NameOf(_hunt.Betrayer) : null;
                string wanted = _hunt.Wanted != 0 ? link.NameOf(_hunt.Wanted) : link.NameOf(_hunt.Targets.Count > 0 ? _hunt.Targets[0] : myId);
                foreach (var t in _hunt.Targets)
                    link.SendNotice(t, NoticeKind.Hunt, HuntMessage.State(_hunt.Id, HuntState.Arrived, soldBy));
                if (_hunt.Betrayer != 0) link.SendNotice(_hunt.Betrayer, NoticeKind.Hunt, HuntMessage.State(_hunt.Id, HuntState.Arrived, wanted));
            }
            if (_hunt.Men.Count > 0 && killed >= _hunt.Men.Count && _hunt.Men.Count >= _hunt.Riders) End("every rider down", now, myId, link);
            else if (now - _hunt.SinceMs > 600000) End("they lost the trail", now, myId, link);
            else if (AllAway(now)) End("they lost the trail", now, myId, link);
        }

        bool NearTarget()
        {
            var me = CoopScript.ToNet(Peds.Position(PLAYER.PLAYER_PED_ID()));
            foreach (var man in _hunt.Men)
                if (!man.Dead && Peds.Exists(man.Ped) && Vec3.Distance(CoopScript.ToNet(Peds.Position(man.Ped)), me) < 100f) return true;
            return false;
        }

        // Every rider further than a hunt's leash for a minute: they lost the trail, and so did the
        // pressure that sent them (spec: escaping buys nothing). A hunt that never got a rider out
        // of the streamer is not an escape: keep trying until its ten minutes are up.
        bool AllAway(long now)
        {
            if (_hunt.Men.Count == 0) return false;
            var me = CoopScript.ToNet(Peds.Position(PLAYER.PLAYER_PED_ID()));
            foreach (var man in _hunt.Men)
                if (!man.Dead && Peds.Exists(man.Ped) && Vec3.Distance(CoopScript.ToNet(Peds.Position(man.Ped)), me) < 400f) return false;
            return now - _hunt.SinceMs > 60000;
        }

        void End(string why, long now, byte myId, ServerLink link)
        {
            int killed = 0;
            foreach (var man in _hunt.Men) if (man.Dead) killed++;
            // Only the game that holds this player's pressure ends it, and only for its own player.
            if (_hunt.Wanted == myId) _pressure.EndHunt(killed, _hunt.Riders, now);
            if (link != null)
                foreach (var t in _hunt.Targets) link.SendNotice(t, NoticeKind.Hunt, HuntMessage.State(_hunt.Id, HuntState.Ended));
            CoopScript.Log($"hunt {_hunt.Id}: over ({why}), {killed}/{_hunt.Riders} down");
            Despawn();
        }

        void Despawn()
        {
            foreach (var man in _men)
            {
                Blips.Remove(ref man.Blip);
                if (!Peds.Exists(man.Ped)) continue;
                int ped = man.Ped;
                ENTITY.SET_ENTITY_AS_MISSION_ENTITY(ped, false, true);
                unsafe { ENTITY.DELETE_ENTITY(&ped); }
            }
            _men.Clear();
            _hunt = null;
            _faceTry = 0;
        }

        static byte Killer(int ped, byte myId, IDictionary<byte, Puppet> followers)
        {
            int source = PED.GET_PED_SOURCE_OF_DEATH(ped);
            if (source == 0) return 0;
            if (source == PLAYER.PLAYER_PED_ID()) return myId;
            if (followers != null)
                foreach (var kv in followers) if (kv.Value.Handle == source) return kv.Key;
            return 0;
        }

        int TargetHandle(byte id, byte myId, IDictionary<byte, Puppet> followers)
        {
            if (id == myId) return PLAYER.PLAYER_PED_ID();
            return followers != null && followers.TryGetValue(id, out var puppet) && puppet.Exists ? puppet.Handle : 0;
        }

        static bool InTown(Vec3 at) => Vec3.Distance(PosseJobSites.Drop(at).At, at) < 100f;

        // A fight already on us: riders wait, so they do not stack on enRAGE's own posses.
        static bool FightGoingOn(int me)
        {
            foreach (int ped in EntityScan.Peds(new[] { Peds.Position(me) }, 150f))
                if (ped != me && Peds.Exists(ped) && PED.IS_PED_IN_COMBAT(ped, me)) return true;
            return false;
        }

        public void OnNotice(byte from, string text, ServerLink link, byte owner, byte myId, long now)
        {
            if (HuntMessage.TryRequest(text, out var req))
            {
                if (owner == myId && from != myId) { _pending = req; _pendingFrom = from; }
                return;
            }
            if (HuntMessage.TryTip(text, out int tipId, out byte target, out long pay))
            {
                if (target != myId || from == myId) return;
                _queuedTip = new Queued { HuntId = tipId, Betrayer = from, PayCents = pay, UntilMs = now + 600000 };
                CoopScript.Log($"hunt tip {tipId}: queued");   // never the name of who sold us out, not yet
                return;
            }
            if (HuntMessage.TryKill(text, out int huntId, out _))
            {
                if (_hunt != null && huntId == _hunt.Id) _pressure.OnKill(now);
                return;
            }
            if (HuntMessage.TryState(text, out int id, out var state, out string with))
            {
                if (state == HuntState.Arrived && _myTips.TryGetValue(id, out var tip))
                {
                    _myTips.Remove(id);
                    Money.Give((int)Math.Min(int.MaxValue, tip.PayCents));
                    CoopScript.Say($"Co-op: you were paid {Money.Dollars((int)tip.PayCents)} for {with}");
                    return;
                }
                if (state == HuntState.Lapsed && _myTips.Remove(id))
                {
                    CoopScript.Say("Co-op: the law lost track of " + with);
                    return;
                }
                if (state == HuntState.Arrived && !string.IsNullOrEmpty(with)) CoopScript.Say("Co-op: " + with + " sold you out.");
                if (_hunt != null && id == _hunt.Id && state == HuntState.Ended && _hunt.Wanted == myId)
                    _pressure.EndHunt(0, _hunt.Riders, now);   // only our own hunt moves our own timer
                return;
            }
            if (HuntMessage.TryBoard(text, out var board)) OnBoard(from, board, now);
        }

        public void OnBoard(byte from, BoardMsg m, long now) { _boards[from] = m; _boardAt[from] = now; }

        // A partner's board line, if it is still live (review: a stale line kept a player in hunts).
        public BoardMsg? Board(byte id, long now) =>
            _boards.TryGetValue(id, out var b) && _boardAt.TryGetValue(id, out long at) && HuntBoardRules.Fresh(now, at) ? b : (BoardMsg?)null;

        // Tearing your own poster: once per town per in-game day. A day in this game runs 48 real
        // minutes, which is close enough for a poster to be worth tearing.
        const long DayMs = 2880000;
        long _tornAtMs = long.MinValue;

        // Never torn (long.MinValue) counts as days ago: subtracting it overflows and reads as "torn a
        // moment ago", which kept the poster up and the tear row away for the whole session (Dec 6).
        public bool CanTear(long now) => _tornAtMs == long.MinValue || now - _tornAtMs >= DayMs;

        public void Tear(long now)
        {
            if (!CanTear(now)) return;
            _tornAtMs = now;
            _pressure.TrailLost(now);
            CoopScript.Log($"wanted board: our poster torn down, pressure {_pressure.Value:0}, quiet until {_pressure.QuietUntilMs - now} ms");
        }

        // Who could be sold out right now: a connected partner whose board line carries a bounty.
        public List<(byte id, string name, long bounty)> Sellable(ServerLink link, byte myId, long now)
        {
            var list = new List<(byte, string, long)>();
            if (link == null || link.State != LinkState.Connected || _boards.Count == 0) return list;
            foreach (var p in link.Roster)
                if (p.Id != myId && Board(p.Id, now).HasValue && Board(p.Id, now).Value.BountyCents > 0)
                    list.Add((p.Id, link.NameOf(p.Id), Board(p.Id, now).Value.BountyCents));
            return list;
        }

        // Sell one out. The tip goes to their game, so it can hold it until they are free of anything
        // that must not be interrupted; only then does the area owner hear about it.
        public void Sell(ServerLink link, byte myId, byte target, long now)
        {
            if (!Sync.Hunts || link == null || !Board(target, now).HasValue || Board(target, now).Value.BountyCents <= 0) return;
            var board = Board(target, now).Value;
            int id = (_nextId++ << 8) | myId;
            long pay = TipOffRules.PayCents(board.BountyCents);
            _myTips[id] = new Tip { Target = target, PayCents = pay };
            link.SendNotice(target, NoticeKind.Hunt, HuntMessage.Tip(id, target, pay));
            CoopScript.Say("Co-op: the law has your tip on " + link.NameOf(target));
            CoopScript.Log($"hunt tip {id}: we sold out {link.NameOf(target)} for ${pay / 100}");
        }

        void TickQueuedTip(ServerLink link, byte myId, bool blocked, long now)
        {
            if (_queuedTip == null) return;
            if (now > _queuedTip.UntilMs)
            {
                link.SendNotice(_queuedTip.Betrayer, NoticeKind.Hunt, HuntMessage.State(_queuedTip.HuntId, HuntState.Lapsed, link.NameOf(myId)));
                CoopScript.Log($"hunt tip {_queuedTip.HuntId}: lapsed, we never got clear");
                _queuedTip = null;
                return;
            }
            if (blocked) return;
            var req = new HuntRequestMsg
            {
                HuntId = _queuedTip.HuntId,
                Riders = HuntRules.Riders(_pressure.HeatCents) + 1,
                Targets = new[] { myId },
                Tip = _queuedTip.Betrayer,
                PayCents = _queuedTip.PayCents,
            };
            link.SendNotice(_areaOwner, NoticeKind.Hunt, HuntMessage.Request(req));
            CoopScript.Log($"hunt tip {_queuedTip.HuntId}: clear, asked for the riders");
            _queuedTip = null;
        }

        // Our bounty and the look witnesses saw, to everyone, when it changes and at most every
        // 30 s: the wanted board needs a partner's reward, and the hunt needs to know they can be
        // in one (their H1 B line is the proof their build has hunts on).
        long _lastBoardMs;
        uint _lastBoardSig;

        void TickBoard(ServerLink link, byte myId, long now)
        {
            if (_lastBoardMs != 0 && now - _lastBoardMs < 30000) return;
            int ped = PLAYER.PLAYER_PED_ID();
            if (ped == 0 || !Peds.Exists(ped)) return;
            var look = Looks.Capture(ped);
            uint sig = look.Signature();
            long bounty = _pressure.BountyCents;
            bool changed = sig != _lastBoardSig;
            _lastBoardSig = sig;
            _lastBoardMs = now;
            string text = HuntMessage.Board(bounty, sig, 0, 0, Disguise.Masked(ped), sig);
            foreach (var p in link.Roster)
                if (p.Id != myId) link.SendNotice(p.Id, NoticeKind.Hunt, text);
            if (changed) CoopScript.Log($"hunt: board line sent, bounty ${bounty / 100}, look 0x{sig:X8}");
        }
    }
}
