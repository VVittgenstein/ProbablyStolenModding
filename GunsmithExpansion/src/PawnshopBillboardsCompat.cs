using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;

namespace GunsmithExpansion
{
    [HarmonyPatch(typeof(Certificates), "ReplaceCertificate")]
    internal static class PawnshopBillboardsCompat
    {
        private const string ModId = "PawnshopBillboards";
        private static bool warned;

        private sealed class Replacement
        {
            internal Type Core;
            internal Type Manager;
            internal Type Advertising;
            internal GameGridInventory Inventory;
            internal IDictionary Records;
            internal object Placement;
            internal HashSet<int> ExistingIds;
        }

        private static Type NeedType(string name)
        {
            return ModReflect.FindType(ModId + "." + name) ?? throw new MissingMemberException(ModId, name);
        }

        private static bool IsReady(Type core, Type manager)
        {
            return ModReflect.GetStatic<bool>(core, "Enabled")
                && ModReflect.GetStatic<bool>(manager, "CurrentOwner")
                && ModReflect.GetStatic<bool>(manager, "initialized")
                && !ModReflect.GetStatic<bool>(manager, "fault")
                && !ModReflect.GetStatic<bool>(manager, "busy");
        }

        private static void Prefix(int level, out Replacement __state)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) { __state = default; return; }
            __state = null;
            try
            {
                if (!ModHelper.IsModRunning(ModId) || EmporiumEntry.Instance == null)
                    return;

                Type core = NeedType("Core");
                Type manager = NeedType("BillboardManager");
                if (!IsReady(core, manager))
                    return;

                // Match the order used by Certificates.ReplaceCertificate when it chooses the original inventory.
                List<GameItem> owned = EmporiumEntry.Instance.GetAllOwnedItems(false, true);
                GameItem old = owned.Find(item => Certificates.LevelOf(item) > 0);
                if (old == null || old.parentInventory == null)
                    return;

                var inventory = ModReflect.GetStatic<GameGridInventory>(NeedType("HangingStorage"), "Inventory");
                if (!ReferenceEquals(old.parentInventory, inventory) ||
                    !(bool)ModReflect.CallStatic(manager, "IsStored", old))
                    return;

                IDictionary records = ModReflect.GetStatic<IDictionary>(manager, "records");
                object placement = records[old.uniqueId];
                if (placement == null)
                    return;

                string id = Certificates.ItemId(level);
                var existing = new HashSet<int>();
                foreach (GameItem item in owned)
                {
                    if (item?.identifier == id)
                        existing.Add(item.uniqueId);
                }
                foreach (GameItem item in inventory.childItems)
                {
                    if (item?.identifier == id)
                        existing.Add(item.uniqueId);
                }
                __state = new Replacement
                {
                    Core = core,
                    Manager = manager,
                    Advertising = NeedType("HangingAdvertising"),
                    Inventory = inventory,
                    Records = records,
                    Placement = placement,
                    ExistingIds = existing,
                };
            }
            catch (Exception e)
            {
                Warn(e);
            }
        }

        private static void Postfix(int level, Replacement __state)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (__state == null)
                return;
            try
            {
                if (ModHelper.IsModRunning(ModId) && IsReady(__state.Core, __state.Manager))
                    Restore(level, __state);
            }
            catch (Exception e)
            {
                Warn(e);
            }
        }

        private static void Restore(int level, Replacement state)
        {
            string id = Certificates.ItemId(level);
            GameItemElement item = FindNew(state.Inventory.childItems, id, state.ExistingIds);
            if (item == null)
                item = FindNew(EmporiumEntry.Instance.GetAllOwnedItems(false, true), id, state.ExistingIds);
            if (item == null)
                throw new InvalidOperationException("Replacement certificate was not found.");
            if (state.Records.Contains(item.uniqueId))
                return;

            object old = state.Placement;
            object placement = ModReflect.New(old.GetType());
            int orientation = ModReflect.Get<int>(old, "orientation");
            var size = ((int width, int height))ModReflect.CallStatic(state.Manager, "Size", item, orientation);
            ModReflect.Set(placement, "uid", item.uniqueId);
            ModReflect.Set(placement, "id", item.identifier);
            ModReflect.Set(placement, "width", size.width);
            ModReflect.Set(placement, "height", size.height);
            foreach (string field in new[] { "region", "x", "y", "orientation", "flipped" })
                ModReflect.Set(placement, field, ModReflect.Get(old, field));
            int brightness = ModReflect.Get<int>(old, "brightness");
            int lastBrightness = ModReflect.Get<int>(old, "lastBrightness");
            ModReflect.Set(placement, "brightness", brightness);
            ModReflect.Set(placement, "lastBrightness", lastBrightness);

            if (!ReferenceEquals(item.parentInventory, state.Inventory))
            {
                // 1.0.65 returns BillboardMessage? (null on success). Earlier versions return bool.
                object result = ModReflect.CallStatic(state.Manager, "MoveWhole", item, state.Inventory, placement);
                if ((result is bool moved ? !moved : result != null) ||
                    !ReferenceEquals(item.parentInventory, state.Inventory) || !state.Records.Contains(item.uniqueId))
                    throw new InvalidOperationException("The wall storage did not accept the replacement certificate.");
                ModReflect.CallStatic(state.Manager, "UpdateLighting", item, brightness, lastBrightness);
            }
            else
            {
                state.Records.Add(item.uniqueId, placement);
                try
                {
                    // Commit records the placement lighting on the item before capturing it for the save.
                    ModReflect.CallStatic(state.Manager, "Commit");
                }
                catch
                {
                    state.Records.Remove(item.uniqueId);
                    throw;
                }
            }
            ModReflect.SetStatic(state.Manager, "refreshAt", 0f);
            ModReflect.CallStatic(state.Advertising, "Invalidate");
            ClienteleUIManager.Instance?.RefreshUI();
        }

        private static GameItemElement FindNew(List<GameItem> items, string id, HashSet<int> existing)
        {
            GameItemElement match = null;
            foreach (GameItem candidate in items)
            {
                if (!(candidate is GameItemElement item) || item.identifier != id || existing.Contains(item.uniqueId))
                    continue;
                if (match != null && !ReferenceEquals(match, item))
                    throw new InvalidOperationException("Multiple replacement certificates were found.");
                match = item;
            }
            return match;
        }

        private static void Warn(Exception e)
        {
            if (warned)
                return;
            warned = true;
            GunsmithMod.Warn("PawnshopBillboards certificate placement: " + e.Message);
        }
    }
}
