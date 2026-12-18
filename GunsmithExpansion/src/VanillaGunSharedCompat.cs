using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using Part = GunsmithExpansion.G009Data.AccessoryDef;
using Slot = GunsmithExpansion.G009Data.SlotNodeDef;
using Window = GunsmithExpansion.WeaponModdingUI;

namespace GunsmithExpansion
{
    // VGE 0.7.3 GapAttachments. These are single native parts on otherwise
    // hierarchical GSE guns. No catalog entries, extra inventories or saved UIDs.
    internal static class VanillaGunSharedCompat
    {
        private const string ModId = "vanilla_gun_expansion";
        private const string Plate = "vge_pistol_backplate", Drum = "vge_shotgun_tube";
        private const string Stock = "vge:stock", Magazine = "vge:magazine";
        private static readonly ConditionalWeakTable<Window, View> views = new ConditionalWeakTable<Window, View>();
        private static bool Active => G009UISystems.Active && ModHelper.IsModRunning(ModId);

        // Without the companion's reservation and migration filters the special
        // slot must not exist in the editor. Bind only to this mod's own helpers.
        private sealed class Native
        {
            internal readonly Func<string, string> Role;
            internal readonly Func<GameItem, string, GameSlotInventory> Panel;
            internal readonly Func<GameItem, GameSlotInventory, GameItem, bool> Matches;

            internal Native(Type type)
            {
                Role = ModReflect.StaticMethod<Func<string, string>>(type, "SharedPanel");
                Panel = ModReflect.StaticMethod<Func<GameItem, string, GameSlotInventory>>(type, "Panel");
                Matches = ModReflect.StaticMethod<Func<GameItem, GameSlotInventory, GameItem, bool>>(type, "Matches");
            }
        }

        private static readonly Lazy<Native> native = new Lazy<Native>(() =>
        {
            var type = ModReflect.FindType("GunsmithExpansion.VanillaGunExpansionCompat");
            return type == null ? null : new Native(type);
        });

        private static bool Registered(string id)
        {
            var factory = DirectoryMaster.GetFactory<GameItem>(id);
            return factory != null && factory.GetInvocationList().Length == 1 &&
                ModLoader.ModIdOfAssembly(factory.Method.DeclaringType?.Assembly) == ModId;
        }

        private static bool Fits(GameItem gun, GameSlotInventory slot, GameItem part)
        {
            return part != null && !(part is GameItemElement element && element.IsDestroyed()) &&
                part.unitCount == 1 && Mounting.GetSlotUid(part) == null &&
                native.Value.Matches(gun, slot, part);
        }

        private sealed class View
        {
            internal readonly GameItem Gun, Installed;
            internal readonly GameInventory Home;
            internal readonly GameSlotInventory Physical;
            internal readonly Slot Slot;
            internal readonly Part Part;
            internal readonly object Node;
            internal readonly Dictionary<object, Mounting.Move> Offered = new Dictionary<object, Mounting.Move>();

            internal View(GameItem gun, GameSlotInventory slot, string role)
            {
                Gun = gun;
                Home = gun.parentInventory;
                Physical = slot;
                Installed = slot.childItem;
                bool stock = role == "stock";
                string id = stock ? Plate : Drum;
                var empty = Array.Empty<double>();
                Slot = new Slot(stock ? Stock : Magazine, role, stock ? "枪托" : "弹匣",
                    stock ? "rear_stock_grip" : "mag_feed", stock ? "vital" : "gear",
                    null, null, null, null, false, false, new[] { id }, Array.Empty<string>(),
                    empty, empty, empty, empty, empty);
                // Every row has a real item. Scores reads its actual percentage
                // and base tags, with no adjustment for missing tags.
                Part = new Part(id, id, null, null, null, null, role, role, true, false, false, false,
                    Array.Empty<string>(), 0, 0, 0, new int[6], new int[6], id, null, null,
                    0, 0, 0, 0, Array.Empty<string>(), 0, 0);
                Node = ModReflect.New("GunsmithExpansion.WeaponModdingUI+Node");
            }

