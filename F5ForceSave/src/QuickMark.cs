using System;
using HarmonyLib;

namespace F5ForceSave
{
    // This subsecond mark survives native rotation and slot copying.
    internal static class QuickMark
    {
        // Ticks within the second (0 to 9 999 999) that only an F5 save carries.
        internal const long Code = 4715309;

        internal static bool Has(DateTime time)
        {
            return time.Ticks % TimeSpan.TicksPerSecond == Code;
        }

        // Same second, so the time shown and the history file name do not change.
        internal static DateTime Apply(DateTime time)
        {
            return new DateTime(time.Ticks - time.Ticks % TimeSpan.TicksPerSecond + Code, time.Kind);
        }

        // Reserve this one value for F5, even when the clock happens to produce it.
        internal static DateTime Avoid(DateTime time)
        {
            return Has(time) ? time.AddTicks(1) : time;
        }

    }

    [HarmonyPatch(typeof(SavePreviewData), nameof(SavePreviewData.GenerateData))]
    internal static class QuickMarkPatch
    {
        private static void Prefix()
        {
            if (Retention.Current != null) Retention.Current.Cleaning = false;
        }
        private static void Postfix(SavePreviewData __result, bool __runOriginal)
        {
            if (!__runOriginal || __result == null || !QuickHistory.Handles()) return;
            bool quick = QuickSave.InProgress && QuickSave.Writing.LastSaveWritten &&
                QuickSave.AcceptSlot(QuickSave.RequestedSlot, __result.slotId);
            __result.lastSaveDateTime = quick ? QuickMark.Apply(__result.lastSaveDateTime) : QuickMark.Avoid(__result.lastSaveDateTime);
        }
    }
}
