using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;

namespace F5SnapshotSave
{
    // On 1.0.1.5 the game reads the index inside this callback. Mono shares its
    // implementation across reference-type values. A skipped callback supplies no receipt.
    [HarmonyPatch]
    internal static class LegacyIndexReaderPatch
    {
        internal static readonly MethodBase Reader = FindReader();

        private static MethodBase FindReader()
        {
            try
            {
                var type = ModReflect.FindType("SaveFiles+<>c__DisplayClass23_0`1");
                if (type == null || type.DeclaringType != typeof(SaveFiles)) return null;
                return ModReflect.Target(type.MakeGenericType(typeof(object)), "<IndexLoad>b__0", Type.EmptyTypes);
            }
            catch (Exception) { return null; }
        }

        private static bool Prepare() { return Reader != null; }
        private static MethodBase TargetMethod() { return Reader; }
        private static void Prefix() { }

        private static void Postfix(string ___key, object ___defaultValue, bool __runOriginal)
        {
            var call = LegacyIndex.Current;
            if (__runOriginal && call != null && ___key == call.Key && call.Sentinel != null &&
                ReferenceEquals(___defaultValue, call.Sentinel)) call.MarkReadExecuted();
        }
    }

    [HarmonyPatch(typeof(SaveFiles), nameof(SaveFiles.IndexDeleteKey))]
    internal static class LegacyIndexDeletePatch
    {
        private static void Prefix() { }

        private static void Postfix(string __0, bool __runOriginal)
        {
            const string prefix = "history_";
            if (__runOriginal && __0 != null && __0.StartsWith(prefix, StringComparison.Ordinal) &&
                int.TryParse(__0.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int slot) &&
                __0 == prefix + slot.ToString(CultureInfo.InvariantCulture))
                LegacyIndex.HistoryDeleteRequested(slot);
        }
    }

    [HarmonyPatch(typeof(SaveFiles), "TryHealIndex")]
    internal static class LegacyHealPatch
    {
        private static bool Prefix(bool __runOriginal, ref bool __result)
        {
            if (LegacyIndex.Current == null && !LegacyIndex.SuppressingHeal) return __runOriginal;
            LegacyIndex.BlockHeal();
            if (__runOriginal) __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(SaveFiles), "SaveHistory")]
    internal static class LegacyHistoryFilterPatch
    {
        private static bool Prefix(int slotId, bool __runOriginal)
        {
            if (!__runOriginal) return false;
            var call = LegacyIndex.Current;
            return !(call != null && call.FilteringHistory && call.Slot == slotId);
        }

        private static void Postfix(int __0, List<SaveHistoryEntry> __1, bool __runOriginal)
        {
            if (__runOriginal && (__1 == null || __1.Count == 0))
                LegacyIndex.HistoryDeleteRequested(__0);
        }
    }
}
