using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;

namespace F5ForceSave
{
    // One user option covers three independent sold-item paths. A changed checkout
    // method must not turn off loading, opening or the entry settings optimization.
    internal static class PerfCoordinator
    {
        internal const int Load = 1, SoldCompact = 2, Options = 4, Encode = 8, Open = 16, Sell = 32, Barter = 64, SnapshotFields = 128;
        internal const int Sales = Sell | Barter, SoldLoad = Load | Open | Sales;
        private const string Owner = "mod." + F5ForceSaveMod.ModId;
        private static int mainThread, effective;
        private static bool active;
        private static volatile bool dirty;
        internal static bool Starting;
        internal static Func<bool> CompatibilityChanged = null;
        internal static bool IsProvider { get { return active; } }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int ResolveYieldMask(int enabledMask) { return 0; }

        internal static int Settings()
        {
            int mask = 0;
            if (SaveSettings.PerformanceEnabled(SaveSettings.SoldLoadKey)) mask |= SoldLoad;
            if (SaveSettings.PerformanceEnabled(SaveSettings.SoldCompactKey)) mask |= SoldCompact;
            if (SaveSettings.PerformanceEnabled(SaveSettings.EntryOptionsKey)) mask |= Options;
            if (SaveSettings.PerformanceEnabled(SaveSettings.EncodeKey)) mask |= Encode;
            if (SaveSettings.PerformanceEnabled(SaveSettings.CustomerFieldsKey)) mask |= SnapshotFields;
            return mask;
        }

        // Only report paths the player requested. Rechecking on load, on a
        // settings change or after a Harmony rebuild must not repeat the notice.
        private static readonly HashSet<string> reported = new HashSet<string>();
        internal static void Yield(int bits, string mod, string reason)
        {
            if (bits == 0) return;
            var paths = new List<string>();
            if ((bits & Load) != 0) paths.Add("sold load");
            if ((bits & Open) != 0) paths.Add("sold settlement");
            if ((bits & Sell) != 0) paths.Add("sell multiple");
            if ((bits & Barter) != 0) paths.Add("barter");
            if ((bits & SoldCompact) != 0) paths.Add("compact sold saves");
            if ((bits & Encode) != 0) paths.Add("inventory encoding");
            if ((bits & Options) != 0) paths.Add("entry settings");
            if ((bits & SnapshotFields) != 0) paths.Add("snapshot fields");
            string message = "performance disabled [" + string.Join(", ", paths.ToArray()) +
                "] mod=" + mod + " (" + reason + ")";
            if (reported.Add(message)) UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + message);
        }

        private sealed class Hook
        {
            private readonly Func<MethodInfo> resolve;
            private readonly string name;
            private readonly HarmonyMethod prefix, postfix, transpiler, finalizer;
            internal readonly uint Expected;
            internal readonly int RequiredBy;
            internal MethodInfo Target;
            internal bool Installed, Matched, Failed;
            internal readonly List<MethodInfo> Callbacks = new List<MethodInfo>();

            internal Hook(int bits, string label, uint expected, Func<MethodInfo> target,
                MethodInfo before = null, MethodInfo after = null, MethodInfo rewrite = null, MethodInfo finish = null)
            {
                RequiredBy = bits;
                name = label;
                Expected = expected;
                resolve = target;
                prefix = Callback(before);
                postfix = Callback(after);
                transpiler = Callback(rewrite);
                finalizer = Callback(finish);
            }

            internal void Fail(string reason)
            {
                if (Failed) return;
                Failed = true;
                dirty = true;
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "performance: " + name + " (" + reason + ")");
            }

            private HarmonyMethod Callback(MethodInfo method)
            {
                if (method == null) return null;
                Callbacks.Add(method);
                return new HarmonyMethod(method) { priority = Priority.Last };
            }

