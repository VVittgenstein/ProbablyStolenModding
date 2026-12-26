using System;
using System.Collections.Generic;
using HarmonyLib;

namespace F5ForceSave
{
    // A null expansion means either a collapse or an empty history. Capture the slot before the UI recycles its plate.
    [HarmonyPatch(typeof(LoadGameUI), "ExpandMostRecent")]
    internal static class RecentList
    {
        private static void Prefix() { }
        private static void Postfix(List<int> ___entries, List<SaveHistoryEntry> ___expandedHistory, bool __runOriginal)
        {
            if (__runOriginal && ___entries.Count > 0) QuickHistory.Observe(___entries[0], ___expandedHistory);
        }
    }

    [HarmonyPatch(typeof(LoadGameUI), "ToggleExpanded")]
    internal static class SlotList
    {
        private static void Prefix(object __0, int ___expandedIndex, object ___renamingPlate, bool __runOriginal, out int __state)
        {
            __state = -1;
            if (!__runOriginal || ___renamingPlate != null || __0 == null) return;
            int index = ModReflect.Get<int>(__0, "index");
            if (index >= 0 && index != ___expandedIndex) __state = ModReflect.Get<int>(__0, "slotId");
        }

        private static void Postfix(int __state, List<SaveHistoryEntry> ___expandedHistory, bool __runOriginal)
        {
            if (__runOriginal && __state >= 0) QuickHistory.Observe(__state, ___expandedHistory);
        }
    }

    [HarmonyPatch(typeof(LoadGameUI), "Bind")]
    internal static class PlateLabel
    {
        [ThreadStatic] internal static Queue<QuickHistory.Row> Labels;
        private static void Prefix(int index, List<int> ___entries, bool __runOriginal, out Queue<QuickHistory.Row> __state)
        {
            __state = Labels;
            Labels = null;
            if (!__runOriginal || !QuickHistory.Handles() || index < 0 || index >= ___entries.Count) return;
            var row = QuickHistory.Current(___entries[index]).Head;
            if (row != null) Labels = new Queue<QuickHistory.Row>(new[] { row });
        }

        private static void Finalizer(Queue<QuickHistory.Row> __state) { Labels = __state; }
    }

    [HarmonyPatch(typeof(LoadGameUI), "BuildExpanded")]
    internal static class HistoryLabels
    {
        private static void Prefix(object __0, List<SaveHistoryEntry> history, bool __runOriginal, out Queue<QuickHistory.Row> __state)
        {
            __state = PlateLabel.Labels;
            PlateLabel.Labels = null;
            if (!__runOriginal || !QuickHistory.Handles() || history == null) return;
            int slot = ModReflect.Get<int>(__0, "slotId");
            var rows = QuickHistory.Current(slot).Rows;
            var labels = new Queue<QuickHistory.Row>();
            for (int i = 0; i < history.Count; i++)
            {
                var item = history[i];
                var known = i + 1 < rows.Count ? rows[i + 1] : null;
                labels.Enqueue(known != null && known.File == item.file && known.Ticks == item.saveDateTime.Ticks
                    ? known : new QuickHistory.Row { Quick = QuickMark.Has(item.saveDateTime) });
            }
            PlateLabel.Labels = labels;
        }

        private static void Finalizer(Queue<QuickHistory.Row> __state) { PlateLabel.Labels = __state; }
    }

    [HarmonyPatch(typeof(LoadGameUI), "DayAndMoney")]
    internal static class SaveLabel
    {
        private static void Prefix() { }
        private static void Postfix(ref string __result, bool __runOriginal)
        {
            var labels = PlateLabel.Labels;
            if (!__runOriginal || labels == null || labels.Count == 0) return;
            var row = labels.Dequeue();
            __result += Text.SaveKind(row.Quick);
            if (row.Quick && row.Details != null) __result = SaveDetailsUi.Describe(__result, row.Details);
        }
    }
}
