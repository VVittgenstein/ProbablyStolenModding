using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace GunsmithExpansion
{
    // NightRun 0.3.6.1 (Workshop 3844631228) adds a native rail to the revolver.
    internal static class NightRunCompat
    {
        private const string ModId = "nightrun";
        private static bool Active => G009UISystems.Active && !GunsmithMod.VanillaReplaceOnlyMode &&
            ModHelper.IsModRunning(ModId);
        [ThreadStatic] private static int migratingDepth;
        private static readonly ConditionalWeakTable<GameSlotInventory, object> wrappedRailSlots =
            new ConditionalWeakTable<GameSlotInventory, object>();

        private static bool TryGetRevolverRailSlot(GameItem gun, out GameSlotInventory railSlot)
        {
            railSlot = null;
            if (!Active || gun == null || gun.identifier != "revolver" || gun.contentWindow == null ||
                gun.contentWindow.isLocked || gun is GameItemElement element && element.IsDestroyed() ||
                !gun.IsGameItemType("FIREARM") || gun.IsTag("GUN_FRAME_TAG") ||
                WeaponNativeWindowUI.ShouldManage(gun) || WeaponModdingUI.IsModdable(gun) ||
                !(gun.contentWindow.childElement is MachineryPanelRow row) ||
                row.Panels == null || row.Panels.Count != 8) return false;

            // RevolverRail leaves all eight panels visible and enables only the rail.
            foreach (var panel in row.Panels)
                if (panel == null || panel.isHidden) return false;
            var railPanel = row.GetPanel("mech_gun_tag_rail");
            if (railPanel == null || railPanel.isHidden || !(railPanel.content is GridPixelElement railGrid) ||
                railGrid.gridWidth != 1 || railGrid.gridHeight != 1) return false;
            var candidate = (railGrid.GetElement(0, 0) as MachineryIntake)?.content as GameSlotInventory;
            if (candidate == null || candidate.isHidden || candidate.GetParentItem() != gun ||
                candidate.mayInventoryAddItemFunc == null || candidate.maxSlotAddItemFunc == null) return false;
            foreach (var panel in row.Panels)
            {
                if (panel == railPanel || !(panel.content is GridPixelElement grid)) continue;
                if (grid.gridWidth < 1 || grid.gridHeight < 1) return false;
                if (grid.GetElement(0, 0) is MachineryIntake intake && intake.content is GameSlotInventory otherSlot &&
                    (otherSlot == candidate || otherSlot.maxSlotAddItemFunc != null)) return false;
            }
            EnsureRailRemoveGuard(candidate);
            railSlot = candidate;
            return true;
        }

        private static bool InspectionOnly(GameItem item) =>
            GraphUtils.FindParentEquals(item, G009UISystems.TrashInventory()) ||
            (PlayerStore.HasInstance && item.IsInsideContainerPlacedForSelling());

        private static void EnsureRailRemoveGuard(GameSlotInventory railSlot)
        {
            if (wrappedRailSlots.TryGetValue(railSlot, out _)) return;
            var remove = railSlot.mayInventoryRemoveItemFunc;
            railSlot.mayInventoryRemoveItemFunc = (part, inv) =>
            {
                if (!SaveManager.IsDecoding && Active && inv == railSlot)
                {
                    if (part == null || ItemPinHelper.IsPinned(part) || GeneralHelper.IsItemLocked(part) ||
                        Repair.LockedForDisassembly(part) || WeaponModdingUI.IsQuestLockedItem(part)) return false;
                    var parent = railSlot.GetParentItem();
                    if (parent != null && (Repair.LockedForDisassembly(parent) ||
                        WeaponModdingUI.IsQuestLockedItem(parent) || GeneralHelper.IsDisplayOnly(parent) ||
                        InspectionOnly(parent) || (GeneralHelper.IsItemLocked(parent) && !GunHelper.IsServiceGun(parent))))
                        return false;
                }
                return remove == null || remove.InvokeAllReduce(part, inv, InvokeFuncExtensions.BoolReduceOR);
            };
            wrappedRailSlots.Add(railSlot, new object());
        }

        [HarmonyPatch(typeof(DirectoryMaster), nameof(DirectoryMaster.Item), new[] { typeof(string), typeof(bool) })]
        private static class RevolverCreatedPatch
        {
            private static void Postfix(GameItem __result)
            {
                if (__result?.identifier == "revolver") TryGetRevolverRailSlot(__result, out _);
            }
        }

        [HarmonyPatch(typeof(SaveRecord), "MigrateTo089")]
        private static class MigrationScope
        {
            private static void Prefix() => ++migratingDepth;

            private static void Finalizer()
            {
                if (migratingDepth > 0) --migratingDepth;
            }
        }

        [HarmonyPatch(typeof(Mounting), nameof(Mounting.Resolve))]
        private static class PreserveMigratingRail
        {
            private static void Postfix(GameItem gun, List<GameItem> rejected)
            {
                if (migratingDepth <= 0 || rejected == null || rejected.Count == 0 || !Active ||
                    !TryGetRevolverRailSlot(gun, out var railSlot)) return;
                for (int i = rejected.Count - 1; i >= 0; --i)
                {
                    var part = rejected[i];
                    // GunModHelper.TableAllows is private and tests this public fit result.
                    if (part != null && part.parentInventory == railSlot && railSlot.childItem == part &&
                        part.IsTag("MOD_RAIL_TAG") && GunModPlacements.GetFit(gun, part) != GunModFit.No)
                        rejected.RemoveAt(i);
                }
            }
        }

        private static bool NativeWindow(GameItem gun) =>
            TryGetRevolverRailSlot(gun, out _) && !GeneralHelper.IsDisplayOnly(gun) &&
            (GeneralHelper.IsItemOwned(gun) || GunHelper.IsServiceGun(gun));

        [HarmonyPatch(typeof(LockedGunContentPatch), "Prefix")]
        private static class NativeEntry
        {
            private static void Postfix(GameItem newItem, ref bool __result)
            {
                if (!__result && NativeWindow(newItem)) __result = true;
            }
        }

        [HarmonyPatch]
        private static class NativeClick
        {
            private static MethodBase TargetMethod() =>
                AccessTools.Method("GunsmithExpansion.ModificationMenu+DoubleClickPatch:Prefix");

            private static bool Prepare() => TargetMethod() != null;

            private static void Postfix(GameItem newItem, ref bool __result)
            {
                if (!__result && NativeWindow(newItem)) __result = true;
            }
        }

        [HarmonyPatch]
        private static class NativeButton
        {
            private static MethodBase TargetMethod() =>
                AccessTools.Method("GunsmithExpansion.ModificationMenu+ConditionsPatch:Postfix");

            private static bool Prepare() => TargetMethod() != null;

            // Preserve the incoming canOpen flag for the current item. Leave canUnload alone.
            private static void Prefix(GameItem __3, bool __5, out bool __state) =>
                __state = __5 && NativeWindow(__3);

            private static void Postfix(ref bool __5, bool __state)
            {
                if (__state) __5 = true;
            }
        }

        [HarmonyPatch(typeof(GunModDirectory), "InitDirectory")]
        private static class RailAttachmentBindingPatch
        {
            // Wrap the factories after the normal item binding has been registered.
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(GunModDirectory __instance)
            {
                var factories = __instance?.factoryDictionary;
                if (factories == null) return;
                foreach (string id in new List<string>(factories.Keys))
                {
                    var create = factories[id];
                    if (create == null) continue;
                    factories[id] = () =>
                    {
                        GameItem item = create();
                        if (item != null && item.IsTag("MOD_RAIL_TAG"))
                            item.mayInventoryAddItemFunc += AllowRevolverRail;
                        return item;
                    };
                }
            }
        }

        // The game combines item checks with OR, then runs the native slot's own fit checks.
        private static bool AllowRevolverRail(GameItem part, GameInventory inv)
        {
            if (!Active || part == null || !part.IsTag("MOD_RAIL_TAG") || !(inv is GameSlotInventory slot))
                return false;
            var gun = slot.GetParentItem();
            if (!NativeWindow(gun) || !TryGetRevolverRailSlot(gun, out var railSlot) || slot != railSlot)
                return false;
            if (InspectionOnly(gun) || InspectionOnly(part) ||
                (!SaveManager.IsDecoding && part.parentInventory != null && gun.parentInventory == null))
                return false;
            return slot.childItem == null && !slot.IsInsertLocked() &&
                !Repair.LockedForDisassembly(gun) && !WeaponModdingUI.IsQuestLockedItem(gun) &&
                (!GeneralHelper.IsItemLocked(gun) || GunHelper.IsServiceGun(gun)) &&
                GeneralHelper.IsItemOwned(part) && !GeneralHelper.IsDisplayOnly(part) &&
                !GeneralHelper.IsItemLocked(part) && !ItemPinHelper.IsPinned(part) &&
                !Repair.LockedForDisassembly(part) && !WeaponModdingUI.IsQuestLockedItem(part) &&
                part.unitCount == 1;
        }
    }
}
