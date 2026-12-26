using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;

namespace GunsmithExpansion
{
    // PlayerStore decodes counter items independently of the F5 customer graph.
    // After a fallback an old repair gun can remain on either counter.
    // Never infer a missing owner merely from currentClientInstance being null:
    // F5 restores customers later, in the shutter update.
    internal static class F5ServiceGunRecovery
    {
        // Both versions use the Plus ID for snap.* and the original F5 ID for save.*.
        const string Plus = "F5SnapshotSave";
        const string Legacy = "F5ForceSave";

        sealed class Load
        {
            internal PlayerStore Store;
            internal EmporiumEntry Entry;
            internal int Slot, Day;
            internal bool InUpdate, Completed;
            internal string Graph, Front;
            internal StoreClient FreshRepair;
            internal readonly Dictionary<GameItem, int> Seen = new Dictionary<GameItem, int>();
        }

        static Load load;

        static bool Enabled()
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return false;
            foreach (var mod in ModLoader.Mods)
            {
                if (mod?.Instance == null || !mod.IsEnabled || mod.Manifest?.ModVersion == null) continue;
                var manifest = mod.Manifest;
                if ((manifest.ID == Legacy && manifest.ModVersion.StartsWith("2.", StringComparison.Ordinal)) ||
                    (manifest.ID == Plus && manifest.ModVersion.StartsWith("0.", StringComparison.Ordinal))) return true;
            }
            return false;
        }

        static bool SameLoad(Load s)
        {
            return s != null && s.Entry != null && ReferenceEquals(s.Entry, EmporiumEntry.Instance) &&
                ReferenceEquals(s.Store, PlayerStore.Instance) && s.Store.saveSlotId == s.Slot &&
                StoreStation.Instance != null && StoreStation.Instance.dayCounter == s.Day && Enabled();
        }

        static bool CustomerGun(GameItem item)
        {
            return item != null && !(item is GameItemElement element && element.IsDestroyed()) &&
                Faults.IsModGun(item) && item.IsTag(Repair.ServiceTag) && GunHelper.IsServiceGun(item) &&
                !GeneralHelper.IsItemOwned(item) && !GeneralHelper.IsItemEffectivelyOwned(item);
        }

        static void Capture(Load s, GameGridInventory counter, string front = null)
        {
            if (counter == null) return;
            foreach (GameItem item in counter.childItems)
            {
                if (!CustomerGun(item) || item.parentInventory != counter || s.Seen.ContainsKey(item)) continue;
                // Only accept items added during the late event if the legacy
                // front counter record contains their saved ID.
                if (front != null && !front.Contains("\"uniqueId\":" +
                    item.uniqueId.ToString(CultureInfo.InvariantCulture) + ",")) continue;
                // Keep a guard for uncertain cases. A zero ID cannot be returned
                // later even if a migration moved the attachment in the meantime.
                s.Seen[item] = HasAssets(item) ? 0 : item.uniqueId;
            }
        }

        [HarmonyPatch(typeof(ModHook), "FireOnGameLoadedLate")]
        static class Read
        {
            // Capture both native inventories before F5 consumes the keys. Older saves
            // can also restore the front counter during this event (see Postfix).
            static void Prefix()
            {
                load = null;
                if (!Enabled()) return;
                var store = PlayerStore.Instance;
                var entry = EmporiumEntry.Instance;
                var station = StoreStation.Instance;
                if (store == null || entry == null || station == null ||
                    store.storeState != PlayerStore.StoreState.OPEN) return;
                int day = station.dayCounter;
                string d = day.ToString(CultureInfo.InvariantCulture);
                string state = ((int)store.storeState).ToString(CultureInfo.InvariantCulture);
                if (ModHelper.GetModData(Plus, "snap.day", "") != d ||
                    ModHelper.GetModData(Plus, "snap.state", "") != state ||
                    ModHelper.GetModData(Legacy, "save.day", "") != d ||
                    ModHelper.GetModData(Legacy, "save.state", "") != state ||
                    !ModHelper.HasModData(Plus, "snap.graph")) return;
                var s = new Load {
                    Store = store, Entry = entry, Day = day, Slot = store.saveSlotId,
                    Front = ModHelper.GetModData(Legacy, "save.frontCounter", "")
                };
                Capture(s, entry.backInvinvElement);
                Capture(s, entry.frontInvinvElement);
                if (s.Seen.Count == 0 && string.IsNullOrEmpty(s.Front)) return;
                string queue = ModHelper.GetModData(Legacy, "save.customerQueue", "");
                string format = ModHelper.GetModData(Plus, "snap.format", "");
                if (queue != null && queue.StartsWith("v1|" + Certificates.ClientId + ";", StringComparison.Ordinal)
                    && (format == "3" || format == "4"))
                {
                    string graph = ModHelper.GetModData(Plus, "snap.graph", "");
                    if (graph != null && graph.StartsWith("H\tF5SnapshotSave\t" + format + "\n", StringComparison.Ordinal))
                        s.Graph = graph;
                }
                load = s;
            }

