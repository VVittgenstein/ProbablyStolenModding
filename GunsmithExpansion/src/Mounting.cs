using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Host = GunsmithExpansion.G009Data.HostDef;
using Node = GunsmithExpansion.G009Data.SlotNodeDef;

namespace GunsmithExpansion
{
    internal static partial class Mounting
    {
        internal const string SlotUidTag = Fittings.SlotUidTag;
        private static readonly ConditionalWeakTable<GridPixelElement, GameSlotInventory[]> extensions =
            new ConditionalWeakTable<GridPixelElement, GameSlotInventory[]>();
        private static readonly string[] legacy = { "stock", "rail", "magazine", "under", "barrel", "special", "special", "special" };

        // The eight panel grids are nodes 2..9 in the native breadth-first save graph.
        // Only the final grid gains children, after its own slot (17).
        internal static void SetUpSlots(GameItem gun, Host host)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode || gun.contentWindow == null) return;
            var row = gun.contentWindow.childElement as MachineryPanelRow;
            var grid = row?.GetPanel("mech_gun_tag_special3")?.content as GridPixelElement;
            if (host.IsEcosystem && host.Moddable && grid != null && !extensions.TryGetValue(grid, out _))
            {
                var extra = new GameSlotInventory[20];
                for (int i = 0; i < extra.Length; ++i)
                {
                    var slot = new GameSlotInventory();
                    if (!slot.AddParent(grid)) throw new InvalidOperationException("Cannot attach backing slot.");
                    slot.handler.SetParent(grid.handler);
                    slot.Hide();
                    extra[i] = slot;
                }
                extensions.Add(grid, extra);
            }
            foreach (var slot in Backing(gun))
            {
                GunModHelper.EnableSpecialSlot(slot);
                slot.maxSlotAddItemFunc = (part, inventory, marker) => 1;
                slot.mayInventoryAddItemFunc = (part, inventory) => CanEnterSlot(gun, part, inventory);
                var added = slot.onSlotAddItemEndFunc;
                var removed = slot.onSlotRemoveItemEndFunc;
                slot.onSlotAddItemEndFunc = (part, inventory, marker) =>
                {
                    if (SaveManager.IsDecoding) return;
                    if (GetSlotUid(part) == null) GetMountedItems(gun);
                    added?.Invoke(part, inventory, marker);
                    RefreshBody(gun);
                };
                slot.onSlotRemoveItemEndFunc = (part, inventory, marker) =>
                {
                    if (SaveManager.IsDecoding) return;
                    ClearSlotUid(part);
                    removed?.Invoke(part, inventory, marker);
                    RefreshBody(gun);
                };
            }
        }

        internal static void AppendSlots(GridPixelElement grid, List<GraphNodeStorage> nodes)
        {
            if (extensions.TryGetValue(grid, out var extra)) nodes.AddRange(extra);
        }

        internal static List<GameSlotInventory> Backing(GameItem gun)
        {
            return GraphUtils.FindChildrenType<GameSlotInventory>(gun);
        }

        // Read the persistent tag directly. During a move the derived tag set
        // can still reflect the previous parent until the next validation.
        internal static string GetSlotUid(GameItem mod)
        {
            if (mod == null || !mod.state.IsTag(SlotUidTag)) return null;
            string value = mod.state.GetTag(SlotUidTag).GetString();
            return string.IsNullOrEmpty(value) ? null : value;
        }

        internal static void SetSlotUid(GameItem mod, string slotUid)
        {
            if (mod == null || GetSlotUid(mod) == slotUid) return;
            if (string.IsNullOrEmpty(slotUid)) { ClearSlotUid(mod); return; }
            mod.ModifyTag(SlotUidTag, t => t.Enable().SetString(slotUid), true);
            mod.SyncModifiedState();
        }

        internal static void ClearSlotUid(GameItem mod)
        {
            if (mod == null || !mod.state.IsTag(SlotUidTag)) return;
            mod.DisableTag(SlotUidTag, true);
            mod.SyncModifiedState();
        }

        internal static bool TryGetPartCode(GameItem mod, out string code)
        {
            code = null;
            if (mod?.identifier == ReedSuppressor.Id) code = "VAN_silencer_makeshift";
            else if (G009Data.TryGetAccessory(mod?.identifier, out var part)) code = part.Code;
            return code != null;
        }

        internal static List<Node> GetActiveSlotNodes(Host host, IDictionary<string, string> mountedCodes)
            => Fittings.GetActiveSlotNodes(host, mountedCodes);

        internal static List<Node> GetActiveSlotNodes(GameItem gun)
            => G009Data.TryGetHost(gun?.identifier, out var h) ? GetActiveSlotNodes(h, GetMountedCodes(gun)) : new List<Node>();

        internal static bool CanInstallCode(Host host, IDictionary<string, string> mountedCodes, string slotUid,
            string candidateCode, out string failReason)
            => Fittings.CanInstallCode(host, mountedCodes, slotUid, candidateCode, out failReason);

        // Resolve a physical graph in parent-first passes. Explicit valid UIDs win
        // over inferred legacy positions. Rejected items stay in their slots until
        // the migration has reserved space or recorded the refund.
        internal static Dictionary<string, GameItem> Resolve(GameItem gun, bool audit, bool stamp, out List<GameItem> rejected)
        {
            var result = new Dictionary<string, GameItem>(StringComparer.Ordinal);
            var codes = new Dictionary<string, string>(StringComparer.Ordinal);
            rejected = new List<GameItem>();
            if (!G009Data.TryGetHost(gun?.identifier, out var h)) return result;
            var slots = Backing(gun);
            foreach (var slot in slots)
                if (slot.childItem != null) rejected.Add(slot.childItem);
            if (!h.Moddable) return result;
            int count;
            do
            {
                count = rejected.Count;
                var active = GetActiveSlotNodes(h, codes);
                for (int pass = 0; pass < 3; ++pass)
                {
                    for (int i = 0; i < rejected.Count; ++i)
                    {
                        GameItem part = rejected[i];
                        if (!TryGetPartCode(part, out string code)) continue;
                        string tag = GetSlotUid(part);
                        if ((pass == 0) != (tag != null)) continue;
                        if (pass == 0 && codes.ContainsKey(tag)) continue;
                        int position = slots.IndexOf(part.parentInventory as GameSlotInventory);
                        foreach (Node node in active)
                        {
                            string uid = node.SlotUid;
                            if (codes.ContainsKey(uid) || tag != null && tag != uid) continue;
                            if (pass == 1 && !MatchesLegacy(h, node, code, position)) continue;
                            if (!Fittings.FitsNode(h, node, G009Data.AccessoriesByCode[code])) continue;
                            if (audit && !CanInstallCode(h, codes, uid, code, out _)) continue;
                            codes.Add(uid, code);
                            result.Add(uid, part);
                            if (stamp && tag != uid) SetSlotUid(part, uid);
                            rejected.RemoveAt(i--);
                            break;
                        }
                    }
                }
            } while (rejected.Count > 0 && rejected.Count < count);
            return result;
        }

        private static bool MatchesLegacy(Host host, Node node, string code, int index)
        {
            if (index < 0 || index >= legacy.Length) return false;
            if (!host.IsEcosystem) return node.SlotUid == "game:" + legacy[index];
            if (index >= 5) return node.SlotUid == "internal:special_" + (index - 4);
            string role = G009Data.AccessoriesByCode[code].VanillaSlot;
            return node.ParentUid == null && (role == "barrel_suppressor" ? "barrel" : role) == legacy[index];
        }

        // A read may stamp a missing legacy UID. For display-only queries use
        // Resolve(gun, false, false, out rejected) to leave both item and tags intact.
        internal static Dictionary<string, GameItem> GetMountedItems(GameItem gun)
            => Resolve(gun, false, !SaveManager.IsDecoding && !GunsmithMod.VanillaReplaceOnlyMode, out _);

        private static Dictionary<string, string> Codes(IDictionary<string, GameItem> mounted)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in mounted)
                if (TryGetPartCode(pair.Value, out string code)) result[pair.Key] = code;
            return result;
        }

        internal static Dictionary<string, string> GetMountedCodes(GameItem gun) => Codes(GetMountedItems(gun));

        // Child-first removal order. A null root selects the entire loadout.
        internal static List<string> GetCascadeSlotUids(IDictionary<string, GameItem> mounted, string rootSlotUid)
        {
            var list = new List<string>();
            foreach (string uid in mounted.Keys)
                if (rootSlotUid == null || Fittings.Below(uid, rootSlotUid)) list.Add(uid);
            list.Sort((a, b) => b.Length != a.Length ? b.Length.CompareTo(a.Length) : string.CompareOrdinal(a, b));
            return list;
        }

        private static bool Editable(GameItem gun)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode || gun?.parentInventory == null || Repair.LockedForDisassembly(gun)
                || !G009Data.TryGetHost(gun.identifier, out var h) || !h.Moddable || RepairOrders.IsRepairOnly(gun))
                return false;
            if (!GunHelper.IsServiceGun(gun) && (!GeneralHelper.IsItemEffectivelyOwned(gun) || GeneralHelper.IsItemLocked(gun))) return false;
            foreach (var state in Faults.Get(gun).Values)
                if (state != FaultState.Fixed) return false;
            return true;
        }

        internal static bool CanInstall(GameItem gun, string slotUid, GameItem candidateMod, out string failReason)
        {
            failReason = Fittings.Conflict;
            if (!Editable(gun) || !TryGetPartCode(candidateMod, out string code) ||
                Repair.LockedForDisassembly(candidateMod) || !GeneralHelper.IsItemEffectivelyOwned(candidateMod) || ItemPinHelper.IsPinned(candidateMod) ||
                GeneralHelper.IsItemLocked(candidateMod) || candidateMod.unitCount != 1 ||
                candidateMod.parentInventory == null || candidateMod.parentInventory.IsRemoveLocked() ||
                candidateMod.parentInventory.GetParentItem() == gun || !candidateMod.MayRemove()) return false;
            return CanInstallCode(G009Data.HostsByItemId[gun.identifier], GetMountedCodes(gun), slotUid, code, out failReason);
        }

        internal static bool CanEnterSlot(GameItem gun, GameItem item, GameInventory inv)
        {
            if (!G009Data.TryGetHost(gun?.identifier, out var h) || !h.Moddable || !TryGetPartCode(item, out var code))
                return false;
            if (Repair.LockedForDisassembly(gun) || !(inv is GameSlotInventory slot) || slot.childItem != null) return false;
            var codes = Codes(Resolve(gun, false, false, out _));
            string requested = GetSlotUid(item);
            foreach (var node in GetActiveSlotNodes(h, codes))
                if ((requested == null || requested == node.SlotUid) && !codes.ContainsKey(node.SlotUid)
                    && CanInstallCode(h, codes, node.SlotUid, code, out _)) return true;
            return false;
        }

        internal static void Refresh(GameItem gun)
        {
            if (gun == null) return;
            RefreshBody(gun);
            GunHelper.UpdateCurrentGunStats(gun);
            gun.ValidateShapeState();
            gun.Validate();
        }

        internal sealed class Move
        {
            internal readonly GameItem Item;
            internal readonly GameInventory From;
            internal readonly GridShape Before;
            internal readonly string OldUid;
            internal GameGridInventory Destination;
            internal GridShape After;

            internal Move(GameItem item)
            {
                Item = item;
                From = item.parentInventory;
                Before = item.modifiedShape.Clone();
                OldUid = GetSlotUid(item);
            }

            internal bool Detach() => Item.parentInventory == null || Item.parentInventory.Expel(Item);

            internal bool Place(GameInventory dest, GridShape at)
            {
                Item.modifiedShape = new GridShapeBuilder(Item.modifiedShape).SetTransform(at).Build();
                return dest.UncheckedAccept(Item) && Item.parentInventory == dest;
            }

            internal void Restore()
            {
                SetSlotUid(Item, OldUid);
                if (Item.parentInventory == From) { Item.modifiedShape = Before; return; }
                if (!Detach() || !Place(From, Before))
                    throw new InvalidOperationException("Could not restore " + Item.identifier);
            }
        }

        private static bool Intersect(byte a, byte b) => a != 0 && b != 0;

        internal static GridShape Locate(GameInventory inventory, GameItem item, GridShape anchor,
            List<GameItem> ignored, List<Move> reserved)
        {
            int width, height;
            if (inventory is GameGridInventory grid)
            {
                width = grid.inventoryShape.width;
                height = grid.inventoryShape.height;
            }
            else if (inventory is GameGridScrollableInventory scroll)
            {
                width = scroll.width;
                height = scroll.height;
            }
            else return null;
            for (int turn = 0; turn < 4; ++turn)
            {
                var b = new GridShapeBuilder(item.modifiedShape)
                    .SetTransform(0, 0, anchor?.flipped ?? false, ((anchor?.orientation ?? 0) + turn) % 4);
                GridShape best = null;
                int distance = int.MaxValue;
                for (int y = 0; y <= height - b.globalHeight; ++y)
                    for (int x = 0; x <= width - b.globalWidth; ++x)
                    {
                        int d = anchor == null ? 0 : Math.Abs(x - anchor.minX) + Math.Abs(y - anchor.minY);
                        if (d >= distance) continue;
                        GridShape at = b.SetPosition(x, y).Build();
                        if (reserved != null && reserved.Exists(r => r.Destination == inventory &&
                            r.After.IntersectsBounds(at) && r.After.Intersects(at, Intersect))) continue;
                        if (!inventory.CheckShapePlacement(item, at, ignored)) continue;
                        if (item.MayParentShapeModifier())
                        {
                            var marker = new SlotMarker { item = item, inventory = inventory, itemGridShape = at, numTransfer = item.unitCount };
                            if (!inventory.CheckChangeParentShapeStateModifier(item, marker, at, item.modifiedState)) continue;
                        }
                        if (d == 0) return at;
                        distance = d;
                        best = at.Clone();
                    }
                if (best != null) return best;
            }
            return null;
        }

        private static bool PlanReturns(List<Move> moves, Move incoming, IList<GameGridInventory> destinations)
        {
            var placed = new List<Move>();
            var largest = new List<Move>(moves);
            largest.Sort((a, b) => (b.Before.width * b.Before.height).CompareTo(a.Before.width * a.Before.height));
            foreach (var move in largest)
            {
                foreach (var grid in destinations)
                {
                    if (grid == null || grid.IsInsertLocked() || !grid.MayHaveValidInventorySlot(move.Item)) continue;
                    var ignore = new List<GameItem>();
                    if (incoming?.From == grid) ignore.Add(incoming.Item);
                    GridShape at = Locate(grid, move.Item, null, ignore, placed);
                    if (at == null) continue;
                    move.Destination = grid;
                    move.After = at;
                    placed.Add(move);
                    break;
                }
                if (move.Destination == null) return false;
            }
            return true;
        }

        private static bool Reposition(Move body)
        {
            GameItem gun = body.Item;
            if (body.From is GameSlotInventory slot)
            {
                gun.modifiedShape = new GridShapeBuilder(gun.modifiedShape).SetTransform(0, 0, false, slot.defaultOrientation).Build();
                return gun.parentInventory == slot;
            }
            var ignore = new List<GameItem> { gun };
            var home = Locate(body.From, gun, body.Before, ignore, null);
            if (home != null)
            {
                gun.modifiedShape = home;
                return true;
            }
            var store = EmporiumEntry.Instance;
            if (store == null || !GeneralHelper.IsItemEffectivelyOwned(gun) || !gun.MayRemove()) return false;
            foreach (GameInventory dest in new GameInventory[] { store.invElement, store.backInvinvElement })
            {
                if (dest == null || dest == body.From || dest.IsInsertLocked() || !dest.MayHaveValidInventorySlot(gun)) continue;
                var at = Locate(dest, gun, null, ignore, null);
                if (at != null) return body.Detach() && body.Place(dest, at);
            }
            return false;
        }

        // Reserve returns before detaching anything. A false result leaves the
        // original item instances and their grid transforms in place.
        internal static bool TryInstall(GameItem gun, string slotUid, GameItem candidateMod, GameGridInventory returnInventory,
            out List<GameItem> displacedItems, out string failReason)
        {
            displacedItems = new List<GameItem>();
            if (!CanInstall(gun, slotUid, candidateMod, out failReason)) return false;
            return Change(gun, slotUid, candidateMod, new[] { returnInventory }, displacedItems, out failReason);
        }

        internal static bool TryUninstall(GameItem gun, string slotUid, GameGridInventory returnInventory,
            out List<GameItem> removedItems, out string failReason)
        {
            removedItems = new List<GameItem>();
            return Change(gun, slotUid, null, new[] { returnInventory }, removedItems, out failReason);
        }

        // Detach the loadout as a single transaction. On failure unplaced
        // contains the items still on the gun. The gun itself is never consumed.
        internal static bool DisassembleAll(GameItem gun, IList<GameGridInventory> targetInventories,
            out List<GameItem> unmounted, out List<GameItem> unplaced)
        {
            unmounted = new List<GameItem>();
            unplaced = new List<GameItem>();
            if (gun == null) return false;
            if (Change(gun, null, null, targetInventories, unmounted, out _)) return true;
            foreach (var slot in Backing(gun))
                if (slot.childItem != null) unplaced.Add(slot.childItem);
            return false;
        }

        private static bool Change(GameItem gun, string root, GameItem candidate, IList<GameGridInventory> destinations,
            List<GameItem> returns, out string reason)
        {
            reason = Fittings.Conflict;
            if (!Editable(gun) || destinations == null) return false;
            var mounted = Resolve(gun, true, true, out var invalid);
            if (invalid.Count != 0 || (candidate == null && root != null && !mounted.ContainsKey(root))) return false;
            var moves = new List<Move>();
            foreach (string key in GetCascadeSlotUids(mounted, root))
            {
                var item = mounted[key];
                if (!GeneralHelper.IsItemOwned(item) || ItemPinHelper.IsPinned(item) ||
                    item.parentInventory.IsRemoveLocked() || Repair.LockedForDisassembly(item)) return false;
                moves.Add(new Move(item));
            }
            Move incoming = candidate != null ? new Move(candidate) : null;
            GameSlotInventory target = null;
            if (incoming != null)
            {
                target = mounted.TryGetValue(root, out var old) ? old.parentInventory as GameSlotInventory :
                    Backing(gun).Find(slot => slot.childItem == null && !slot.IsInsertLocked());
                if (target == null || target.IsInsertLocked()) return false;
            }
            var body = new Move(gun);
            reason = PlayerStore.HasInstance
                ? Text.Pick("库存空间不足，已取消本次操作。", "Insufficient inventory space. Changes cancelled.")
                : "Insufficient inventory space. Changes cancelled.";
            if (!PlanReturns(moves, incoming, destinations)) return false;
            bool committed = false;
            try
            {
                if (incoming != null && !incoming.Detach()) return false;
                foreach (Move move in moves)
                {
                    if (!move.Detach()) return false;
                    ClearSlotUid(move.Item);
                    if (!move.Place(move.Destination, move.After)) return false;
                }
                if (incoming != null)
                {
                    SetSlotUid(candidate, root);
                    var at = new GridShapeBuilder(incoming.Before).SetTransform(0, 0, false, target.defaultOrientation).Build();
                    if (!incoming.Place(target, at)) return false;
                }
                Refresh(gun);
                if (!Reposition(body)) return false;
                foreach (var move in moves) returns.Add(move.Item);
                committed = true;
                reason = null;
                return true;
            }
            finally
            {
                if (!committed)
                {
                    if (incoming != null && incoming.Item.parentInventory == target) incoming.Detach();
                    for (int i = moves.Count - 1; i >= 0; --i) moves[i].Restore();
                    incoming?.Restore();
                    Refresh(gun);
                    body.Restore();
                }
                gun.parentInventory?.Validate();
                gun.Validate();
                OverlayHandler.current?.UpdateInventoryStateUI();
            }
        }
    }

    // Preserve the native slot previews, tag aggregation and independent guns.
    // Refit only the final composition with all of its visible layers present.
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.ComputeModifiedShapeState))]
    internal static class MountedGridPatch
    {
        private static void Postfix(GameItem __instance, GridShape addModItem, GridShape addModInv,
            GameItem ignoreItem, ref (GridShape, int, int, TagSystem) __result)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode || SaveManager.IsDecoding || addModItem != null ||
                addModInv != null || ignoreItem != null || __instance.modifiedShape == null ||
                !__instance.useSpriteFromMod || !G009Data.TryGetHost(__instance.identifier, out var host) || !host.Moddable) return;
            Mounting.ApplyComposite(__instance, host, ref __result);
        }
    }

    [HarmonyPatch(typeof(GridPixelElement), "get_children")]
    internal static class ExtraSlotChildrenPatch
    {
        private static void Postfix(GridPixelElement __instance, List<GraphNodeStorage> __result)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            Mounting.AppendSlots(__instance, __result);
        }
    }

    [HarmonyPatch(typeof(ItemMouseDoubleClickHandler), nameof(ItemMouseDoubleClickHandler.OpenContentAction))]
    internal static class LockedGunContentPatch
    {
        private static bool Prefix(GameItem newItem)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return true;
            return !G009Data.TryGetHost(newItem?.identifier, out var h) || !h.IsFirearm;
        }
    }
}
