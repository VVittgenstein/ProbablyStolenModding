using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace GunsmithExpansion
{
    // The first decode pass has already restored each item's identity and tags.
    // The second numbers the parent's storage nodes breadth first, then calls
    // UncheckedAccept for each saved edge. Missing nodes lose the entire subtree.
    [HarmonyPatch(typeof(SaveManager), "DecodeNodesInternal")]
    internal static class VanillaSaveCompatibility
    {
        // Track only slots created here. On a native gun the eight existing slots
        // stay usable even if we had to restore additional slots for a saved part.
        private static readonly ConditionalWeakTable<GameItem, List<GameSlotInventory>> restoredSlots =
            new ConditionalWeakTable<GameItem, List<GameSlotInventory>>();

        internal static void LockSlot(GameItem gun, GameSlotInventory slot)
        {
            slot.LockInv();
            restoredSlots.GetOrCreateValue(gun).Add(slot);
        }

        private static bool HasLockedParts(GameItem item)
        {
            if (item == null || !restoredSlots.TryGetValue(item, out var slots)
                || !GunsmithMod.VanillaReplaceOnlyMode || item.contentWindow == null || !item.IsTag("ADV_GUN_TAG"))
                return false;
            foreach (var slot in slots)
                if (slot.childItem != null && slot.IsRemoveLocked() && ReferenceEquals(slot.GetParentItem(), item))
                    return true;
            return false;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            if (!GunsmithMod.VanillaReplaceOnlyMode) return instructions;
            var code = new List<CodeInstruction>(instructions);
            var link = AccessTools.Field(typeof(SaveItemNode), nameof(SaveItemNode.tempLink));
            int index = code.FindIndex(i => i.LoadsField(link));
            if (index < 0 || index != code.FindLastIndex(i => i.LoadsField(link)))
            {
                GunsmithMod.Warn("Cannot identify the saved parent in DecodeNodesInternal. Expansion storage may be lost.");
                return code;
            }
            // Replace only the read of tempLink. Keep the original decoder's
            // objects, node numbers, ownership, and attachment order.
            code.Insert(index, new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(code[index]).MoveBlocksFrom(code[index]));
            code[index + 1] = CodeInstruction.Call(typeof(VanillaSaveCompatibility), nameof(Parent));
            return code;
        }

        private static GameItem Parent(SaveItemNode node, List<SaveItemNode> savedItems)
        {
            GameItem item = node.tempLink;
            if (!SaveManager.IsDecoding || item == null || string.IsNullOrEmpty(node.identifier) || item.identifier != node.identifier ||
                node.childItems == null || node.childItems.Count == 0) return item;
            try
            {
                string id = node.identifier;
                bool expansion = id.StartsWith("gse_", StringComparison.Ordinal);
                if (expansion)
                {
                    if (item.contentWindow != null || item.examineWindow != null || DirectoryMaster.Has<GameItem>(id)) return item;
                    PixelWindow window = Storage(id, out bool gun);
                    if (window == null)
                    {
                        GunsmithMod.Warn("Unknown saved storage for " + id + " uid=" + node.uniqueId);
                        return item;
                    }
                    foreach (var inventory in GraphUtils.FindChildrenType<GameInventory>(window))
                    {
                        if (gun && inventory is GameSlotInventory slot) LockSlot(item, slot);
                        else inventory.LockInv();
                    }
                    item.SetContentWindow(window.Lock());
                }

                if (!node.childItemInventoryNode.Exists(VanillaSavedMounts.IsExtra) ||
                    !G009Data.HostsByItemId.TryGetValue(id, out var host) || !host.Moddable) return item;
                if (expansion || (host.IsVanillaHost && HasSavedMount(node, savedItems)))
                    VanillaSavedMounts.Restore(item);
                else
                    GunsmithMod.Warn("Unverified extra attachment slots for " + id + " uid=" + node.uniqueId);
            }
            catch (Exception e)
            {
                // An incompatible window must not abort the rest of the inventory.
                GunsmithMod.Warn("Could not restore storage for " + node.identifier + " uid=" + node.uniqueId + ": " + e);
            }
            return item;
        }

        private static bool HasSavedMount(SaveItemNode gun, List<SaveItemNode> savedItems)
        {
            for (int i = 0; i < gun.childItems.Count; ++i)
            {
                if (!VanillaSavedMounts.IsExtra(gun.childItemInventoryNode[i])) continue;
                long id = gun.childItems[i];
                var part = id >= 0 && id < savedItems.Count && savedItems[(int)id].uuid == id
                    ? savedItems[(int)id] : savedItems.Find(n => n.uuid == id);
                if (part != null && part.itemState.IsTag(Mounting.SlotUidTag)) return true;
            }
            return false;
        }

        // Recreate only the storage used by the original factories. No item
        // registration, callbacks, unlocks, machine logic or migration steps.
        private static PixelWindow Storage(string id, out bool gun)
        {
            gun = false;
            switch (id)
            {
                case Cabinets.SmallId:
                case Cabinets.LargeId:
                    bool small = id == Cabinets.SmallId;
                    var panels = new MachineryPanel[Cabinets.SlotCount];
                    for (int i = 0; i < panels.Length; ++i)
                    {
                        var slot = new GameSlotInventory(small ? 3 : 5, 2, false, false);
                        slot.identifier = "gse_cabinet_slot_" + i;
                        panels[i] = MachineHelper.Panel("", slot, "slot" + i, true);
                    }
                    return MachineHelper.CreateMachineryWindow(true, panels);
                case ChipBox.Id: return DirectoryUtils.CreateInventoryWindow(5, 5, true).Item1;
                case LincolnItems.AmmoBoxId: return DirectoryUtils.CreateInventoryWindow(6, 6, true).Item1;
                case LincolnItems.DeliveryCaseId: return DirectoryUtils.CreateInventoryWindow(19, 14, true).Item1;
                case DeliveryBoxes.ParcelId: return DirectoryUtils.CreateInventoryWindow(6, 4, true).Item1;
                case DeliveryBoxes.CartonId:
                    return DirectoryUtils.CreateInventoryWindow(DeliveryBoxes.CartonWidth, DeliveryBoxes.CartonHeight, true).Item1;
                case "gse_reloader": return MachinePrinter.CreateMachineInventoryWindow(8, 8, true, true, 5).Item1;
                case "gse_w020":
                case "gse_w057":
                case "gse_w045":
                case "gse_w122":
                    break;
                default:
                    if (!G009Data.HostsByItemId.TryGetValue(id, out var h) || !h.IsFirearm || h.IsAddOn2077)
                        return null;
                    break;
            }
            gun = true;
            return GunModHelper.CreateGunModWindow(true, true, 5).Item1;
        }

        // Both native tool paths destroy the gun even when TryUnloadAll leaves parts
        // inside. Reject targeting and guard direct execution before any transfers.
        [HarmonyPatch(typeof(ToolDirectory), nameof(ToolDirectory.IsScrewdriverJob))]
        private static class Screwdriver
        {
            private static bool Prefix(GameItem target) => !HasLockedParts(target);
        }

        [HarmonyPatch(typeof(PrecisionToolHelper), nameof(PrecisionToolHelper.CanDisassemble))]
        private static class PrecisionTool
        {
            private static bool Prefix(GameItem gun) => !HasLockedParts(gun);
        }

        [HarmonyPatch(typeof(GunHelper), nameof(GunHelper.DisassembleWeapon))]
        private static class Disassemble
        {
            private static bool Prefix(GameItem targetItem) => !HasLockedParts(targetItem);
        }

        [HarmonyPatch(typeof(GunHelper), nameof(GunHelper.DisassembleWeaponLossless))]
        private static class Lossless
        {
            private static bool Prefix(GameItem targetItem) => !HasLockedParts(targetItem);
        }
    }

    // Mounting.SetUpSlots stores 10..17 in the eight native grids and 18..57
    // after the last native slot. Only affected decoded guns need this suffix.
    [HarmonyPatch(typeof(GridPixelElement), "get_children")]
    internal static class VanillaSavedMounts
    {
        private const int First = 18, Count = 40;
        private static ConditionalWeakTable<GridPixelElement, GameSlotInventory[]> saved;

        internal static bool IsExtra(int index) => index >= First && index < First + Count;

        internal static void Restore(GameItem gun)
        {
            var row = gun.contentWindow?.childElement as MachineryPanelRow;
            var grid = row?.GetPanel("mech_gun_tag_special3")?.content as GridPixelElement;
            if (grid == null || grid.children.Count != 1 || Mounting.Backing(gun).Count != 8)
            {
                GunsmithMod.Warn("Unrecognized saved gun layout for " + gun.identifier + " uid=" + gun.uniqueId);
                return;
            }
            var extra = new GameSlotInventory[Count];
            for (int i = 0; i < extra.Length; ++i)
            {
                var slot = new GameSlotInventory();
                if (!slot.AddParent(grid)) throw new InvalidOperationException("Cannot attach saved slot.");
                slot.handler.SetParent(grid.handler);
                VanillaSaveCompatibility.LockSlot(gun, slot);
                slot.Hide();
                extra[i] = slot;
            }
            if (saved == null) saved = new ConditionalWeakTable<GridPixelElement, GameSlotInventory[]>();
            saved.Add(grid, extra);
        }

        private static void Postfix(GridPixelElement __instance, List<GraphNodeStorage> __result)
        {
            if (saved != null && saved.TryGetValue(__instance, out var extra)) __result.AddRange(extra);
        }
    }
}
