using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using HarmonyLib;
using SlotCallback = System.Action<GameItem, GameInventory, SlotMarker>;

namespace GunsmithExpansion
{
    // What a save knows of this mod's versions (VVittgenstein 2026-11-06 03:40 and 04:01, current/008 quotes 23 and 24, item 79). Until 0.7 nothing recorded which version a save came from, so every change for older saves had to guess from
    // what the save holds, and item 48 could not be done at all: a save does not show whether the store ever got its pistol cabinet. From 0.7 each save keeps in
    // PlayerStore.modData:
    //   - save_version: the version that last loaded it;
    //   - save_first_version: the version of its first record; "before-0.7" for a save that held this mod's data and no record;
    //   - save_history: each version that loaded it and on which day, as "before-0.7;0.7.0@12";
    //   - save_steps_done: the update steps it has been through;
    //   - given_<what>: the one-time things the store got from 0.7 on (Given).
    // On loading, the steps it has not been through run in the order of the list, each once per save, and what they gave is told in the game's notice. A new game goes
    // through none. A save with no record and none of this mod's data is one this mod was just added to, and the steps marked ForSavesWithMod are not for it.
    // Its name is the save version record (存档版本记录; VVittgenstein 2026-11-08 02:15, current/T-006 quote 32). Updates are for saves that have it, that is from 0.7 on: a save
    // from before 0.7 has no record, so what happened in it cannot be told, and it goes through no step (VVittgenstein 2026-11-08 02:09, quote 31 point 3; 02:15, quote 32). The five 0.7.0 steps written before (the game's firearm
    // sign given back, the sign's text, the sign's size, the guns' names and texts, the blank chips' names and values) were taken out then: such a save keeps the
    // cells, names, texts and values its items were saved with (SaveManager.DecodeNodesInternal).
    // An update for a release: a new Step at the end of the list, its version in its id. The item list says for each new design what saves need
    // (review/2026-11-05/round-items.md).
    internal static class SaveRecord
    {
        internal const string BeforeRecords = "before-0.7";
        private const string VersionKey = "save_version";
        private const string FirstKey = "save_first_version";
        private const string HistoryKey = "save_history";
        private const string DoneKey = "save_steps_done";
        private const string GivenPrefix = "given_";

        private sealed class Step
        {
            internal readonly string Id;
            internal readonly bool ForSavesWithMod;
            // What to tell the player, or null.
            internal readonly Func<string> Run;

            internal Step(string id, bool forSavesWithMod, Func<string> run)
            {
                Id = id;
                ForSavesWithMod = forSavesWithMod;
                Run = run;
            }
        }

        // For saves that have the record, as new Step("<version>-<what>", true, <method>); the version of T-013's release is not set yet, so its
        // step is named after the task.
        private const string PhaseOne = "0.8.9-phase1-migration";
        private static readonly Step[] Steps =
        {
            new Step("t013-removed-guns", true, RemoveTakenOut),
            new Step(PhaseOne, true, () => MigrateTo089(null)),
            new Step("0.8.9-parked-retired", true, RecoverParked),
            new Step("0.8.13-frame-values", true, UpdateFrameValues),
        };

        // Decode restores the saved unit value even when the frame factory has a new price.
        private static string UpdateFrameValues()
        {
            var entry = EmporiumEntry.Instance;
            if (entry == null) throw new InvalidOperationException("Store unavailable");
            foreach (var item in ItemShapes.CollectAllStoreItems(entry))
            {
                if (Removed(item) || !item.IsTag("GUN_FRAME_TAG") || ExternalDefinition(item) || !PlayerItem(item)) continue;
                if (G009Data.TryGetHost(item.GetTagReadonly("GUN_FRAME_GUN_ID_STRING").GetString(), out var host) &&
                    !host.IsVanillaHost && host.FrameItemId != null && host.FrameItemId == item.identifier)
                    item.unitValue = host.FrameValue;
            }
            return null;
        }

        // The guns W045, W122, W132 and the gun mod A041, taken out of the mod in T-013 (final-strategy 341 ③; data/removed.tsv): what of them is
        // in the store, in a container or mounted on a gun, with their frames and printer chips, goes, for what was paid for it or, never
        // bought, its value (a printed frame's); a phone order of their chips still on its way is paid back as the old catalog priced it; a
        // reservation of one of the three guns is called off without the reputation loss, its deposit going back to the customer. The game
        // rebuilds an item it no longer knows from the save under its identifier, with its saved value and tags (DirectoryMaster.Item:
        // ItemDirectory.CreateEmptyItem), so they are found by identifier; the mod no longer registers them.
        internal static readonly string[] TakenOutGuns = { "gse_w045", "gse_w122", "gse_w132" };
        internal const string TakenOutMod = "gse_a041";
        // the level of each gun's chips (its tier), for the old catalog's price of a chip on order (Production.ChipValueOfLevel)
        private static readonly int[] TakenOutLevels = { 3, 2, 1 };

        private static HashSet<string> TakenOutItemIds()
        {
            // Section 341 includes the chip if present. Never create a missing one.
            var ids = new HashSet<string> { TakenOutMod, "gse_chip_a041" };
            foreach (string gun in TakenOutGuns)
            {
                ids.Add(gun);
                ids.Add("gse_frame_" + gun.Substring(4));
                ids.Add("gse_chip_" + gun.Substring(4));
            }
            return ids;
        }

