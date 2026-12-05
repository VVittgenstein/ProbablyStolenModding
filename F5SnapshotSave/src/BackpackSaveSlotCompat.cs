using System;
using HarmonyLib;

namespace F5SnapshotSave
{
    [HarmonyPatch(typeof(QuickSave), nameof(QuickSave.AcceptSlot))]
    internal static class BackpackSaveSlotCompat
    {
        private static void Prefix() { }

        private static void Postfix(bool __runOriginal, int writtenSlot, ref bool __result)
        {
            if (!__runOriginal || __result || writtenSlot < 0) return;
            try { __result = ModHelper.IsModRunning("backpack_wall_slot_mod"); }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "checking Backpack Wall Slot failed: " + e.Message);
            }
        }
    }
}
