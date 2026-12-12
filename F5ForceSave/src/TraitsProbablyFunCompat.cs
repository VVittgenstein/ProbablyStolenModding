using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace F5ForceSave
{
    // A void prefix from traits_probably_fun can still run when F5 suppresses the
    // original report. Bypass the call itself only on the load path in Start.
    [HarmonyPatch(typeof(EmporiumEntry), "Start")]
    internal static class TraitsProbablyFunCompat
    {
        private const string TraitsId = "traits_probably_fun";

        private static bool SkipClosedReport(EmporiumEntry entry)
        {
            // ReadBatch has already checked the day and state and removed the save
            // keys. SkipMorningReport covers OPEN as well, so exclude that case.
            if (!ShutterRestore.InEntry || !ShutterRestore.SkipMorningReport ||
                SaveExtras.PendingOpenShutter || !ReferenceEquals(entry, SaveExtras.PendingEntry)) return false;
            try
            {
                return entry != null && ReferenceEquals(entry, EmporiumEntry.Instance) &&
                    ModHelper.IsModRunning(TraitsId) && QuickHistory.Handles() &&
                    PlayerStore.HasInstance && PlayerStore.Instance.storeState == PlayerStore.StoreState.CLOSED;
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix +
                    "could not check traits_probably_fun on entry, keeping the report call: " + e.Message);
                return false;
            }
        }

        private static bool Calls(CodeInstruction op, Type owner, string name, Type result, bool isStatic = false)
        {
            return op.opcode == (isStatic ? OpCodes.Call : OpCodes.Callvirt) &&
                op.operand is MethodInfo m && m.DeclaringType == owner && m.Name == name &&
                m.IsStatic == isStatic && m.ReturnType == result && m.GetParameters().Length == 0;
        }

        private static bool LoadsGame(CodeInstruction op)
        {
            return Calls(op, typeof(PlayerStore), nameof(PlayerStore.LoadGame), typeof(void));
        }

        private static bool ShowsReport(CodeInstruction op)
        {
            return Calls(op, typeof(StartOfDayUIManager), nameof(StartOfDayUIManager.ShowMorningReport), typeof(void));
        }

        // Keep the game's call and branch intact. Both F5 assemblies may patch Start
        // in either order. Each guard branches to the existing empty-log destination.
        private static bool PeerGuard(List<CodeInstruction> code, int i, Label done)
        {
            if (code[i].opcode != OpCodes.Ldarg_0 || code[i + 1].opcode != OpCodes.Call ||
                !(code[i + 1].operand is MethodInfo m) || !m.IsStatic || m.ReturnType != typeof(bool) ||
                m.DeclaringType?.FullName != "F5SnapshotSave.TraitsProbablyFunCompat" || m.Name != nameof(SkipClosedReport) ||
                (code[i + 2].opcode != OpCodes.Brtrue && code[i + 2].opcode != OpCodes.Brtrue_S) ||
                !done.Equals(code[i + 2].operand)) return false;
            var args = m.GetParameters();
            return args.Length == 1 && args[0].ParameterType == typeof(EmporiumEntry);
        }

        private static int FindCall(List<CodeInstruction> code)
        {
            int load = code.FindIndex(LoadsGame);
            int report = code.FindIndex(ShowsReport);
            if (load < 1 || load != code.FindLastIndex(LoadsGame) || report != code.FindLastIndex(ShowsReport) ||
                report < load + 7 || report + 1 >= code.Count) return -1;

            // PlayerStore.Instance.LoadGame(); if (PlayerStore.Instance.nightLogs.Count > 0) ...
            var test = code[load + 5];
            if (!Calls(code[load - 1], typeof(PlayerStore), "get_Instance", typeof(PlayerStore), true) ||
                !Calls(code[load + 1], typeof(PlayerStore), "get_Instance", typeof(PlayerStore), true) ||
                code[load + 2].opcode != OpCodes.Ldfld || !(code[load + 2].operand is FieldInfo logs) ||
                logs.DeclaringType != typeof(PlayerStore) || logs.Name != nameof(PlayerStore.nightLogs) ||
                logs.FieldType != typeof(List<string>) ||
                !Calls(code[load + 3], typeof(List<string>), "get_Count", typeof(int)) ||
                code[load + 4].opcode != OpCodes.Ldc_I4_0 ||
                (test.opcode != OpCodes.Ble && test.opcode != OpCodes.Ble_S) || !(test.operand is Label done))
                return -1;

            int first = load + 6;
            int ui = report - 1;
            if (ui != first && (ui != first + 3 || !PeerGuard(code, first, done))) return -1;
            var exit = code[report + 1];
            if (!Calls(code[ui], typeof(StartOfDayUIManager), "get_Instance", typeof(StartOfDayUIManager), true) ||
                (exit.opcode != OpCodes.Br && exit.opcode != OpCodes.Br_S) || !(exit.operand is Label after))
                return -1;

            // Do not cross unfamiliar entry points or exception boundaries.
            for (int i = load; i <= report + 1; i++)
                if (code[i].blocks.Count != 0 || code[i].labels.Count != 0) return -1;
            int join = code.FindIndex(op => op.labels.Contains(done));
            if (join <= report + 1 || !code[join].labels.Contains(after)) return -1;
            return first;
        }

        [HarmonyPriority(Priority.Last)]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            int first = FindCall(code);
            if (first < 0)
            {
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix +
                    "traits_probably_fun compatibility: EmporiumEntry.Start load/report sequence not uniquely recognized, keeping input IL");
                return code;
            }
            code.InsertRange(first, new[] {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Call, new Func<EmporiumEntry, bool>(SkipClosedReport).Method),
                new CodeInstruction(OpCodes.Brtrue, code[first - 1].operand)
            });
            return code;
        }
    }
}
