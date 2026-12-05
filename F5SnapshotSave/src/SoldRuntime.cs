using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace F5SnapshotSave
{
    // The caller owns the setting, current owner, supported-build and compatibility decisions.
    // A false compatibility decision is always available, including on an unrecognised build.
    internal static class SoldRuntime
    {
        private static bool PlainGrid
        {
            get
            {
                return Active != null;
            }
        }

        [ThreadStatic]
        public static Scope Active;
        public struct Token
        {
            internal bool Entered;
            internal Scope Previous;
        }

        public static Token Mark()
        {
            return new Token
            {
                Entered = true,
                Previous = Active
            };
        }

        public static void Restore(Token token)
        {
            if (token.Entered)
                Active = token.Previous;
        }

        public struct DecodeFrame
        {
            internal Token Token;
            internal bool Owner;
        }

        public static DecodeFrame BeginDecode(List<SaveItemNode> nodes)
        {
            var frame = new DecodeFrame
            {
                Token = Mark()
            };
            var s = Active;
            if (s == null || !s.Loading || s.Root != null || nodes == null || nodes.Count == 0 || nodes[0] == null || nodes[0].identifier != "sold_save_bag")
            {
                Active = null;
                return frame;
            }

            frame.Owner = true;
            s.BeginRoot(nodes[0]);
            return frame;
        }

        public static void DecodeResult(GameItem root, DecodeFrame frame)
        {
            if (frame.Owner)
                frame.Token.Previous.Handoff(root);
        }

        public static void EndDecode(DecodeFrame frame)
        {
            if (frame.Owner)
                frame.Token.Previous.EndRoot();
            Restore(frame.Token);
        }

        public sealed class Scope
        {
            public readonly GameGridInventory Grid;
            public readonly bool Settlement;
            private readonly long epoch = PerfCoordinator.Epoch;
            private bool invalid;
            internal bool Revoked { get { return invalid; } }
            internal bool Current()
            {
                if (!invalid && (!PerfCoordinator.Enabled(PerfCoordinator.SoldLoad) || epoch != PerfCoordinator.Epoch ||
                    !PerfCoordinator.NoForeignGetter())) invalid = true;
                return !invalid;
            }
            public SaveItemNode Root;
            public readonly Membership Target = new Membership();
            public Membership Wrapper = new Membership();
            public bool Loading, BatchUI;
            private bool gridDirty;
            private GameGridInventory dirtyWrapper;
            private GameItem dirtyBag;

            internal bool Hidden(GameGridInventory grid)
            {
                if (!BatchUI || !Loading || grid == null || grid.GetType() != typeof(GameGridInventory) || !Current()) return false;
                var entry = EmporiumEntry.Instance;
                if (entry == null || !ReferenceEquals(entry.soldElement, Grid) || Grid.parent != null) return false;
                var members = For(grid);
                if (members == null || !members.Batchable || grid.parentItemSpriteModifierForItemFunc != null ||
                    grid.parentItemShapeModifierForItemFunc != null || grid.parentItemStateModifierForItemFunc != null) return false;
                if (ReferenceEquals(grid, Grid)) return true;
                var window = observedRoot?.tempLink?.contentWindow;
                return window != null && ReferenceEquals(window.child, grid) &&
                    (window.handler == null || !window.handler.gameObject.activeInHierarchy);
            }

            internal bool DeferParent(GameGridInventory grid)
            {
                if (!Hidden(grid)) return false;
                if (ReferenceEquals(grid, Grid)) gridDirty = true;
                else dirtyWrapper = grid;
                return true;
            }

            internal bool DeferBag(GameItem bag, GameGridInventory grid, List<GameItem> items)
            {
                if (!handedOff || !ReferenceEquals(grid, observedWrapper) || !ReferenceEquals(observedRoot?.tempLink, bag)) return false;
                if (items.Count != 0 && bag.GetType() == typeof(GameItemElement) && bag.parentInventory == null && Hidden(grid))
                {
                    dirtyBag = bag;
                    return true;
                }
                // The final removal executes both original calls on the empty bag.
                dirtyBag = null;
                return false;
            }

            internal void FlushWrapper()
            {
                var wrapper = dirtyWrapper;
                dirtyWrapper = null;
                if (wrapper != null) wrapper.Validate();
            }

            internal void Finish()
            {
                try
                {
                    FlushWrapper();
                    var bag = dirtyBag;
                    dirtyBag = null;
                    if (bag != null) { bag.ValidateShapeState(); bag.Validate(); }
                }
                finally { if (gridDirty) { gridDirty = false; Grid.Validate(); } }
            }

            private bool handedOff;
            private SaveItemNode observedRoot;
            private GameGridInventory observedWrapper;
            private List<GameItem> live;
            private bool abandoned;
            public Scope(GameGridInventory grid, bool settlement)
            {
                Grid = grid;
                Settlement = settlement;
            }

            internal void BeginRoot(SaveItemNode root)
            {
                Root = root;
                observedRoot = null;
                observedWrapper = null;
                handedOff = false;
                Wrapper = new Membership();
            }

            internal void EndRoot()
            {
                if (!handedOff)
                {
                    observedRoot = null;
                    observedWrapper = null;
                }

                Root = null;
            }

            public Membership For(GameGridInventory grid)
            {
                if (ReferenceEquals(Grid, grid))
                    return Target;
                if (!PlainGrid)
                    return null;
                if (Root != null && !ReferenceEquals(observedRoot, Root) && Root.tempLink != null && Root.tempLink.contentWindow != null)
                {
                    try
                    {
                        observedWrapper = Root.tempLink.contentWindow.child as GameGridInventory;
                    }
                    catch (Exception)
                    {
                        observedWrapper = null;
                    }

                    observedRoot = Root;
                }

                if (ReferenceEquals(observedWrapper, grid))
                    return Wrapper;
                return null;
            }

            public void Handoff(GameItem root)
            {
                FlushWrapper();
                var previousWrapper = observedWrapper;
                observedRoot = null;
                observedWrapper = null;
                handedOff = false;
                if (PlainGrid && Root != null && ReferenceEquals(root, Root.tempLink) && root != null && root.contentWindow != null)
                {
                    observedRoot = Root;
                    try
                    {
                        observedWrapper = root.contentWindow.child as GameGridInventory;
                    }
                    catch (Exception)
                    {
                        observedWrapper = null;
                    }

                    if (!ReferenceEquals(previousWrapper, observedWrapper)) Wrapper = new Membership();
                    handedOff = observedWrapper != null;
                }
            }

            public List<GameItem> ListFor(GameInventory grid)
            {
                if (!PlainGrid || !ReferenceEquals(Grid, grid) || grid.GetType() != typeof(GameGridInventory))
                    return null;
                // The game checks the caller's scope on its own Get API. On denial leave the native getter in place.
                if (live == null && !abandoned)
                {
                    try
                    {
                        live = ModReflect.Get<List<GameItem>>(grid, "items");
                    }
                    catch (Exception)
                    {
                        abandoned = true;
                    }

                    if (live == null)
                        abandoned = true;
                }

                return live;
            }
        }

        internal static bool SameVersion(List<GameItem>.Enumerator stamp)
        {
            try
            {
                stamp.MoveNext();
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        public sealed class Membership
        {
            private List<GameItem> live;
            private List<GameItem>.Enumerator version;
            private Dictionary<GameItem, int> positions;
            private int removedFront;
            private bool abandoned;
            private bool simple = true;
            internal bool Batchable { get { return !abandoned && simple && live != null && SameVersion(version); } }
            private static bool Simple(GameItem x)
            {
                return Leaf(x) && x.contentWindow == null && x.parentItemShapeModifierForItemFunc == null &&
                    x.parentItemStateModifierForItemFunc == null && x.parentItemSpriteModifierForItemFunc == null;
            }
            private static bool Leaf(GameItem x)
            {
                return x != null && x.GetType() == typeof(GameItemElement);
            }

            private bool Valid(List<GameItem> list, GameItem item)
            {
                if (abandoned || !Leaf(item))
                    return false;
                if (live != null)
                {
                    if (ReferenceEquals(live, list) && SameVersion(version))
                        return true;
                    abandoned = true;
                    return false;
                }

                live = list;
                positions = new Dictionary<GameItem, int>(list.Count);
                for (int i = 0; i < list.Count; ++i)
                {
                    var x = list[i];
                    if (!Leaf(x) || positions.ContainsKey(x))
                    {
                        abandoned = true;
                        return false;
                    }

                    simple &= Simple(x);
                    positions.Add(x, i);
                }

                version = list.GetEnumerator();
                return true;
            }

            public bool Contains(List<GameItem> list, GameItem item)
            {
                return Valid(list, item) ? positions.ContainsKey(item) : list.Contains(item);
            }

            public bool TryIndex(List<GameItem> items, GameItem item, out int index)
            {
                index = -1;
                if (live == null || !ReferenceEquals(live, items) || !Valid(items, item))
                    return false;
                if (positions.TryGetValue(item, out index))
                    index = unchecked(index - removedFront);
                else
                    index = -1;
                return true;
            }

            public void Add(List<GameItem> list, GameItem item)
            {
                bool ok = Valid(list, item);
                list.Add(item);
                if (ok && !positions.ContainsKey(item))
                {
                    simple &= Simple(item);
                    positions.Add(item, unchecked(removedFront + list.Count - 1));
                    version = list.GetEnumerator();
                }
                else
                    abandoned = true;
            }

            public bool Remove(List<GameItem> list, GameItem item)
            {
                if (!Valid(list, item))
                    return list.Remove(item);
                int last = list.Count - 1;
                if (last >= 0 && ReferenceEquals(list[last], item))
                    list.RemoveAt(last);
                else if (last >= 0 && ReferenceEquals(list[0], item))
                {
                    list.RemoveAt(0);
                    removedFront = unchecked(removedFront + 1);
                }
                else
                {
                    abandoned = true;
                    return list.Remove(item);
                }

                positions.Remove(item);
                version = list.GetEnumerator();
                return true;
            }
        }

        public static void Push(GameGridInventory grid, bool settlement)
        {
            Active = grid != null && grid.GetType() == typeof(GameGridInventory) && PerfCoordinator.Begin(PerfCoordinator.SoldLoad) && PerfCoordinator.NoForeignGetter() ? new Scope(grid, settlement) : null;
        }

        public static List<GameItem> LookupView(GameInventory grid)
        {
            if (!PerfCoordinator.Enabled(PerfCoordinator.SoldLoad) || !PerfCoordinator.NoForeignGetter() ||
                !PerfCoordinator.NoForeignUidGetter() || !PerfCoordinator.LookupMethodClean ||
                grid.GetType() != typeof(GameGridInventory)) return grid.childItems;
            var entry = EmporiumEntry.Instance;
            if (entry == null || !ReferenceEquals(grid, entry.soldElement)) return grid.childItems;
            try
            {
                var scope = Active;
                // The readonly backing list is independent of the membership table's epoch.
                var items = scope != null && scope.Settlement && ReferenceEquals(scope.Grid, grid)
                    ? scope.ListFor(grid) : ModReflect.Get<List<GameItem>>(grid, "items");
                if (NativeUidItems(grid, items)) return items;
            }
            catch (Exception) {}
            return grid.childItems;
        }

        private static bool NativeUidItems(GameInventory grid, List<GameItem> items)
        {
            return items != null && grid.GetType() == typeof(GameGridInventory) &&
                GridSlotsHook.NativeItems((GameGridInventory)grid, items);
        }

        public static List<GameItem> CleanupView(GameInventory grid)
        {
            var s = Active;
            return s != null && s.Settlement && grid != null && s.Current() ? s.ListFor(grid) ?? grid.childItems : grid.childItems;
        }

        private static Membership Of(GameGridInventory grid)
        {
            var scope = Active;
            return scope != null && scope.Current() && grid.GetType() == typeof(GameGridInventory) ? scope.For(grid) : null;
        }

        public static bool Contains(List<GameItem> list, GameItem item, GameGridInventory grid)
        {
            var table = Of(grid);
            return table == null ? list.Contains(item) : table.Contains(list, item);
        }

        public static void Add(List<GameItem> list, GameItem item, GameGridInventory grid)
        {
            var table = Of(grid);
            if (table == null)
                list.Add(item);
            else
                table.Add(list, item);
        }

        public static bool Remove(List<GameItem> list, GameItem item, GameGridInventory grid)
        {
            var table = Of(grid);
            return table == null ? list.Remove(item) : table.Remove(list, item);
        }

        internal static void ValidateParent(GameInventory parent)
        {
            if (Active == null || !Active.DeferParent(parent as GameGridInventory)) parent.Validate();
        }

        internal static void ValidateBagShape(GameItem bag, GameGridInventory grid, List<GameItem> items)
        {
            if (Active == null || !Active.DeferBag(bag, grid, items)) bag.ValidateShapeState();
        }

        internal static void ValidateBagView(GameItem bag, GameGridInventory grid, List<GameItem> items)
        {
            if (Active == null || !Active.DeferBag(bag, grid, items)) bag.Validate();
        }

        internal static bool TrySlot(GameGridInventory grid, List<GameItem> items, GameItem item, out int index)
        {
            index = -1;
            var table = Active == null ? null : Of(grid);
            return table != null && table.TryIndex(items, item, out index);
        }

        public static void EnterSold(bool open)
        {
            var entry = EmporiumEntry.Instance;
            Push(entry == null ? null : entry.soldElement, open);
        }
    }

    internal static class SoldIL
    {
        private static readonly MethodInfo ShapeState = AccessTools.DeclaredMethod(typeof(GameItem), nameof(GameItem.ValidateShapeState));
        private static readonly MethodInfo ItemView = AccessTools.DeclaredMethod(typeof(GameItem), nameof(GameItem.Validate));
        private static readonly MethodInfo ParentView = AccessTools.DeclaredMethod(typeof(GameInventory), nameof(GameInventory.Validate));
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            return PerfCoordinator.Convert(original, instructions, Transform);
        }

        private static IEnumerable<CodeInstruction> Transform(List<CodeInstruction> il)
        {
            var calls = il.FindAll(i => i.Calls(ParentView));
            if (calls.Count != 1 || calls[0].opcode != OpCodes.Callvirt) return null;
            int index = il.IndexOf(calls[0]);
            if (index == 0 || !il[index-1].Calls(AccessTools.PropertyGetter(typeof(GameItem), "parentInventory"))) return null;
            calls[0].opcode = OpCodes.Call;
            calls[0].operand = new Action<GameInventory>(SoldRuntime.ValidateParent).Method;
            return il;
        }

        internal static bool CanBatchViews()
        {
            foreach (var method in new[]{AccessTools.DeclaredMethod(typeof(GameGridInventory),"Validate"),
                AccessTools.DeclaredMethod(typeof(GameItemElement),"Validate"),AccessTools.DeclaredMethod(typeof(GameItemElement),"ValidateSelectLocked"),
                AccessTools.DeclaredMethod(typeof(GameItem),"ComputeModifiedShapeState"),ShapeState})
            {
                if (!PerfCoordinator.OnlyKnownHook(method)) return false;
            }
            return true;
        }

        private static readonly List<GameItem> PublicList = new List<GameItem>();
        private static readonly MethodInfo ContainsMethod = new Func<GameItem, bool>(PublicList.Contains).Method;
        private static readonly MethodInfo AddMethod = new Action<GameItem>(PublicList.Add).Method;
        private static readonly MethodInfo RemoveMethod = new Func<GameItem, bool>(PublicList.Remove).Method;
        private static readonly MethodInfo EnumeratorMethod = new Func<List<GameItem>.Enumerator>(PublicList.GetEnumerator).Method;
        private static readonly MethodInfo Children = typeof(GameInventory).GetProperty("childItems").GetGetMethod();
        private static readonly MethodInfo Count = typeof(List<GameItem>).GetProperty("Count").GetGetMethod();
        private static readonly MethodInfo Item = typeof(List<GameItem>).GetProperty("Item").GetGetMethod();
        // Keep the original branch labels and exception block boundaries. Decline a changed instruction window.
        private static bool Boundary(CodeInstruction op)
        {
            return op.labels.Count != 0 || op.blocks.Count != 0;
        }

        private static readonly MethodInfo Lookup = AccessTools.DeclaredMethod(typeof(EmporiumEntry), nameof(EmporiumEntry.GetItemFromSoldElement));
        private static OpCode LongBranch(OpCode op)
        {
            if (op == OpCodes.Br_S) return OpCodes.Br;
            if (op == OpCodes.Brfalse_S) return OpCodes.Brfalse;
            if (op == OpCodes.Brtrue_S) return OpCodes.Brtrue;
            if (op == OpCodes.Beq_S) return OpCodes.Beq;
            if (op == OpCodes.Bge_S) return OpCodes.Bge;
            if (op == OpCodes.Bgt_S) return OpCodes.Bgt;
            if (op == OpCodes.Ble_S) return OpCodes.Ble;
            if (op == OpCodes.Blt_S) return OpCodes.Blt;
            if (op == OpCodes.Bne_Un_S) return OpCodes.Bne_Un;
            if (op == OpCodes.Bge_Un_S) return OpCodes.Bge_Un;
            if (op == OpCodes.Bgt_Un_S) return OpCodes.Bgt_Un;
            if (op == OpCodes.Ble_Un_S) return OpCodes.Ble_Un;
            if (op == OpCodes.Blt_Un_S) return OpCodes.Blt_Un;
            if (op == OpCodes.Leave_S) return OpCodes.Leave;
            return op;
        }

        private static bool NativeLookupLoop(List<CodeInstruction> actual)
        {
            // The pinned SDK method contains the getter, enumerator, UID comparison,
            // finally/Dispose and miss warning. Compare its complete consumer, including branches.
            var expected = PatchProcessor.GetOriginalInstructions(Lookup);
            if (actual.Count != 33 || expected.Count != actual.Count) return false;
            for (int i = 0; i < actual.Count; i++)
            {
                var a = actual[i]; var b = expected[i];
                if (LongBranch(a.opcode) != LongBranch(b.opcode) || a.blocks.Count != b.blocks.Count) return false;
                for (int k = 0; k < a.blocks.Count; k++)
                    if (a.blocks[k].blockType != b.blocks[k].blockType || a.blocks[k].catchType != b.blocks[k].catchType) return false;
                if (a.operand is Label al && b.operand is Label bl)
                {
                    int to = actual.FindIndex(op => op.labels.Contains(al));
                    if (to < 0 || expected.FindIndex(op => op.labels.Contains(bl)) != to) return false;
                }
                else if (a.operand is Label[] ax && b.operand is Label[] bx)
                {
                    if (ax.Length != bx.Length) return false;
                    for (int k = 0; k < ax.Length; k++)
                    {
                        int to = actual.FindIndex(op => op.labels.Contains(ax[k]));
                        if (to < 0 || expected.FindIndex(op => op.labels.Contains(bx[k])) != to) return false;
                    }
                }
                else if (a.operand is LocalBuilder av && b.operand is LocalBuilder bv)
                {
                    if (av.LocalIndex != bv.LocalIndex || av.LocalType != bv.LocalType) return false;
                }
                else if (!Equals(a.operand,b.operand)) return false;
            }
            return true;
        }

        internal static IEnumerable<CodeInstruction> Views(IEnumerable<CodeInstruction> input, bool lookup)
        {
            var code = new List<CodeInstruction>(input);
            if (lookup && !NativeLookupLoop(code)) return null;
            var found = code.FindAll(x => x.Calls(Children));
            if (found.Count != (lookup ? 1 : 2))
                return null;
            for (int k = 0; k < found.Count; ++k)
            {
                int j = code.IndexOf(found[k]);
                if (Boundary(found[k]) || j + 2 >= code.Count)
                    return null;
                if (lookup && !code[j + 1].Calls(EnumeratorMethod))
                    return null;
                if (!lookup && !(k == 0 ? code[j + 1].Calls(Count) : code[j + 2].Calls(Item)))
                    return null;
            }

            var result = new List<CodeInstruction>();
            foreach (var op in code)
            {
                if (!op.Calls(Children))
                {
                    result.Add(op);
                    continue;
                }

                MethodInfo target = lookup ? new Func<GameInventory, List<GameItem>>(SoldRuntime.LookupView).Method : new Func<GameInventory, List<GameItem>>(SoldRuntime.CleanupView).Method;
                result.Add(new CodeInstruction(OpCodes.Call, target));
            }

            return result;
        }

        internal static IEnumerable<CodeInstruction> ListCalls(IEnumerable<CodeInstruction> input, bool accept)
        {
            var code = new List<CodeInstruction>(input);
            var test = ContainsMethod;
            var write = accept ? AddMethod : RemoveMethod;
            if (code.FindAll(x => x.Calls(test)).Count != 1 || code.FindAll(x => x.Calls(write)).Count != 1)
                return null;
            foreach (var x in code)
                if ((x.Calls(test) || x.Calls(write)) && Boundary(x))
                    return null;
            FieldInfo items = null;
            if (!accept)
            {
                var fields = code.FindAll(op => op.opcode == OpCodes.Ldfld && op.operand is FieldInfo f &&
                    f.DeclaringType == typeof(GameGridInventory) && f.Name == "items" && f.FieldType == typeof(List<GameItem>));
                if (fields.Count != 2 || code.FindAll(op => op.Calls(ShapeState)).Count != 1 ||
                    code.FindAll(op => op.Calls(ItemView)).Count != 1) return null;
                items = (FieldInfo)fields[0].operand;
            }
            var result = new List<CodeInstruction>();
            foreach (var op in code)
            {
                if (!accept && (op.Calls(ShapeState) || op.Calls(ItemView)))
                {
                    // Branches to these calls must still load both added arguments.
                    var loadGrid = new CodeInstruction(OpCodes.Ldarg_0);
                    loadGrid.labels.AddRange(op.labels);
                    if (op.blocks.Count != 0) return null;
                    result.Add(loadGrid);
                    result.Add(new CodeInstruction(OpCodes.Ldarg_0));
                    result.Add(new CodeInstruction(OpCodes.Ldfld, items));
                    var method = op.Calls(ShapeState) ? new Action<GameItem,GameGridInventory,List<GameItem>>(SoldRuntime.ValidateBagShape).Method :
                        new Action<GameItem,GameGridInventory,List<GameItem>>(SoldRuntime.ValidateBagView).Method;
                    result.Add(new CodeInstruction(OpCodes.Call,method));
                    continue;
                }
                if (!op.Calls(test) && !op.Calls(write))
                {
                    result.Add(op);
                    continue;
                }

                result.Add(new CodeInstruction(OpCodes.Ldarg_0));
                MethodInfo target = op.Calls(test) ? new Func<List<GameItem>, GameItem, GameGridInventory, bool>(SoldRuntime.Contains).Method : accept ? new Action<List<GameItem>, GameItem, GameGridInventory>(SoldRuntime.Add).Method : new Func<List<GameItem>, GameItem, GameGridInventory, bool>(SoldRuntime.Remove).Method;
                result.Add(new CodeInstruction(OpCodes.Call, target));
            }

            return result;
        }
    }

    internal static class OpenPatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(bool __runOriginal, out SoldRuntime.Token __state)
        {
            __state = default;
            if (!__runOriginal) return;
            __state = SoldRuntime.Mark();
            SoldRuntime.EnterSold(true);
        }

        private static void Finalizer(SoldRuntime.Token __state)
        {
            SoldRuntime.Restore(__state);
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            return PerfCoordinator.Convert(original, instructions, input => SoldIL.Views(input, false));
        }
    }

    internal static class LookupPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            return PerfCoordinator.Convert(original, instructions, input => SoldIL.Views(input, true));
        }
    }

    internal static class AcceptPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            return PerfCoordinator.Convert(original, instructions, input => SoldIL.ListCalls(input, true));
        }
    }

    internal static class ExpelPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            return PerfCoordinator.Convert(original, instructions, input => SoldIL.ListCalls(input, false));
        }
    }

    internal static class LoadPatch
    {
        private static void Prefix(GameInventory __1, bool __runOriginal, out SoldRuntime.Token __state)
        {
            __state = default;
            if (!__runOriginal) return;
            __state = SoldRuntime.Mark();
            SoldRuntime.Active = null;
            if (__1 == null || __1.GetType() != typeof(GameGridInventory))
                return;
            var entry = EmporiumEntry.Instance;
            if (entry != null && ReferenceEquals(__1, entry.soldElement))
            {
                SoldRuntime.Push(entry.soldElement, false);
                if (SoldRuntime.Active != null)
                {
                    SoldRuntime.Active.Loading = true;
                    SoldRuntime.Active.BatchUI = SoldIL.CanBatchViews();
                }
            }
        }

        private static Exception Finalizer(SoldRuntime.Token __state, Exception __exception)
        {
            if (!__state.Entered) return __exception;
            var scope = SoldRuntime.Active;
            SoldRuntime.Active = null;
            try { scope?.Finish(); }
            catch (Exception error) { if (__exception == null) return error; UnityEngine.Debug.LogWarning(error); }
            finally { SoldRuntime.Restore(__state); }
            return __exception;
        }
    }

    internal static class DecodePatch
    {
        private static void Prefix(List<SaveItemNode> __0, bool __runOriginal, out SoldRuntime.DecodeFrame __state)
        {
            __state = default;
            if (!__runOriginal) return;
            __state = SoldRuntime.BeginDecode(__0);
        }

        private static void Postfix(GameItem __result, bool __runOriginal, SoldRuntime.DecodeFrame __state)
        {
            if (__runOriginal)
                SoldRuntime.DecodeResult(__result, __state);
        }

        private static void Finalizer(SoldRuntime.DecodeFrame __state)
        {
            SoldRuntime.EndDecode(__state);
        }
    }

    internal static class BulkPatch
    {
        private static void Prefix(bool __runOriginal, out SoldRuntime.Token __state)
        {
            __state = default;
            if (!__runOriginal) return;
            __state = SoldRuntime.Mark();
            SoldRuntime.EnterSold(false);
        }

        private static void Finalizer(SoldRuntime.Token __state)
        {
            SoldRuntime.Restore(__state);
        }
    }
}