            internal bool Registered(int requested)
            {
                if (!Installed || Failed) return false;
                // A dependency without a patch has already passed the original
                // IL check. Other mods may observe or extend it independently.
                if (Callbacks.Count == 0) return true;
                var info = Harmony.GetPatchInfo(Target);
                if (info == null || !Present(info.Prefixes, prefix) || !Present(info.Postfixes, postfix) ||
                    !Present(info.Transpilers, transpiler) || !Present(info.Finalizers, finalizer))
                {
                    Yield(requested & RequiredBy, "unknown", name + " missing F5 patch");
                    return false;
                }
                if (Matched) return true;

                // Inspect the published chain here, after Harmony finished rebuilding
                // the wrapper. During a transpiler call it can still show the old owners.
                var owners = info.Transpilers.Where(p => p.owner != Owner)
                    .Select(p => ModLoader.ModIdOfAssembly(p.PatchMethod.Module.Assembly) ?? p.owner)
                    .Distinct().OrderBy(id => id, StringComparer.Ordinal).ToArray();
                Yield(requested & RequiredBy, owners.Length == 0 ? "unknown" : string.Join(", ", owners),
                    name + " changed call site" + (owners.Length > 1 ? ", transpiler candidates" : ""));
                return false;
            }

            private static bool Present(IEnumerable<Patch> patches, HarmonyMethod expected)
            {
                return expected == null || patches.Count(p => p.owner == Owner && p.PatchMethod == expected.method) == 1;
            }

            internal void Install(Harmony harmony)
            {
                if (Failed || Installed) return;
                try
                {
                    Target = resolve();
                    if (Target == null) throw new MissingMethodException(name);
                    uint actual = Signature(Target);
                    if (actual != Expected) throw new InvalidOperationException("game IL " + actual + ", expected " + Expected);
                    Matched = true;
                    if (Callbacks.Count != 0)
                    {
                        if (transpiler != null) Matched = false;
                        harmony.Patch(Target, prefix, postfix, transpiler, finalizer);
                    }
                    Installed = true;
                }
                catch (Exception ex)
                {
                    Fail(ex.Message);
                    Remove(harmony);
                }
            }

