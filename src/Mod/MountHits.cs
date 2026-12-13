// A partner's horse under friendly fire (slice E). Our shots at a partner's stand-in horse are read back from the
// damage trap and sent to their game as MountHit, where their real last mount takes the health. When a game's own
// last mount dies it sends MountDown, and every partner's stand-in copy of that horse is killed.
using System;
using System.Collections.Generic;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    sealed class MountHits
    {
        /// <summary>Events for our next State packet (CoopScript.Parts drains it).</summary>
        public readonly List<SyncEvent> Outbox = new List<SyncEvent>();
        public int Sent, Taken, Refused, Downs;

        int _downHorse;               // the dead horse already reported this session (0: none)
        long _lastRefuseLog;

        /// <summary>Every frame, on both sides.</summary>
        public void Tick(ServerLink link, int me, Dictionary<byte, Puppet> puppets, ushort myNetId, Func<byte, ushort> netIdOf,
            Func<byte, bool> mutualOf, long now)
        {
            if (myNetId == 0) return;
            int horse = PED._GET_LAST_MOUNT(me);
            if (horse != _downHorse) _downHorse = 0;
            if (Peds.Exists(horse) && ENTITY.IS_ENTITY_DEAD(horse) && _downHorse == 0)
            {
                _downHorse = horse;
                Outbox.Add(new SyncEvent { Kind = SyncEventKind.MountDown, Entity = myNetId, TimeMs = (int)now });
                Downs++;
                CoopScript.Log("mount: our horse died: told partners to kill their copies of it");
            }
            uint weapon = Peds.CurrentWeapon(me);
            if (weapon == 0) weapon = FriendlyFireRules.Unarmed;
            foreach (var kv in puppets)
            {
                if (!kv.Value.Exists) continue;
                if (!mutualOf(kv.Key)) { kv.Value.SetHorseHurtable(false); continue; }   // disarmed here too, not only when their follow branch runs
                int dmg = kv.Value.TakeHorseHits(me, out int bone);
                if (dmg <= 0) continue;
                ushort victim = netIdOf(kv.Key);
                if (victim == 0) continue;   // their parts haven't named them yet
                Outbox.Add(new SyncEvent
                {
                    Kind = SyncEventKind.MountHit, Entity = myNetId, Target = victim, Weapon = weapon,
                    Damage = (short)FriendlyFireRules.MountDamage(dmg), TimeMs = (int)now,
                });
                Sent++;
                CoopScript.Log($"friendly fire: shot {link.NameOf(kv.Key)}'s horse for {dmg} (bone {bone})");
            }
        }

        /// <summary>A mount hit or a mount death from a partner.</summary>
        public void OnEvent(byte from, SyncEvent e, int senderNowMs, ServerLink link, Puppet actor, int me, ushort myNetId,
            bool mutual, bool blocked, long now)
        {
            if (e.Kind == SyncEventKind.MountHit)
            {
                if (e.Target == 0 || e.Target != myNetId) return;   // someone else's horse
                int mount = PED._GET_LAST_MOUNT(me);
                bool alive = Peds.Exists(mount) && !ENTITY.IS_ENTITY_DEAD(mount);
                bool busy = blocked || MissionProbe.InMissionScene || Cutscenes.Playing;
                bool accept = false;
                if (alive && actor != null && actor.Exists && !busy && mutual)
                    accept = FriendlyFireRules.CanAcceptMountHit(mutual, alive, busy,
                        CoopScript.ToNet(actor.Position), CoopScript.ToNet(Peds.Position(mount)), senderNowMs - e.TimeMs);
                if (!accept)
                {
                    Refused++;
                    if (now - _lastRefuseLog > 2000)
                    {
                        _lastRefuseLog = now;
                        CoopScript.Log($"friendly fire: refused {link.NameOf(from)}'s shot on our horse (alive {alive}, mutual {mutual})");
                    }
                    return;
                }
                PED.APPLY_DAMAGE_TO_PED(mount, FriendlyFireRules.MountDamage(e.Damage), 0, 0, actor.Handle);
                Taken++;
                CoopScript.Log($"friendly fire: took {link.NameOf(from)}'s shot on our horse ({e.Damage})");
                return;
            }
            if (e.Kind == SyncEventKind.MountDown)
            {
                if (actor != null && actor.KillHorse()) CoopScript.Log($"mount: {link.NameOf(from)}'s horse died: our copy of it is killed");
            }
        }

        public void Clear()
        {
            Outbox.Clear();
            _downHorse = 0;
        }
    }
}
