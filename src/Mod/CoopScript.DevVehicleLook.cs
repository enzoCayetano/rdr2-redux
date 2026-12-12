// Dev bridge: read and set a vehicle's look (livery, tint, extras, cargo prop set), to check in game that the
// getters report real values and the setters change what is drawn (vehicle looks, gap 8). Testing only.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RDR2;
using RDR2.Math;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    public partial class CoopScript
    {
        // GET /vehicle/look?radius=25&limit=8: the look of the vehicles around us, as the sender would read it.
        Json DevVehicleLookList(float radius, int limit)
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
                var look = VehicleLooks.Read(f.h);
                j.Obj().Key("handle").Num(f.h).Key("model").Hex(ENTITY.GET_ENTITY_MODEL(f.h)).Key("dist").Num(f.d, "0.#")
                 .Key("livery").Num(look.Livery).Key("tint").Num(look.Tint)
                 .Key("extras").Hex(look.Extras).Key("extrasPresent").Hex(look.ExtrasPresent).Key("propSet").Hex(look.PropSet)
                 .End();
            }
            return j.End().End();
        }

        // POST /vehicle/look?handle=N&livery=&tint=&extras=&present=&propset=: sets those values (hex for the masks and
        // the prop set) on a vehicle as a copy would get them, and says what it did.
        Json DevVehicleLookSet(DevRequest q)
        {
            int h = q.QInt("handle", 0);
            if (h == 0 || !Peds.Exists(h)) return new Json().Obj().Key("ok").Bool(false).Key("error").Str("no such vehicle").End();
            var want = new VehicleLook
            {
                Livery = (sbyte)Math.Max(-1, Math.Min(q.QInt("livery", -1), 127)),
                Tint = (sbyte)Math.Max(-1, Math.Min(q.QInt("tint", -1), 127)),
                Extras = HexOf(q.Q("extras", "0")),
                ExtrasPresent = HexOf(q.Q("present", "0")),
                PropSet = HexOf(q.Q("propset", "0")),
            };
            var before = VehicleLooks.Read(h);
            var plan = VehicleLookDiff.Plan(false, default(VehicleLook), want);
            bool done = VehicleLooks.Apply(h, plan, want);
            var after = VehicleLooks.Read(h);
            return new Json().Obj().Key("ok").Bool(true).Key("done").Bool(done)
                .Key("before").Obj().Key("livery").Num(before.Livery).Key("tint").Num(before.Tint).Key("extras").Hex(before.Extras).Key("propSet").Hex(before.PropSet).End()
                .Key("after").Obj().Key("livery").Num(after.Livery).Key("tint").Num(after.Tint).Key("extras").Hex(after.Extras).Key("propSet").Hex(after.PropSet).End()
                .End();
        }

        static uint HexOf(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            return uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v) ? v : 0u;
        }
    }
}