        private static string RemoveTakenOut()
        {
            PlayerStore store = PlayerStore.Instance;
            EmporiumEntry entry = EmporiumEntry.Instance;
            if (store == null || entry == null)
                throw new InvalidOperationException("the store is not there yet");
            var ids = TakenOutItemIds();
            var legacy = new Migration();
            var contents = new Migration();
            int reservations, deposits;
            try
            {
                // A direct upgrade can have a discontinued sight on a discontinued gun.
                // Price it once under its own rule, before it competes for a free cell.
                var pending = Array.IndexOf((ModHelper.GetModData(GunsmithMod.ModId, DoneKey, "") ?? "").Split(';'), PhaseOne) < 0
                    ? RefundValues() : null;
                Predicate<string> candidate = id => ids.Contains(id) || (pending != null && pending.ContainsKey(id));
                var all = entry.GetAllOwnedItems(false, true).FindAll(item =>
                    !Removed(item) && item.identifier != null && candidate(item.identifier));
                AddParked(all, candidate);
                all.Sort((a, b) => ItemShapes.NestingDepth(b).CompareTo(ItemShapes.NestingDepth(a)));
                foreach (GameItem item in all)
                {
                    if (Removed(item)) continue;
                    if (ids.Contains(item.identifier))
                        Retire(entry, item, 0, legacy);
                    else if (pending != null && pending.TryGetValue(item.identifier, out int price) &&
                        GraphUtils.FindParentType<GameItem>(item, parent => ids.Contains(parent.identifier), parent => true) != null)
                        Retire(entry, item, price, contents);
                }
                for (int i = 0; i < TakenOutGuns.Length; i++)
                {
                    int markup = Difficulty.Rules != null ? Difficulty.Rules.retiredSupplierMarkup : 15;
                    int price = (int)Math.Ceiling(Production.ChipValueOfLevel(TakenOutLevels[i]) * Phone.PriceFactor * (100 + markup) / 100.0);
                    int n = Phone.RemoveOrders("gse_chip_" + TakenOutGuns[i].Substring(4));
                    legacy.Orders += n;
                    legacy.OrderCredit += (long)n * price;
                }
                reservations = Reservations.CancelGuns(new HashSet<string>(TakenOutGuns), out deposits);
            }
            finally
            {
                // A failure later in the step cannot bring an already removed item back.
                long total = legacy.Total + contents.Total;
                if (total > 0) store.ModCash((int)Math.Min(int.MaxValue, total), true);
            }
            GunsmithMod.Log("taken out of the mod: " + legacy.Items + " items and " + legacy.Orders + " chip orders, "
                + (legacy.Total + contents.Total) + " credits back; "
                + reservations + " reservations called off, deposits " + deposits);
            var told = new List<string>();
            if (legacy.Items + legacy.Orders > 0)
                told.Add(string.Format(Text.Pick("已下架的“掠影”无托步枪、“雾港”冲锋枪、“落日”雕花左轮与“弧线”枪托（含机匣、芯片与在途的芯片订单）共 {0} 件已移除，退还 {1} 信用点。",
                    "{0} pieces of the Glimpse Bullpup Rifle, Fogport SMG, Sundown Engraved Revolver and Arcline Stock, which are no longer in the mod (with their frames, chips and chip orders on the way), were removed; {1} credits paid back."),
                    legacy.Items + legacy.Orders, legacy.ItemCredit + legacy.OrderCredit));
            if (contents.Items > 0)
                told.Add(string.Format(G009Texts.Extra("migration_089_refunds"), contents.Items, contents.ItemCredit));
            legacy.AddReturns(told);
            contents.AddReturns(told);
            if (reservations > 0)
                told.Add(string.Format(Text.Pick("这三把枪的 {0} 个预订已取消，不影响声望，定金 {1} 信用点退还给顾客。",
                    "{0} reservations of these three guns were called off without any loss of reputation; the deposits of {1} credits went back to the customers."),
                    reservations, deposits));
            return told.Count > 0 ? string.Join("\n\n", told.ToArray()) : null;
        }

        private const string LincolnOrdersKey = "lincoln_orders";

        internal static Dictionary<string, int> RefundValues()
        {
            var values = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var item in G009Data.RetiredItems)
            {
                values[item.ItemId] = item.FallbackUnitValue;
                if (!string.IsNullOrEmpty(item.ChipItemId))
                    values[item.ChipItemId] = item.ChipTier > 0 ? Production.ChipValueOfLevel(item.ChipTier) : 0;
            }
            foreach (string code in G009Data.ExcludedAccessoryCodes)
                values["gse_" + code.ToLowerInvariant()] = 0;
            foreach (string code in G009Data.ExcludedWeaponCodes)
            {
                string suffix = code.ToLowerInvariant();
                values["gse_" + suffix] = 0;
                values["gse_frame_" + suffix] = 0;
                // Historical tiers in removed.tsv: W020 III, W057 II.
                values["gse_chip_" + suffix] = Production.ChipValueOfLevel(code == "W020" ? 3 : 2);
            }
            return values;
        }

        internal static long Refund(GameItem item, int fallback)
        {
            long unit = item.IsTag("BOUGHT_PRICE_TAG") ? item.GetTagReadonly("BOUGHT_PRICE_TAG").GetInt() :
                fallback > 0 ? fallback : item.unitValue;
            return Math.Max(0L, unit) * Math.Max(1, item.unitCount);
        }

