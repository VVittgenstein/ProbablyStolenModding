using System;
using System.Collections.Generic;
using HarmonyLib;

namespace GunsmithExpansion
{
    internal static partial class CorpLink
    {
        // 0.8.9 omits Maker. These are the Meridian codes in data/names.tsv
        // still in the catalog, checked against 0.8.4 plus restored W006 and
        // W024. Tier limits apply to orders only.
        private static readonly HashSet<string> MeridianCodes = new HashSet<string>(StringComparer.Ordinal)
        {
            "W001", "W002", "W003", "W004", "W006", "W007", "W008", "W009", "W010", "W011",
            "W012", "W013", "W015", "W016", "W024", "W025", "W026", "W027", "W028", "W034",
            "W036", "W037", "W038", "W040", "W041", "W042", "W044", "W046", "W047", "W048",
            "W049", "W050", "W051", "W052", "W053", "W054", "W055", "W056", "W058", "W059",
            "W063", "W064", "W065", "W066", "W067", "W068", "W069", "W070", "W073", "W074",
            "W075", "W077", "W078", "W079", "W081", "W082", "W083", "W086", "W093", "W097",
            "W108", "W110", "W111", "W112", "W113", "W114", "W115", "W116", "W117", "W118",
            "W119", "W123", "W124", "W125", "W127", "W133", "W134", "W137", "W141"
        };

        private static bool IsKnownMeridian(GunDef d)
        {
            return !d.AddOn && MeridianCodes.Contains(d.Code) && d.Id == "gse_" + d.Code.ToLowerInvariant();
        }

        static partial void LinkMeridian()
        {
            var guns = new List<GunDef>();
            foreach (GunDef d in Catalog.Guns)
            {
                crateWidth = Math.Max(crateWidth, WidthOf(d));
                if (TierOf(d) == 0)
                    continue;
                bool match = string.IsNullOrEmpty(d.Maker) ? IsKnownMeridian(d) : d.Maker == "meridian";
                if (match)
                    guns.Add(d);
            }
            guns.Sort((a, b) =>
            {
                int tier = TierOf(a).CompareTo(TierOf(b));
                if (tier != 0) return tier;
                int value = a.Value.CompareTo(b.Value);
                return value != 0 ? value : string.CompareOrdinal(a.Id, b.Id);
            });
            Link(guns);
        }

        // CorpPresence reads the gun's tag for both Company.Owns and RefurbishFee.
        // Patch the local factory so orders, ordinary stock and refurbished guns agree.
        [HarmonyPatch(typeof(Items), "CreateGun", new[] { typeof(ModItemDirectory), typeof(GunDef) })]
        private static class MeridianManufacturerPatch
        {
            // HarmonyX 2.3 allocates __runOriginal when it emits prefixes.
            private static void Prefix() { }

            private static void Postfix(GunDef __1, GameItem __result, bool __runOriginal)
            {
                if (!__runOriginal || mergedEntries == null || __result == null || __1 == null ||
                    !string.IsNullOrEmpty(__1.Maker) || !IsKnownMeridian(__1) || !Active)
                    return;

                // Directory.Create sets identifier after this callback. CreateGun
                // already used the registered item ID as the sprite key.
                string id = string.IsNullOrEmpty(__result.identifier) ? __result.spritePath : __result.identifier;
                if (id != __1.Id || !string.IsNullOrEmpty(__result.ReadTagString("manufacturer")))
                    return;
                if (__result.state.TryGetTag("manufacturer", out var tag) && !string.IsNullOrEmpty(tag.GetString()))
                    return;

                // EnableManufacturer also validates and synchronizes modifiedState.
                __result.EnableManufacturer("meridian");
            }
        }
    }
}
