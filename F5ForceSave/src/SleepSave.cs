using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace F5ForceSave
{
    internal static class SleepSave
    {
        private static string pendingNotice;
        private static List<string> pendingMods;
        private static bool pendingSaved;
        private static int pendingDay = -1;

        internal static void BeforeNight()
        {
            pendingNotice = null;
            pendingMods = null;
            pendingDay = -1;
            if (!SaveSettings.SaveBeforeSleep || !QuickHistory.Handles())
                return;
            try
            {
                bool saved;
                List<string> mods;
                string message = QuickSave.SaveBeforeSleep(out saved, out mods);
                if (message == null)
                {
                    UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "the save before sleeping was not made: the store is not there");
                    return;
                }
                pendingNotice = message;
                pendingMods = mods;
                pendingSaved = saved;
                pendingDay = StoreStation.Instance != null ? StoreStation.Instance.dayCounter : -1;
                UnityEngine.Debug.Log(F5ForceSaveMod.LogPrefix + (saved ? "saved before sleeping: " : "not saved before sleeping: ") + message);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "the save before sleeping failed: " + e);
            }
        }

        // The morning report of the day after the night of the click; a message of an earlier night is dropped.
        internal static void ShowNotice()
        {
            string notice = pendingNotice;
            List<string> mods = pendingMods;
            int day = pendingDay;
            pendingNotice = null;
            pendingMods = null;
            pendingDay = -1;
            if (notice == null)
                return;
            try
            {
                StoreStation station = StoreStation.Instance;
                StoreUIManager ui = StoreUIManager.Instance;
                if (station == null || ui == null || station.dayCounter != day + 1)
                    return;
                ui.Notify(notice, "default");
                if (mods != null)
                    IncompatibleNotice.After(mods, pendingSaved);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "showing the message of the save before sleeping failed: " + e);
            }
        }
    }

    [HarmonyPatch(typeof(EndOfDayUIManager), nameof(EndOfDayUIManager.OnEndDayButtonClick))]
    internal static class EndDayButtonPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var track = new Action(EmporiumAnalytics.TrackOnSleep).Method;
            int index = code.FindIndex(op => op.Calls(track));
            if (index < 0 || index + 2 >= code.Count || index != code.FindLastIndex(op => op.Calls(track)) ||
                code[index].blocks.Count != 0 || code[index + 1].opcode != OpCodes.Ldarg_0 ||
                code[index + 2].opcode != OpCodes.Ldfld || !(code[index + 2].operand is System.Reflection.FieldInfo button) ||
                button.DeclaringType != typeof(EndOfDayUIManager) || button.Name != "endDayButton") return code;
            var save = new CodeInstruction(OpCodes.Call, new Action(SleepSave.BeforeNight).Method);
            save.MoveLabelsFrom(code[index]);
            code.Insert(index, save);
            return code;
        }
    }

    [HarmonyPatch(typeof(StartOfDayUIManager), nameof(StartOfDayUIManager.OpenUI))]
    internal static class MorningNoticePatch
    {
        private static void Prefix() { }
        private static void Postfix(bool __runOriginal)
        {
            if (!__runOriginal) return;
            SleepSave.ShowNotice();
        }
    }
}
