// The NPC echo (sync step 5.0, testing only): the people our game sends, played back beside them. Every world
// snapshot our area sends also goes through the simulated link (NetSim: latency, jitter, loss) into a mirror whose
// copies stand 30 m east of the real people, so a copy can be compared with the person it copies without a second
// PC. Only people near us (40 m, at most 24), on foot and outside vehicles; the mirror runs Echo-quiet (no sweep,
// no adoption, nothing of ours hidden), and its copies are never sent on (OwnedWorld.Skip).
//
// Counted once a second per copy, against the snapshot that made it: the action played (scenario, hands up,
// cower...), aiming when CopyAim says it should, and running when the person flees.
using System;
using System.Collections.Generic;
using System.Linq;
using RDR2;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    sealed class NpcEcho
    {
        public static bool On;
        public const float Radius = 40f;
        public const int MaxPeople = 24;
        public const float KeepRadius = 55f;
        readonly HashSet<ushort> _echoed = new HashSet<ushort>();
        static readonly Vec3 Offset = new Vec3(30f, 0f, 0f);

        readonly NetSim _net = new NetSim(23);
        readonly List<byte[]> _arrived = new List<byte[]>();
        readonly WorldAssembler _assembler = new WorldAssembler();
        MirrorWorld _mirror;
        long _checkMs, _aimLogMs, _remadeLogMs;
        readonly Dictionary<ushort, int> _pedOf = new Dictionary<ushort, int>();
        readonly HashSet<ushort> _everSeen = new HashSet<ushort>();
        public int NewIds, Returned, Remade;
        static uint _aimTask;
        static uint AimTask => _aimTask != 0 ? _aimTask : (_aimTask = MISC.GET_HASH_KEY("SCRIPT_TASK_AIM_GUN_AT_COORD"));
        readonly Dictionary<ushort, long> _actionWrongSince = new Dictionary<ushort, long>();

        public int Sends, Arrivals, Checks, ActionMismatch, AimMismatch, FleeMismatch;
        public readonly Dictionary<EntityAction, int> MismatchByAction = new Dictionary<EntityAction, int>();
        public int ScenarioNoSeat, ScenarioInPlace;
        public readonly Dictionary<uint, int> InPlaceHashes = new Dictionary<uint, int>();
        public int Copies => _mirror?.MirrorCount ?? 0;
        public int InFlight => _net.InFlightCount;

        public void Sim(int lat, int jitter, int loss) { _net.LatencyMs = lat; _net.JitterMs = jitter; _net.LossPct = loss; }

        public void Reset()
        {
            Sends = Arrivals = Checks = ActionMismatch = AimMismatch = FleeMismatch = 0;
            MismatchByAction.Clear();
            ScenarioNoSeat = ScenarioInPlace = 0;
            NewIds = Returned = Remade = 0;
            _pedOf.Clear();
            _everSeen.Clear();
            InPlaceHashes.Clear();
            _actionWrongSince.Clear();
        }

        /// <summary>What our area just sent (OwnedWorld.Sent): the near people, moved 30 m east, into the link.</summary>
        public void Sent(WorldSnapshot w, long now)
        {
            if (!On) return;
            var me = CoopScript.ToNet(Game.Player.Character.Position);
            // Someone already echoed stays until KeepRadius, so people at the edge don't flicker out and back.
            var people = w.Entities
                .Where(e => e.MountId == 0 && e.VehicleId == 0 && (e.Flags & EntityFlags.PlayerHorse) == 0
                            && Vec3.Distance(e.Position, me) <= (_echoed.Contains(e.Id) ? KeepRadius : Radius))
                .OrderBy(e => _echoed.Contains(e.Id) ? 0 : 1).ThenBy(e => Vec3.Distance(e.Position, me)).Take(MaxPeople)
                .Select(e => { e.Position = e.Position + Offset; return e; }).ToList();
            _echoed.Clear();
            foreach (var e in people) _echoed.Add(e.Id);
            var echo = new WorldSnapshot { Seq = w.Seq, Entities = people, Vehicles = new List<VehicleState>(), Trains = new List<TrainState>() };
            foreach (var part in Protocol.World(echo)) _net.Send(part, now);
            Sends++;
        }

        public void Tick(ServerLink link, IDictionary<byte, Puppet> puppets, long now)
        {
            if (!On)
            {
                if (_mirror != null) { _mirror.Clear(); _mirror = null; _net.Clear(); CoopScript.Log("npc echo: off, copies removed"); }
                return;
            }
            if (_mirror == null) { _mirror = new MirrorWorld(70) { Echo = true }; CoopScript.Log("npc echo: on (people within 40 m, copies 30 m east)"); }
            _net.Pump(now, _arrived);
            foreach (var bytes in _arrived)
            {
                var p = Protocol.Read(bytes, bytes.Length);
                if (p == null || p.Type != PacketType.World) continue;
                if (_assembler.Add(link.MyId, p.World, out var whole)) { _mirror.Push(whole, now); Arrivals++; }
            }
            _arrived.Clear();
            _mirror.Tick(link, link.MyId, puppets, now);
            if (now - _checkMs >= 1000) { _checkMs = now; Check(now); }
        }

        /// <summary>Its copies are never ours to send.</summary>
        public void Skip(HashSet<int> skip) { if (_mirror != null) skip.UnionWith(_mirror.MadeHandles()); }

        void Check(long now)
        {
            var seenNow = new HashSet<ushort>();
            foreach (var (e, ped) in _mirror.CopiesNow())
            {
                seenNow.Add(e.Id);
                // Churn: a new id is someone entering the 40 m window; the same id on a new ped is a copy made again.
                if (_pedOf.TryGetValue(e.Id, out int was)) { if (was != ped) { Remade++; if (now - _remadeLogMs > 3000) { _remadeLogMs = now; CoopScript.Log($"npc echo: copy {e.Id} ({e.Model:X8}) was made again (ped {was} -> {ped}, old one {(Peds.Exists(was) ? "still there" : "gone")})"); } } }
                else if (_everSeen.Contains(e.Id)) Returned++;
                else NewIds++;
                _pedOf[e.Id] = ped;
                _everSeen.Add(e.Id);
                if (!Peds.Exists(ped) || e.Dead) continue;
                Checks++;
                EntityAction shown = OwnedWorld.ActionOf(ped, out _);
                bool wrong = e.Action != EntityAction.None && e.Action != EntityAction.Fighting && e.Action != EntityAction.Lassoed && shown != e.Action;
                if (wrong)
                {
                    if (!_actionWrongSince.TryGetValue(e.Id, out long since)) _actionWrongSince[e.Id] = now;
                    else if (now - since >= 1000)
                    {
                        ActionMismatch++;
                        MismatchByAction[e.Action] = MismatchByAction.TryGetValue(e.Action, out int n) ? n + 1 : 1;
                        if (e.Action == EntityAction.Scenario)
                        {
                            // A seat or prop scenario 30 m east has no seat there: the copy stands by design (PlayScenario).
                            var at = CoopScript.ToGame(e.Position);
                            if (at.Z - MirrorWorld.OnGround(at).Z > 0.4f) ScenarioNoSeat++;
                            else
                            {
                                ScenarioInPlace++;
                                InPlaceHashes[e.Scenario] = InPlaceHashes.TryGetValue(e.Scenario, out int c) ? c + 1 : 1;
                            }
                        }
                    }
                }
                else _actionWrongSince.Remove(e.Id);
                bool gun = e.Weapon != 0 && WEAPON.IS_WEAPON_A_GUN(e.Weapon);
                int aimStatus = TASK.GET_SCRIPT_TASK_STATUS(ped, AimTask, true);   // 0 waiting, 1 running, more: not running
                if (CopyAim.ShouldAim(gun, e.Aim, e.Velocity.Length, e.Flags, e.Action) && aimStatus > 1 && !PED.IS_PED_AIMING_FROM_COVER(ped)
                    && !TASK.GET_IS_TASK_ACTIVE(ped, (int)TaskId.Aiming) && !TASK.GET_IS_TASK_ACTIVE(ped, (int)TaskId.WeaponAiming)
                    && !TASK.GET_IS_TASK_ACTIVE(ped, (int)TaskId.Gun))
                {
                    AimMismatch++;
                    if (now - _aimLogMs > 5000)
                    {
                        _aimLogMs = now;
                        var tasks = TaskCatalog.Interesting.Where(t => TASK.GET_IS_TASK_ACTIVE(ped, (int)t)).Select(t => t.ToString());
                        CoopScript.Log($"npc echo: copy {e.Id} should aim (weapon {e.Weapon:X8}, target {e.Aim}, {e.Velocity.Length:0.0} m/s, flags {e.Flags}) "
                            + $"but holds {Peds.CurrentWeapon(ped):X8}, aim task status {aimStatus}, tasks [{string.Join(",", tasks)}], ragdoll {PED.IS_PED_RAGDOLL(ped)}");
                    }
                }
                if ((e.Flags & EntityFlags.Fleeing) != 0 && !TASK.IS_PED_RUNNING(ped) && !TASK.IS_PED_SPRINTING(ped) && e.Velocity.Length > 2f) FleeMismatch++;
            }
            foreach (var id in _pedOf.Keys.Where(id => !seenNow.Contains(id)).ToList()) _pedOf.Remove(id);
        }

        public void Clear() { _mirror?.Clear(); _mirror = null; _net.Clear(); }
    }
}
