// A player's look as the list of meta-ped pieces (model parts, textures,
// colours) the game shows, captured from our character and put on puppets.
using System.Collections.Generic;
using RDR2.Native;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    static class Looks
    {
        public static unsafe Appearance Capture(int ped)
        {
            var a = new Appearance { Model = ENTITY.GET_ENTITY_MODEL(ped), Tags = new List<MetaTag>() };
            int n = System.Math.Min(PED._GET_NUM_COMPONENTS_IN_PED(ped), Appearance.MaxTags);
            for (int i = 0; i < n; i++)
            {
                uint drawable = 0, albedo = 0, normal = 0, material = 0, palette = 0;
                int t0 = 0, t1 = 0, t2 = 0;
                if (!PED.GET_META_PED_ASSET_GUIDS(ped, i, &drawable, &albedo, &normal, &material)) continue;
                PED.GET_META_PED_ASSET_TINT(ped, i, &palette, &t0, &t1, &t2);
                a.Tags.Add(new MetaTag
                {
                    Drawable = drawable, Albedo = albedo, Normal = normal, Material = material, Palette = palette,
                    Tint0 = (byte)t0, Tint1 = (byte)t1, Tint2 = (byte)t2,
                });
            }
            return a;
        }

        // Replaces the puppet's random outfit with the player's pieces.
        public static void Apply(int ped, Appearance a)
        {
            if (a.Tags == null || a.Tags.Count == 0) return;
            PED._RESET_PED_COMPONENTS(ped);
            AddTags(ped, a.Tags);
        }

        // Puts pieces on top of what a ped is already wearing: the same category replaces, so the rest stays.
        public static void AddTags(int ped, List<MetaTag> tags)
        {
            foreach (var t in tags)
                PED._SET_META_PED_TAG(ped, t.Drawable, t.Albedo, t.Normal, t.Material, t.Palette, t.Tint0, t.Tint1, t.Tint2);
            PED._UPDATE_PED_VARIATION(ped, false, true, true, true, false);
        }

        // The outer winter articles on a ped (coat, hat, gloves, vest, poncho), and only those: the bodyguard
        // keeps the rest of his own clothes. Empty for a ped with none on.
        public static unsafe List<MetaTag> WinterPieces(int ped)
        {
            var pieces = new List<MetaTag>();
            int n = System.Math.Min(PED._GET_NUM_COMPONENTS_IN_PED(ped), Appearance.MaxTags);
            for (int i = 0; i < n; i++)
            {
                uint category = PED._GET_PED_COMPONENT_CATEGORY_BY_INDEX(ped, i);
                if (!RDR2Coop.Net.BodyguardRules.IsWinterArticle(category)) continue;
                var t = Piece(ped, i);
                if (t.Drawable != 0) pieces.Add(t);
            }
            return pieces;
        }

        // One component of a ped as a meta tag; Drawable 0 when the game has no asset for it.
        static unsafe MetaTag Piece(int ped, int index)
        {
            uint drawable = 0, albedo = 0, normal = 0, material = 0, palette = 0;
            if (!PED.GET_META_PED_ASSET_GUIDS(ped, index, &drawable, &albedo, &normal, &material)) return default(MetaTag);
            if (drawable == 0) return default(MetaTag);
            int t0 = 0, t1 = 0, t2 = 0;
            PED.GET_META_PED_ASSET_TINT(ped, index, &palette, &t0, &t1, &t2);
            return new MetaTag
            {
                Drawable = drawable, Albedo = albedo, Normal = normal, Material = material, Palette = palette,
                Tint0 = (byte)t0, Tint1 = (byte)t1, Tint2 = (byte)t2,
            };
        }

        /// <summary>Testing aid (the dev bridge): every component of a ped, with its category, and whether the
        /// bodyguard would take it as a winter article. Returns the count.</summary>
        public static unsafe int LogComponents(int ped)
        {
            int n = System.Math.Min(PED._GET_NUM_COMPONENTS_IN_PED(ped), Appearance.MaxTags);
            for (int i = 0; i < n; i++)
            {
                uint category = PED._GET_PED_COMPONENT_CATEGORY_BY_INDEX(ped, i);
                var t = Piece(ped, i);
                if (t.Drawable == 0) continue;
                CoopScript.Log($"looks: {i} category 0x{category:X8} drawable 0x{t.Drawable:X8} albedo 0x{t.Albedo:X8}"
                    + (RDR2Coop.Net.BodyguardRules.IsWinterArticle(category) ? " winter" : ""));
            }
            return n;
        }

        // NPCs wear named outfits: put the same one on a copy.
        public static void EquipOutfit(int ped, uint outfit)
        {
            if (outfit == 0) return;
            PED._EQUIP_META_PED_OUTFIT(ped, outfit);
            PED._UPDATE_PED_VARIATION(ped, false, true, true, true, false);
        }
    }
}