            internal void Append(IList nodes, IList loadout)
            {
                var tray = Array.Find(G009Data.ModdingUiFixedTrays, t => t.Id == Slot.TrayGroupId);
                ModReflect.Set(Node, "Slot", Slot);
                ModReflect.Set(Node, "Tray", tray);
                ModReflect.Set(Node, "Group", Slot.FilterGroup);
                ModReflect.Set(Node, "Order", nodes.Count);
                ModReflect.Set(Node, "Depth", 1);
                if (Installed != null)
                {
                    var piece = ModReflect.New("GunsmithExpansion.WeaponModdingUI+Piece");
                    ModReflect.Set(piece, "Uid", Slot.SlotUid);
                    ModReflect.Set(piece, "Item", Installed);
                    ModReflect.Set(piece, "Def", Part);
                    ModReflect.Set(Node, "Installed", piece);
                    loadout.Add(piece);
                }
                nodes.Add(Node);
            }
        }

        private static View Describe(GameItem gun)
        {
            if (gun?.contentWindow == null || gun.contentWindow.isLocked || !Window.IsModdable(gun) ||
                !gun.IsGameItemType("MODDABLE") || !gun.IsTag("ADV_GUN_TAG")) return null;
            string role = native.Value?.Role(gun.identifier);
            if (role == null) return null;
            var slot = native.Value.Panel(gun, role);
            if (slot?.mayInventoryAddItemFunc == null || slot.maxSlotAddItemFunc == null ||
                slot.IsInsertLocked() || slot.IsRemoveLocked()) return null;
            // A legacy GSE item can still own this physical slot. Only a normal
            // removal through its existing GSE branch can free it.
            if (slot.childItem != null && (slot.childItem.parentInventory != slot ||
                !Fits(gun, slot, slot.childItem))) return null;
            return new View(gun, slot, role);
        }

        [HarmonyPatch(typeof(Window), "ReadSlots")]
        private static class AppendSlot
        {
            private static void Postfix(Window __instance, GameItem ___gun, bool ___independent,
                IList ___nodes, IList ___loadout)
            {
                views.Remove(__instance);
                if (___independent || !Active) return;
                var view = Describe(___gun);
                if (view == null || !Registered(view.Part.ItemId)) return;
                view.Append(___nodes, ___loadout);
                views.Add(__instance, view);
            }
        }

        private static bool Current(Window window, out View view)
        {
            view = null;
            return window != null && views.TryGetValue(window, out view) && Active;
        }

        // Keep the actual installed piece in the window for identity checks,
        // statistics and removal. Fittings only accepts GSE tree codes.
        [HarmonyPatch(typeof(Window), "Codes")]
        private static class Tree
        {
            private static void Postfix(Window ___live, Dictionary<string, string> __result)
            {
                if (Current(___live, out var view)) __result.Remove(view.Slot.SlotUid);
            }
        }

        [HarmonyPatch(typeof(Window), "TryPart")]
        private static class PartLookup
        {
            private static void Postfix(Window ___live, string key, ref Part def, ref bool __result)
            {
                if (__result || (key != Plate && key != Drum) || !Current(___live, out var view) ||
                    key != view.Part.ItemId) return;
                def = view.Part;
                __result = true;
            }
        }

        [HarmonyPatch(typeof(Window), "PartName")]
        private static class PartName
        {
            private static bool Prefix(Window ___live, Part part, GameItem item, ref string __result)
            {
                if (item == null || !Current(___live, out var view) || part.ItemId != view.Part.ItemId) return true;
                __result = item.GetDisplayName(true);
                return false;
            }
        }

        [HarmonyPatch(typeof(Window), nameof(Window.InventorySprite))]
        private static class Icon
        {
            private static bool Prefix(Window ___live, Part part, ref Sprite __result)
            {
                if (!Current(___live, out var view) || part.ItemId != view.Part.ItemId) return true;
                __result = CustomUIManager.Instance.GetModSprite(ModId, part.ItemId, true);
                return false;
            }
        }

        [HarmonyPatch(typeof(Window), "Compatible")]
        private static class Compatible
        {
            private static void Postfix(Window __instance, object node, Part part, ref bool __result)
            {
                if (Current(__instance, out var view) && view.Node == node)
                    __result = part.ItemId == view.Part.ItemId && view.Physical.childItem == null;
            }
        }

