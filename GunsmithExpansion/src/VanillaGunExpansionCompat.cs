using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace GunsmithExpansion
{
    // Vanilla Gun Expansion 0.7.3, Workshop 3834135415. The revolver window
    // belongs to VGE. Its two other parts use native panels on shared guns.
    internal static class VanillaGunExpansionCompat
    {
        private const string ModId = "vanilla_gun_expansion";
        private static bool Active => G009UISystems.Active && ModHelper.IsModRunning(ModId);

        private static string SharedPanel(string id)
        {
            switch (id)
            {
                case "printed_gun":
                case "handmade_pistol":
                case "heavy_handmade_pistol":
                case "glock_receiver": return "stock";
                case "shotgun": return "magazine";
                default: return null;
            }
        }

        // The extra GSE inventories are children of a grid, not panel intakes.
        private static GameSlotInventory Panel(GameItem gun, string role)
        {
            var row = gun?.contentWindow?.childElement as MachineryPanelRow;
            var panel = role == null ? null : row?.GetPanel("mech_gun_tag_" + role);
            if (panel == null || panel.isHidden || !(panel.content is GridPixelElement grid) ||
                grid.gridWidth != 1 || grid.gridHeight != 1) return null;
            var slot = (grid.GetElement(0, 0) as MachineryIntake)?.content as GameSlotInventory;
            return slot != null && !slot.isHidden && slot.GetParentItem() == gun ? slot : null;
        }

        // Only a structural lookup. The caller must still check ownership and
        // the slot's own acceptance rules. The native barrel holds the rib.
        internal static bool TryGetRevolverSlots(GameItem gun, out GameSlotInventory cylinder, out GameSlotInventory barrel)
        {
            cylinder = barrel = null;
            return Active && RevolverLayout(gun, out cylinder, out barrel);
        }

        private static bool RevolverLayout(GameItem gun, out GameSlotInventory cylinder, out GameSlotInventory barrel)
        {
            cylinder = barrel = null;
            if (gun?.identifier != "revolver" || !gun.IsGameItemType("FIREARM") || gun.IsTag("GUN_FRAME_TAG") ||
                !gun.IsGameItemType("MODDABLE") ||
                !(gun.contentWindow?.childElement is MachineryPanelRow row) || row.Panels.Count != 8) return false;
            int visible = 0;
            foreach (var panel in row.Panels)
                if (panel != null && !panel.isHidden) ++visible;
            if (visible != 2) return false;
            var magazine = Panel(gun, "magazine");
            var muzzle = Panel(gun, "barrel");
            if (magazine == null || muzzle == null || magazine == muzzle) return false;
            cylinder = magazine;
            barrel = muzzle;
            return true;
        }

        private static bool Matches(GameItem gun, GameSlotInventory slot, GameItem part)
        {
            if (gun == null || slot == null || part == null || !gun.IsGameItemType("FIREARM") ||
                gun.IsTag("GUN_FRAME_TAG") || !part.IsTag("MOD_ID_TAG") ||
                part.GetTagReadonly("MOD_ID_TAG").GetString() != ModId) return false;
            switch (part.identifier)
            {
                case "vge_heavy_cylinder":
                case "vge_brass_cylinder":
                    return RevolverLayout(gun, out var cylinder, out _) && part.IsTag("MOD_MAGAZINE_TAG") && slot == cylinder;
                case "vge_vent_rib":
                    return RevolverLayout(gun, out _, out var barrel) && part.IsTag("MOD_BARREL_TAG") && slot == barrel;
                case "vge_pistol_backplate":
                    return SharedPanel(gun.identifier) == "stock" && part.IsTag("MOD_STOCK_TAG") && slot == Panel(gun, "stock");
                case "vge_shotgun_tube":
                    return gun.identifier == "shotgun" && part.IsTag("MOD_MAGAZINE_TAG") && slot == Panel(gun, "magazine");
                default: return false;
            }
        }

        // Keep the real objects in their original inventories. They have no GSE
        // UID and must not be interpreted as failed GSE tree assignments.
        private static void KeepNativeParts(GameItem gun, List<GameItem> rejected)
        {
            for (int i = rejected.Count - 1; i >= 0; --i)
            {
                var part = rejected[i];
                if (part?.parentInventory is GameSlotInventory slot && slot.childItem == part && Matches(gun, slot, part))
                    rejected.RemoveAt(i);
            }
        }

        private static Dictionary<string, GameItem> Resolve(GameItem gun, bool audit, bool stamp, out List<GameItem> rejected)
        {
            var result = Mounting.Resolve(gun, audit, stamp, out rejected);
            if (rejected.Count != 0 && Active) KeepNativeParts(gun, rejected);
            return result;
        }

        private static Dictionary<string, GameItem> ResolveChange(GameItem gun, bool audit, bool stamp,
            out List<GameItem> rejected, string root)
        {
            // A full disassembly must still see every unsupported child and fail
            // intact. For a single GSE branch, keep VGE items outside its cascade.
            return root == null ? Mounting.Resolve(gun, audit, stamp, out rejected) :
                Resolve(gun, audit, stamp, out rejected);
        }

        private static List<GameSlotInventory> PlacementSlots(GameItem gun)
        {
            var slots = Mounting.Backing(gun);
            string role = SharedPanel(gun?.identifier);
            if (role != null && Active)
            {
                var dedicated = Panel(gun, role);
                if (dedicated != null) slots.Remove(dedicated);
            }
            return slots;
        }

        // Restrict the projection to migration, the GSE editor and a single
        // branch change. Keep save indices, shape calculation and quest audits
        // on the unmodified graph. PlacementSlots is for NEW placements only.
        [HarmonyPatch]
        private static class ResolveCalls
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.DeclaredMethod(typeof(SaveRecord), "MigrateTo089");
                yield return AccessTools.DeclaredMethod(typeof(WeaponModdingUI), "ReadSlots");
                yield return AccessTools.DeclaredMethod(typeof(Mounting), "Change");
            }

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
            {
                bool change = original.DeclaringType == typeof(Mounting);
                var resolve = AccessTools.DeclaredMethod(typeof(Mounting), nameof(Mounting.Resolve));
                var slots = AccessTools.DeclaredMethod(typeof(Mounting), nameof(Mounting.Backing));
                foreach (var ins in instructions)
                {
                    if (ins.Calls(resolve))
                    {
                        if (change) yield return new CodeInstruction(OpCodes.Ldarg_1).MoveLabelsFrom(ins).MoveBlocksFrom(ins);
                        ins.operand = change
                            ? AccessTools.DeclaredMethod(typeof(VanillaGunExpansionCompat), nameof(ResolveChange))
                            : AccessTools.DeclaredMethod(typeof(VanillaGunExpansionCompat), nameof(Resolve));
                    }
                    else if (change && ins.Calls(slots))
                        ins.operand = AccessTools.DeclaredMethod(typeof(VanillaGunExpansionCompat), nameof(PlacementSlots));
                    yield return ins;
                }
            }
        }

        private static bool MayInstall(GameItem gun, GameSlotInventory slot, GameItem part,
            Func<GameItem, GameInventory, bool> native)
        {
            return slot.childItem == null && native != null && Matches(gun, slot, part) && WeaponModdingUI.IsModdable(gun) &&
                !gun.contentWindow.isLocked && !slot.IsInsertLocked() && !Repair.LockedForDisassembly(gun) &&
                (!GeneralHelper.IsItemLocked(gun) || GunHelper.IsServiceGun(gun)) &&
                !GeneralHelper.IsDisplayOnly(gun) && !GeneralHelper.IsDisplayOnly(part) &&
                !GeneralHelper.IsItemLocked(part) && !ItemPinHelper.IsPinned(part) &&
                !Repair.LockedForDisassembly(part) && part.unitCount == 1 &&
                native.InvokeAllReduce(part, slot, InvokeFuncExtensions.BoolReduceOR);
        }

        // Save the native stock/magazine checks before SetUpSlots replaces them.
        // The item-side check, inventory locks and final placement checks still
        // run in GameSlotInventory. A flat window must never remove a GSE parent
        // without its children, or choose a tree position by physical index.
        [HarmonyPatch(typeof(Mounting), nameof(Mounting.SetUpSlots))]
        private static class SharedSlots
        {
            private static void Prefix(GameItem gun, G009Data.HostDef host,
                out Func<GameItem, GameInventory, bool> __state)
            {
                __state = host.IsVanillaHost && Active ? Panel(gun, SharedPanel(host.ItemId))?.mayInventoryAddItemFunc : null;
            }

            private static void Postfix(GameItem gun, G009Data.HostDef host,
                Func<GameItem, GameInventory, bool> __state)
            {
                if (!host.IsVanillaHost || !host.Moddable || !Active) return;
                var dedicated = Panel(gun, SharedPanel(host.ItemId));
                foreach (var slot in Mounting.Backing(gun))
                {
                    if (slot.isHidden || slot.GetParentItem() != gun) continue;
                    var add = slot.mayInventoryAddItemFunc;
                    var remove = slot.mayInventoryRemoveItemFunc;
                    slot.mayInventoryAddItemFunc = (part, inv) =>
                    {
                        if (Active)
                        {
                            if (slot == dedicated)
                                return inv == slot && MayInstall(gun, slot, part, __state);
                            if (gun.contentWindow?.IsVisible() == true) return false;
                        }
                        return add != null && add(part, inv);
                    };
                    slot.mayInventoryRemoveItemFunc = (part, inv) =>
                    {
                        if (gun.contentWindow?.IsVisible() == true && Active &&
                            (!Matches(gun, slot, part) || Repair.LockedForDisassembly(gun))) return false;
                        return remove == null || remove.InvokeAllReduce(part, inv, InvokeFuncExtensions.BoolReduceOR);
                    };
                }
            }
        }

        private static bool NativeWindow(GameItem gun)
        {
            if (gun?.contentWindow == null || gun.contentWindow.isLocked || string.IsNullOrEmpty(gun.identifier) || !Active ||
                (gun is GameItemElement element && element.IsDestroyed()) ||
                !gun.IsGameItemType("FIREARM") || gun.IsTag("GUN_FRAME_TAG") || GeneralHelper.IsDisplayOnly(gun) ||
                !(GeneralHelper.IsItemOwned(gun) || GunHelper.IsServiceGun(gun))) return false;
            if (gun.identifier == "revolver") return TryGetRevolverSlots(gun, out _, out _);
            // IsModdable also checks the company adapter's live panels and
            // registered placements. Only restore the original open action.
            switch (gun.identifier)
            {
                case "vge_lineguard": case "vge_watchtower": case "vge_breakbranch": case "vge_packhorse":
                case "vge_escort": case "vge_cordon": case "vge_hush": case "vge_boundary":
                    return gun.IsTag("MOD_ID_TAG") && gun.GetTagReadonly("MOD_ID_TAG").GetString() == ModId &&
                        GunModPlacements.IsListedOnly(gun.identifier) && gun.contentWindow.childElement is MachineryPanelRow &&
                        gun.IsGameItemType("MODDABLE") && WeaponModdingUI.IsModdable(gun);
            }
            return (SharedPanel(gun.identifier) != null || gun.identifier == "smg" ||
                G009Data.Vanilla1015IndependentHostsByItemId.ContainsKey(gun.identifier)) &&
                gun.contentWindow.childElement is MachineryPanelRow && WeaponModdingUI.IsModdable(gun);
        }

        // Relax only our two vetoes. Do not open a PixelWindow directly or
        // change any permission returned by the game or another mod.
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

            // __3 is the current item and __5 is the incoming canOpen flag.
            // Do not restore the old flat unload action on a hierarchical gun.
            private static void Prefix(GameItem __3, bool __5, out bool __state)
                => __state = __5 && NativeWindow(__3);

            private static void Postfix(ref bool __5, bool __state)
            {
                if (__state) __5 = true;
            }
        }

        [HarmonyPatch(typeof(WeaponModdingUI), nameof(WeaponModdingUI.Open))]
        private static class SwitchWindow
        {
            private static void Prefix(GameItem item)
            {
                if (NativeWindow(item) && WeaponModdingUI.CanOpen(item) && item.contentWindow.IsVisible())
                    item.CloseContentWindow(false);
            }
        }
    }
}