            static void Postfix()
            {
                var s = load;
                if (!SameLoad(s)) return;
                if (!string.IsNullOrEmpty(s.Front)) Capture(s, s.Entry.frontInvinvElement, s.Front);
                s.Front = null;
                if (s.Seen.Count == 0) load = null;
            }
        }

        // The legacy queue calls this factory. A reconstructed exact customer
        // doesn't go through it. Also require that the same newly created object
        // was actually inserted as the first waiting customer by this update.
        [HarmonyPatch(typeof(StoreClientListDict), nameof(StoreClientListDict.CreateStoreClient))]
        static class Factory
        {
            static void Postfix(StoreClient __result)
            {
                var s = load;
                if (s != null && s.InUpdate && s.FreshRepair == null &&
                    __result?.identifier == Certificates.ClientId && RepairOrders.IsRepairOrder(__result.gunOrderData))
                    s.FreshRepair = __result;
            }
        }

        // Format 3 and 4 records are tab-separated; line breaks in data are escaped.
        // A placed item is "O id g type uid". Preserve exact references. A graph
        // rejected for an incompatible module cannot be applied by GraphReader.
        static bool ExcludesExactBinding(string graph, int uid)
        {
            if (uid <= 0 || string.IsNullOrEmpty(graph)) return false;
            bool queue = false, slots = false, counter = false, referenced = false;
            bool game = false, gunsmith = false, changed = false;
            string id = uid.ToString(CultureInfo.InvariantCulture);
            foreach (string line in graph.Split('\n'))
            {
                if (line.StartsWith("R\tqueue\t", StringComparison.Ordinal) || line == "R\tqueue") queue = true;
                else if (line.StartsWith("R\tqueueSlots\t", StringComparison.Ordinal) || line == "R\tqueueSlots") slots = true;
                else if (line.StartsWith("R\tcounter\t", StringComparison.Ordinal)) counter = true;
                else if (line.StartsWith("O\t", StringComparison.Ordinal) && line.EndsWith("\t" + id, StringComparison.Ordinal))
                {
                    var fields = line.Split('\t');
                    if (fields.Length == 5 && fields[2] == "g") referenced = true;
                }
                else if (line.StartsWith("A\t", StringComparison.Ordinal))
                {
                    var fields = line.Split('\t');
                    if (fields.Length != 4 || !Guid.TryParseExact(fields[3], "N", out var module)) return false;
                    if (fields[2] == "Assembly-CSharp")
                    {
                        if (game) return false;
                        game = true;
                        changed |= module != typeof(StoreClient).Module.ModuleVersionId;
                    }
                    if (fields[2] == "VVittgenstein.GunsmithExpansion")
                    {
                        if (gunsmith) return false;
                        gunsmith = true;
                        changed |= module != typeof(GunsmithMod).Module.ModuleVersionId;
                    }
                }
            }
            // Either a customer and its item were present in a rejected snapshot
            // or a later save already lost both references. Keep ambiguous cases.
            return game && gunsmith && changed && queue && slots && counter == referenced;
        }

        static bool Refers(StoreClient client, GameItem item)
        {
            var bound = client?.gunOrderData?.GetPlacedServiceGun();
            return ReferenceEquals(bound, item) || bound != null && item.uniqueId > 0 && bound.uniqueId == item.uniqueId;
        }

        static bool Linked(Load s, GameItem item)
        {
            var store = s.Store;
            var manager = store.storeClientManager;
            if (manager?.clientStack == null || Refers(store.currentClientInstance?.GetClientBlueprint(), item) ||
                Refers(store.lastVisitedClient?.GetClientBlueprint(), item)) return true;
            foreach (var c in manager.clientStack) if (Refers(c, item)) return true;
            if (manager.chemicalFeedbackStack != null)
                foreach (var c in manager.chemicalFeedbackStack) if (Refers(c, item)) return true;
            return false;
        }

        static bool HasAssets(GameItem gun)
        {
            return gun.IsTag("SERVICE_GUN_PARTS_USED_INT") || gun.IsTag("SERVICE_GUN_REPAIR_VALUE_INT") ||
                gun.ReadTagInt("SERVICE_GUN_PARTS_USED_INT") != 0 || gun.ReadTagInt("SERVICE_GUN_REPAIR_VALUE_INT") != 0 ||
                gun.FindAllChildItems().Count != 0 || GunHelper.GetPlayerParts(gun).Count != 0;
        }

        static bool Untouched(GameItem gun)
        {
            if (gun.unitCount != 1 || ItemPinHelper.IsPinned(gun) || GeneralHelper.IsItemLocked(gun) ||
                Repair.LockedForDisassembly(gun) || gun.IsTag(Faults.ShopRepairedTag) || HasAssets(gun)) return false;
            var faults = Faults.Get(gun);
            if (faults.Count == 0) return false;
            foreach (var state in faults.Values)
                if (state != FaultState.Known && state != FaultState.Hidden) return false;
            return true;
        }

