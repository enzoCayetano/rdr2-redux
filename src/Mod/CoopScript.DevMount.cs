// Dev bridge: check the receiving half of a partner's horse under friendly fire (gap 2) without a second player.
// Testing only.
using System.Linq;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    public partial class CoopScript
    {
        // POST /mount/hit?damage=60: a partner's MountHit lands on our own last mount, as if their game had sent it.
        // Needs a partner's stand-in (it is the inflictor) and friendly fire on in F10 (the stand-in's pose is taken as mutual).
        // Reads the horse's health before and after, and the counters.
        Json DevMountHit(DevRequest q)
        {
            int damage = System.Math.Max(1, System.Math.Min(q.QInt("damage", 60), Hit.MaxDamage));
            int me = PLAYER.PLAYER_PED_ID();
            int mount = PED._GET_LAST_MOUNT(me);
            var partner = _remotes.Where(kv => kv.Value.Puppet != null && kv.Value.Puppet.Exists).Select(kv => (kv.Key, kv.Value.Puppet)).FirstOrDefault();
            if (partner.Puppet == null) return new Json().Obj().Key("ok").Bool(false).Key("error").Str("no partner stand-in here").End();
            if (!Peds.Exists(mount)) return new Json().Obj().Key("ok").Bool(false).Key("error").Str("no last mount").End();
            int before = ENTITY.GET_ENTITY_HEALTH(mount), takenBefore = _mounts.Taken, refusedBefore = _mounts.Refused;
            long now = _clock.ElapsedMilliseconds;
            var e = new SyncEvent { Kind = SyncEventKind.MountHit, Entity = 0, Target = _myNetId, Damage = (short)damage, TimeMs = (int)now };
            _mounts.OnEvent(partner.Key, e, (int)now, _link, partner.Puppet, me, _myNetId, Sync.FriendlyFire, TackleBlocked, now);
            return new Json().Obj().Key("ok").Bool(true).Key("friendlyFire").Bool(Sync.FriendlyFire).Key("damage").Num(damage)
                .Key("horseBefore").Num(before).Key("horseAfter").Num(ENTITY.GET_ENTITY_HEALTH(mount))
                .Key("taken").Num(_mounts.Taken - takenBefore).Key("refused").Num(_mounts.Refused - refusedBefore).End();
        }
    }
}
