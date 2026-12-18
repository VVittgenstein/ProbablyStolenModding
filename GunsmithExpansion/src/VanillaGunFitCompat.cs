using System;
using System.Collections.Generic;
using HarmonyLib;
using Move = GunsmithExpansion.Mounting.Move;
using Window = GunsmithExpansion.WeaponModdingUI;

namespace GunsmithExpansion
{
    // VGE 0.7.3: KeepOldFit releases the saved footprint the first time
    // the original part enters any other inventory. Restoring its slot
    // afterwards cannot re-arm that callback.
    [HarmonyPatch(typeof(Window), "ChangeIndependent")]
    internal static class VanillaGunFitCompat
    {
        private const string Source = "vanilla_gun_expansion";

        private static bool Refit(string gun, string part)
        {
            return gun == "vge_breakbranch" && (part == "laser" || part == "laser2") ||
                   gun == "vge_boundary" && (part == "rds" || part == "rds_makeshift");
        }

        // Run after the adapter's removal check. Only the active VGE adapter
        // creates these window-local hosts and recognizes their live items.
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(Window __instance, GameItem ___gun, G009Data.HostDef ___host,
            bool ___independent, object node, object next, GameGridInventory main, ref string __result)
        {
            if (!___independent || node == null || next == null || ___gun == null ||
                ___host.SourceGroup != Source || ___host.ItemId != ___gun.identifier ||
                !G009UISystems.Active || !Window.IsModdable(___gun)) return true;
            var installed = ModReflect.Get(node, "Installed");
            if (installed == null) return true;
            var old = ModReflect.Get<GameItem>(installed, "Item");
            if (old?.onSlotAddItemFunc == null || !Refit(___gun.identifier, old.identifier)) return true;
            var placement = GunModPlacements.Find(___gun, old);
            if (placement == null || placement.source != Source || placement.blocked || placement.HasFootprint) return true;

            var item = ModReflect.Get<GameItem>(next, "Item");
            var slot = (GameSlotInventory)ModReflect.Call(__instance, "TargetSlot", node, next);
            if (slot == null || slot.IsInsertLocked() || slot.IsRemoveLocked() || slot.GetParentItem() != ___gun ||
                slot.childItem != old || old.parentInventory != slot || item == null || item == old ||
                item.parentInventory == null || ___gun.parentInventory == null)
                __result = Message("Conflict");
            else
                __result = Swap(___gun, slot, old, item, main);
            return false;
        }

        private static string Message(string name) => (string)ModReflect.CallStatic(typeof(Window), name);

        private static string Swap(GameItem gun, GameSlotInventory slot, GameItem original, GameItem candidate,
            GameGridInventory main)
        {
            if (main == null || !main.MayHaveValidInventorySlot(original)) return Message("NoSpace");
            var body = new Move(gun);
            var old = new Move(original);
            var incoming = new Move(candidate);
            var at = new GridShapeBuilder(incoming.Before).SetTransform(0, 0, false, slot.defaultOrientation).Build();

            // Preview the same item and slot modifiers as VGE GunModStats.FittedSize.
            // Both searches may reuse the candidate's old cells, but the returned
            // part must avoid every occupied cell of the new gun.
            var marker = new SlotMarker { item = candidate, inventory = slot, itemGridShape = at, numTransfer = 1 };
            var mods = candidate.GetParentShapeModifier(gun, marker, at, candidate.state);
            var trial = gun.ComputeModifiedShapeState(mods.Item1, mods.Item2, null, null, original).Item1;
            var ignored = new List<GameItem> { gun, candidate };
            var home = body.From;
            if (home is GameSlotInventory single)
                body.After = new GridShapeBuilder(trial).SetTransform(0, 0, false, single.defaultOrientation).Build();
            else
                body.After = G009UISystems.Locate(home, gun, trial, body.Before, ignored, null);
            if (body.After == null && home != main && GeneralHelper.IsItemEffectivelyOwned(gun) &&
                gun.MayRemove() && main.MayHaveValidInventorySlot(gun))
            {
                home = main;
                body.After = G009UISystems.Locate(main, gun, trial, null, ignored, null);
            }
            if (body.After == null) return Message("NoRoomForBuild");
            old.After = G009UISystems.Locate(main, original, old.Before, incoming.From == main ? incoming.Before : null,
                ignored, home == main ? new List<GridShape> { body.After } : null);
            if (old.After == null) return Message("NoSpace");

            bool committed = false;
            try
            {
                if (!incoming.Detach() || !old.Detach() || !incoming.Place(slot, at)) return Message("Conflict");
                GunHelper.UpdateCurrentGunStats(gun);
                gun.ValidateShapeState();
                if (home != body.From)
                {
                    if (!main.MayHaveValidInventorySlot(gun) || !body.Detach() || !body.Place(main, body.After))
                        return Message("NoRoomForBuild");
                }
                else gun.modifiedShape = new GridShapeBuilder(gun.modifiedShape).SetTransform(body.After).Build();
                gun.ValidateShapeState();

                // Recheck the real, post-callback shapes before the irreversible handoff.
                ignored.Clear();
                if (gun.parentInventory != home || slot.childItem != candidate || candidate.parentInventory != slot ||
                    !(home is GameSlotInventory) && !home.CheckShapePlacement(gun, gun.modifiedShape, ignored))
                    return Message("NoRoomForBuild");
                var returned = new GridShapeBuilder(original.modifiedShape).SetTransform(old.After).Build();
                if (!main.MayHaveValidInventorySlot(original) ||
                    !main.CheckShapePlacement(original, returned, ignored) || !old.Place(main, returned))
                    return Message("NoSpace");
                committed = true;
                return home == body.From ? null : Message("MovedNotice");
            }
            finally
            {
                if (!committed)
                {
                    if (candidate.parentInventory != incoming.From && !incoming.Detach())
                        throw new InvalidOperationException("VGE replacement detach");
                    if (gun.parentInventory != body.From && !body.Detach())
                        throw new InvalidOperationException("VGE host detach");
                    old.Restore();
                    incoming.Restore();
                    GunHelper.UpdateCurrentGunStats(gun);
                    gun.ValidateShapeState();
                    body.Restore();
                    gun.ValidateShapeState();
                }
                OverlayHandler.current?.UpdateInventoryStateUI();
            }
        }
    }
}
