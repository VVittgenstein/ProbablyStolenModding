using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace F5ForceSave
{
    internal static class EntryOptions
    {
        [ThreadStatic] private static ES3Settings read;

        // Only the call in EmporiumEntry.Start is redirected. The game still applies all
        // options, creates missing keys and saves normally from both options menus.
        internal static void ApplyFromEntry(EmporiumOption options, bool display)
        {
            var previous = read;
            read = null;
            try
            {
                if (!display && options.optionSave && PerfCoordinator.Enabled(PerfCoordinator.Options))
                {
                    try
                    {
                        var settings = (ES3Settings)ES3Settings.defaultSettings.Clone();
                        settings.typeChecking = true;
                        if (ES3.Load("optionSave", false, settings)) read = settings;
                    }
                    catch (Exception) { read = null; }
                }
                options.ApplySetting(display);
            }
            finally { read = previous; }
        }

        // Each missing key returns a sentinel different from this particular proposed
        // value. On a read error, all subsequent writes in this call run as usual.
        private static bool Same<T>(string key, T value, T missing)
        {
            if (read == null) return false;
            try
            {
                T disk = ES3.Load(key, missing, read);
                if (disk is float a && value is float b)
                    return BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
                return EqualityComparer<T>.Default.Equals(disk, value);
            }
            catch (Exception) { read = null; return false; }
        }

        private static void Float(string key, float value)
        {
            if (!Same(key, value, value == 0f ? 1f : 0f)) ES3.Save(key, value);
        }
        private static void Integer(string key, int value)
        {
            if (!Same(key, value, ~value)) ES3.Save(key, value);
        }
        private static void Boolean(string key, bool value)
        {
            if (!Same(key, value, !value)) ES3.Save(key, value);
        }

        internal static IEnumerable<CodeInstruction> Redirect(List<CodeInstruction> code, bool keys)
        {
            var table = new Dictionary<MethodInfo, MethodInfo> {
                { new Action<string, float>(ES3.Save<float>).Method, new Action<string, float>(Float).Method },
                { new Action<string, int>(ES3.Save<int>).Method, new Action<string, int>(Integer).Method },
                { new Action<string, bool>(ES3.Save<bool>).Method, new Action<string, bool>(Boolean).Method }
            };
            int count = 0;
            foreach (var op in code)
            {
                if (op.opcode == OpCodes.Call && op.operand is MethodInfo method && table.TryGetValue(method, out var replacement))
                {
                    op.operand = replacement;
                    count++;
                }
            }
            if (count != (keys ? 1 : 36)) return null;
            if (!keys && code.Count(c => c.Calls(new Action(KeyBindHelper.Save).Method)) != 1) return null;
            return code;
        }
    }

    internal static class EntryOptionsCall
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            return PerfCoordinator.Convert(original, instructions, code =>
            {
                var target = AccessTools.DeclaredMethod(typeof(EmporiumOption), "ApplySetting", new[] { typeof(bool) });
                int i = code.FindIndex(c => c.Calls(target));
                if (i < 1 || code.Count(c => c.Calls(target)) != 1 || code[i-1].opcode != OpCodes.Ldc_I4_0) return null;
                code[i].opcode = OpCodes.Call;
                code[i].operand = new Action<EmporiumOption, bool>(EntryOptions.ApplyFromEntry).Method;
                return code;
            });
        }
    }

    internal static class ApplyOptionsHook
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            return PerfCoordinator.Convert(original, instructions, code => EntryOptions.Redirect(code, false));
        }
    }

    internal static class SaveBindingsHook
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            return PerfCoordinator.Convert(original, instructions, code => EntryOptions.Redirect(code, true));
        }
    }
}
