using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace F5SnapshotSave
{
    internal static class GridSlotsHook
    {
        private static readonly ConditionalWeakTable<GameGridInventory, Members> Checked = new ConditionalWeakTable<GameGridInventory, Members>();
        private static readonly ConditionalWeakTable<GameGridInventory, Members>.CreateValueCallback MakeMembers = g => new Members();
        private sealed class Members
        {
            private const int NativeReadsAfterChange = 31;
            private List<GameItem> list;
            private List<GameItem>.Enumerator witness;
            private bool supported;
            private bool mustInspect;
            private int count, nativeReadsRemaining;
            public bool SupportsLiveSearch(List<GameItem> current)
            {
                if (ReferenceEquals(current, list))
                {
                    if (nativeReadsRemaining > 0)
                    {
                        nativeReadsRemaining--;
                        return false;
                    }

                    bool changed = current.Count != count;
                    if (!changed)
                    {
                        try
                        {
                            witness.MoveNext();
                        }
                        catch (InvalidOperationException)
                        {
                            changed = true;
                        }
                    }

                    if (changed)
                    {
                        count = current.Count;
                        witness = current.GetEnumerator();
                        nativeReadsRemaining = NativeReadsAfterChange;
                        mustInspect = true;
                        return false;
                    }

                    if (!mustInspect)
                        return supported;
                }

                var start = current.GetEnumerator();
                bool pure = true;
                foreach (GameItem item in current)
                {
                    if (item == null)
                        continue;
                    Type type = item.GetType();
                    if (type == typeof(GameItemElement) || type == typeof(GameCharacterItem))
                        continue;
                    pure = false;
                    break;
                }

                list = current;
                witness = start;
                count = current.Count;
                mustInspect = false;
                nativeReadsRemaining = 0;
                supported = pure;
                return pure;
            }
        }

        internal static bool NativeItems(GameGridInventory grid, List<GameItem> list)
        {
            return Checked.GetValue(grid, MakeMembers).SupportsLiveSearch(list);
        }

        private static bool Field(CodeInstruction code, string name)
        {
            var f = code.operand as FieldInfo;
            return code.opcode == OpCodes.Stfld && f != null && f.DeclaringType == typeof(SlotMarker) && f.Name == name;
        }

        internal static int Index(GameGridInventory grid, List<GameItem> items, GameItem item)
        {
            int index;
            return SoldRuntime.TrySlot(grid, items, item, out index) ? index : items.IndexOf(item);
        }

        [HarmonyPriority(Priority.Last)]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            return PerfCoordinator.Convert(original, instructions, Transform);
        }

        private static IEnumerable<CodeInstruction> Transform(List<CodeInstruction> il)
        {
            var getter = PatchProcessor.GetOriginalInstructions(PerfCoordinator.GridGetter);
            var Items = getter.Count == 4 && getter[1].opcode == OpCodes.Ldfld ? getter[1].operand as FieldInfo : null;
            if (il.Count != 18 || Items == null || Items.DeclaringType != typeof(GameGridInventory) || Items.Name != "items" || Items.FieldType != typeof(List<GameItem>) || !Items.IsInitOnly || il.Exists(i => i.labels.Count != 0 || i.blocks.Count != 0))
                return null;
            var signature = new[]
            {
                OpCodes.Newobj,
                OpCodes.Dup,
                OpCodes.Ldarg_1,
                OpCodes.Stfld,
                OpCodes.Dup,
                OpCodes.Ldarg_0,
                OpCodes.Stfld,
                OpCodes.Dup,
                OpCodes.Ldarg_1,
                OpCodes.Callvirt,
                OpCodes.Stfld,
                OpCodes.Dup,
                OpCodes.Ldarg_0,
                OpCodes.Ldfld,
                OpCodes.Ldarg_1,
                OpCodes.Callvirt,
                OpCodes.Stfld,
                OpCodes.Ret
            };
            for (int i = 0; i < signature.Length; i++)
                if (il[i].opcode != signature[i])
                    return null;
            var indexOf = typeof(List<GameItem>).GetMethod("IndexOf", new[] { typeof(GameItem) });
            if (!Equals(il[0].operand, typeof(SlotMarker).GetConstructor(Type.EmptyTypes)) || !Field(il[3], "item") || !Field(il[6], "inventory") || !Equals(il[9].operand, typeof(GameItem).GetProperty("modifiedShape").GetGetMethod()) || !Field(il[10], "itemGridShape") || !Equals(il[13].operand, Items) || !Equals(il[15].operand, indexOf) || !Field(il[16], "index"))
                return null;
            // Native slot lookup already searches items directly. Only the sold inventory
            // needs an extra receiver to use its per-operation index.
            il.Insert(13, new CodeInstruction(OpCodes.Ldarg_0));
            il[16] = new CodeInstruction(OpCodes.Call, new Func<GameGridInventory, List<GameItem>, GameItem, int>(Index).Method);
            return il;
        }
    }

    internal static class GridChildren
    {
        public static List<GraphNodeStorage> Copy(IEnumerable<GraphNodeStorage> values)
        {
            var grid = values as List<GameItem>;
            if (!PerfCoordinator.Enabled(PerfCoordinator.GridSlots) || grid == null || grid.GetType() != typeof(List<GameItem>) || grid.Count <= 4 || grid.Count > (1 << 29))
                return new List<GraphNodeStorage>(values);
            int capacity = 4;
            while (capacity < grid.Count)
                capacity *= 2;
            var result = new List<GraphNodeStorage>(capacity);
            foreach (GameItem item in grid)
                result.Add(item);
            return result;
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            return PerfCoordinator.Convert(original, instructions, Transform);
        }

        private static IEnumerable<CodeInstruction> Transform(List<CodeInstruction> code)
        {
            var constructor = typeof(List<GraphNodeStorage>).GetConstructor(new[] { typeof(IEnumerable<GraphNodeStorage>) });
            int index = code.FindIndex(i => i.opcode == OpCodes.Newobj && Equals(i.operand, constructor));
            if (index < 0 || code.FindIndex(index + 1, i => i.opcode == OpCodes.Newobj && Equals(i.operand, constructor)) >= 0)
                return null;
            var changed = new CodeInstruction(code[index])
            {
                opcode = OpCodes.Call,
                operand = new Func<IEnumerable<GraphNodeStorage>, List<GraphNodeStorage>>(Copy).Method
            };
            code[index] = changed;
            return code;
        }
    }
}
