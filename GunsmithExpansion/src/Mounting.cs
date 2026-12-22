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
        private static readonly ConditionalWeakTable<GameSlotInventory, Func<GameItem, GameInventory, bool>> slotEnterGuards =
            new ConditionalWeakTable<GameSlotInventory, Func<GameItem, GameInventory, bool>>();
        private static readonly ConditionalWeakTable<GameSlotInventory, Func<GameItem, GameInventory, bool>> slotLeaveGuards =
            new ConditionalWeakTable<GameSlotInventory, Func<GameItem, GameInventory, bool>>();
        private sealed class CompanionSlotInfo
        {
            internal GameItem Gun;
            internal string PanelTag;
        }
        private static readonly ConditionalWeakTable<GameSlotInventory, CompanionSlotInfo> companionSlots =
            new ConditionalWeakTable<GameSlotInventory, CompanionSlotInfo>();
        private static readonly string[] legacy = { "stock", "rail", "magazine", "under", "barrel", "special", "special", "special" };

        // The eight panel grids are nodes 2..9 in the native breadth-first save graph.
        // Only the final grid gains children, after its own slot (17).
        internal static void SetUpSlots(GameItem gun, Host host)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode || gun.contentWindow == null) return;
            var row = gun.contentWindow.childElement as MachineryPanelRow;
            var grid = row?.GetPanel("mech_gun_tag_special3")?.content as GridPixelElement;
            if (host.Moddable && grid != null && !extensions.TryGetValue(grid, out _))
            {
                var extra = new GameSlotInventory[40];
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
                Func<GameItem, GameInventory, bool> enter = (part, inventory) => CanEnterSlot(gun, part, inventory);
                slot.mayInventoryAddItemFunc = enter;
                slotEnterGuards.Remove(slot);
                slotEnterGuards.Add(slot, enter);
                Func<GameItem, GameInventory, bool> leave = (part, inventory) => CanLeaveSlot(gun, part, inventory);
                slot.mayInventoryRemoveItemFunc = leave;
                slotLeaveGuards.Remove(slot);
                slotLeaveGuards.Add(slot, leave);
                var added = slot.onSlotAddItemEndFunc;
                var removed = slot.onSlotRemoveItemEndFunc;
                slot.onSlotAddItemEndFunc = (part, inventory, marker) =>
                {
                    if (SaveManager.IsDecoding) return;
                    if (GetSlotUid(part) == null) GetMountedItems(gun);
                    added?.Invoke(part, inventory, marker);
                    RefreshBody(gun);
                    NotifyViews(gun);
                };
                slot.onSlotRemoveItemEndFunc = (part, inventory, marker) =>
                {
                    if (SaveManager.IsDecoding) return;
                    ClearSlotUid(part);
                    removed?.Invoke(part, inventory, marker);
                    RefreshBody(gun);
                    NotifyViews(gun);
                };
            }
        }

        // A shared panel is identified by its native intake, never by a save index.
        private static string CompanionPanelTag(string id)
        {
            switch (id)
            {
                case "printed_gun":
                case "handmade_pistol":
                case "heavy_handmade_pistol":
                case "glock_receiver": return "mech_gun_tag_stock";
                case "shotgun": return "mech_gun_tag_magazine";
                default: return null;
            }
        }

        [HarmonyPatch(typeof(Mounting), nameof(Mounting.SetUpSlots))]
        private static class SharedPanelPatch
        {
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(GameItem gun, Host host)
            {
                if (gun?.contentWindow == null || GunsmithMod.VanillaReplaceOnlyMode) return;
                var slots = Backing(gun);
                foreach (var slot in slots) companionSlots.Remove(slot);
                if (!host.IsVanillaHost || !host.Moddable) return;
                string tag = CompanionPanelTag(host.ItemId);
                if (tag == null && host.ItemId != "smg") return;
                var row = gun.contentWindow.childElement as MachineryPanelRow;
                var grid = tag == null ? null : row?.GetPanel(tag)?.content as GridPixelElement;
                var dedicated = (grid?.GetElement(0, 0) as MachineryIntake)?.content as GameSlotInventory;
                foreach (var slot in slots)
                {
                    if (slot.isHidden || slot.GetParentItem() != gun ||
                        !slotEnterGuards.TryGetValue(slot, out var enter) ||
                        !slotLeaveGuards.TryGetValue(slot, out var leave) ||
                        ReferenceEquals(slot.mayInventoryAddItemFunc, enter)) continue;
                    if (slot != dedicated)
                    {
                        slot.mayInventoryAddItemFunc = enter;
                        slot.mayInventoryRemoveItemFunc = leave;
                        continue;
                    }

                    var extAdd = slot.mayInventoryAddItemFunc;
                    var extRemove = slot.mayInventoryRemoveItemFunc;
                    if (extAdd == null || extRemove == null) continue;
                    Func<GameItem, GameInventory, bool> combined = (part, inv) =>
                        Editable(gun) && WeaponModdingUI.GetLockReason(gun) == null && extAdd(part, inv);
                    slot.mayInventoryAddItemFunc = combined;
                    // The saved leave guard checks both the editor lock and the part itself.
                    // A companion still needs its external removal permission during disassembly.
                    slot.mayInventoryRemoveItemFunc = (part, inv) => SaveManager.IsDecoding ||
                        (leave(part, inv) && (TryGetPartCode(part, out _) || extRemove(part, inv)));
                    slotEnterGuards.Remove(slot);
                    slotEnterGuards.Add(slot, combined);
                    companionSlots.Add(slot, new CompanionSlotInfo { Gun = gun, PanelTag = tag });
                }
            }
        }

        // A catalog part already in this panel keeps its tree binding until it leaves.
        internal static bool IsCompanionSlot(GameItem gun, GameSlotInventory slot)
        {
            return slot != null && companionSlots.TryGetValue(slot, out var info) && info.Gun == gun &&
                (slot.childItem == null || !TryGetPartCode(slot.childItem, out _));
        }

        internal static bool TryGetCompanionSlot(GameItem gun, out GameSlotInventory slot, out string panelTag)
        {
            slot = null;
            panelTag = null;
            if (gun == null) return false;
            foreach (var candidate in Backing(gun))
                if (IsCompanionSlot(gun, candidate) && companionSlots.TryGetValue(candidate, out var info))
                {
                    slot = candidate;
                    panelTag = info.PanelTag;
                    return true;
                }
            return false;
        }

        // Only the tree ignores the independent intake. Audits and complete disassembly see every child.
        internal static Dictionary<string, GameItem> ResolveTree(GameItem gun, bool stamp, out List<GameItem> rejected)
        {
            var mounted = Resolve(gun, false, stamp, out rejected);
            rejected.RemoveAll(item => item.parentInventory is GameSlotInventory slot &&
                slot.childItem == item && IsCompanionSlot(gun, slot));
            return mounted;
        }

        internal static void AppendSlots(GridPixelElement grid, List<GraphNodeStorage> nodes)
        {
            if (extensions.TryGetValue(grid, out var extra)) nodes.AddRange(extra);
        }

        internal static List<GameSlotInventory> Backing(GameItem gun)
        {
            return GraphUtils.FindChildrenType<GameSlotInventory>(gun);
        }

        // A wrapper can impose its own placement rules and require the original panels.
        internal static bool HasExclusiveSlotControl(GameItem gun)
        {
            if (gun == null) return false;
            bool found = false;
            foreach (var slot in Backing(gun))
            {
                if (slot.GetParentItem() != gun) continue;
                if (!slotEnterGuards.TryGetValue(slot, out var expected) ||
                    !ReferenceEquals(slot.mayInventoryAddItemFunc, expected)) return false;
                found = true;
            }
            return found;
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

        internal static int LegacySlotIndex(string uid)
        {
            for (int i = 0; i < legacy.Length; ++i)
                if (uid == "game:" + legacy[i]) return i;
            return -1;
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

        internal static bool Editable(GameItem gun)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode || gun?.parentInventory == null || Repair.LockedForDisassembly(gun)
                || GeneralHelper.IsDisplayOnly(gun) || !G009Data.TryGetHost(gun.identifier, out var h)
                || !h.Moddable || RepairOrders.IsRepairOnly(gun))
                return false;
            if (!GunHelper.IsServiceGun(gun) && (!GeneralHelper.IsItemEffectivelyOwned(gun) || GeneralHelper.IsItemLocked(gun))) return false;
            foreach (var state in Faults.Get(gun).Values)
                if (state != FaultState.Fixed) return false;
            return true;
        }

        private static bool CanUsePart(GameItem item)
        {
            return item != null && item.unitCount == 1 && !Repair.LockedForDisassembly(item) &&
                !GeneralHelper.IsDisplayOnly(item) && GeneralHelper.IsItemEffectivelyOwned(item) &&
                !ItemPinHelper.IsPinned(item) && !GeneralHelper.IsItemLocked(item) &&
                !WeaponModdingUI.IsQuestLockedItem(item) && item.parentInventory != null &&
                !item.parentInventory.IsRemoveLocked() && item.MayRemove() && !item.IsInsideContainerPlacedForSelling();
        }

        internal static bool CanInstall(GameItem gun, string slotUid, GameItem candidateMod, out string failReason)
        {
            failReason = Fittings.Conflict;
            if (!Editable(gun) || WeaponModdingUI.GetLockReason(gun) != null ||
                !TryGetPartCode(candidateMod, out string code) || !CanUsePart(candidateMod) ||
                candidateMod.parentInventory.GetParentItem() == gun) return false;
            return CanInstallCode(G009Data.HostsByItemId[gun.identifier], GetMountedCodes(gun), slotUid, code, out failReason);
        }

        [ThreadStatic]
        private static (GameItem Gun, GameItem Part) disassemblyCheck;

        private static bool CanLeaveSlot(GameItem gun, GameItem part, GameInventory inventory)
        {
            if (SaveManager.IsDecoding || GunsmithMod.VanillaReplaceOnlyMode) return true;
            bool disassembling = disassemblyCheck.Gun == gun && disassemblyCheck.Part == part;
            return part != null && inventory == part.parentInventory &&
                (disassembling || Editable(gun) && WeaponModdingUI.GetLockReason(gun) == null) &&
                !Repair.LockedForDisassembly(part) && !ItemPinHelper.IsPinned(part) && !GeneralHelper.IsItemLocked(part);
        }

        internal static bool CanEnterSlot(GameItem gun, GameItem item, GameInventory inv)
        {
            if (gun == null || item == null || !G009Data.TryGetHost(gun.identifier, out var h) || !h.Moddable ||
                !TryGetPartCode(item, out var code) || !(inv is GameSlotInventory slot) ||
                slot.childItem != null || slot.IsInsertLocked()) return false;
            bool programmatic = item.parentInventory == null;
            if (programmatic)
            {
                if (item.unitCount != 1 || Repair.LockedForDisassembly(gun)) return false;
            }
            else if (!Editable(gun) || WeaponModdingUI.GetLockReason(gun) != null || !CanUsePart(item))
                return false;
            bool sameGun = !programmatic && item.parentInventory.GetParentItem() == gun;
            if (WeaponNativeWindowUI.ShouldManage(gun))
            {
                WeaponNativeWindowUI.EnsureBindings(gun);
                if (!WeaponNativeWindowUI.TryGetBoundSlotUid(gun, slot, out var boundUid)) return false;
                string wanted = GetSlotUid(item);
                if (programmatic && wanted != null && wanted != boundUid) return false;
                var mounted = ResolveTree(gun, false, out var rejected);
                if (rejected.Count != 0 || mounted.ContainsKey(boundUid)) return false;
                var simulatedCodes = Codes(mounted);
                if (sameGun)
                {
                    if (!(item.parentInventory is GameSlotInventory fromSlot) ||
                        !WeaponNativeWindowUI.TryGetBoundSlotUid(gun, fromSlot, out var fromUid) ||
                        fromUid == boundUid || Fittings.Below(boundUid, fromUid)) return false;
                    foreach (var uid in GetCascadeSlotUids(mounted, fromUid)) simulatedCodes.Remove(uid);
                }
                return CanInstallCode(h, simulatedCodes, boundUid, code, out _);
            }
            if (!programmatic && (sameGun || gun.contentWindow == null || gun.contentWindow.isLocked ||
                !WeaponModdingUI.IsModdable(gun))) return false;
            var codes = Codes(Resolve(gun, false, false, out _));
            string requested = GetSlotUid(item);
            int slotIndex = Backing(gun).IndexOf(slot);
            foreach (var node in GetActiveSlotNodes(h, codes))
                if ((programmatic ? (requested == null || requested == node.SlotUid)
                    : (requested == null ? MatchesLegacy(h, node, code, slotIndex) : requested == node.SlotUid))
                    && !codes.ContainsKey(node.SlotUid)
                    && CanInstallCode(h, codes, node.SlotUid, code, out _)) return true;
            return false;
        }

        // A slot callback can run between two placements. Publish the final layout only.
        private static readonly HashSet<GameItem> moving = new HashSet<GameItem>();
        internal static bool IsMoving(GameItem gun) => moving.Contains(gun);

        private static void NotifyViews(GameItem gun)
        {
            if (SaveManager.IsDecoding || IsMoving(gun)) return;
            // View failures must not interrupt inventory callbacks or change a committed drop result.
            try { WeaponNativeWindowUI.NotifyGunChanged(gun); }
            catch (Exception ex) { GunsmithMod.Warn("Gun window refresh: " + ex.Message); }
            try { WeaponModdingUI.NotifyExternalGunChanged(gun); }
            catch (Exception ex) { GunsmithMod.Warn("Weapon editor refresh: " + ex.Message); }
        }

        internal static void Refresh(GameItem gun)
        {
            if (gun == null) return;
            RefreshBody(gun);
            GunHelper.UpdateCurrentGunStats(gun);
            gun.ValidateShapeState();
            gun.Validate();
            NotifyViews(gun);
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
                if (dest == null || at == null || Item.parentInventory != null ||
                    dest is GameSlotInventory slot && slot.childItem != null) return false;
                Item.modifiedShape = new GridShapeBuilder(Item.modifiedShape).SetTransform(at).Build();
                return dest.UncheckedAccept(Item) && Item.parentInventory == dest;
            }

            internal void Restore()
            {
                // Expelling a part from a managed slot clears its UID.
                if (Item.parentInventory != From && !Detach())
                    throw new InvalidOperationException("Could not release " + Item.identifier);
                Item.modifiedShape = Before;
                SetSlotUid(Item, OldUid);
                if (Item.parentInventory != From && !Place(From, Before))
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

        private static bool CanEnterReturnContainer(GameItem item, GameItem excludedGun, GameItem excludedTrash)
        {
            return WeaponModdingUI.CanEnterContainer(item, excludedGun, excludedTrash);
        }

        internal static bool IsBackCounterProtectedForTrade()
        {
            var store = PlayerStore.Instance;
            var client = store?.currentClientInstance?.GetClientBlueprint();
            var nego = NegociationUIManager.Instance;
            var counter = EmporiumEntry.Instance?.backInvinvElement;
            return (client != null && !client.isBusinessComplete &&
                (client.clientIntent == StoreClient.ClientIntent.BUY ||
                 client.clientIntent == StoreClient.ClientIntent.SELLNBUY ||
                 client.clientIntent == StoreClient.ClientIntent.BARTER ||
                 (int)client.clientIntent >= 10 || store.currentNegociatedItem != null)) ||
                (nego != null && (nego.IsOpen || nego.currentNegociatedItem != null)) ||
                (counter != null && store?.currentNegociatedItem != null &&
                 store.currentNegociatedItem.parentInventory == counter);
        }

        internal static List<GameGridInventory> GetOwnedReturnGrids(GameItem excludedGun = null)
        {
            var result = new List<GameGridInventory>();
            var e = EmporiumEntry.Instance;
            if (e == null) return result;
            var bin = G009UISystems.TrashInventory(e);
            var excludedTrash = e.trashcan ?? bin?.GetParentItem();
            var seen = new HashSet<GameInventory> { bin, e.trashInvElement, e.trashcanInvElement,
                e.soldElement, e.frontInvinvElement, e.backInvinvElementCounter, e.afterhourInventory };
            bool protectedCounter = IsBackCounterProtectedForTrade();
            if (protectedCounter) seen.Add(e.backInvinvElement);
            var excludedDirectGrids = new HashSet<GameInventory>(seen) { e.showcaseElement, e.hiddenElement };
            void AddGrid(GameInventory inventory)
            {
                if (inventory is GameGridInventory grid && !excludedDirectGrids.Contains(grid) &&
                    !result.Contains(grid) && !grid.IsInsertLocked() && GeneralHelper.MayPlayerInsertInto(grid))
                    result.Add(grid);
            }
            void Visit(GameInventory inventory)
            {
                if (inventory == null || !seen.Add(inventory)) return;
                var children = new List<GameInventory>();
                foreach (var item in inventory.childItems)
                {
                    if (!CanEnterReturnContainer(item, excludedGun, excludedTrash)) continue;
                    children.Clear();
                    WeaponModdingUI.CollectContainerInventories(item, children);
                    foreach (var child in children)
                    {
                        if (child == null || seen.Contains(child)) continue;
                        AddGrid(child);
                        Visit(child);
                    }
                }
            }

            AddGrid(e.invElement);
            Visit(e.invElement);
            Visit(e.showcaseElement);
            Visit(e.hiddenElement);
            Visit(e.afterhourPocketSlotInvBackpack);
            if (!protectedCounter)
            {
                AddGrid(e.backInvinvElement);
                Visit(e.backInvinvElement);
            }
            return result;
        }

        internal static bool PlanReturns(List<Move> moves, Move incoming, IList<GameGridInventory> destinations)
        {
            return PlanReturnsWithReserved(moves, null, destinations, incoming);
        }

        private static bool PlanReturnsWithReserved(List<Move> moves, Move reservedDrop,
            IList<GameGridInventory> destinations, Move incoming = null)
        {
            var placed = new List<Move>();
            if (reservedDrop?.Destination != null) placed.Add(reservedDrop);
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

        internal static bool Reposition(Move body)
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
            if (!GeneralHelper.IsItemEffectivelyOwned(gun) || !gun.MayRemove() || ItemPinHelper.IsPinned(gun)) return false;
            foreach (var dest in GetOwnedReturnGrids(gun))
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
            return TryInstall(gun, slotUid, candidateMod, new[] { returnInventory }, out displacedItems, out failReason);
        }

        internal static bool TryInstall(GameItem gun, string slotUid, GameItem candidateMod, IList<GameGridInventory> returnInventories,
            out List<GameItem> displacedItems, out string failReason)
        {
            displacedItems = new List<GameItem>();
            if (!CanInstall(gun, slotUid, candidateMod, out failReason)) return false;
            return Change(gun, slotUid, candidateMod, returnInventories, displacedItems, out failReason);
        }

        internal static bool TryUninstall(GameItem gun, string slotUid, GameGridInventory returnInventory,
            out List<GameItem> removedItems, out string failReason)
        {
            return TryUninstall(gun, slotUid, new[] { returnInventory }, out removedItems, out failReason);
        }

        internal static bool TryUninstall(GameItem gun, string slotUid, IList<GameGridInventory> returnInventories,
            out List<GameItem> removedItems, out string failReason)
        {
            removedItems = new List<GameItem>();
            return Change(gun, slotUid, null, returnInventories, removedItems, out failReason);
        }

        [HarmonyPatch(typeof(Repair), nameof(Repair.Disassemble))]
        private static class RepairDisassemblyPatch
        {
            private static bool Prefix(GameItem gun)
            {
                return gun == null || gun.parentInventory == null || PrepareSafeDisassembly(gun);
            }
        }

        [HarmonyPatch(typeof(GunHelper), nameof(GunHelper.DisassembleWeapon))]
        private static class NativeDisassemblyPatch
        {
            // Existing tool and quest vetoes run before the native destruction path.
            [HarmonyPriority(Priority.Last)]
            private static bool Prefix(GameItem targetItem)
            {
                return targetItem == null || !targetItem.IsTag("ADV_GUN_TAG") ||
                    targetItem.parentInventory == null || PrepareSafeDisassembly(targetItem);
            }
        }

        private static List<GameItem> CollectAttachedChildItems(GameItem gun)
        {
            var children = new List<GameItem>();
            foreach (var slot in Backing(gun))
                if (slot.childItem != null && slot.childItem != gun && !children.Contains(slot.childItem))
                    children.Add(slot.childItem);
            if (gun.contentWindow != null)
                foreach (var child in GraphUtils.FindChildrenType<GameItem>(gun.contentWindow, null, _ => true))
                    if (child != null && child != gun && !children.Contains(child)) children.Add(child);
            return children;
        }

        private static bool CanRemoveForDisassembly(GameItem gun, GameItem child)
        {
            if (ItemPinHelper.IsPinned(child) || GeneralHelper.IsItemLocked(child) ||
                Repair.LockedForDisassembly(child) || WeaponModdingUI.IsQuestLockedItem(child) ||
                !GeneralHelper.IsItemOwned(child) || child.parentInventory == null ||
                child.parentInventory.IsRemoveLocked()) return false;

            // Scope the fault exception to this one permission query, including nested callbacks.
            var previous = disassemblyCheck;
            try
            {
                disassemblyCheck = (gun, child);
                return child.MayRemove();
            }
            finally { disassemblyCheck = previous; }
        }

        private static int AttachmentDepth(GameItem gun, GameItem child)
        {
            int depth = 0;
            for (var parent = child.parentInventory?.GetParentItem(); parent != null && parent != gun;
                parent = parent.parentInventory?.GetParentItem()) ++depth;
            return depth;
        }

        private static bool EmptyForDisassembly(GameItem gun)
        {
            return CollectAttachedChildItems(gun).Count == 0 && !Backing(gun).Exists(slot => slot.childItem != null);
        }

        private static bool RefuseDisassembly(GameItem gun, string message)
        {
            try { StoreUIManager.Instance?.Notify(message, "default"); }
            catch (Exception ex) { GunsmithMod.Warn("Store disassembly notice: " + ex.Message); }
            try { WeaponNativeWindowUI.ShowNotice(gun, message); }
            catch (Exception ex) { GunsmithMod.Warn("Gun disassembly notice: " + ex.Message); }
            return false;
        }

        internal static bool PrepareSafeDisassembly(GameItem gun)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return true;
            if (IsMoving(gun)) return false;
            if (Repair.LockedForDisassembly(gun) || GeneralHelper.IsItemLocked(gun) ||
                WeaponModdingUI.IsQuestLockedItem(gun) || GunHelper.IsServiceGun(gun) || gun.IsTag(Repair.ServiceTag) ||
                !GeneralHelper.IsItemEffectivelyOwned(gun) || GeneralHelper.IsDisplayOnly(gun) ||
                gun.IsInsideContainerPlacedForSelling() || GraphUtils.FindParentEquals(gun, G009UISystems.TrashInventory()))
                return RefuseDisassembly(gun, G009UISystems.Label(
                    "This gun cannot be disassembled.", "Это оружие нельзя разобрать.",
                    "Cette arme ne peut pas être démontée.", "Esta arma no se puede desmontar.",
                    "この銃は分解できません。", "此枪械当前不可拆解。"));
            var children = CollectAttachedChildItems(gun);
            if (children.Count == 0) return true;
            if (gun.IsTag("IS_UNLOAD_DISABLED_TAG") || children.Exists(child => !CanRemoveForDisassembly(gun, child)))
                return RefuseDisassembly(gun, G009UISystems.Label(
                    "Unpin or unlock all attachments before disassembling the gun.",
                    "Перед разборкой оружия открепите или разблокируйте все модули.",
                    "Désépinglez ou déverrouillez tous les accessoires avant le démontage.",
                    "Desfija o desbloquea todos los accesorios antes de desmontar el arma.",
                    "銃を分解する前に、すべての部品の固定やロックを解除してください。",
                    "请先取消枪上配件的图钉固定或解除锁定，再拆解枪械。"));

            var destinations = GetOwnedReturnGrids(gun);
            bool unloaded = false;
            if (G009Data.TryGetHost(gun.identifier, out var h) && h.Moddable &&
                Editable(gun) && WeaponModdingUI.GetLockReason(gun) == null)
            {
                unloaded = DisassembleAll(gun, destinations, out _, out _);
                if (!unloaded && Resolve(gun, true, false, out _).Count == children.Count)
                    return RefuseDisassembly(gun, WeaponModdingUI.GetNoSpaceText());
            }
            if (!unloaded)
            {
                // Faulted, mixed and independent loadouts share a single reservation and rollback.
                var allMoves = new List<Move>();
                foreach (var child in children) allMoves.Add(new Move(child));
                allMoves.Sort((a, b) =>
                {
                    int depth = AttachmentDepth(gun, b.Item).CompareTo(AttachmentDepth(gun, a.Item));
                    return depth != 0 ? depth : (b.OldUid?.Length ?? 0).CompareTo(a.OldUid?.Length ?? 0);
                });
                if (!PlanReturns(allMoves, null, destinations) ||
                    !ApplyMoves(gun, null, null, null, null, null, allMoves))
                    return RefuseDisassembly(gun, WeaponModdingUI.GetNoSpaceText());
            }
            return EmptyForDisassembly(gun) || RefuseDisassembly(gun, WeaponModdingUI.GetNoSpaceText());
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
            if (!Editable(gun) || destinations == null || IsMoving(gun) || WeaponModdingUI.GetLockReason(gun) != null)
                return false;
            var mounted = Resolve(gun, true, root != null, out var invalid);
            if (invalid.Count != 0 || (candidate == null && root != null && !mounted.ContainsKey(root)) ||
                (root == null && mounted.Count != CollectAttachedChildItems(gun).Count)) return false;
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
                if (mounted.TryGetValue(root, out var old)) target = old.parentInventory as GameSlotInventory;
                else if (WeaponNativeWindowUI.ShouldManage(gun))
                    target = WeaponNativeWindowUI.GetBoundSlot(gun, root);
                else target = Backing(gun).Find(slot => slot.childItem == null && !slot.IsInsertLocked());
                if (target == null || target.IsInsertLocked()) return false;
            }
            reason = WeaponModdingUI.GetNoSpaceText();
            if (!PlanReturns(moves, incoming, destinations)) return false;
            GridShape at = incoming == null ? null : SlotShape(incoming, target);
            reason = WeaponModdingUI.GetNoRoomForBuildText();
            if (!ApplyMoves(gun, null, incoming, target, at, root, moves)) return false;
            foreach (var move in moves) returns.Add(move.Item);
            reason = null;
            return true;
        }

        private static GridShape SlotShape(Move incoming, GameSlotInventory slot)
        {
            return new GridShapeBuilder(incoming.Before).SetTransform(0, 0, false, slot.defaultOrientation).Build();
        }

        private static bool MayReturn(GameItem part)
        {
            return part?.parentInventory != null && GeneralHelper.IsItemOwned(part) &&
                !ItemPinHelper.IsPinned(part) && !part.parentInventory.IsRemoveLocked() &&
                !Repair.LockedForDisassembly(part) && !GeneralHelper.IsItemLocked(part) && part.MayRemove();
        }

        // The marker identifies the actual physical target. Its UID wins over any old tag on a loose part.
        internal static bool TryMovePart(SlotMarker marker, GameItem fromGun, GameItem toGun, out string reason)
        {
            reason = Fittings.Conflict;
            var item = marker.item;
            var target = marker.inventory;
            var toSlot = target as GameSlotInventory;
            if (item.parentInventory == null || target == null || marker.itemGridShape == null ||
                item.parentInventory == target || item.unitCount != 1 || target.IsInsertLocked()) return false;
            if (fromGun != null && (IsMoving(fromGun) || !Editable(fromGun) ||
                WeaponModdingUI.GetLockReason(fromGun) != null || !MayReturn(item))) return false;
            if (toGun != null && (IsMoving(toGun) || !Editable(toGun) ||
                WeaponModdingUI.GetLockReason(toGun) != null)) return false;
            if (marker.numTransfer < 1 || item.MaxNumRemove() < 1) return false;

            var parentMove = new Move(item);
            var childMoves = new List<Move>();
            string rootUid = null;
            if (fromGun != null)
            {
                var mounted = ResolveTree(fromGun, false, out var rejected);
                if (rejected.Count != 0) return false;
                foreach (var pair in mounted)
                    if (pair.Value == item) { rootUid = pair.Key; break; }
                if (rootUid == null) rootUid = GetSlotUid(item);
                if (rootUid == null || !mounted.TryGetValue(rootUid, out var parent) || parent != item) return false;
                foreach (var uid in GetCascadeSlotUids(mounted, rootUid))
                {
                    if (uid == rootUid) continue;
                    var child = mounted[uid];
                    if (!MayReturn(child)) return false;
                    childMoves.Add(new Move(child));
                }
            }

            string targetUid = null;
            GridShape drop = marker.itemGridShape;
            if (toGun != null)
            {
                if (toSlot == null || toSlot.childItem != null || !CanEnterSlot(toGun, item, toSlot) ||
                    !WeaponNativeWindowUI.TryGetBoundSlotUid(toGun, toSlot, out targetUid)) return false;
                if (fromGun == toGun)
                {
                    // CanEnterSlot has also checked the simulated tree after removing this branch.
                    if (targetUid == rootUid || Fittings.Below(targetUid, rootUid)) return false;
                }
                else if (!CanInstall(toGun, targetUid, item, out reason)) return false;
                drop = SlotShape(parentMove, toSlot);
            }
            else
            {
                if (!GeneralHelper.MayPlayerInsertInto(target) || !target.MayHaveValidInventorySlot(item) ||
                    (toSlot != null && toSlot.childItem != null)) return false;
                if ((target is GameGridInventory || target is GameGridScrollableInventory) &&
                    !target.CheckShapePlacement(item, drop, new List<GameItem>())) return false;
                parentMove.Destination = target as GameGridInventory;
                parentMove.After = drop;
            }

            if (childMoves.Count > 0)
            {
                var destinations = GetOwnedReturnGrids(fromGun);
                var reservedDrop = parentMove.Destination != null ? parentMove : null;
                if (!PlanReturnsWithReserved(childMoves, reservedDrop, destinations))
                {
                    reason = WeaponModdingUI.GetNoSpaceText();
                    return false;
                }
            }
            reason = WeaponModdingUI.GetNoRoomForBuildText();
            if (!ApplyMoves(fromGun ?? toGun, fromGun != null && fromGun != toGun ? toGun : null,
                parentMove, target, drop, targetUid, childMoves)) return false;
            reason = null;
            return true;
        }

        private static void PlacePart(Move move, GameInventory target, GridShape at, string uid)
        {
            if (target.IsInsertLocked() || ((target is GameGridInventory || target is GameGridScrollableInventory) &&
                !target.CheckShapePlacement(move.Item, at, new List<GameItem>())))
                throw new InvalidOperationException("Drop position changed");
            if (uid == null) ClearSlotUid(move.Item);
            else SetSlotUid(move.Item, uid);
            if (!move.Place(target, at)) throw new InvalidOperationException("Cannot place " + move.Item.identifier);
        }

        // Both editors use the same reservation, relocation and rollback rules. In a cross-gun
        // transfer the source must reach its final size before testing the destination gun.
        private static bool ApplyMoves(GameItem gun, GameItem other, Move part, GameInventory target,
            GridShape drop, string uid, List<Move> returns)
        {
            var body = new Move(gun);
            var second = other != null ? new Move(other) : null;
            bool committed = false;
            moving.Add(gun);
            if (other != null) moving.Add(other);
            try
            {
                foreach (var child in returns)
                    if (!child.Detach()) return false;
                var toUnmanagedSlot = part != null && uid == null ? target as GameSlotInventory : null;
                var unmanagedGun = toUnmanagedSlot?.GetParentItem();
                if (unmanagedGun == null && part != null)
                {
                    if (!part.Detach()) return false;
                    if (uid == null) PlacePart(part, target, drop, null);
                }
                foreach (var child in returns)
                    PlacePart(child, child.Destination, child.After, null);
                if (unmanagedGun != null && !part.Detach()) return false;
                if (part != null && uid != null) PlacePart(part, target, drop, uid);

                Refresh(gun);
                if (!Reposition(body)) return false;
                if (unmanagedGun != null)
                {
                    var checkMarker = new SlotMarker { item = part.Item, inventory = toUnmanagedSlot,
                        itemGridShape = drop, numTransfer = part.Item.unitCount };
                    if (!toUnmanagedSlot.CheckAcceptParentShapeStateModifier(part.Item, checkMarker, drop,
                        part.Item.modifiedState)) return false;
                    PlacePart(part, toUnmanagedSlot, drop, null);
                    unmanagedGun.ValidateShapeState();
                    unmanagedGun.parentInventory?.Validate();
                    unmanagedGun.Validate();
                }
                if (second != null)
                {
                    Refresh(other);
                    if (!Reposition(second)) return false;
                }
                if (part == null && uid == null && !EmptyForDisassembly(gun)) return false;
                committed = true;
                return true;
            }
            catch (Exception ex)
            {
                GunsmithMod.Warn("Mount change: " + ex.Message);
                return false;
            }
            finally
            {
                try
                {
                    if (!committed) RestoreMoves(body, second, part, returns);
                }
                finally
                {
                    moving.Remove(gun);
                    if (other != null) moving.Remove(other);
                    FinishMove(gun);
                    if (other != null) FinishMove(other);
                    try { OverlayHandler.current?.UpdateInventoryStateUI(); }
                    catch (Exception ex) { GunsmithMod.Warn("Inventory display: " + ex.Message); }
                }
            }
        }

        private static void ReleasePlacement(Move move)
        {
            if (move == null || move.Item.parentInventory == move.From || move.Item.parentInventory == null) return;
            try { move.Detach(); }
            catch (Exception ex) { GunsmithMod.Warn("Undo placement: " + ex.Message); }
        }

        private static void RestoreOne(Move move)
        {
            if (move == null) return;
            try { move.Restore(); }
            catch (Exception ex)
            {
                // If a callback failed after expulsion, reattach the original instance before EndDrag.
                GunsmithMod.Warn("Restore " + move.Item.identifier + ": " + ex.Message);
                try
                {
                    if (move.Item.parentInventory == null)
                    {
                        move.Item.modifiedShape = move.Before;
                        if (!move.Place(move.From, move.Before))
                            throw new InvalidOperationException("Original location unavailable");
                    }
                    SetSlotUid(move.Item, move.OldUid);
                }
                catch (Exception retry)
                {
                    // Continue restoring the other items even if a separate callback has failed.
                    GunsmithMod.Warn("Restore retry " + move.Item.identifier + ": " + retry.Message);
                }
            }
        }

        private static void RestoreMoves(Move body, Move second, Move part, List<Move> returns)
        {
            // A relocated gun or a displaced part can occupy the original candidate's cell.
            // Clear the new placements first. Restore tags after the removal callbacks.
            ReleasePlacement(second);
            ReleasePlacement(body);
            ReleasePlacement(part);
            for (int i = returns.Count - 1; i >= 0; --i) ReleasePlacement(returns[i]);
            try
            {
                RestoreOne(part);
                for (int i = returns.Count - 1; i >= 0; --i) RestoreOne(returns[i]);
                Refresh(body.Item);
                if (second != null) Refresh(second.Item);
            }
            finally
            {
                try { RestoreOne(second); }
                finally { RestoreOne(body); }
            }
        }

        private static void FinishMove(GameItem gun)
        {
            try
            {
                gun.parentInventory?.Validate();
                gun.Validate();
            }
            catch (Exception ex) { GunsmithMod.Warn("Gun display: " + ex.Message); }
            NotifyViews(gun);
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
            if (!G009Data.TryGetHost(newItem?.identifier, out var h) || !h.IsFirearm) return true;
            if (!h.Moddable || !WeaponModdingUI.IsModdable(newItem)) return false;
            if (WeaponNativeWindowUI.ShouldManage(newItem)) WeaponNativeWindowUI.PrepareForOpen(newItem);
            return true;
        }
    }
}
