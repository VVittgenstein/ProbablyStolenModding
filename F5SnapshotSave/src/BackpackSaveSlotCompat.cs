// When Backpack Wall Slot temporarily changes the save slot, record F5 history against the slot actually written.
using System;
using HarmonyLib;

namespace F5SnapshotSave
{
    [HarmonyPatch]
    internal static class BackpackSaveSlotCompat
    {
        internal sealed class SaveFrame
        {
            internal PlayerStore Store;
            internal int? WrittenSlot;
            internal bool Ambiguous;
        }

        [ThreadStatic] private static SaveFrame current;
        private const string OtherId = "backpack_wall_slot_mod";

        [HarmonyPrefix]
        [HarmonyPatch(typeof(QuickSave), "Save")]
        private static void Begin(PlayerStore store, out SaveFrame __state)
        {
            __state = current;
            current = null;
            try
            {
                if (ModHelper.IsModRunning(OtherId)) current = new SaveFrame { Store = store };
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "checking Backpack Wall Slot failed: " + e.Message);
            }
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(QuickSave), "Save")]
        private static void End(SaveFrame __state) { current = __state; }


        [HarmonyPrefix]
        [HarmonyPriority(Priority.Last)]
        [HarmonyPatch(typeof(PlayerStore), "WriteSlotFile")]
        private static void BeforeWrite(PlayerStore __instance, out int? __state)
        {
            __state = current != null && ReferenceEquals(current.Store, __instance) && QuickSave.InProgress
                ? (int?)__instance.saveSlotId : null;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerStore), "WriteSlotFile")]
        private static void AfterWrite(int? __state, bool __runOriginal)
        {
            if (current == null || !__runOriginal || !__state.HasValue || __state.Value < 0) return;
            if (current.WrittenSlot.HasValue && current.WrittenSlot != __state) current.Ambiguous = true;
            current.WrittenSlot = __state;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(QuickHistory), "RecordLatest")]
        private static void Record(ref int slotId)
        {
            if (current != null && !current.Ambiguous && current.WrittenSlot.HasValue) slotId = current.WrittenSlot.Value;
        }
    }
}
