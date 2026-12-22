using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GunsmithExpansion
{
    // Combat Contracts 0.4.24 uses CreateEnemyBase for both previews and loot.
    // Only disposable templates keep the native slots, filters and stat tags.
    [HarmonyPatch]
    internal static class CombatContractsCompat
    {
        private const string Creation = "at CombatContracts.Native.NativeItems.CreateEnemyBase";
        private const string EnemyTemplate = "at CombatContracts.Native.NativeItems.ReadEnemyTemplate";
        private const string Loot = "at CombatContracts.Native.NativeItems.Materialize";
        private const string Restore = "at CombatContracts.Native.NativeItems.RestoreNative";
        private const string RestoreState = "at CombatContracts.Native.NativeItems.RestoreNativeState";
        private const string EnemyTemplateTag = "GSE_CC_ENEMY_TEMPLATE";
        private const string Energy = "power_source_item_energy";
        private const string UseCount = "CURRENT_USE_COUNT_INT";

        private sealed class ItemSnapshot
        {
            internal long UnitValue, LateUnitValue;
            internal List<ItemFeature> Features;
            internal TagSystem StateClone;
        }

        private sealed class PendingEntry
        {
            internal ItemSnapshot GunSnapshot;
            internal readonly Dictionary<GameItem, ItemSnapshot> PartSnapshots = new Dictionary<GameItem, ItemSnapshot>();
            internal readonly List<GameItem> Rejected = new List<GameItem>();
            internal bool SnapshottedBeforeRestore;
        }

        private static readonly Dictionary<GameItem, PendingEntry> PendingLoot = new Dictionary<GameItem, PendingEntry>();
        private static int pendingCount;

        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(GameGunLevels), nameof(GameGunLevels.OnCreated));
            yield return AccessTools.DeclaredMethod(typeof(VanillaMods), nameof(VanillaMods.ApplyStats));
            yield return AccessTools.DeclaredMethod(typeof(VanillaModBindingPatch), "Bind");
        }

        private static bool Prefix(GameItem __0)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode || __0 == null || __0.parentInventory != null ||
                !(__0.IsGameItemType("FIREARM") || __0.IsTag("WEAPON_MOD_TAG")) ||
                !ModHelper.IsModRunning("combat_contracts")) return true;
            string trace = Environment.StackTrace;
            if (!CreatingEnemy(trace)) return true;
            if (__0.IsGameItemType("FIREARM") && HasFrame(trace, EnemyTemplate))
                __0.EnableTag(EnemyTemplateTag, true);
            return false;
        }

        private static bool CreatingEnemy(string trace) => HasFrame(trace, Creation) && !HasFrame(trace, Loot);

        // Mono prints a space before the argument list. Check both boundaries
        // so a method with a longer name cannot match.
        private static bool HasFrame(string trace, string frame)
        {
            int start = 0;
            while ((start = trace.IndexOf(frame, start, StringComparison.Ordinal)) >= 0)
            {
                int end = start + frame.Length;
                if (end < trace.Length && trace[end] == ' ') end++;
                if ((start == 0 || char.IsWhiteSpace(trace[start - 1])) &&
                    end < trace.Length && trace[end] == '(') return true;
                start = end;
            }
            return false;
        }

        private static bool Alive(GameItem item) =>
            item != null && !(item is GameItemElement element && element.IsDestroyed());

        private static ItemSnapshot Snapshot(GameItem item)
        {
            // TagSystem.Clone copies the dictionary but shares each mutable TagState.
            var tags = item.state.Clone();
            foreach (var pair in item.state.dict) tags.dict[pair.Key] = pair.Value.Clone();
            return new ItemSnapshot
            {
                UnitValue = item.unitValue,
                LateUnitValue = item.lateUnitValue,
                Features = new List<ItemFeature>(item.itemFeatures),
                StateClone = tags
            };
        }

        private static PendingEntry Register(GameItem gun)
        {
            if (PendingLoot.TryGetValue(gun, out var entry)) return entry;
            entry = new PendingEntry { GunSnapshot = Snapshot(gun) };
            PendingLoot.Add(gun, entry);
            pendingCount = PendingLoot.Count;
            return entry;
        }

        private static void CaptureMounted(GameItem gun, PendingEntry entry, List<GameItem> children)
        {
            entry.GunSnapshot = Snapshot(gun);
            entry.PartSnapshots.Clear();
            foreach (var part in children)
                if (Alive(part) && part.parentInventory != null && part.IsTag("WEAPON_MOD_TAG"))
                    entry.PartSnapshots[part] = Snapshot(part);
        }

        [HarmonyPatch(typeof(DirectoryMaster), nameof(DirectoryMaster.Item), new[] { typeof(string), typeof(bool) })]
        private static class LootFactoryPatch
        {
            private static void Postfix(GameItem __result)
            {
                if (__result == null || __result.parentInventory != null || GunsmithMod.VanillaReplaceOnlyMode ||
                    !ModHelper.IsModRunning("combat_contracts") || !G009Data.TryGetHost(__result.identifier, out _)) return;
                string trace = Environment.StackTrace;
                if (HasFrame(trace, Creation) && HasFrame(trace, Loot)) Register(__result);
            }
        }

        // Keep rejected parts loose until RestoreNative has matched all serialized identifiers.
        [HarmonyPatch(typeof(GraphUtils), nameof(GraphUtils.TryAcceptAll),
            new[] { typeof(GraphNodeStorage), typeof(GameItem), typeof(int) })]
        private static class LootAttachmentPatch
        {
            // TryAcceptAll replaces a negative amount with item.unitCount before returning.
            private static void Prefix(int amount, out int __state) => __state = amount;

            private static void Postfix(GraphNodeStorage currentNode, GameItem item, int __state, ref int __result)
            {
                if (pendingCount == 0 && __result == 0) return;
                if (!(currentNode is GameItem gun) || item == null || gun.parentInventory != null) return;
                if (__result == 0)
                {
                    if (item.parentInventory != null && PendingLoot.TryGetValue(gun, out var tracked) &&
                        !tracked.SnapshottedBeforeRestore)
                        CaptureMounted(gun, tracked, gun.FindAllChildItems());
                    return;
                }
                if (__state != -1 || item.parentInventory != null || !gun.IsGameItemType("FIREARM") ||
                    GunsmithMod.VanillaReplaceOnlyMode || !ModHelper.IsModRunning("combat_contracts")) return;
                string trace = Environment.StackTrace;
                if (!HasFrame(trace, Creation) || !HasFrame(trace, Loot)) return;
                var entry = Register(gun);
                if (!entry.Rejected.Contains(item)) entry.Rejected.Add(item);
                CaptureMounted(gun, entry, gun.FindAllChildItems());
                __result = 0;
            }
        }

        [HarmonyPatch(typeof(GameItem), nameof(GameItem.FindAllChildItems))]
        private static class RestoreChildrenPatch
        {
            private static void Postfix(GameItem __instance, ref List<GameItem> __result)
            {
                if (pendingCount == 0 || __instance == null || !PendingLoot.TryGetValue(__instance, out var entry) ||
                    GunsmithMod.VanillaReplaceOnlyMode || !ModHelper.IsModRunning("combat_contracts") ||
                    !HasFrame(Environment.StackTrace, Restore)) return;
                if (!entry.SnapshottedBeforeRestore)
                {
                    CaptureMounted(__instance, entry, __result);
                    entry.SnapshottedBeforeRestore = true;
                }
                if (entry.Rejected.Count == 0) return;
                var list = new List<GameItem>(__result);
                foreach (var part in entry.Rejected)
                    if (Alive(part) && !list.Contains(part)) list.Add(part);
                __result = list;
            }
        }

        private static void Release(GameItem gun, PendingEntry entry)
        {
            // Destroy can trigger validation or another destroy on this graph.
            PendingLoot.Remove(gun);
            pendingCount = PendingLoot.Count;
            foreach (var part in entry.Rejected)
                if (Alive(part) && part.parentInventory == null) part.Destroy();
        }

        private static bool FromEnemyTemplate(GameItem gun, PendingEntry entry)
        {
            if (gun.state.dict.ContainsKey(EnemyTemplateTag) || gun.IsTag(EnemyTemplateTag) ||
                entry.Rejected.Count != 0) return true;
            // Older battle saves predate the marker. Only inspect newly materialized vanilla hosts.
            if (!G009Data.TryGetHost(gun.identifier, out var host) || !host.IsVanillaHost || !host.IsFirearm) return false;
            if (gun.unitValue != entry.GunSnapshot.UnitValue ||
                (gun.state.dict.TryGetValue("GUN_FIREPOWER_TAG", out var fp) && fp.GetInt() != host.BareStats[0]))
                return true;
            if (host.Moddable)
                foreach (var part in entry.PartSnapshots.Keys)
                    if (!part.state.dict.ContainsKey(Mounting.SlotUidTag) && !part.state.dict.ContainsKey("GSE_MOD_UID"))
                        return true;
            return false;
        }

        private static bool Changed(ItemSnapshot initial, string key, TagState current)
        {
            if (!initial.StateClone.dict.TryGetValue(key, out var prior)) return true;
            return prior.valueEnabled != current.valueEnabled || prior.valueInt != current.valueInt ||
                prior.valueLong != current.valueLong || prior.valueFloat != current.valueFloat ||
                prior.valueDouble != current.valueDouble || prior.valueBool != current.valueBool ||
                prior.valueString != current.valueString;
        }

        private static void RestoreSnapshot(GameItem item, ItemSnapshot snapshot)
        {
            item.RemoveAllFeature();
            foreach (var feature in snapshot.Features)
            {
                feature.parentItemUniqueId = item.uniqueId;
                item.itemFeatures.Add(feature);
            }
            item.state.dict.Clear();
            foreach (var pair in snapshot.StateClone.dict)
                if (pair.Key != EnemyTemplateTag) item.state.dict.Add(pair.Key, pair.Value);
            item.unitValue = snapshot.UnitValue;
            item.lateUnitValue = snapshot.LateUnitValue;
        }

        private static void RestoreLoadout(GameItem gun, PendingEntry entry)
        {
            bool firearm = gun.IsGameItemType("FIREARM");
            var condition = firearm ? GunFrameHelper.GetCondition(gun) : default;
            bool owned = GeneralHelper.IsItemOwned(gun);
            int amount = gun.unitCount;
            var dynamicTags = new Dictionary<string, TagState>(StringComparer.Ordinal);
            foreach (var pair in gun.state.dict)
                if (pair.Key.StartsWith("combat_contracts.", StringComparison.Ordinal) ||
                    ((pair.Key == Energy || pair.Key == UseCount) && Changed(entry.GunSnapshot, pair.Key, pair.Value)))
                    dynamicTags.Add(pair.Key, pair.Value.Clone());

            foreach (var pair in entry.PartSnapshots)
            {
                var part = pair.Key;
                if (!Alive(part) || part.parentInventory?.GetParentItem() != gun) continue;
                RestoreSnapshot(part, pair.Value);
                part.SyncModifiedState();
            }
            RestoreSnapshot(gun, entry.GunSnapshot);
            if (firearm) GunHelper.SetEquipmentCondition(gun, condition);
            if (amount > 0 && gun.unitCount != amount) gun.SetAmount(amount);
            GeneralHelper.SetItemOwned(gun, owned);
            foreach (var pair in dynamicTags) gun.state.dict[pair.Key] = pair.Value;
            gun.SyncModifiedState();
            if (firearm) GunHelper.UpdateCurrentGunStats(gun);
            if (gun.state.dict.ContainsKey(Energy)) PowerHelper.UpdateEnergyCreditSprite(gun);
        }

        [HarmonyPatch(typeof(GameItemElement), nameof(GameItemElement.Validate))]
        private static class LootValidatePatch
        {
            private static void Prefix(GameItemElement __instance)
            {
                if (pendingCount == 0 || __instance == null || !PendingLoot.TryGetValue(__instance, out var entry)) return;
                string trace = Environment.StackTrace;
                // SetAmount and shape updates call Validate before Materialize finishes adding drop tags.
                if (!HasFrame(trace, Loot) || HasFrame(trace, Creation) || HasFrame(trace, Restore) ||
                    HasFrame(trace, RestoreState) || HasFrame(trace, "at GameItem.SetUnitCount") ||
                    HasFrame(trace, "at GameItem.SetAmount") || HasFrame(trace, "at GameItem.ValidateShapeState")) return;
                Release(__instance, entry);
                bool fromEnemy = FromEnemyTemplate(__instance, entry);
                __instance.state.dict.Remove(EnemyTemplateTag);
                __instance.modifiedState.dict.Remove(EnemyTemplateTag);
                if (fromEnemy) RestoreLoadout(__instance, entry);
            }
        }

        [HarmonyPatch(typeof(GameItemElement), nameof(GameItemElement.Destroy))]
        private static class LootDestroyPatch
        {
            private static void Prefix(GameItemElement __instance)
            {
                if (pendingCount == 0 || __instance == null || !PendingLoot.TryGetValue(__instance, out var entry)) return;
                Release(__instance, entry);
            }
        }
    }
}