        private static bool Unlocked(GameItem item)
        {
            return item != null && item.unitCount == 1 &&
                !GeneralHelper.IsDisplayOnly(item) && !GeneralHelper.IsItemLocked(item) &&
                !item.IsTag("ITEM_BEHIND_LOCK_TAG") && !Repair.LockedForDisassembly(item) &&
                !ItemPinHelper.IsPinned(item) && GeneralHelper.IsItemOwned(item);
        }

        private static bool Movable(GameItem item)
        {
            return item?.parentInventory != null && Unlocked(item) && !item.IsInsideContainerPlacedForSelling() &&
                item.MayRemove() && item.MaxNumRemove() == 1;
        }

        private static bool Editable(GameItem gun, GameSlotInventory slot)
        {
            return gun?.parentInventory != null && gun.contentWindow != null && !gun.contentWindow.isLocked &&
                !gun.contentWindow.IsVisible() && !Repair.LockedForDisassembly(gun) && !RepairOrders.IsRepairOnly(gun) &&
                GunModHelper.MayModGun(gun) && GeneralHelper.MayPlayerInsertInto(slot) &&
                !GeneralHelper.IsDisplayOnly(gun) && (!GeneralHelper.IsItemLocked(gun) || GunHelper.IsServiceGun(gun)) &&
                slot != null && slot.GetParentItem() == gun && !slot.IsInsertLocked() && !slot.IsRemoveLocked();
        }

        [HarmonyPatch(typeof(Window), "Choices")]
        private static class Candidates
        {
            private static void Postfix(Window __instance, object node, object __result)
            {
                if (!Current(__instance, out var view) || node != view.Node) return;
                var choices = (IList)__result;
                var slot = view.Physical;
                view.Offered.Clear();
                bool blocked = slot.childItem != view.Installed || !Editable(view.Gun, slot);
                for (int i = choices.Count - 1; i >= 0; --i)
                {
                    var choice = choices[i];
                    if (ModReflect.Get<bool>(choice, "Installed")) continue;
                    var piece = ModReflect.Get(choice, "Part");
                    if (piece == null)
                    {
                        if (blocked || !Movable(view.Installed)) ModReflect.Set(choice, "Conflict", true);
                        continue;
                    }
                    var item = ModReflect.Get<GameItem>(piece, "Item");
                    if (!Fits(view.Gun, slot, item) || !Movable(item))
                    {
                        choices.RemoveAt(i);
                        continue;
                    }
                    if (blocked || !slot.MayHaveValidInventorySlot(item))
                        ModReflect.Set(choice, "Conflict", true);
                    else view.Offered.Add(piece, new Mounting.Move(item));
                }
            }
        }

        private static bool SameLoadout(IList before, IList after)
        {
            if (before.Count != after.Count) return false;
            for (int i = 0; i < before.Count; ++i)
                if (ModReflect.Get<string>(before[i], "Uid") != ModReflect.Get<string>(after[i], "Uid") ||
                    ModReflect.Get<GameItem>(before[i], "Item") != ModReflect.Get<GameItem>(after[i], "Item"))
                    return false;
            return true;
        }

        [HarmonyPatch(typeof(Window), "Commit")]
        private static class Edit
        {
            private static bool Prefix(Window __instance, object node, object next, GameItem ___gun,
                IList ___loadout, List<GameItem> ___available, ref string __result)
            {
                if (!Current(__instance, out var view) || view.Node != node) return true;
                __result = (string)ModReflect.CallStatic(typeof(Window), "Conflict");
                if (view.Gun != ___gun || view.Home != ___gun.parentInventory || !Window.CanOpen(___gun)) return false;
                var before = new ArrayList(___loadout);
                ModReflect.Call(__instance, "ReadSlots");
                if (!Current(__instance, out var fresh) || fresh.Physical != view.Physical ||
                    fresh.Installed != view.Installed || !SameLoadout(before, ___loadout)) return false;
                var reason = (string)ModReflect.Call(__instance, "LockReason");
                if (reason != null) { __result = reason; return false; }

                GameItem incoming = null;
                if (next != null)
                {
                    if (!view.Offered.TryGetValue(next, out var source) ||
                        ModReflect.Get<string>(next, "Uid") != view.Slot.SlotUid) return false;
                    incoming = ModReflect.Get<GameItem>(next, "Item");
                    ModReflect.Call(__instance, "Inventory");
                    if (incoming == null || incoming != source.Item || incoming.parentInventory != source.From ||
                        !___available.Contains(incoming) || incoming.modifiedShape.minX != source.Before.minX ||
                        incoming.modifiedShape.minY != source.Before.minY ||
                        incoming.modifiedShape.orientation != source.Before.orientation ||
                        incoming.modifiedShape.flipped != source.Before.flipped)
                        return false;
                }
                __result = Transfer(___gun, fresh.Physical, fresh.Installed, incoming, EmporiumEntry.Instance.invElement);
                return false;
            }
        }