            internal void Remove(Harmony harmony)
            {
                Installed = Matched = false;
                for (int i = Callbacks.Count - 1; i >= 0; i--)
                {
                    try { harmony.Unpatch(Target, Callbacks[i]); }
                    catch (Exception ex) { Fail(ex.Message); }
                }
            }
        }

        private static readonly Hook[] Hooks = {
            new Hook(Encode | SoldCompact, "PlayerStore.EncodeSaveItem", 3246365761u,
                () => AccessTools.DeclaredMethod(typeof(PlayerStore), "EncodeSaveItem", new[] { typeof(string), typeof(PixelElement), typeof(PixelWindow) }),
                before: AccessTools.DeclaredMethod(typeof(SoldEncoding), "Prefix"),
                rewrite: AccessTools.DeclaredMethod(typeof(SoldEncoding), "Transpiler"),
                finish: AccessTools.DeclaredMethod(typeof(SoldEncoding), "Finalizer")),
            new Hook(Encode | SoldCompact, "SaveManager.EncodeNodes", 2555964537u,
                () => AccessTools.DeclaredMethod(typeof(SaveManager), "EncodeNodes", new[] { typeof(GraphNodeStorage) })),
            new Hook(Encode | SoldCompact, "SaveManager.EncodeNode", 2521822014u,
                () => AccessTools.DeclaredMethod(typeof(SaveManager), "EncodeNode", new[] { typeof(GameItem) })),
            new Hook(Encode, "PixelWindow.set_childElement", 798313884u,
                () => AccessTools.DeclaredMethod(typeof(PixelWindow), "set_childElement", new[] { typeof(PixelElement) })),
            new Hook(Encode, "PixelWindow.ChildStorage", 3304959887u,
                () => AccessTools.DeclaredMethod(typeof(PixelWindow), "ChildStorage", Type.EmptyTypes)),
            new Hook(SoldCompact, "SaveItemNode.OnBeforeSerialize", 1002002045u,
                () => AccessTools.DeclaredMethod(typeof(SaveItemNode), "OnBeforeSerialize", Type.EmptyTypes)),
            new Hook(SoldCompact, "SaveItemNode.OnAfterDeserialize", 2706423382u,
                () => AccessTools.DeclaredMethod(typeof(SaveItemNode), "OnAfterDeserialize", Type.EmptyTypes)),
            new Hook(Load, "PlayerStore.DecodeSaveItem", 2198655066u,
                () => AccessTools.DeclaredMethod(typeof(PlayerStore), "DecodeSaveItem", new[] { typeof(string), typeof(GameInventory) }),
                before: AccessTools.DeclaredMethod(typeof(LoadPatch), "Prefix"),
                finish: AccessTools.DeclaredMethod(typeof(LoadPatch), "Finalizer")),
            new Hook(Load, "SaveManager.DecodeNodes", 2377353501u,
                () => AccessTools.DeclaredMethod(typeof(SaveManager), "DecodeNodes", new[] { typeof(List<SaveItemNode>) }),
                before: AccessTools.DeclaredMethod(typeof(DecodePatch), "Prefix"),
                after: AccessTools.DeclaredMethod(typeof(DecodePatch), "Postfix"),
                finish: AccessTools.DeclaredMethod(typeof(DecodePatch), "Finalizer")),
            new Hook(Load, "SaveManager.DecodeNodesInternal", 2605536497u,
                () => AccessTools.DeclaredMethod(typeof(SaveManager), "DecodeNodesInternal", new[] { typeof(List<SaveItemNode>) })),
            new Hook(Load | Sales, "GameGridInventory.Validate", 1842066029u,
                () => AccessTools.DeclaredMethod(typeof(GameGridInventory), "Validate", Type.EmptyTypes)),
            new Hook(Load | Sales, "GameGridInventory.UncheckedAccept", 202635595u,
                () => AccessTools.DeclaredMethod(typeof(GameGridInventory), "UncheckedAccept", new[] { typeof(GameItem) })),
            new Hook(Load | Sales, "GameItem.ValidateShapeState", 3741083436u,
                () => AccessTools.DeclaredMethod(typeof(GameItem), "ValidateShapeState", Type.EmptyTypes),
                rewrite: AccessTools.DeclaredMethod(typeof(ShapePatch), "Transpiler")),
            new Hook(Load | Open, "GameGridInventory.Expel", 4088086371u,
                () => AccessTools.DeclaredMethod(typeof(GameGridInventory), "Expel", new[] { typeof(GameItem) }),
                rewrite: AccessTools.DeclaredMethod(typeof(ExpelPatch), "Transpiler")),
            new Hook(Sell, "NegociationUIManager.SellMultiple", 365852364u,
                () => AccessTools.DeclaredMethod(typeof(NegociationUIManager), "SellMultiple", new[] { typeof(List<GameItem>), typeof(bool) }),
                before: AccessTools.DeclaredMethod(typeof(BulkPatch), "Prefix"),
                finish: AccessTools.DeclaredMethod(typeof(BulkPatch), "Finalizer")),
            new Hook(Barter, "PlayerStore.OnItemsSold", 819614373u,
                () => AccessTools.DeclaredMethod(typeof(PlayerStore), "OnItemsSold", new[] { typeof(List<GameItem>) }),
                before: AccessTools.DeclaredMethod(typeof(BulkPatch), "Prefix"),
                finish: AccessTools.DeclaredMethod(typeof(BulkPatch), "Finalizer")),
            new Hook(Open, "SoldItem.HandleSoldItem", 1653075611u,
                () => AccessTools.DeclaredMethod(typeof(SoldItem), "HandleSoldItem", Type.EmptyTypes),
                before: AccessTools.DeclaredMethod(typeof(OpenPatch), "Prefix"),
                rewrite: AccessTools.DeclaredMethod(typeof(OpenPatch), "Transpiler"),
                finish: AccessTools.DeclaredMethod(typeof(OpenPatch), "Finalizer")),
            new Hook(Open, "EmporiumEntry.GetItemFromSoldElement", 3598532674u,
                () => AccessTools.DeclaredMethod(typeof(EmporiumEntry), "GetItemFromSoldElement", new[] { typeof(int) }),
                rewrite: AccessTools.DeclaredMethod(typeof(LookupPatch), "Transpiler")),
            new Hook(Open, "GameGridInventory.get_childItems", 3227288954u,
                () => AccessTools.DeclaredMethod(typeof(GameGridInventory), "get_childItems", Type.EmptyTypes)),
            new Hook(Open, "GameItem.get_uniqueId", 560107621u,
                () => AccessTools.DeclaredMethod(typeof(GameItem), "get_uniqueId", Type.EmptyTypes)),
            new Hook(Options, "EmporiumEntry.Start", 2870541740u,
                () => AccessTools.DeclaredMethod(typeof(EmporiumEntry), "Start", Type.EmptyTypes),
                rewrite: AccessTools.DeclaredMethod(typeof(EntryOptionsCall), "Transpiler")),
            new Hook(Options, "EmporiumOption.ApplySetting", 3939756180u,
                () => AccessTools.DeclaredMethod(typeof(EmporiumOption), "ApplySetting", new[] { typeof(bool) }),
                rewrite: AccessTools.DeclaredMethod(typeof(ApplyOptionsHook), "Transpiler")),
            new Hook(Options, "KeyBindHelper.Save", 431393349u,
                () => AccessTools.DeclaredMethod(typeof(KeyBindHelper), "Save", Type.EmptyTypes),
                rewrite: AccessTools.DeclaredMethod(typeof(SaveBindingsHook), "Transpiler"))
        };

        private static string TypeName(Type type)
        {
            return type.Name.StartsWith("<>c__DisplayClass", StringComparison.Ordinal) ? "closure" : type.Name;
        }

        // FNV-1a over stable IL names, calls, branch destinations and literals.
        // Use instruction indices for jumps, independent of short/long branch encoding.
        private static uint Signature(MethodInfo target)
        {
            var code = PatchProcessor.GetOriginalInstructions(target);
            var labels = new Dictionary<Label, int>();
            for (int i = 0; i < code.Count; ++i)
                foreach (var label in code[i].labels) labels[label] = i;
            uint hash = 2166136261u;
            foreach (var op in code)
            {
                string name = op.opcode.Name, value = "";
                if (op.operand is Label dest)
                {
                    if (op.opcode.OperandType == OperandType.ShortInlineBrTarget) name = name.Substring(0, name.Length - 2);
                    value = labels[dest].ToString(CultureInfo.InvariantCulture);
                }
                else if (op.operand is Label[] targets) value = string.Join(",", targets.Select(t => labels[t]));
                else if (op.operand is Type type) value = TypeName(type);
                else if (op.operand is MemberInfo member)
                {
                    value = TypeName(member.DeclaringType) + "." + member.Name;
                    if (member is MethodBase method) value += "/" + method.GetParameters().Length;
                }
                else if (op.operand is string || name.StartsWith("ldc.i", StringComparison.Ordinal))
                    value = System.Convert.ToString(op.operand, CultureInfo.InvariantCulture);
                foreach (char c in name + ":" + value + "|") hash = unchecked((hash ^ c) * 16777619);
            }
            return hash;
        }

        // Harmony may rebuild a method after a second mod patches it. Check the actual input again.
        internal static IEnumerable<CodeInstruction> Convert(MethodBase original, IEnumerable<CodeInstruction> instructions,
            Func<List<CodeInstruction>, IEnumerable<CodeInstruction>> transform)
        {
            var hook = Hooks.First(h => h.Target == original);
            var input = instructions.ToList();
            hook.Matched = false;
            dirty = true;
            if (hook.Failed) return input;
            var output = transform(input.Select(c => new CodeInstruction(c)).ToList());
            // Keep the matcher registered on a miss. A later rebuild (e.g.
            // removing the overlapping mod) can restore this path without restarting.
            if (output == null) return input;
            hook.Matched = true;
            return output;
        }

        internal static void Enable()
        {
            if (active) return;
            mainThread = Thread.CurrentThread.ManagedThreadId;
            var harmony = new Harmony(Owner);
            foreach (var hook in Hooks) hook.Install(harmony);
            active = true;
            Refresh();
        }

        internal static void Disable()
        {
            active = false;
            effective = 0;
            CompatibilityChanged = null;
            var harmony = new Harmony(Owner);
            foreach (var hook in Hooks.Reverse()) hook.Remove(harmony);
        }

        internal static void Refresh()
        {
            if (!active) return;
            dirty = false;
            effective = 0;
            try
            {
                int mask = Settings();
                mask &= ~ResolveYieldMask(mask);
                foreach (var hook in Hooks)
                    if ((mask & hook.RequiredBy) != 0 && !hook.Registered(mask)) mask &= ~hook.RequiredBy;
                effective = mask;
            }
            catch (Exception e) { UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "performance settings: " + e.Message); }
        }

        internal static bool Enabled(int bit)
        {
            if (!active || Thread.CurrentThread.ManagedThreadId != mainThread || (!Starting && !F5ForceSaveMod.ListenerActive)) return false;
            if (dirty || (CompatibilityChanged != null && CompatibilityChanged())) Refresh();
            return (effective & bit) != 0;
        }
    }
}
