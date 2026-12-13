// Dev bridge probes for gap 7 (dropped pickups) and gap 4 (a partner's looting animation). Testing only: nothing here
// runs unless a request asks for it, and every pickup it makes is one it can remove again.
using System;
using System.Collections.Generic;
using System.Linq;
using RDR2;
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    public partial class CoopScript
    {
        // GET /pickup/scan?radius=40&limit=20: objects near us the game calls pickups (portable or placed), nearest first.
        Json DevPickupScan(float radius, int limit)
        {
            radius = Math.Max(1f, Math.Min(radius, 150f));
            limit = Math.Max(1, Math.Min(limit, 60));
            var me = Game.Player.Character;
            var j = new Json().Obj().Key("ok").Bool(true);
            if (me == null || !me.Exists()) return j.Key("objects").Arr().End().End();
            Vector3 at = me.Position;
            var found = new List<(float d, int h)>();
            var all = EntityScan.Objects(at, radius);
            var volume = new HashSet<int>(all);
            int poolCount = 0;
            try
            {
                foreach (var prop in World.GetAllObjects())
                {
                    poolCount++;
                    if (prop != null && prop.Handle != 0 && !volume.Contains(prop.Handle)) all.Add(prop.Handle);
                }
            }
            catch (Exception e) { j.Key("poolError").Str(e.GetType().Name); }
            j.Key("volumeCount").Num(volume.Count).Key("poolCount").Num(poolCount);
            foreach (int h in all)
            {
                float d = ENTITY.GET_ENTITY_COORDS(h, true, true).DistanceTo(at);
                if (d <= radius) found.Add((d, h));
            }
            found.Sort((a, b) => a.d.CompareTo(b.d));
            int pickups = 0;
            j.Key("scanned").Num(all.Count).Key("objects").Arr();
            foreach (var f in found)
            {
                bool portable = OBJECT.IS_OBJECT_A_PORTABLE_PICKUP(f.h);
                bool pickupObject = OBJECT.DOES_PICKUP_OBJECT_EXIST(f.h);
                if (!portable && !pickupObject) continue;
                pickups++;
                if (pickups > limit) continue;
                Vector3 p = ENTITY.GET_ENTITY_COORDS(f.h, true, true);
                j.Obj().Key("handle").Num(f.h).Key("model").Hex(ENTITY.GET_ENTITY_MODEL(f.h)).Key("dist").Num(f.d, "0.#")
                 .Key("portable").Bool(portable).Key("pickupObject").Bool(pickupObject)
                 .Key("pos").Arr().Num(p.X, "0.##").Num(p.Y, "0.##").Num(p.Z, "0.##").End().End();
            }
            return j.End().Key("pickups").Num(pickups).End();
        }

        // POST /pickup/make?name=PICKUP_MONEY_VARIABLE&value=100&model=&dist=3&flags=0&kind=ambient|portable
        // Creates one pickup ahead of us and says what the game reports about it.
        Json DevPickupMake(DevRequest q)
        {
            var me = Game.Player.Character;
            if (me == null || !me.Exists()) return new Json().Obj().Key("ok").Bool(false).Key("error").Str("no player").End();
            string name = q.Q("name", "PICKUP_MONEY_VARIABLE");
            uint hash;
            if (!TryHash(name, out hash)) return new Json().Obj().Key("ok").Bool(false).Key("error").Str("bad name").End();
            string modelArg = q.Q("model", "");
            uint model = 0;
            if (modelArg != "" && !TryHash(modelArg, out model)) return new Json().Obj().Key("ok").Bool(false).Key("error").Str("bad model").End();
            if (model != 0)
            {
                if (!STREAMING.IS_MODEL_IN_CDIMAGE(model)) return new Json().Obj().Key("ok").Bool(false).Key("error").Str("no such model").End();
                if (!STREAMING.HAS_MODEL_LOADED(model))
                {
                    STREAMING.REQUEST_MODEL(model, false);
                    return new Json().Obj().Key("ok").Bool(false).Key("error").Str("model requested: retry in a second").End();
                }
            }
            float dist = Math.Max(1f, Math.Min(q.QFloat("dist", 3f), 20f));
            int flags = q.QInt("flags", 0), value = q.QInt("value", 100);
            Vector3 at = me.Position + me.ForwardVector * dist;
            bool valid = OBJECT._IS_PICKUP_TYPE_VALID(hash);
            int pickup;
            if (q.Q("kind", "ambient") == "portable") pickup = OBJECT.CREATE_PORTABLE_PICKUP(hash, at, true, model);
            else pickup = OBJECT.CREATE_AMBIENT_PICKUP(hash, at, flags, value, model, false, false, 0, 0f);
            if (model != 0) STREAMING.SET_MODEL_AS_NO_LONGER_NEEDED(model);
            if (pickup == 0)
                return new Json().Obj().Key("ok").Bool(false).Key("error").Str("the game made no pickup").Key("validType").Bool(valid).End();
            var j = new Json().Obj().Key("ok").Bool(true).Key("name").Str(name).Key("hash").Hex(hash).Key("validType").Bool(valid)
                .Key("weaponType").Hex(OBJECT.GET_WEAPON_TYPE_FROM_PICKUP_TYPE(hash)).Key("pickup").Num(pickup);
            return DevPickupFill(j, pickup).End();
        }

        static bool TryHash(string text, out uint hash)
        {
            if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return uint.TryParse(text.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out hash);
            hash = (uint)MISC.GET_HASH_KEY(text);
            return true;
        }

        // A portable pickup may hand back its object, not a pickup handle: then it is the object that exists.
        static bool IsPortableObject(int h) => h != 0 && Peds.Exists(h) && OBJECT.IS_OBJECT_A_PORTABLE_PICKUP(h);

        // GET /pickup/info?pickup=N: what the game says about one pickup handle.
        Json DevPickupInfo(int pickup) => DevPickupFill(new Json().Obj().Key("ok").Bool(true).Key("pickup").Num(pickup), pickup).End();

        Json DevPickupFill(Json j, int pickup)
        {
            bool exists = OBJECT.DOES_PICKUP_EXIST(pickup);
            j.Key("exists").Bool(exists);
            if (!exists)
            {
                if (!IsPortableObject(pickup)) return j;
                Vector3 oc = ENTITY.GET_ENTITY_COORDS(pickup, true, true);
                return j.Key("portableObject").Bool(true).Key("model").Hex(ENTITY.GET_ENTITY_MODEL(pickup))
                    .Key("coords").Arr().Num(oc.X, "0.##").Num(oc.Y, "0.##").Num(oc.Z, "0.##").End();
            }
            int obj = OBJECT.GET_PICKUP_OBJECT(pickup);
            Vector3 c = OBJECT.GET_PICKUP_COORDS(pickup);
            j.Key("collected").Bool(OBJECT.HAS_PICKUP_BEEN_COLLECTED(pickup))
             .Key("object").Num(obj).Key("objectExists").Bool(obj != 0 && Peds.Exists(obj))
             .Key("coords").Arr().Num(c.X, "0.##").Num(c.Y, "0.##").Num(c.Z, "0.##").End();
            if (obj != 0 && Peds.Exists(obj))
                j.Key("model").Hex(ENTITY.GET_ENTITY_MODEL(obj)).Key("portable").Bool(OBJECT.IS_OBJECT_A_PORTABLE_PICKUP(obj));
            return j;
        }

        // POST /pickup/remove?pickup=N: removes it and says whether it is gone.
        Json DevPickupRemove(int pickup)
        {
            bool before = OBJECT.DOES_PICKUP_EXIST(pickup);
            if (before) OBJECT.REMOVE_PICKUP(pickup);
            bool portable = !before && IsPortableObject(pickup);
            if (portable) Peds.Delete(pickup);
            return new Json().Obj().Key("ok").Bool(true).Key("pickup").Num(pickup).Key("existedBefore").Bool(before)
                .Key("existsAfter").Bool(OBJECT.DOES_PICKUP_EXIST(pickup)).Key("portableObjectDeleted").Bool(portable).End();
        }

        // POST /world/kill?ped=H: kills a ped the dev bridge or the cheats spawned (never an ambient one), as a loot target.
        Json DevKillSpawned(int ped)
        {
            if (!Cheats.IsSpawnedPed(ped) || !Peds.Exists(ped))
                return new Json().Obj().Key("ok").Bool(false).Key("error").Str("not a ped we spawned").End();
            ENTITY.SET_ENTITY_HEALTH(ped, 0, 0);
            return new Json().Obj().Key("ok").Bool(true).Key("ped").Num(ped).Key("dead").Bool(ENTITY.IS_ENTITY_DEAD(ped)).End();
        }

        // POST /probe/loot?ped=H&target=H: orders the game's own loot task (gap 4: does a stand-in play a real looting animation?).
        // GET  /probe/loot?ped=H: which loot tasks that ped is running now.
        Json DevLootProbe(DevRequest q, bool start)
        {
            int ped = q.QInt("ped", 0), target = q.QInt("target", 0);
            if (ped == 0 || !Peds.Exists(ped)) return new Json().Obj().Key("ok").Bool(false).Key("error").Str("no such ped").End();
            if (start)
            {
                if (target == 0 || !Peds.Exists(target)) return new Json().Obj().Key("ok").Bool(false).Key("error").Str("no such target").End();
                TASK.TASK_LOOT_ENTITY(ped, target);
            }
            var j = new Json().Obj().Key("ok").Bool(true).Key("ped").Num(ped).Key("tasks").Arr();
            foreach (int t in PartnerAction.LootTasks) if (TASK.GET_IS_TASK_ACTIVE(ped, t)) j.Num(t);
            j.End().Key("lootTarget").Num(PED.GET_LOOTING_PICKUP_TARGET_ENTITY(ped));
            return j.End();
        }
    }
}