        // TryInventorySlot checks both acceptance delegates, parent growth,
        // state and quantity. No recursive search into a different container.
        private static SlotMarker ExactMarker(GameInventory target, GameItem item, GridShape at)
        {
            if (at == null || target.IsInsertLocked() || !GeneralHelper.MayPlayerInsertInto(target)) return null;
            var marker = target.TryInventorySlot(item, 1, at, item.modifiedState);
            return marker != null && marker.inventory == target && marker.item == item && marker.targetItem == null &&
                marker.itemGridShape != null && marker.numTransfer == 1 ? marker : null;
        }

        // Each panel has just one legal part type. An occupied panel offers
        // removal only. Never evict another object to install a new one.
        private static string Transfer(GameItem gun, GameSlotInventory slot, GameItem installed,
            GameItem incoming, GameGridInventory main)
        {
            var item = incoming ?? installed;
            bool add = incoming != null;
            if (add == (installed != null) || !Editable(gun, slot) || slot.childItem != installed ||
                !Fits(gun, slot, item) || !Movable(item) ||
                (add ? item.parentInventory.GetParentItem() == gun : item.parentInventory != slot))
                return Fittings.Conflict;

            GameInventory target = add ? (GameInventory)slot : main;
            if (target == null || target.IsInsertLocked() || !GeneralHelper.MayPlayerInsertInto(target) ||
                !target.MayHaveValidInventorySlot(item)) return Fittings.Conflict;
            var at = add ? item.modifiedShape : Mounting.Locate(main, item, null, new List<GameItem>(), null);
            if (ExactMarker(target, item, at) == null)
                return (string)ModReflect.CallStatic(typeof(Window), add ? "NoRoomForBuild" : "NoSpace");

            var body = new Mounting.Move(gun);
            var move = new Mounting.Move(item);
            // SetUpSlots can stamp an unrelated legacy part on any add callback,
            // including a rollback. Keep the existing tree's original UIDs.
            var unstamped = new List<GameItem>();
            foreach (var other in Mounting.Backing(gun))
                if (other != slot && other.childItem != null && Mounting.GetSlotUid(other.childItem) == null)
                    unstamped.Add(other.childItem);
            bool complete = false;
            try
            {
                // SlotMarker.TryAcceptOnce ignores a failed source Expel. Check
                // it separately before handing the exact marker to the game.
                if (!move.Detach() || item.parentInventory != null || slot.childItem != null ||
                    gun.parentInventory != body.From || !Editable(gun, slot) || !Unlocked(item) ||
                    !Fits(gun, slot, item)) return Fittings.Conflict;
                var marker = ExactMarker(target, item, at);
                if (marker == null || marker.TryAcceptOnce(1) != 1 || item.parentInventory != target ||
                    slot.childItem != incoming || item.unitCount != 1) return Fittings.Conflict;
                Mounting.Refresh(gun);
                if (gun.parentInventory != body.From || Mounting.GetSlotUid(item) != null ||
                    !(body.From is GameSlotInventory single ? single.childItem == gun :
                        body.From.CheckShapePlacement(gun, gun.modifiedShape, new List<GameItem> { gun })) ||
                    !add && !main.CheckShapePlacement(item, item.modifiedShape, new List<GameItem> { item }))
                    return (string)ModReflect.CallStatic(typeof(Window), "NoRoomForBuild");
                complete = true;
                return null;
            }
            finally
            {
                if (!complete)
                {
                    move.Restore();
                    Mounting.Refresh(gun);
                    body.Restore();
                }
                foreach (var part in unstamped)
                    if (Mounting.GetSlotUid(part) != null) Mounting.ClearSlotUid(part);
                gun.parentInventory?.Validate();
                gun.Validate();
                OverlayHandler.current?.UpdateInventoryStateUI();
            }
        }
    }
}