        static bool StillOnCounter(Load s, GameItem gun)
        {
            return CustomerGun(gun) && gun.parentInventory != null &&
                (gun.parentInventory == s.Entry.backInvinvElement || gun.parentInventory == s.Entry.frontInvinvElement);
        }

        static void Finish(Load s)
        {
            var store = s.Store;
            var queue = store.storeClientManager?.clientStack;
            if (queue == null || store.storeState != PlayerStore.StoreState.OPEN ||
                ModHelper.HasModData(Plus, "snap.graph") || ModHelper.HasModData(Legacy, "save.customerQueue")) return;

            // F5 has consumed the save and run its shutter callback. Exact restores
            // and failed factories can leave an unbound gun without a new queue head.
            // Keep checking live bindings before each repair in all three cases.
            s.Completed = true;

            // Only the original, positively identified fallback permits a return.
            if (s.FreshRepair == null || queue.Count == 0 || !ReferenceEquals(queue[0], s.FreshRepair) ||
                store.currentClientInstance != null) return;

            var all = ItemShapes.CollectAllStoreItems(s.Entry);
            foreach (var pair in s.Seen)
            {
                GameItem gun = pair.Key;
                // AddedItemToWeightedArea sets currentNegociatedItem even without
                // a customer. It is a selection, not a service order reference.
                if (!ReferenceEquals(load, s) || !SameLoad(s) || !StillOnCounter(s, gun) ||
                    gun.uniqueId != pair.Value || Linked(s, gun) || store.currentClientInstance != null ||
                    !ExcludesExactBinding(s.Graph, pair.Value) || !Untouched(gun)) continue;
                int count = 0;
                foreach (GameItem other in all) if (other.uniqueId == pair.Value) count++;
                if (count != 1 || !all.Contains(gun) || !gun.parentInventory.childItems.Contains(gun)) continue;

                // GunOrderData.ReleaseServiceGun uses exactly these operations.
                // The lost order no longer exists. No other counter item is touched.
                string name = gun.identifier;
                GunHelper.ReturnPlayerParts(gun);
                gun.Destroy();
                GunsmithMod.Log("F5 returned unbound repair gun " + name + "/" + pair.Value);
            }
        }

        [HarmonyPatch(typeof(StoreShutterButton), "Update")]
        [HarmonyAfter("mod.F5ForceSave", "mod.F5SnapshotSave")]
        static class Shutter
        {
            static void Prefix(StoreShutterButton __instance, out Load __state)
            {
                __state = null;
                var s = load;
                if (s == null || s.Completed || s.InUpdate || __instance != StoreShutterButton.Instance) return;
                if (!SameLoad(s)) { load = null; return; }
                s.InUpdate = true;
                __state = s;
            }

            static void Postfix(Load __state, bool __runOriginal)
            {
                var s = __state;
                if (s == null || !ReferenceEquals(load, s)) return;
                s.InUpdate = false;
                if (!__runOriginal) { s.FreshRepair = null; return; }
                if (!SameLoad(s)) { load = null; return; }
                try { Finish(s); }
                catch (Exception e) { GunsmithMod.Warn("F5 service gun recovery: " + e.Message); }
                finally
                {
                    s.Graph = null;
                    s.FreshRepair = null;
                    if (ReferenceEquals(load, s) && (!s.Completed || !AnyRemaining(s))) load = null;
                }
            }
        }

        static bool AnyRemaining(Load s)
        {
            foreach (var gun in s.Seen.Keys) if (StillOnCounter(s, gun)) return true;
            return false;
        }

        // If the loaded gun carries parts, has been worked on, or has uncertain
        // provenance, leave it for the game's normal dismissal. Never divert a
        // currently valid service call, including a restored one on the same model.
        static bool Protect(GameItem target)
        {
            var s = load;
            return s != null && s.Completed && target != null && s.Seen.ContainsKey(target) &&
                SameLoad(s) && StillOnCounter(s, target) && !Linked(s, target);
        }

        [HarmonyPatch(typeof(Repair), nameof(Repair.Allow))]
        static class CanRepair
        {
            static void Postfix(GameItem target, ref bool? __result)
            {
                if (__result == true && Protect(target)) __result = false;
            }
        }

        [HarmonyPatch(typeof(Repair), nameof(Repair.Handle))]
        static class RepairTarget
        {
            static bool Prefix(GameItem source, GameItem target, ref bool __result)
            {
                if (!Protect(target) || Repair.Allow(source, target) != false) return true;
                __result = true;
                return false;
            }
        }

        [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.RemoveNotOwnedItemFromTable))]
        static class Dismissed
        {
            static void Postfix()
            {
                var s = load;
                if (s != null && s.Completed && (!SameLoad(s) || !AnyRemaining(s))) load = null;
            }
        }
    }
}
