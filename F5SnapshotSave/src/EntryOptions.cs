using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace F5SnapshotSave
{
    internal static class EntryOptions
    {
        internal sealed class Frame
        {
            internal bool Skip;
            internal readonly ES3Settings ReadSettings;
            internal Frame()
            {
                ReadSettings = (ES3Settings)ES3Settings.defaultSettings.Clone();
                ReadSettings.typeChecking = true;
            }
        }

        [ThreadStatic]
        private static EmporiumOption nextEntry;
        [ThreadStatic]
        private static Frame applying;
        [ThreadStatic]
        private static Frame pendingBindings;
        [ThreadStatic]
        private static Frame bindings;
        internal static void ApplyFromEntry(EmporiumOption options, bool display)
        {
            var previous = nextEntry;
            nextEntry = !display && PerfCoordinator.Begin(PerfCoordinator.Options) ? options : null;
            try
            {
                options.ApplySetting(display);
            }
            finally
            {
                nextEntry = previous;
            }
        }

        internal static Frame Enter(EmporiumOption options, bool display)
        {
            var previous = applying;
            applying = null;
            bool scene = !display && ReferenceEquals(nextEntry, options);
            nextEntry = null;
            if (scene && options.optionSave)
            {
                try
                {
                    var frame = new Frame();
                    frame.Skip = ES3.Load<bool>("optionSave", false, frame.ReadSettings);
                    applying = frame;
                }
                catch (Exception)
                {
                }
            }

            return previous;
        }

        internal static void Leave(Frame previous)
        {
            applying = previous;
        }

        internal static void SaveBindings()
        {
            var previous = pendingBindings;
            pendingBindings = applying;
            try
            {
                KeyBindHelper.Save();
            }
            finally
            {
                pendingBindings = previous;
            }
        }

        internal static Frame EnterBindings()
        {
            var previous = bindings;
            bindings = pendingBindings;
            pendingBindings = null;
            return previous;
        }

        internal static void LeaveBindings(Frame previous)
        {
            bindings = previous;
        }

        internal static bool Same<T>(T disk, T current)
        {
            if (disk is float a && current is float b)
                return BitConverter.ToInt32(BitConverter.GetBytes(a), 0) == BitConverter.ToInt32(BitConverter.GetBytes(b), 0);
            return EqualityComparer<T>.Default.Equals(disk, current);
        }

        // Only the original call site can skip its own write. A missing/changed key and
        // all later writes in this ApplySetting invocation follow the original ES3 path.
        internal static bool Accept<T>(Frame frame, string key, T value)
        {
            if (frame == null || !frame.Skip)
                return false;
            try
            {
                frame.Skip = ES3.KeyExists(key, frame.ReadSettings) && Same(ES3.Load<T>(key, frame.ReadSettings), value);
            }
            catch (Exception)
            {
                frame.Skip = false;
            }

            return frame.Skip;
        }

        internal static bool Float(string key, float value)
        {
            return Accept(applying, key, value);
        }

        internal static bool Integer(string key, int value)
        {
            return Accept(applying, key, value);
        }

        internal static bool Boolean(string key, bool value)
        {
            return Accept(applying, key, value);
        }

        internal static bool Binding(string key, int value)
        {
            return Accept(bindings, key, value);
        }
    }

    internal static class EntryOptionsCall
    {
        private static MethodBase TargetMethod() { return PerfCoordinator.TargetFor(typeof(EntryOptionsCall)); }
        [HarmonyTranspiler]
        internal static IEnumerable<CodeInstruction> ReceiptTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            return PerfCoordinator.ReceiptTranspiler(instructions);
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var method = AccessTools.Method(typeof(EmporiumOption), nameof(EmporiumOption.ApplySetting), new[] { typeof(bool) });
            int index = code.FindIndex(op => op.Calls(method));
            if (index < 1 || code.Count(op => op.Calls(method)) != 1 || code[index - 1].opcode != OpCodes.Ldc_I4_0)
                return PerfCoordinator.ShapeMiss(code);
            code[index] = new CodeInstruction(code[index])
            {
                opcode = OpCodes.Call,
                operand = new Action<EmporiumOption, bool>(EntryOptions.ApplyFromEntry).Method
            };
            return code;
        }
    }

    internal static class ApplyOptionsHook
    {
        private static MethodBase TargetMethod() { return PerfCoordinator.TargetFor(typeof(ApplyOptionsHook)); }
        [HarmonyTranspiler]
        internal static IEnumerable<CodeInstruction> ReceiptTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            return PerfCoordinator.ReceiptTranspiler(instructions);
        }

        private static void Prefix(EmporiumOption __instance, bool __0, out EntryOptions.Frame __state)
        {
            __state = EntryOptions.Enter(__instance, __0);
        }

        private static void Finalizer(EntryOptions.Frame __state)
        {
            EntryOptions.Leave(__state);
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            return OptionIL.Transform(instructions, generator, false);
        }
    }

    internal static class SaveBindingsHook
    {
        private static MethodBase TargetMethod() { return PerfCoordinator.TargetFor(typeof(SaveBindingsHook)); }
        [HarmonyTranspiler]
        internal static IEnumerable<CodeInstruction> ReceiptTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            return PerfCoordinator.ReceiptTranspiler(instructions);
        }

        private static void Prefix(out EntryOptions.Frame __state)
        {
            __state = EntryOptions.EnterBindings();
        }

        private static void Finalizer(EntryOptions.Frame __state)
        {
            EntryOptions.LeaveBindings(__state);
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            return OptionIL.Transform(instructions, generator, true);
        }
    }

    internal static class OptionIL
    {
        public static IEnumerable<CodeInstruction> Transform(IEnumerable<CodeInstruction> input, ILGenerator il, bool keys)
        {
            var code = input.ToList();
            var table = new Dictionary<MethodInfo, MethodInfo>
            {
                {
                    new Action<string, float>(ES3.Save<float>).Method,
                    new Func<string, float, bool>(EntryOptions.Float).Method
                },
                {
                    new Action<string, int>(ES3.Save<int>).Method,
                    keys ? new Func<string, int, bool>(EntryOptions.Binding).Method : new Func<string, int, bool>(EntryOptions.Integer).Method
                },
                {
                    new Action<string, bool>(ES3.Save<bool>).Method,
                    new Func<string, bool, bool>(EntryOptions.Boolean).Method
                }
            };
            var bind = new Action(KeyBindHelper.Save).Method;
            var matched = code.Where(c => c.opcode == OpCodes.Call && c.operand is MethodInfo m && table.ContainsKey(m)).ToArray();
            if (matched.Length != (keys ? 1 : 34) || matched.Any(c => c.blocks.Count != 0) || (!keys && code.Count(c => c.Calls(bind)) != 1))
                return PerfCoordinator.ShapeMiss(code);
            var output = new List<CodeInstruction>();
            var key = il.DeclareLocal(typeof(string));
            var locals = table.Keys.ToDictionary(m => m, m => il.DeclareLocal(m.GetParameters()[1].ParameterType));
            foreach (var c in code)
            {
                if (!keys && c.Calls(bind))
                {
                    output.Add(new CodeInstruction(c) { operand = new Action(EntryOptions.SaveBindings).Method });
                    continue;
                }

                if (!(c.opcode == OpCodes.Call && c.operand is MethodInfo m && table.ContainsKey(m)))
                {
                    output.Add(c);
                    continue;
                }

                var end = il.DefineLabel();
                var first = new CodeInstruction(OpCodes.Stloc, locals[m]);
                first.MoveLabelsFrom(c);
                output.Add(first);
                output.Add(new CodeInstruction(OpCodes.Stloc, key));
                output.Add(new CodeInstruction(OpCodes.Ldloc, key));
                output.Add(new CodeInstruction(OpCodes.Ldloc, locals[m]));
                output.Add(new CodeInstruction(OpCodes.Call, table[m]));
                output.Add(new CodeInstruction(OpCodes.Brtrue, end));
                output.Add(new CodeInstruction(OpCodes.Ldloc, key));
                output.Add(new CodeInstruction(OpCodes.Ldloc, locals[m]));
                output.Add(c);
                var landing = new CodeInstruction(OpCodes.Nop);
                landing.labels.Add(end);
                output.Add(landing);
            }

            return output;
        }
    }
}
