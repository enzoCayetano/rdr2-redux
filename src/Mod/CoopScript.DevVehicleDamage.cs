// Dev bridge: read and break a vehicle's wheels, doors and body, to check in game which natives work on a copy
// (vehicle damage, gap 8's second half). Testing only.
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
        // GET /vehicle/damage?radius=25&limit=8: the wheels (0-7) and doors (0-7) the game calls broken, and the body health.
        Json DevVehicleDamageList(float radius, int limit)
        {
            radius = Math.Max(1f, Math.Min(radius, 100f));
            limit = Math.Max(1, Math.Min(limit, 16));
            var me = Game.Player.Character;
            var j = new Json().Obj().Key("ok").Bool(true);
            if (me == null || !me.Exists()) return j.Key("vehicles").Arr().End().End();
            Vector3 at = me.Position;
            var found = new List<(float d, int h)>();
            foreach (int h in EntityScan.Vehicles(new[] { at }, radius))
            {
                float d = ENTITY.GET_ENTITY_COORDS(h, true, true).DistanceTo(at);
                if (d <= radius) found.Add((d, h));
            }
            found.Sort((a, b) => a.d.CompareTo(b.d));
            j.Key("vehicles").Arr();
            foreach (var f in found.Take(limit))
            {
                int wheels = 0, doors = 0;
                for (int i = 0; i < 8; i++)
                {
                    if (VEHICLE._IS_VEHICLE_WHEEL_DESTROYED(f.h, i)) wheels |= 1 << i;
                    if (VEHICLE._IS_VEHICLE_DOOR_BROKEN(f.h, i)) doors |= 1 << i;
                }
                j.Obj().Key("handle").Num(f.h).Key("model").Hex(ENTITY.GET_ENTITY_MODEL(f.h)).Key("dist").Num(f.d, "0.#")
                 .Key("draft").Bool(VEHICLE.IS_DRAFT_VEHICLE(f.h))
                 .Key("wheels").Num(wheels).Key("doors").Num(doors)
                 .Key("body").Num(VEHICLE.GET_VEHICLE_BODY_HEALTH(f.h), "0.#")
                 .Key("health").Num(ENTITY.GET_ENTITY_HEALTH(f.h)).Key("maxHealth").Num(ENTITY.GET_ENTITY_MAX_HEALTH(f.h, false))
                 .End();
            }
            return j.End().End();
        }

        // POST /vehicle/damage?handle=N&action=breakwheel|breakdraft|breakdoor|body|fix|invincible|vulnerable&index=&value=&force=
        // Does one thing to the vehicle and reads wheels, doors and body before and after.
        Json DevVehicleDamageSet(DevRequest q)
        {
            int h = q.QInt("handle", 0);
            if (h == 0 || !Peds.Exists(h)) return new Json().Obj().Key("ok").Bool(false).Key("error").Str("no such vehicle").End();
            string action = q.Q("action", "");
            int index = q.QInt("index", 0);
            float value = q.QFloat("value", 0f);
            float force = q.QFloat("force", 1000f);
            int wb, db; float bb;
            Read(h, out wb, out db, out bb);
            string said = action;
            switch (action)
            {
                case "breakwheel": said += " -> " + VEHICLE._BREAK_OFF_VEHICLE_WHEEL(h, index); break;
                case "breakdraft": VEHICLE._BREAK_OFF_DRAFT_WHEEL(h, index, force); break;
                case "breakdoor": VEHICLE.SET_VEHICLE_DOOR_BROKEN(h, index, false); break;
                case "body": VEHICLE.SET_VEHICLE_BODY_HEALTH(h, value); break;
                case "fix": VEHICLE.SET_VEHICLE_FIXED(h); break;
                case "invincible": ENTITY.SET_ENTITY_INVINCIBLE(h, true); break;
                case "vulnerable": ENTITY.SET_ENTITY_INVINCIBLE(h, false); break;
                default: return new Json().Obj().Key("ok").Bool(false).Key("error").Str("action: breakwheel breakdraft breakdoor body fix invincible vulnerable").End();
            }
            int wa, da; float ba;
            Read(h, out wa, out da, out ba);
            return new Json().Obj().Key("ok").Bool(true).Key("did").Str(said)
                .Key("before").Obj().Key("wheels").Num(wb).Key("doors").Num(db).Key("body").Num(bb, "0.#").End()
                .Key("after").Obj().Key("wheels").Num(wa).Key("doors").Num(da).Key("body").Num(ba, "0.#").End()
                .End();
        }

        static void Read(int h, out int wheels, out int doors, out float body)
        {
            wheels = 0; doors = 0;
            for (int i = 0; i < 8; i++)
            {
                if (VEHICLE._IS_VEHICLE_WHEEL_DESTROYED(h, i)) wheels |= 1 << i;
                if (VEHICLE._IS_VEHICLE_DOOR_BROKEN(h, i)) doors |= 1 << i;
            }
            body = VEHICLE.GET_VEHICLE_BODY_HEALTH(h);
        }
    }
}