        internal static string FilterOrders(string text, Dictionary<string, int> retired, out long credit, out int count)
        {
            var kept = new List<string>();
            credit = 0;
            count = 0;
            foreach (string row in (text ?? "").Split(';'))
            {
                var fields = row.Split('|');
                if (fields.Length == 4 && retired.ContainsKey(fields[0]) &&
                    int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int price) && price >= 0)
                {
                    credit += price;
                    ++count;
                }
                else kept.Add(row);
            }
            return string.Join(";", kept.ToArray());
        }

        internal static bool CleanRecipe(GameItem chip, Dictionary<string, int> retired)
        {
            if (!ProgrammableChipHelper.IsProgrammableChip(chip)) return false;
            string active = ProgrammableChipHelper.GetActiveId(chip);
            string target = chip.IsTag("PROGRESS_ITEM_TARGET_ITEM_ID_TAG")
                ? chip.GetTagReadonly("PROGRESS_ITEM_TARGET_ITEM_ID_TAG").GetString() : null;
            var memory = ProgrammableChipHelper.GetMemory(chip);
            bool clear = (!string.IsNullOrEmpty(active) && retired.ContainsKey(active)) ||
                (!string.IsNullOrEmpty(target) && retired.ContainsKey(target));
            if (clear) ModReflect.CallStatic(typeof(ProgrammableChipHelper), "ClearRecipe", chip);
            int removed = memory.RemoveAll(id => retired.ContainsKey(id) || (clear && id == active));
            if (removed > 0) ModReflect.CallStatic(typeof(ProgrammableChipHelper), "SetMemory", chip, memory);
            if (clear || removed > 0) chip.SyncModifiedState();
            return clear || removed > 0;
        }

        internal static bool RemoveRetiredLiquid(GameItem container)
        {
            if (!container.IsTag("LIQUID_CONTAINER_TAG")) return false;
            // Liquid.SetIdentifier stores CURRENT_PART_ followed by the upper-case id.
            // Looking up an unregistered id through Liquid.GetCurrentPartFromId logs an error.
            string key = "CURRENT_PART_" + Chemistry.NitroId.ToUpperInvariant();
            if (!container.state.dict.TryGetValue(key, out TagState part) || part == null) return false;
            bool hadLiquid = part.GetInt() > 0;
            container.state.dict.Remove(key);
            container.modifiedState.dict.Remove(key);
            container.SyncModifiedState();
            return hadLiquid;
        }

        private sealed class Migration
        {
            internal int Items, Orders, Containers, Recipes, RelocatedMods, Recovered, FallbackRefundedMods, Cancelled;
            internal long ItemCredit, OrderCredit, FallbackCredit;
            internal long Total => ItemCredit + OrderCredit + FallbackCredit;

            internal string Summary()
            {
                var lines = new List<string>();
                if (Items > 0) lines.Add(string.Format(G009Texts.Extra("migration_089_refunds"), Items, ItemCredit));
                if (Orders > 0) lines.Add(string.Format(Text.Pick("已取消 {0} 件在途商品，退还 {1} 信用点。",
                    "Cancelled {0} items in transit and refunded {1} credits."), Orders, OrderCredit));
                if (Containers > 0) lines.Add(string.Format(G009Texts.Extra("migration_089_nitro"), Containers));
                AddReturns(lines);
                if (Cancelled > 0) lines.Add(string.Format(Text.Pick("已取消 {0} 笔停用型号预订，声望不变。",
                    "Cancelled {0} reservations for discontinued models without a reputation penalty."), Cancelled));
                if (Contracts.Load() != null) lines.Add(G009Texts.Extra("migration_089_contracts_kept"));
                return lines.Count == 0 ? G009Texts.Extra("migration_089_intro") : string.Join("\n", lines.ToArray());
            }

            internal void AddReturns(List<string> lines)
            {
                if (Recovered > 0) lines.Add(string.Format(
                    Text.Russian() ? "В магазин возвращено предметов из снятого с продажи снаряжения: {0}." :
                    Text.French() ? "Objets récupérés dans le matériel retiré et remis en boutique : {0}." :
                    Text.Japanese() ? "廃止された装備から取り出したアイテムを {0} 個、店に戻しました。" :
                    Text.Spanish() ? "Objetos recuperados del equipo retirado y devueltos a la tienda: {0}." :
                    Text.Chinese() ? "已从下架物品中取出 {0} 件物品并放回店内。" :
                    "Returned {0} items from discontinued equipment to the shop.", Recovered));
                if (RelocatedMods > 0) lines.Add(string.Format(G009Texts.Extra("migration_089_unmounted"), RelocatedMods));
                if (FallbackRefundedMods > 0) lines.Add(string.Format(G009Texts.Extra("migration_089_unmounted_refund"),
                    FallbackRefundedMods, FallbackCredit));
            }
        }

        private static bool Removed(GameItem item)
        {
            return item == null || (item is GameItemElement element && element.IsDestroyed());
        }

        // The game's load path adds this separate inventory after GetAllItems.
        // Only consider the retiring ids here; leave other parked items alone.
        private static void AddParked(List<GameItem> all, Predicate<string> retired)
        {
            foreach (var item in HiddenStashHelper.GetParkedItems())
                if (!Removed(item) && item.identifier != null && retired(item.identifier) && PlayerItem(item) && !all.Contains(item))
                    all.Add(item);
        }

        internal static bool PlayerItem(GameItem item)
        {
            // A part in a customer's gun can have its own ownership flag.
            for (var current = item; current != null; current = current.parentInventory?.GetParentItem())
                if (!GeneralHelper.IsItemOwned(current) || current.IsTag(Repair.ServiceTag) ||
                    GunHelper.IsServiceGun(current) || current.IsTag(LincolnItems.QuestLoanTag)) return false;
            return true;
        }

        private static void Detach(Mounting.Move move)
        {
            if (move.From == null || move.Item.parentInventory != move.From || !move.From.childItems.Contains(move.Item) ||
                !move.Detach() || move.Item.parentInventory != null || move.From.childItems.Contains(move.Item))
                throw new InvalidOperationException("Cannot detach " + move.Item.identifier);
            Mounting.ClearSlotUid(move.Item);
        }

        // Expel calls the item and inventory before unlinking. UncheckedAccept
        // calls the inventory before linking. A fault in one of those callbacks
        // must not prevent the very same operation during rollback. Keep normal
        // transfers unchanged and isolate only this item's recovery call.
        private sealed class RollbackCallback : IDisposable
        {
            private readonly Func<SlotCallback> read;
            private readonly Action<SlotCallback> write;
            private readonly SlotCallback original, guarded;

            internal RollbackCallback(GameItem item, GameInventory inventory, Func<SlotCallback> read, Action<SlotCallback> write)
            {
                this.read = read;
                this.write = write;
                original = read();
                if (original == null) return;
                guarded = (x, inv, marker) =>
                {
                    // Restore the delegate first so reentrant calls and changes
                    // to the subscription see the original callback.
                    Dispose();
                    try { original(x, inv, marker); }
                    catch (Exception e) when (x == item && inv == inventory)
                    {
                        GunsmithMod.Warn("Restoring " + item.identifier + " uid=" + item.uniqueId + ": " + e.Message);
                    }
                };
                write(guarded);
            }

            public void Dispose()
            {
                if (guarded != null && ReferenceEquals(read(), guarded)) write(original);
            }
        }

        private static void Restore(Mounting.Move move)
        {
            GameItem item = move.Item;
            if (Removed(item) || item.unitCount <= 0) return; // Already merged into a stack.
            GameInventory current = item.parentInventory;
            if (current != null && current != move.From)
            {
                try
                {
                    using (new RollbackCallback(item, current, () => item.onSlotRemoveItemFunc, cb => item.onSlotRemoveItemFunc = cb))
                    using (new RollbackCallback(item, current, () => current.onSlotRemoveItemFunc, cb => current.onSlotRemoveItemFunc = cb))
                        current.Expel(item);
                }
                catch (Exception e) { GunsmithMod.Warn("Undoing transfer of " + item.identifier + ": " + e.Message); }
                if (item.parentInventory != null || current.childItems.Contains(item))
                    throw new InvalidOperationException("Cannot reverse transfer of " + item.identifier);
            }

            // A late notification can throw after either link has changed.
            // Inspect both sides before attempting another insertion.
            var source = move.From;
            if (item.parentInventory == null)
            {
                if (source == null || source.childItems.Contains(item) ||
                    (source is GameSlotInventory slot && slot.childItem != null))
                    throw new InvalidOperationException("Original slot unavailable for " + item.identifier);
                try
                {
                    item.modifiedShape = move.Before.Clone();
                    using (new RollbackCallback(item, source, () => source.onSlotAddItemFunc, cb => source.onSlotAddItemFunc = cb))
                        source.UncheckedAccept(item);
                }
                catch (Exception e) { GunsmithMod.Warn("Reattaching " + item.identifier + ": " + e.Message); }
            }
            if (source == null || item.parentInventory != source || !source.childItems.Contains(item))
                throw new InvalidOperationException("Cannot restore " + item.identifier + " uid=" + item.uniqueId);
            // Slot callbacks can stamp or clear the logical mount during the move.
            try { Mounting.SetSlotUid(item, move.OldUid); }
            finally { item.modifiedShape = move.Before; }
        }

        // Keep every slot, including slots in nested containers, alive until all
        // returns for this one parent have succeeded. A later sibling can fail
        // after earlier siblings have occupied the parent's former cells.
        private sealed class Returns
        {
            private readonly List<Mounting.Move> moves = new List<Mounting.Move>();
            private readonly List<KeyValuePair<GameItem, long>> overflow = new List<KeyValuePair<GameItem, long>>();
            internal Mounting.Move Parent;

            internal void ReleaseParent()
            {
                if (Parent == null) return;
                Detach(Parent);
                Parent = null;
            }

            internal Mounting.Move Remember(GameItem item)
            {
                var move = new Mounting.Move(item);
                moves.Add(move);
                return move;
            }

            internal void Defer(GameItem item, long value)
            {
                overflow.Add(new KeyValuePair<GameItem, long>(item, value));
            }

            internal void Commit(Migration report)
            {
                foreach (var pair in overflow)
                {
                    FinishRemoval(pair.Key);
                    report.FallbackCredit += pair.Value;
                    ++report.FallbackRefundedMods;
                }
            }

            internal void Rollback(EmporiumEntry store)
            {
                Exception failure = null;
                for (int i = moves.Count - 1; i >= 0; --i)
                {
                    try { Restore(moves[i]); }
                    catch (Exception e)
                    {
                        GunsmithMod.Warn("Migration rollback: " + e.Message);
                        failure = e;
                    }
                }
                var reachable = new HashSet<GameItem>(ItemShapes.CollectAllStoreItems(store));
                foreach (var move in moves)
                    if (!Removed(move.Item) && move.Item.unitCount > 0 && !reachable.Contains(move.Item))
                        throw new InvalidOperationException("Unreachable after rollback: " + move.Item.identifier +
                            " uid=" + move.Item.uniqueId, failure);
                if (failure != null) throw new InvalidOperationException("Incomplete migration rollback", failure);
            }
        }

        private static void FinishRemoval(GameItem item)
        {
            if (item.parentInventory != null || item.FindAllChildItems().Count != 0)
                throw new InvalidOperationException("Cannot remove linked item " + item.identifier);
            try { item.Destroy(); }
            catch (Exception e) when (Removed(item))
            {
                GunsmithMod.Warn("Cleanup after removing " + item.identifier + ": " + e.Message);
            }
            if (!Removed(item)) throw new InvalidOperationException("Cannot remove " + item.identifier);
        }

        private static void Retire(EmporiumEntry store, GameItem item, int fallback, Migration report)
        {
            if (!PlayerItem(item) || item.FindAllChildItems().Exists(child => !PlayerItem(child))) return;
            long credit = Refund(item, fallback);
            int units = Math.Max(1, item.unitCount);
            var returns = new Returns();
            returns.Parent = returns.Remember(item);
            var parts = GraphUtils.FindChildrenType<GameItem>(item);
            try
            {
                foreach (var child in parts) Detach(returns.Remember(child));
                // When the original inventory has a pre-insertion callback, keep
                // the parent rooted unless its cells are actually needed.
                if (returns.Parent.From?.onSlotAddItemFunc == null) returns.ReleaseParent();
                if (item.FindAllChildItems().Count != 0)
                    throw new InvalidOperationException("Contents remain in " + item.identifier);
                foreach (var part in parts) ReturnPart(store, part, report, returns, true);
                returns.ReleaseParent();
                returns.Commit(report);
                FinishRemoval(item);
            }
            catch
            {
                returns.Rollback(store);
                throw;
            }
            report.Items += units;
            report.ItemCredit += credit;
        }

        private static void ReturnPart(EmporiumEntry store, GameItem part, Migration report)
        {
            var returns = new Returns();
            try
            {
                ReturnPart(store, part, report, returns, false);
                returns.Commit(report);
            }
            catch
            {
                returns.Rollback(store);
                throw;
            }
        }

        private static void ReturnPart(EmporiumEntry store, GameItem part, Migration report, Returns returns, bool recovered)
        {
            if (Removed(part)) return;
            long value = Refund(part, 0);
            if (part.parentInventory != null) Detach(returns.Remember(part));
            if (TryReturn(store, part, returns))
            {
                if (recovered) ++report.Recovered;
                else ++report.RelocatedMods;
                return;
            }
            foreach (var child in GraphUtils.FindChildrenType<GameItem>(part))
                ReturnPart(store, child, report, returns, recovered);
            returns.Defer(part, value);
        }

        private static SlotMarker FindReturnSlot(GameInventory destination, GameItem part)
        {
            var marker = destination.TryFindOneValidInventorySlot(part);
            if (marker != null && marker.item == part && marker.numTransfer >= part.unitCount &&
                marker.inventory == destination && (marker.targetItem == null ||
                (part.contentWindow == null && marker.targetItem.parentInventory == destination && PlayerItem(marker.targetItem))))
                return marker;
            if (!destination.MayHaveValidInventorySlot(part)) return null;
            var at = Mounting.Locate(destination, part, null, new List<GameItem>(), null);
            return at == null ? null : new SlotMarker { item = part, inventory = destination, itemGridShape = at, numTransfer = part.unitCount };
        }

        private static bool TryReturn(EmporiumEntry store, GameItem part, Returns returns)
        {
            Exception failure = null;
            // The front counter is cleared on departure and at EndNight, before SaveGame.
            foreach (GameInventory destination in new GameInventory[] { store.invElement, store.backInvinvElement })
            {
                if (destination == null || destination.IsInsertLocked()) continue;
                GameItem stack = null;
                int units = part.unitCount, previous = 0;
                bool releasing = false;
                try
                {
                    var marker = FindReturnSlot(destination, part);
                    if (marker == null && returns.Parent?.From == destination)
                    {
                        // Probe the same inventory again before considering the
                        // next destination. A failed removal must abort the batch.
                        releasing = true;
                        returns.ReleaseParent();
                        releasing = false;
                        marker = FindReturnSlot(destination, part);
                    }
                    if (marker == null) continue;
                    stack = marker.targetItem;
                    previous = stack?.unitCount ?? 0;
                    marker.TryAcceptOnce(units);
                    if (part.parentInventory == null && part.unitCount > 0)
                        failure = new InvalidOperationException("Could not insert " + part.identifier);
                }
                catch (Exception e) when (!releasing)
                {
                    failure = e;
                    GunsmithMod.Warn("Returning " + part.identifier + ": " + e.Message);
                }
                // UncheckedAccept and stack callbacks may throw after committing.
                // Never attempt a second insertion or pay for units already moved.
                if (part.unitCount == 0 || Removed(part))
                {
                    if (Removed(stack) || stack.parentInventory != destination || !destination.childItems.Contains(stack) ||
                        !PlayerItem(stack) || stack.unitCount - previous != units || part.parentInventory != null)
                        throw new InvalidOperationException("Cannot verify stack transfer of " + part.identifier);
                    if (!Removed(part)) part.Destroy();
                    return true;
                }
                var actual = part.parentInventory;
                if (actual != null)
                {
                    if ((actual == store.invElement || actual == store.backInvinvElement) &&
                        actual.childItems.Contains(part) && PlayerItem(part)) return true;
                    throw new InvalidOperationException("Unexpected placement of " + part.identifier);
                }
            }
            // Technical failures must not be mistaken for a full shop.
            if (failure != null) throw new InvalidOperationException("Cannot return " + part.identifier, failure);
            return false;
        }

        // Earlier 0.8.9 saves can already have the phase marker without having
        // traversed the parked stash. Never replay orders, deposits or store-wide
        // migration. DoneKey still contains the steps from before this load.
        private static string RecoverParked()
        {
            if (Array.IndexOf((ModHelper.GetModData(GunsmithMod.ModId, DoneKey, "") ?? "").Split(';'), PhaseOne) < 0 ||
                ModHelper.GetModData(GunsmithMod.ModId, FirstKey, "") == BeforeRecords) return null;
            var all = HiddenStashHelper.GetParkedItems();
            if (!all.Exists(item => !Removed(item) && HiddenStashHelper.IsInStash(item))) return null;
            // GetPlacedServiceGun only sees the two counters. Protect a binding
            // even when the item has moved or the order still has the saved UID.
            var store = PlayerStore.Instance;
            var assigned = new HashSet<GameItem>();
            var assignedIds = new HashSet<int>();
            void Protect(StoreClient client)
            {
                var order = client?.gunOrderData;
                if (order == null || !order.isServiceOrder) return;
                var bound = ModReflect.Get<GameItem>(order, "serviceGun");
                if (Removed(bound)) return;
                assigned.Add(bound);
                if (bound.uniqueId > 0) assignedIds.Add(bound.uniqueId);
            }
            Protect(store.currentClientInstance?.GetClientBlueprint());
            Protect(store.lastVisitedClient?.GetClientBlueprint());
            var manager = store.storeClientManager;
            if (manager?.clientStack != null)
                foreach (var client in manager.clientStack) Protect(client);
            if (manager?.chemicalFeedbackStack != null)
                foreach (var client in manager.chemicalFeedbackStack) Protect(client);
            all.RemoveAll(item =>
            {
                if (Removed(item) || !HiddenStashHelper.IsInStash(item) || !PlayerItem(item)) return true;
                for (var current = item; current != null; current = current.parentInventory?.GetParentItem())
                    if (assigned.Contains(current) || assignedIds.Contains(current.uniqueId) ||
                        Repair.LockedForDisassembly(current) || GeneralHelper.IsItemLocked(current) ||
                        (current != item && ExternalDefinition(current))) return true;
                return false;
            });
            return all.Count == 0 ? null : MigrateTo089(all);
        }

        private static bool ExternalDefinition(GameItem item)
        {
            if (!item.IsTag("MOD_ID_TAG")) return false;
            string id = item.GetTagReadonly("MOD_ID_TAG").GetString();
            return !string.IsNullOrEmpty(id) && id != GunsmithMod.ModId && id != AddOn2077.ModId;
        }

        // Keep the single direct Resolve call in this method. Compatibility
        // patches intercept this call site, not every use of Mounting.Resolve.
        private static string MigrateTo089(List<GameItem> parked)
        {
            var store = PlayerStore.Instance;
            var entry = EmporiumEntry.Instance;
            if (entry == null || store == null) throw new InvalidOperationException("Store unavailable");
            var retired = RefundValues();
            var report = new Migration();
            var phoneValues = parked == null ? new Dictionary<string, int>(retired, StringComparer.Ordinal) : null;
            var all = parked ?? ItemShapes.CollectAllStoreItems(entry);
            if (parked != null)
                foreach (var id in TakenOutItemIds()) retired[id] = 0;
            var owned = new HashSet<GameItem>();
            foreach (var item in all)
            {
                if (Removed(item)) continue;
                if (PlayerItem(item)) owned.Add(item);
                if (phoneValues != null && item.identifier != null && phoneValues.TryGetValue(item.identifier, out int price) && price <= 0
                    && item.unitValue > 0 && owned.Contains(item))
                    phoneValues[item.identifier] = (int)Math.Min(item.unitValue, int.MaxValue);
            }
            // Containers and legacy weapons may still have live contents in a save.
            // Work from the leaves so that a retired child is never refunded twice.
            all.Sort((a, b) => ItemShapes.NestingDepth(b).CompareTo(ItemShapes.NestingDepth(a)));
            try
            {
                foreach (GameItem item in all)
                {
                    if (Removed(item)) continue;
                    if (parked != null)
                    {
                        if (item.identifier != null && retired.TryGetValue(item.identifier, out int value) &&
                            HiddenStashHelper.IsInStash(item) && owned.Contains(item) && !ExternalDefinition(item) &&
                            !item.FindAllChildItems().Exists(child => !owned.Contains(child) || ExternalDefinition(child)))
                            Retire(entry, item, value, report);
                        continue;
                    }
                    if (!owned.Contains(item) && HiddenStashHelper.IsInStash(item)) continue;
                    if (RemoveRetiredLiquid(item))
                    {
                        WaterHelper.UpdateContainerGoodType(item);
                        WaterHelper.UpdateWaterBottleSound(item);
                        item.Validate();
                        ++report.Containers;
                    }
                    if (!owned.Contains(item)) continue;
                    if (CleanRecipe(item, retired)) ++report.Recipes;
                    if (item.identifier == null || !retired.TryGetValue(item.identifier, out int fallback)) continue;
                    Retire(entry, item, fallback, report);
                }
                foreach (GameItem gun in all)
                {
                    if (Removed(gun) || !owned.Contains(gun) || !G009Data.TryGetHost(gun.identifier, out var h)
                        || !h.IsFirearm || gun.IsTag("GUN_FRAME_TAG")) continue;
                    if (parked != null && (!HiddenStashHelper.IsInStash(gun) || !PlayerItem(gun) ||
                        ExternalDefinition(gun) || gun.contentWindow == null)) continue;
                    if (gun.FindAllChildItems().Exists(part => !owned.Contains(part)))
                    {
                        // Refresh also resolves and stamps the mounted parts.
                        owned.Remove(gun);
                        continue;
                    }
                    Mounting.Resolve(gun, true, parked == null, out var rejected);
                    bool changed = false;
                    foreach (var mod in rejected)
                    {
                        if (Removed(mod) || mod.parentInventory?.GetParentItem() != gun || !PlayerItem(mod)) continue;
                        if (parked != null && (!owned.Contains(mod) || !HiddenStashHelper.IsInStash(mod) ||
                            ExternalDefinition(mod) || !Mounting.TryGetPartCode(mod, out _) ||
                            mod.FindAllChildItems().Exists(ExternalDefinition))) continue;
                        ReturnPart(entry, mod, report);
                        changed = true;
                    }
                    if (parked != null && changed) Mounting.Refresh(gun);
                }
                if (parked != null)
                {
                    var lines = new List<string>();
                    if (report.Items > 0) lines.Add(string.Format(
                        Text.Russian() ? "Из тайника удалено устаревших предметов: {0}. Возвращено кредитов: {1}." :
                        Text.French() ? "Objets retirés de la cache : {0}. Crédits remboursés : {1}." :
                        Text.Japanese() ? "隠し収納から廃止されたアイテムを {0} 個取り除き、{1} クレジットを返金しました。" :
                        Text.Spanish() ? "Objetos retirados del escondite: {0}. Créditos reembolsados: {1}." :
                        Text.Chinese() ? "已从垃圾场暗格中移除 {0} 件停用物品，退还 {1} 信用点。" :
                        "Removed {0} discontinued items from the hidden stash and refunded {1} credits.",
                        report.Items, report.ItemCredit));
                    report.AddReturns(lines);
                    return lines.Count == 0 ? null : string.Join("\n", lines.ToArray());
                }
                // Price incompatible parts against the saved unit value, then
                // recalibrate surviving definitions from leaves to roots.
                foreach (GameItem item in all)
                {
                    if (Removed(item) || !owned.Contains(item)) continue;
                    Items.RefreshSavedDefinition(item);
                    if (G009Data.TryGetHost(item.identifier, out var host) && host.IsFirearm)
                        Mounting.Refresh(item);
                }

                int markup = Difficulty.Rules != null ? Difficulty.Rules.retiredSupplierMarkup : 15;
                foreach (var pair in phoneValues)
                {
                    int n = Phone.RemoveOrders(pair.Key);
                    if (n <= 0) continue;
                    report.Orders += n;
                    report.OrderCredit += n * (long)Math.Ceiling(pair.Value * Phone.PriceFactor * (100 + markup) / 100.0);
                }
                string orders = ModHelper.GetModData(GunsmithMod.ModId, LincolnOrdersKey, "");
                string kept = FilterOrders(orders, retired, out long returned, out int removed);
                if (removed != 0)
                {
                    ModHelper.SetModData(GunsmithMod.ModId, LincolnOrdersKey, kept);
                    report.Orders += removed;
                    report.OrderCredit += returned;
                }
                var excluded = new HashSet<string>();
                foreach (string code in G009Data.ExcludedWeaponCodes) excluded.Add("gse_" + code.ToLowerInvariant());
                report.Cancelled = Reservations.CancelGuns(excluded, out int deposits);
                GunsmithMod.Log("0.8.9 migration: " + report.Cancelled + " reservations, deposits " + deposits);
            }
            finally
            {
                // Completed removals are absent on retry if a later operation failed.
                if (report.Total > 0) store.ModCash((int)Math.Min(int.MaxValue, report.Total), true);
                GunsmithMod.Log((parked == null ? "0.8.9 migration: items " : "0.8.9 parked recovery: items ") +
                    report.Items + " (" + report.ItemCredit +
                    "), orders " + report.Orders + " (" + report.OrderCredit + "), containers " + report.Containers +
                    ", recipes " + report.Recipes + ", relocated " + (report.RelocatedMods + report.Recovered) +
                    ", overflow " + report.FallbackRefundedMods + " (" + report.FallbackCredit + "), credits " + report.Total);
            }
            return report.Summary();
        }

        internal const string UpdateWindowId = "gse_update_notice";

        internal static void ShowUpdatePopup(string version, string details)
        {
            string message = string.Format(Text.Pick("枪匠拓展已更新到 {0}：{1}", "Gunsmith Expansion updated to {0}: {1}"), version, details);
            CustomUIManager manager = CustomUIManager.Instance;
            if (manager == null)
            {
                if (StoreUIManager.Instance != null)
                    StoreUIManager.Instance.Notify(message, "default");
                return;
            }
            if (manager.IsOpen(UpdateWindowId))
                manager.CloseWindow(UpdateWindowId);
            string layer = StoreUIManager.Instance != null ? "meta" : "menu";
            CustomUIBuilder b = manager.CreateWindow(UpdateWindowId, Text.Pick("枪匠拓展", "Gunsmith Expansion"), layer);
            b.SetSize(760f, 320f).Center().SetCloseOnEscape(true);
            b.AddLabel(message, "body");
            if (b.Last != null)
            {
                if (b.Last.text != null)
                    b.Last.text.enableWordWrapping = true;
                b.Last.SetPreferredSize(700f, 180f);
            }
            b.AddSpace(8f);
            b.BeginRow(12f, TextAnchor.MiddleCenter);
            b.AddFlexibleSpace();
            b.AddButton(Text.Pick("好的。", "Okay."), () =>
            {
                if (CustomUIManager.Instance != null && CustomUIManager.Instance.IsOpen(UpdateWindowId))
                    CustomUIManager.Instance.CloseWindow(UpdateWindowId);
            }, "ok");
            if (b.Last != null)
                b.Last.SetFixedWidth(180f);
            b.AddFlexibleSpace();
            b.End();
            CustomUIWindow window = b.Show();
            if (window != null)
                window.BringToFront();
        }

        private static string Today()
        {
            try
            {
                return StoreStation.GetDayCounter().ToString(CultureInfo.InvariantCulture);
            }
            catch (Exception)
            {
                return "?";
            }
        }

        // A one-time thing the store got, so that a later update can tell.
        internal static void Given(string what)
        {
            ModHelper.SetModDataBool(GunsmithMod.ModId, GivenPrefix + what, true);
        }

        internal static void OnNewGame()
        {
            string version = GunsmithMod.Version;
            ModHelper.SetModData(GunsmithMod.ModId, VersionKey, version);
            ModHelper.SetModData(GunsmithMod.ModId, FirstKey, version);
            ModHelper.SetModData(GunsmithMod.ModId, HistoryKey, version + "@" + Today());
            var done = new List<string>();
            foreach (Step step in Steps)
                done.Add(step.Id);
            ModHelper.SetModData(GunsmithMod.ModId, DoneKey, string.Join(";", done.ToArray()));
            GunsmithMod.Log("save record: new game on " + version);
        }

        // Subscribed first of the load hooks (GunsmithMod.OnEnable): the others write this mod's data, which tells a save that held it before.
        internal static void OnGameLoaded()
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            try
            {
                if (!PlayerStore.HasInstance)
                    return;
                string version = GunsmithMod.Version;
                string last = ModHelper.GetModData(GunsmithMod.ModId, VersionKey, null);
                if (last == null)
                {
                    string first = ModHelper.GetModDataKeys(GunsmithMod.ModId).Count > 0 ? BeforeRecords : version;
                    ModHelper.SetModData(GunsmithMod.ModId, FirstKey, first);
                    if (first == BeforeRecords)
                        ModHelper.SetModData(GunsmithMod.ModId, HistoryKey, first);
                }
                // The steps are for saves that had the record before this load (final-strategy 295): a save from before 0.7 gets its record now
                // and goes through no step, as does a save this mod was just added to. Until T-013 this read the first version and ran the
                // steps for the saves from before 0.7 only; the list was empty, so nothing ran either way.
                bool heldMod = last != null;
                var done = new List<string>((ModHelper.GetModData(GunsmithMod.ModId, DoneKey, "") ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
                var told = new List<string>();
                foreach (Step step in Steps)
                {
                    if (done.Contains(step.Id))
                        continue;
                    if (!step.ForSavesWithMod || heldMod)
                    {
                        try
                        {
                            string line = step.Run();
                            if (!string.IsNullOrEmpty(line))
                                told.Add(line);
                            GunsmithMod.Log("save record: update step " + step.Id + " run");
                        }
                        catch (Exception e)
                        {
                            // Retry in order. Later steps may otherwise change the
                            // saved prices or remove a parent needed on retry.
                            GunsmithMod.Warn("save record: update step " + step.Id + ": " + e.Message);
                            break;
                        }
                    }
                    done.Add(step.Id);
                }
                ModHelper.SetModData(GunsmithMod.ModId, DoneKey, string.Join(";", done.ToArray()));
                if (last != version)
                {
                    string history = ModHelper.GetModData(GunsmithMod.ModId, HistoryKey, "");
                    string entry = version + "@" + Today();
                    ModHelper.SetModData(GunsmithMod.ModId, HistoryKey, string.IsNullOrEmpty(history) ? entry : history + ";" + entry);
                    ModHelper.SetModData(GunsmithMod.ModId, VersionKey, version);
                    GunsmithMod.Log("save record: was " + (last ?? "without a record") + ", now " + version + "; history " + ModHelper.GetModData(GunsmithMod.ModId, HistoryKey, ""));
                }
                if (told.Count > 0)
                    ShowUpdatePopup(version, string.Join("\n\n", told.ToArray()));
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("save record: " + e.Message);
            }
        }
    }

    // A missing directory entry decodes as an empty item with the original id.
    // Restore its old storage topology only while reading the save, until the
    // migration has recovered the contents. No retired factory is registered.
    [HarmonyPatch(typeof(ItemDirectory), nameof(ItemDirectory.CreateEmptyItem), new[] { typeof(string) })]
    internal static class LegacyStoragePatch
    {
        private static void Postfix(string identifier, GameItem __result)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode || !SaveManager.IsDecoding || __result == null || __result.contentWindow != null) return;
            if (identifier == "gse_reloader")
                __result.SetContentWindow(MachinePrinter.CreateMachineInventoryWindow(8, 8, true, true, 5).Item1);
            // W045 and W122 used the same eight native panels. W132 had no slots.
            else if (identifier == "gse_w020" || identifier == "gse_w057" ||
                identifier == "gse_w045" || identifier == "gse_w122")
                __result.SetContentWindow(GunModHelper.CreateGunModWindow(true, true, 5).Item1);
        }
    }
}
