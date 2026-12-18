using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace GunsmithExpansion
{
    // The link with the workshop mod CorpPresence (公司增强, item 3828913695, aamobe; VVittgenstein 2026-11-05 13:05 and 13:59,
    // current/008 quote 3 point 24, quote 4 point 24). When that mod is enabled, and only then:
    //   - Meridian Ballistics' order form also lists this mod's guns of the maker meridian, in tiers one to three, on
    //     pages after its own first page. final-strategy 11 keeps the special tier to what sellers bring, so it is not listed.
    //     MinTier uses the current tier. CorpPresence handles access, prices, limits, the cart and delivery.
    //   - Its delivery crates are as wide as this mod's widest gun, 17 cells instead of 12, or the longer guns would not
    //     fit. Height stays 10.
    //   - Its factory refurbishing makes a new gun of the same identifier (MeridianCo.MakeRefurbished), which clears this
    //     mod's faults, as they sit on the gun. VVittgenstein wants that kept; there is no code for it here.
    //   - From its version 1.2.0 (2026-11-11) an entry makes its item with the entry's own Factory, and an entry without one
    //     with CatalogEntry.MakeDefault: that mod's own goods, else ItemRegistry.Create, which makes the game directory's item
    //     of exactly the entry's Id. These entries keep the @ before the gun's identifier, as that mod's own guns do, so
    //     nothing was made: no sample to price (the form showed them unavailable) and nothing to deliver
    //     (CompanyVisitors.MakeOrdered). The gun entries get that mod's own MeridianCo.MakeNew as Factory, as its own guns
    //     have (read in its version 1.3.4: it takes off the @, makes the item with DirectoryMaster.Item and sets it factory
    //     new); a version whose CatalogEntry has no Factory is left as before (final-strategy 325, VVittgenstein 2026-11-16,
    //     T-034 item 6).
    // None of that mod's code or pictures is copied; its source is public to read and its README does not allow passing on
    // changed copies, so everything is done from outside, at run time. Its catalog and windows are internal, with no
    // interface for other mods, so this rests on names that may change: what is missing is logged and the link stays off,
    // and long-term compatibility is not promised (VVittgenstein: the update notes must say so). The declared prerequisite
    // permits the game's ModReflect broker to check access. With CorpPresence absent this integration stays inactive.
    // The patches go on when the item directory is built: every mod is loaded by then, and no saved crate has been
    // read yet, so a crate holding a long gun comes back at its full width. The game's own [HarmonyPatch] pass runs before
    // that mod may have loaded, so it cannot be used for these.
    internal static partial class CorpLink
    {
        private const string CorpAssembly = "CorpPresence";
        private const int PerPage = 8; // 1.4.5: 440 high, 56 header, 70 footer, 36 per row
        private const int CrateWidth = 12;
        private const int CrateHeight = 10;

        private static bool tried;
        private static object ownEntries;
        private static object mergedEntries;
        private static Array[] gunPages;
        private static int page;
        private static int crateWidth = CrateWidth;
        private static Type windowType;
        private static Type uiType;
        private static bool pagerFailed;
        private static Func<float, float, int, int, string, int> orderPage;
        private static bool Active => !GunsmithMod.VanillaReplaceOnlyMode && ModHelper.IsModRunning(CorpAssembly);

        // Items calls Apply unconditionally in full mode. Removing CorpLink.Meridian.cs
        // also removes the call to LinkMeridian, without any changes to Items.
        static partial void LinkMeridian();
        internal static void Apply()
        {
            if (tried || !Active)
                return;
            tried = true;
            try
            {
                LinkMeridian();
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("the link with CorpPresence is off: " + e.Message);
            }
        }

        private static Type NeedType(string name)
        {
            Type type = ModReflect.FindType(name);
            if (type == null)
                throw new MissingMemberException(name);
            return type;
        }

        private static void Link(List<GunDef> guns)
        {
            Type meridian = NeedType("CorpPresence.MeridianCo");
            Type entry = NeedType("CorpPresence.CatalogEntry");
            Type crates = NeedType("CorpPresence.Crates");
            windowType = NeedType("CorpPresence.UI.CompanyWindow");
            MethodBase catalog = ModReflect.Target(meridian, "get_Catalog");
            MethodBase shell = ModReflect.Target(crates, "CreateShell");
            var old = ModReflect.GetStatic<Array>(meridian, "AllEntries");
            ownEntries = ModReflect.GetStatic(meridian, "Entries");
            MethodBase order;
            try
            {
                order = ModReflect.Target(windowType, "VisibleOrderRows", new[] { typeof(Rect), typeof(float), ownEntries.GetType() });
                orderPage = ModReflect.StaticMethod<Func<float, float, int, int, string, int>>(windowType, "OrderPage");
            }
            catch (ModReflectAccessException)
            {
                // Older builds render the entire array, with no shared order pager.
                order = ModReflect.Target(windowType, "DrawEquipmentOrder");
                uiType = NeedType("CorpPresence.UI.Ui");
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (object original in old)
                ids.Add(ModReflect.Get<string>(original, "Id"));
            Func<string, GameItem> factory = ModReflect.Has(ModReflect.New(entry), "Factory")
                ? ModReflect.StaticMethod<Func<string, GameItem>>(meridian, "MakeNew") : null;
            var entries = new List<object>();
            foreach (GunDef d in guns)
            {
                string id = "@" + d.Id;
                if (ids.Contains(d.Id) || !ids.Add(id))
                    continue;
                object e = ModReflect.New(entry);
                ModReflect.Set(e, "Id", id);
                ModReflect.Set(e, "Page", "制式");
                ModReflect.Set(e, "MinTier", TierOf(d));
                ModReflect.Set(e, "Label", d.NameZh);
                ModReflect.Set(e, "LabelEn", d.NameEn);
                if (factory != null)
                    ModReflect.Set(e, "Factory", factory);
                entries.Add(e);
            }

            // OrderEntryError checks membership by reference. Use the same objects
            // for the visible rows, cart keys and MakeOrdered's catalog lookup.
            Array merged = Array.CreateInstance(entry, old.Length + entries.Count);
            Array.Copy(old, merged, old.Length);
            for (int i = 0; i < entries.Count; i++)
                merged.SetValue(entries[i], old.Length + i);
            gunPages = new Array[(entries.Count + PerPage - 1) / PerPage];
            for (int p = 0; p < gunPages.Length; p++)
            {
                int count = Math.Min(PerPage, entries.Count - p * PerPage);
                gunPages[p] = Array.CreateInstance(entry, count);
                for (int i = 0; i < count; i++)
                    gunPages[p].SetValue(entries[p * PerPage + i], i);
            }

            // Under the Harmony ID the game's ModLoader gives this mod ("mod." and the manifest ID): when the game stops the mod while it runs
            // (ModLoader.StopRunningMod, for the trust list or its Steam guard) or quits, it takes off the patches of that ID only (UnpatchAll).
            var harmony = new Harmony("mod." + GunsmithMod.ModId);
            harmony.Patch(catalog, postfix: new HarmonyMethod(AccessTools.Method(typeof(CorpLink), nameof(CatalogPostfix))));
            harmony.Patch(shell, postfix: new HarmonyMethod(AccessTools.Method(typeof(CorpLink), nameof(ShellPostfix))));
            string prefix = orderPage == null ? nameof(OrderPrefix) : nameof(RowsPrefix);
            harmony.Patch(order, prefix: new HarmonyMethod(AccessTools.Method(typeof(CorpLink), prefix)));
            mergedEntries = merged;
            GunsmithMod.Log("linked with CorpPresence: " + entries.Count + " guns on the Meridian form" + (factory != null ? ", made by MeridianCo.MakeNew" : "")
                + ", crates " + crateWidth + " x " + CrateHeight);
        }

        private static int TierOf(GunDef d)
        {
            return d.Tier == "一档" ? 1 : d.Tier == "二档" ? 2 : d.Tier == "三档" ? 3 : 0;
        }

        private static int WidthOf(GunDef d)
        {
            int width;
            string size = d.Size ?? "";
            int x = size.IndexOf('x');
            return x > 0 && int.TryParse(size.Substring(0, x), out width) ? width : 0;
        }

        // MakeOrdered finds what was ordered in the company's Catalog. (A patch, as its field is read-only and Mono may
        // have compiled the array into the getter.)
        private static void CatalogPostfix(ref object __result)
        {
            if (mergedEntries != null && Active)
                __result = mergedEntries;
        }

        private static void ShellPostfix(GameItem __result)
        {
            if (__result == null || mergedEntries == null || !Active)
                return;
            foreach (GameInventory inside in GraphUtils.FindChildrenType<GameInventory>(__result))
            {
                var grid = inside as GameGridInventory;
                if (grid == null)
                    continue;
                grid.SetShape(crateWidth, CrateHeight);
                if (__result.contentWindow != null)
                    __result.contentWindow.Validate();
                return;
            }
        }

        private static bool IsMeridianForm(object entries)
        {
            return mergedEntries != null && !pagerFailed && gunPages.Length > 0 && ReferenceEquals(entries, ownEntries) && Active;
        }

        // In 1.4.5 DrawEquipmentOrder delegates to VisibleOrderRows. Let its own
        // OrderPage handle Ui.Button, page reset and bounds. Each selectable unit
        // is a complete page so the six company rows keep the first page to themselves.
        private static bool RowsPrefix(Rect __0, object __2, ref object __result)
        {
            if (!IsMeridianForm(__2))
                return true;
            try
            {
                page = orderPage(__0.x, __0.yMax - 70f, gunPages.Length + 1, 1, "meridian/0");
                __result = page == 0 ? ownEntries : gunPages[page - 1];
                return false;
            }
            catch (Exception e)
            {
                pagerFailed = true;
                GunsmithMod.Warn("the Meridian form's pages are off: " + e.Message);
                return true;
            }
        }

        // Legacy DrawEquipmentOrder has no pager on the equipment tab.
        private static void OrderPrefix(Rect __0, ref object __1)
        {
            if (!IsMeridianForm(__1))
                return;
            try
            {
                object theme = ModReflect.GetStatic(windowType, "_theme");
                var buttonStyle = ModReflect.Get<GUIStyle>(theme, "BtnStyle");
                int total = gunPages.Length + 1;
                page = Math.Max(0, Math.Min(page, total - 1));
                if (PageButton(new Rect(__0.xMax - 150f, __0.y - 40f, 32f, 26f), "‹", buttonStyle) && page > 0)
                    page--;
                GUI.Label(new Rect(__0.xMax - 116f, __0.y - 40f, 80f, 26f), (page + 1) + "/" + total, ModReflect.Get<GUIStyle>(theme, "Center"));
                if (PageButton(new Rect(__0.xMax - 34f, __0.y - 40f, 32f, 26f), "›", buttonStyle) && page < total - 1)
                    page++;
                if (page > 0)
                    __1 = gunPages[page - 1];
            }
            catch (Exception e)
            {
                pagerFailed = true;
                GunsmithMod.Warn("the Meridian form's pages are off: " + e.Message);
            }
        }

        private static bool PageButton(Rect rect, string text, GUIStyle style)
        {
            return (bool)ModReflect.CallStatic(uiType, "Button", new[] { typeof(Rect), typeof(string), typeof(GUIStyle) }, rect, text, style);
        }
    }
}
