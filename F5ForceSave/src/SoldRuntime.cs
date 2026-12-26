using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace F5ForceSave
{
    // Only the sold inventory and its temporary decode carrier participate.
    // Never replace the public childItems getter or the individual item callbacks.
    internal sealed class SoldRuntime
    {
        [ThreadStatic] internal static SoldRuntime Current;
        internal readonly SoldRuntime Previous;
        internal readonly GameGridInventory Grid;
        internal readonly int Path;
        internal SaveItemNode Root;
        internal GameItem Carrier;
        private GameGridInventory dirtyCarrier;
        private bool dirtyGrid;
        private List<GameItem> live;
        private List<GameItem>.Enumerator version;
        private Dictionary<int, int> byId;
        private readonly List<GameItem> match = new List<GameItem>(1);
        private bool observeGetter;

        private SoldRuntime(int path, GameGridInventory grid)
        {
            Previous = Current;
            Grid = grid;
            Path = path;
        }

        internal static SoldRuntime Begin(int path, GameInventory destination = null)
        {
            if (!PerfCoordinator.Enabled(path)) return null;
            var entry = EmporiumEntry.Instance;
            var grid = entry == null ? null : entry.soldElement;
            if (grid == null || grid.GetType() != typeof(GameGridInventory) ||
                (path == PerfCoordinator.Load && !ReferenceEquals(destination, grid))) return null;
            var scope = new SoldRuntime(path, grid);
            if (path == PerfCoordinator.Open) scope.Index();
            return Current = scope;
        }

        private void Index()
        {
            try
            {
                // If another mod decorates the getter, ask it for the current
                // view on every query and removal, including indexed hits.
                var getter = AccessTools.PropertyGetter(typeof(GameGridInventory), "childItems");
                observeGetter = Harmony.GetPatchInfo(getter)?.Owners.Count > 0;
                live = ModReflect.Get<List<GameItem>>(Grid, "items");
                if (live == null) return;
                version = live.GetEnumerator();
                var map = new Dictionary<int, int>(live.Count);
                foreach (var item in live)
                {
                    if (item == null || item.GetType() != typeof(GameItemElement) || map.ContainsKey(item.uniqueId)) return;
                    map.Add(item.uniqueId, map.Count);
                }
                byId = map;
            }
            catch (Exception) { live = null; }
        }

        internal static List<GameItem> ForCleanup(GameInventory grid)
        {
            var s = Current;
            return s != null && s.live != null && !s.observeGetter && ReferenceEquals(grid, s.Grid)
                ? s.live : grid.childItems;
        }

        // This list is consumed only by the original local enumeration. Its
        // comparison, not-found behavior and all Harmony callbacks stay intact.
        internal static List<GameItem> ForLookup(GameInventory grid, int id)
        {
            var s = Current;
            var items = ForCleanup(grid);
            if (s?.byId == null || !ReferenceEquals(grid, s.Grid) || items == null ||
                items.Count != s.live.Count || !s.byId.TryGetValue(id, out int index)) return items;
            var stamp = s.version;
            try { stamp.MoveNext(); }
            catch (InvalidOperationException) { s.byId = null; return items; }
            var item = items[index];
            if (!ReferenceEquals(item, s.live[index]) || item.uniqueId != id) return items;
            s.match.Clear();
            s.match.Add(item);
            return s.match;
        }

        private static bool Plain(GameGridInventory grid, GameItem item)
        {
            return grid.GetType() == typeof(GameGridInventory) && item.GetType() == typeof(GameItemElement) &&
                grid.parentItemShapeModifierForItemFunc == null && grid.parentItemStateModifierForItemFunc == null &&
                grid.parentItemSpriteModifierForItemFunc == null && item.parentItemShapeModifierForItemFunc == null &&
                item.parentItemStateModifierForItemFunc == null && item.parentItemSpriteModifierForItemFunc == null;
        }

        // GameItem.ValidateShapeState has already computed the item's shape and
        // updated its own view. Fold only the following whole-grid redraw.
        internal static void ValidateParent(GameInventory parent, GameItem item)
        {
            var s = Current;
            if (s != null && s.Path != PerfCoordinator.Open && parent is GameGridInventory grid && Plain(grid, item))
            {
                if (ReferenceEquals(s.Grid, grid))
                {
                    s.dirtyGrid = true;
                    return;
                }
                var window = s.Root?.tempLink?.contentWindow;
                if (window != null && ReferenceEquals(window.childElement, grid) &&
                    (window.handler == null || !window.handler.gameObject.activeInHierarchy))
                {
                    s.dirtyCarrier = grid;
                    return;
                }
            }
            parent.Validate();
        }

        internal void FlushCarrier()
        {
            var pending = dirtyCarrier;
            dirtyCarrier = null;
            pending?.Validate();
        }

        // Expel has already removed the child and fired its events. Leave the final
        // removal intact so the empty bag gets the two normal validation calls.
        internal static GameItem ParentForRefresh(GameItem bag, GameGridInventory grid, GameItem item, List<GameItem> items)
        {
            var s = Current;
            if (s == null || bag == null || items.Count == 0 || bag.identifier != "sold_save_bag" ||
                bag.GetType() != typeof(GameItemElement) || bag.parentInventory != null ||
                !ReferenceEquals(bag.contentWindow?.childElement, grid) || !Plain(grid, item)) return bag;
            if (s.Path == PerfCoordinator.Load && ReferenceEquals(bag, s.Carrier)) return null;
            if (s.Path == PerfCoordinator.Open && ReferenceEquals(grid, s.Grid)) return null;
            return bag;
        }

        internal void Finish()
        {
            Current = Previous;
            try { FlushCarrier(); }
            finally { if (dirtyGrid) Grid.Validate(); }
        }
    }

    internal static class LoadPatch
    {
        private static void Prefix(GameInventory __1, bool __runOriginal, out SoldRuntime __state)
        {
            __state = __runOriginal ? SoldRuntime.Begin(PerfCoordinator.Load, __1) : null;
        }
        private static void Finalizer(SoldRuntime __state) { __state?.Finish(); }
    }

    internal static class DecodePatch
    {
        private static void Prefix(List<SaveItemNode> __0, bool __runOriginal, out SoldRuntime __state)
        {
            var s = SoldRuntime.Current;
            __state = null;
            if (!__runOriginal || s == null || s.Path != PerfCoordinator.Load || s.Root != null ||
                __0 == null || __0.Count == 0 || __0[0]?.identifier != "sold_save_bag") return;
            s.Root = __0[0];
            __state = s;
        }
        private static void Postfix(GameItem __result, SoldRuntime __state)
        {
            if (__state == null) return;
            __state.FlushCarrier();
            if (ReferenceEquals(__state.Root.tempLink, __result)) __state.Carrier = __result;
        }
        private static void Finalizer(SoldRuntime __state)
        {
            if (__state != null) __state.Root = null;
        }
    }

    internal static class BulkPatch
    {
        private static void Prefix(List<GameItem> __0, MethodBase __originalMethod, bool __runOriginal, out SoldRuntime __state)
        {
            int bit = __originalMethod.DeclaringType == typeof(PlayerStore) ? PerfCoordinator.Barter : PerfCoordinator.Sell;
            __state = __runOriginal && __0 != null && __0.Count > 1 ? SoldRuntime.Begin(bit) : null;
        }
        private static void Finalizer(SoldRuntime __state) { __state?.Finish(); }
    }

    internal static class ShapePatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            return PerfCoordinator.Convert(original, instructions, code =>
            {
                var validate = AccessTools.DeclaredMethod(typeof(GameInventory), "Validate");
                int i = code.FindIndex(c => c.Calls(validate));
                if (i < 1 || code.Count(c => c.Calls(validate)) != 1 || code[i].labels.Count != 0 ||
                    !code[i-1].Calls(AccessTools.PropertyGetter(typeof(GameItem), "parentInventory"))) return null;
                code[i].opcode = OpCodes.Call;
                code[i].operand = new Action<GameInventory, GameItem>(SoldRuntime.ValidateParent).Method;
                code.Insert(i, new CodeInstruction(OpCodes.Ldarg_0));
                return code;
            });
        }
    }

    internal static class ExpelPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            return PerfCoordinator.Convert(original, instructions, code =>
            {
                var items = AccessTools.DeclaredField(typeof(GameGridInventory), "items");
                int i = code.FindIndex(c => c.operand is MethodInfo m && m.DeclaringType == typeof(GraphUtils) &&
                    m.Name == "FindParentType" && m.ReturnType == typeof(GameItem));
                if (items?.FieldType != typeof(List<GameItem>) || i < 0 || i + 11 >= code.Count ||
                    code[i+1].opcode != OpCodes.Dup || code[i+2].opcode != OpCodes.Dup ||
                    !code[i+6].Calls(AccessTools.DeclaredMethod(typeof(GameItem), "ValidateShapeState")) ||
                    !code[i+11].Calls(AccessTools.DeclaredMethod(typeof(GameItem), "Validate"))) return null;
                code.InsertRange(i+1, new[] { new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldarg_1),
                    new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, items),
                    new CodeInstruction(OpCodes.Call, new Func<GameItem, GameGridInventory, GameItem, List<GameItem>, GameItem>(SoldRuntime.ParentForRefresh).Method) });
                return code;
            });
        }
    }

    internal static class OpenPatch
    {
        private static void Prefix(bool __runOriginal, out SoldRuntime __state)
        {
            __state = __runOriginal ? SoldRuntime.Begin(PerfCoordinator.Open) : null;
        }
        private static void Finalizer(SoldRuntime __state) { __state?.Finish(); }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            return PerfCoordinator.Convert(original, instructions, code =>
            {
                var getter = AccessTools.PropertyGetter(typeof(GameInventory), "childItems");
                var sold = AccessTools.PropertyGetter(typeof(EmporiumEntry), "soldElement");
                var length = AccessTools.PropertyGetter(typeof(List<GameItem>), "Count");
                var element = AccessTools.PropertyGetter(typeof(List<GameItem>), "Item");
                int count = 0;
                for (int i = 1; i + 1 < code.Count; i++)
                {
                    if (!code[i].Calls(getter)) continue;
                    if (!code[i-1].Calls(sold) || code[i].labels.Count != 0) return null;
                    // Only share the live list for these two read-only operations.
                    if (count == 0 ? !code[i+1].Calls(length) :
                        i + 2 >= code.Count || !code[i+1].IsLdloc() || !code[i+2].Calls(element)) return null;
                    code[i].opcode = OpCodes.Call;
                    code[i].operand = new Func<GameInventory, List<GameItem>>(SoldRuntime.ForCleanup).Method;
                    count++;
                }
                return count == 2 ? code : null;
            });
        }
    }

    internal static class LookupPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            return PerfCoordinator.Convert(original, instructions, code =>
            {
                var children = AccessTools.PropertyGetter(typeof(GameInventory), "childItems");
                var sold = AccessTools.PropertyGetter(typeof(EmporiumEntry), "soldElement");
                var iterator = AccessTools.DeclaredMethod(typeof(List<GameItem>), "GetEnumerator", Type.EmptyTypes);
                var uid = AccessTools.PropertyGetter(typeof(GameItem), "uniqueId");
                int i = code.FindIndex(c => c.Calls(children));
                if (i < 1 || i + 1 >= code.Count || code.Count(c => c.Calls(children)) != 1 ||
                    !code[i-1].Calls(sold) || !code[i+1].Calls(iterator) || code[i].labels.Count != 0 ||
                    code.Count(c => c.Calls(uid)) != 1) return null;
                code[i].opcode = OpCodes.Call;
                code[i].operand = new Func<GameInventory, int, List<GameItem>>(SoldRuntime.ForLookup).Method;
                code.Insert(i, new CodeInstruction(OpCodes.Ldarg_1));
                return code;
            });
        }
    }
}
