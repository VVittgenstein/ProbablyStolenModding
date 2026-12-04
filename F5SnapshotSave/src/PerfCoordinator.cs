using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;

namespace F5SnapshotSave
{
    internal static class PerfCoordinator
    {
        internal const int SoldLoad = 1, SoldCompact = 2, Options = 4, GridSlots = 8;
        private const string Registry = "VVittgenstein.F5.perf.v1.registry";
        private const string Role = F5SnapshotSaveMod.ModId;
        private const string Other = "F5ForceSave";
        private const string Plus = "F5SnapshotSave", Force = "F5ForceSave";
        private const string HarmonyId = "mod." + Role;
        private static readonly object Gate = typeof(GameGridInventory);
        internal static readonly MethodInfo GridGetter = AccessTools.PropertyGetter(typeof(GameGridInventory), "childItems");
        internal static readonly MethodInfo BaseGetter = AccessTools.PropertyGetter(typeof(GameInventory), "childItems");
        private static int mainThread, effective;
        // The loader discovers both entries before enabling them. Keep its live flag for
        // hot grid calls occurring between enable callbacks and the next operation boundary.
        private static LoadedMod observedPlus;
        private static bool plusWasRunning;
        private static bool installing, shapeMiss;
        internal static bool Starting;
        internal static long Epoch { get; private set; }
        private static LoadedMod ownerRecord, providerRecord;
        private static int registrationThread;
        private static Dictionary<string, object> registry;
        private static readonly MethodInfo Anchor = AccessTools.DeclaredMethod(typeof(PerfCoordinator), nameof(AnchorProbe));
        private static readonly MethodInfo AnchorPrefix = AccessTools.DeclaredMethod(typeof(PerfCoordinator), nameof(ProbeMounted));
        private static readonly MethodInfo LookupTarget = AccessTools.DeclaredMethod(typeof(EmporiumEntry), nameof(EmporiumEntry.GetItemFromSoldElement));
        private static readonly MethodInfo LookupTranspiler = AccessTools.DeclaredMethod(typeof(LookupPatch), "Transpiler");
        private static readonly MethodInfo UidGetter = AccessTools.PropertyGetter(typeof(GameItem), nameof(GameItem.uniqueId));
        private static readonly MethodInfo Receipt = AccessTools.DeclaredMethod(typeof(PerfCoordinator), nameof(ReceiptTranspiler));
        private static readonly MethodInfo LookupReceipt = AccessTools.DeclaredMethod(typeof(LookupPatch), nameof(ReceiptTranspiler));
        // Build 26525552 declares the base getter abstract. Only concrete methods have an executable wrapper.
        private static readonly MethodInfo[] ObservedGetters = BaseGetter.IsAbstract
            ? new[] { GridGetter, UidGetter } : new[] { GridGetter, BaseGetter, UidGetter };
        internal static IEnumerable<CodeInstruction> ReceiptTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            Interlocked.Increment(ref changed);
            return instructions;
        }

        private static int changed, inspected, verified;
        internal static Func<bool> CompatibilityChanged = null;
        private static Func<bool> providerChanged;
        private static string electedRole;
        private static bool getterClean, uidGetterClean;
        internal static bool LookupMethodClean { get; private set; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool AnchorProbe() { return false; }
        private static bool ProbeMounted(ref bool __result) { __result = true; return false; }

        private static Dictionary<string, object> Table()
        {
            if (registry != null) return registry;
            var domain = AppDomain.CurrentDomain;
            registry = domain.GetData(Registry) as Dictionary<string, object>;
            if (registry == null) domain.SetData(Registry, registry = new Dictionary<string, object>(StringComparer.Ordinal));
            return registry;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int ResolveYieldMask(int enabledMask) { return 0; }

        internal static int Settings()
        {
            int mask = 0;
            if (SaveSettings.PerformanceEnabled(SaveSettings.SoldLoadKey)) mask |= SoldLoad;
            if (SaveSettings.PerformanceEnabled(SaveSettings.SoldCompactKey)) mask |= SoldCompact;
            if (SaveSettings.PerformanceEnabled(SaveSettings.EntryOptionsKey)) mask |= Options;
            if (SaveSettings.PerformanceEnabled(SaveSettings.GridSlotsKey)) mask |= GridSlots;
            return mask;
        }

        private static int Provide()
        {
            int settings = Settings();
            int resolved = settings & ~ResolveYieldMask(settings);
            Table()[Role + ".watch"] = CompatibilityChanged;
            return resolved;
        }

        internal static bool IsProvider
        {
            get
            {
                lock (Gate)
                {
                    var table = Table();
                    try { Reconcile(table); return table.ContainsKey("owner") && Elected(table) == Role; }
                    catch (Exception) { return false; }
                }
            }
        }

        private static bool Running(Dictionary<string, object> table, string id)
        {
            object startup;
            return !table.ContainsKey(id + ".disabled") &&
                (ModHelper.IsModRunning(id) || (table.TryGetValue(id + ".starting", out startup) && ((Func<bool>)startup)()));
        }

        private static string Elected(Dictionary<string, object> table)
        {
            object provider;
            if (Running(table, Plus)) return table.TryGetValue(Plus, out provider) && provider is Func<int> ? Plus : null;
            return Running(table, Force) && table.TryGetValue(Force, out provider) && provider is Func<int> ? Force : null;
        }

        internal static void Enable()
        {
            lock (Gate)
            {
                var t = Table();
                registrationThread = Thread.CurrentThread.ManagedThreadId;
                t.Remove(Role + ".disabled");
                t[Role] = new Func<int>(Provide);
                t[Role + ".assembly"] = typeof(PerfCoordinator).Assembly;
                t[Role + ".starting"] = new Func<bool>(() => Starting);
                t[Role + ".mount"] = new Action(Mount);
                Refresh();
            }
        }

        private static void Forget(Dictionary<string, object> table, string id)
        {
            table.Remove(id);
            table.Remove(id + ".mount");
            table.Remove(id + ".starting");
            table.Remove(id + ".assembly");
            table.Remove(id + ".watch");
        }

        private static void Retire(Dictionary<string, object> table)
        {
            var detach = (Func<bool>)table["detach"];
            table.Remove("owner");
            table.Remove("refresh");
            table.Remove("invalidate");
            table.Remove("healthy");
            table.Remove("detach");
            if (!detach()) table["blocked"] = table["residue"];
            table.Remove("residue");
        }

        private static bool ReleasePhysical()
        {
            effective = 0;
            getterClean = uidGetterClean = LookupMethodClean = false;
            mainThread = 0;
            electedRole = null;
            providerChanged = null;
            Epoch++;
            return Detach(Hooks);
        }

        internal static void Disable()
        {
            lock (Gate)
            {
                var t = Table();
                registrationThread = 0;
                Forget(t, Role);
                t[Role + ".disabled"] = true;
                try { Refresh(); }
                finally { t.Remove(Role + ".disabled"); }
            }
        }

        private static void Reconcile(Dictionary<string, object> t)
        {
            if (t.ContainsKey("reconciling")) return;
            t["reconciling"] = true;
            try
            {
                foreach (string id in Roles)
                {
                    if (!t.ContainsKey(id)) continue;
                    var record = ModLoader.Mods.Find(m => m?.Manifest?.ID == id);
                    bool starting = ((Func<bool>)t[id + ".starting"])();
                    if (!Running(t, id) || (!starting && (record == null || !ReferenceEquals(record.Assembly, t[id + ".assembly"]))))
                        Forget(t, id);
                }
                object previous;
                t.TryGetValue("owner", out previous);
                if (previous != null && (!t.ContainsKey((string)previous) || !((Func<bool>)t["healthy"])()))
                    Retire(t);
                object refused;
                if (t.TryGetValue("blocked", out refused) && !((Func<bool>)refused)()) t.Remove("blocked");
                if (t.ContainsKey("owner") || t.ContainsKey("blocked")) return;
                string first = Equals(previous, Role) ? Other : Role;
                TryMount(t, first);
                if (!t.ContainsKey("owner")) TryMount(t, first == Role ? Other : Role);
            }
            finally { t.Remove("reconciling"); }
        }
        private static readonly string[] Roles = { Force, Plus };

        private static void TryMount(Dictionary<string, object> t, string id)
        {
            object provider, mount;
            if (t.TryGetValue(id, out provider) && provider is Func<int> && t.TryGetValue(id + ".mount", out mount))
                ((Action)mount)();
        }

        internal static void Refresh()
        {
            lock (Gate)
            {
                var t = Table();
                try
                {
                    Reconcile(t);
                    object refresh;
                    if (t.TryGetValue("refresh", out refresh)) ((Action)refresh)();
                }
                catch (Exception e)
                {
                    object invalidate;
                    if (t.TryGetValue("invalidate", out invalidate)) ((Action)invalidate)();
                    UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "performance refresh unavailable: " + e.Message);
                }
            }
        }

        private static void ReadSettings()
        {
            var table = Table();
            try
            {
                // Publish only a generation for which every registration was inspected.
                int revision = Volatile.Read(ref inspected);
                string elected = Elected(table);
                var mods = ModLoader.Mods;
                var owner = mods.Find(m => m?.Manifest?.ID == Role);
                var provider = elected == null ? null : mods.Find(m => m?.Manifest?.ID == elected);
                var plus = mods.Find(m => m?.Manifest?.ID == Plus);
                bool running = plus != null && plus.IsEnabled;
                int mask = elected == null ? 0 : ((Func<int>)table[elected])();
                bool gridClean = OnlyReceipt(GridGetter) && OnlyReceipt(BaseGetter);
                bool uidClean = OnlyReceipt(UidGetter);
                bool lookupClean = All(LookupTarget).All(p => p.owner == HarmonyId &&
                    (p.PatchMethod == LookupTranspiler || p.PatchMethod == LookupReceipt));
                if (ownerRecord != owner || providerRecord != provider || observedPlus != plus || running != plusWasRunning ||
                    elected != electedRole || effective != mask || LookupMethodClean != lookupClean || getterClean != gridClean || uidGetterClean != uidClean) Epoch++;
                ownerRecord = owner;
                providerRecord = provider;
                observedPlus = plus;
                plusWasRunning = running;
                electedRole = elected;
                effective = mask;
                LookupMethodClean = lookupClean;
                object watch;
                providerChanged = elected != null && table.TryGetValue(elected + ".watch", out watch) ? watch as Func<bool> : null;
                getterClean = gridClean;
                uidGetterClean = uidClean;
                Volatile.Write(ref verified, revision);
            }
            catch (Exception e)
            {
                Invalidate();
                UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "performance settings unavailable: " + e.Message);
            }
        }

        private static void Invalidate()
        {
            if (effective != 0 || LookupMethodClean || getterClean || uidGetterClean) Epoch++;
            getterClean = uidGetterClean = false;
            effective = 0;
            LookupMethodClean = false;
        }

        internal static bool Enabled(int bit)
        {
            int thread = Thread.CurrentThread.ManagedThreadId;
            if (thread != registrationThread) return false;
            if (mainThread == thread && AnchorProbe() && Volatile.Read(ref changed) == Volatile.Read(ref verified) &&
                (Starting || (ownerRecord != null && ownerRecord.IsEnabled)) &&
                (observedPlus != null && observedPlus.IsEnabled) == plusWasRunning &&
                (providerRecord == null || providerRecord.IsEnabled || Starting) &&
                (providerChanged == null || !providerChanged()))
                return (effective & bit) != 0;
            Refresh();
            return mainThread == thread && Volatile.Read(ref changed) == Volatile.Read(ref verified) && (effective & bit) != 0;
        }

        private static bool Registered(MethodInfo target, MethodInfo patch)
        {
            return All(target).Any(p => p.owner == HarmonyId && p.PatchMethod == patch);
        }
        private static bool HasResidual()
        {
            return Hooks.Any(h => h.Target != null && All(h.Target).Any(h.Owns)) ||
                ObservedGetters.Any(g => Registered(g, Receipt)) || Registered(Anchor, AnchorPrefix);
        }

        private static bool AllRegistered()
        {
            int revision = Volatile.Read(ref changed);
            foreach (var hook in Hooks)
            {
                var installed = All(hook.Target).Where(hook.Owns).ToArray();
                foreach (var expected in new[] { hook.Prefix, hook.Postfix, hook.Transpiler, hook.Finalizer, hook.Receipt })
                    if (expected != null && installed.Count(p => p.PatchMethod == expected.method) != 1) return false;
            }
            if (!AnchorProbe() || !Registered(Anchor, AnchorPrefix) ||
                !ObservedGetters.All(g => All(g).Count(p => p.owner == HarmonyId && p.PatchMethod == Receipt) == 1)) return false;
            Volatile.Write(ref inspected, revision);
            return true;
        }

        internal static bool Begin(int bit)
        {
            if (Thread.CurrentThread.ManagedThreadId != registrationThread) return false;
            Refresh();
            return mainThread != 0 && Volatile.Read(ref changed) == Volatile.Read(ref verified) && (effective & bit) != 0;
        }

        private sealed class Hook
        {
            internal readonly MethodInfo Target;
            internal readonly int Token, Count;
            internal readonly HarmonyMethod Prefix, Postfix, Transpiler, Finalizer, Receipt;
            internal Hook(MethodInfo target, int token, int count, MethodInfo prefix = null, MethodInfo postfix = null,
                MethodInfo transpiler = null, MethodInfo finalizer = null, bool lastPrefix = false, bool lastTranspiler = false,
                Func<IEnumerable<CodeInstruction>, IEnumerable<CodeInstruction>> receipt = null)
            {
                Target = target;
                Token = token;
                Count = count;
                Prefix = Patch(prefix, lastPrefix);
                Postfix = Patch(postfix, false);
                Transpiler = Patch(transpiler, lastTranspiler);
                Finalizer = Patch(finalizer, false);
                Receipt = new HarmonyMethod(receipt == null ? PerfCoordinator.Receipt : receipt.Method);
            }

            private static HarmonyMethod Patch(MethodInfo method, bool last)
            {
                if (method == null) return null;
                var patch = new HarmonyMethod(method);
                if (last) patch.priority = Priority.Last;
                return patch;
            }

            internal bool Owns(Patch p)
            {
                return p.owner == HarmonyId && (p.PatchMethod == Prefix?.method || p.PatchMethod == Postfix?.method ||
                    p.PatchMethod == Transpiler?.method || p.PatchMethod == Finalizer?.method || p.PatchMethod == Receipt?.method);
            }
        }

        internal static MethodBase TargetFor(Type group)
        {
            return Hooks.Single(h => h.Transpiler?.method.DeclaringType == group).Target;
        }

        private static readonly Hook[] Hooks =
        {
            new Hook(AccessTools.DeclaredMethod(typeof(PlayerStore), "EncodeSaveItem"), 100669384, 22,
                prefix: AccessTools.DeclaredMethod(typeof(SoldEncoding), "Prefix"),
                postfix: AccessTools.DeclaredMethod(typeof(SoldEncoding), "Postfix")),
            new Hook(AccessTools.DeclaredMethod(typeof(PlayerStore), "DecodeSaveItem"), 100669388, 102,
                prefix: AccessTools.DeclaredMethod(typeof(LoadPatch), "Prefix"),
                finalizer: AccessTools.DeclaredMethod(typeof(LoadPatch), "Finalizer")),
            new Hook(AccessTools.DeclaredMethod(typeof(SaveManager), "DecodeNodes"), 100678227, 13,
                prefix: AccessTools.DeclaredMethod(typeof(DecodePatch), "Prefix"),
                postfix: AccessTools.DeclaredMethod(typeof(DecodePatch), "Postfix"),
                finalizer: AccessTools.DeclaredMethod(typeof(DecodePatch), "Finalizer")),
            new Hook(AccessTools.DeclaredMethod(typeof(GameItem), "ValidateShapeState"), 100675745, 75,
                receipt: SoldIL.ReceiptTranspiler, transpiler: AccessTools.DeclaredMethod(typeof(SoldIL), "Transpiler")),
            new Hook(AccessTools.DeclaredMethod(typeof(GameGridInventory), "UncheckedAccept"), 100675169, 90,
                receipt: AcceptPatch.ReceiptTranspiler,
                transpiler: AccessTools.DeclaredMethod(typeof(AcceptPatch), "Transpiler")),
            new Hook(AccessTools.DeclaredMethod(typeof(GameGridInventory), "Expel"), 100675170, 106,
                receipt: ExpelPatch.ReceiptTranspiler,
                transpiler: AccessTools.DeclaredMethod(typeof(ExpelPatch), "Transpiler")),
            new Hook(AccessTools.DeclaredMethod(typeof(PlayerStore), "OnItemsSold"), 100669516, 38,
                prefix: AccessTools.DeclaredMethod(typeof(BulkPatch), "Prefix"),
                finalizer: AccessTools.DeclaredMethod(typeof(BulkPatch), "Finalizer")),
            new Hook(AccessTools.DeclaredMethod(typeof(SoldItem), "HandleSoldItem"), 100671276, 160,
                prefix: AccessTools.DeclaredMethod(typeof(OpenPatch), "Prefix"),
                receipt: OpenPatch.ReceiptTranspiler,
                transpiler: AccessTools.DeclaredMethod(typeof(OpenPatch), "Transpiler"),
                finalizer: AccessTools.DeclaredMethod(typeof(OpenPatch), "Finalizer"),
                lastPrefix: true),
            new Hook(AccessTools.DeclaredMethod(typeof(EmporiumEntry), "GetItemFromSoldElement"), 100677821, 33,
                receipt: LookupPatch.ReceiptTranspiler,
                transpiler: AccessTools.DeclaredMethod(typeof(LookupPatch), "Transpiler")),
            new Hook(AccessTools.DeclaredMethod(typeof(GameGridInventory), "GetIncompleteItemInventorySlot"), 100675167, 18,
                receipt: GridSlotsHook.ReceiptTranspiler,
                transpiler: AccessTools.DeclaredMethod(typeof(GridSlotsHook), "Transpiler"),
                lastTranspiler: true),
            new Hook(AccessTools.DeclaredMethod(typeof(GameGridInventory), "get_children"), 100675110, 4,
                receipt: GridChildren.ReceiptTranspiler,
                transpiler: AccessTools.DeclaredMethod(typeof(GridChildren), "Transpiler")),
            new Hook(AccessTools.DeclaredMethod(typeof(EmporiumEntry), "Start"), 100677748, 946,
                receipt: EntryOptionsCall.ReceiptTranspiler,
                transpiler: AccessTools.DeclaredMethod(typeof(EntryOptionsCall), "Transpiler")),
            new Hook(AccessTools.DeclaredMethod(typeof(EmporiumOption), "ApplySetting"), 100669142, 241,
                prefix: AccessTools.DeclaredMethod(typeof(ApplyOptionsHook), "Prefix"),
                receipt: ApplyOptionsHook.ReceiptTranspiler,
                transpiler: AccessTools.DeclaredMethod(typeof(ApplyOptionsHook), "Transpiler"),
                finalizer: AccessTools.DeclaredMethod(typeof(ApplyOptionsHook), "Finalizer")),
            new Hook(AccessTools.DeclaredMethod(typeof(KeyBindHelper), "Save"), 100666631, 25,
                prefix: AccessTools.DeclaredMethod(typeof(SaveBindingsHook), "Prefix"),
                receipt: SaveBindingsHook.ReceiptTranspiler,
                transpiler: AccessTools.DeclaredMethod(typeof(SaveBindingsHook), "Transpiler"),
                finalizer: AccessTools.DeclaredMethod(typeof(SaveBindingsHook), "Finalizer")),
        };

        private static IEnumerable<Patch> All(MethodBase method)
        {
            var patches = Harmony.GetPatchInfo(method);
            return patches == null ? Enumerable.Empty<Patch>() :
                patches.Prefixes.Concat(patches.Postfixes).Concat(patches.Transpilers).Concat(patches.Finalizers).Concat(patches.InnerPrefixes).Concat(patches.InnerPostfixes);
        }

        private static bool OnlyReceipt(MethodBase method)
        {
            return All(method).All(p => p.owner == HarmonyId && p.PatchMethod == Receipt);
        }

        private static bool GetterStateCurrent()
        {
            if (Thread.CurrentThread.ManagedThreadId != registrationThread) return false;
            if (Volatile.Read(ref changed) == Volatile.Read(ref verified)) return mainThread != 0;
            Refresh();
            return mainThread != 0 && Volatile.Read(ref changed) == Volatile.Read(ref verified);
        }

        internal static bool NoForeignGetter() { return GetterStateCurrent() && getterClean; }
        internal static bool NoForeignUidGetter() { return GetterStateCurrent() && uidGetterClean; }

        internal static List<CodeInstruction> ShapeMiss(List<CodeInstruction> original)
        {
            if (installing) shapeMiss = true;
            return original;
        }

#if BENCHMARK
        internal static bool BenchmarkMounted { get { return AnchorProbe(); } }
        internal static int MeasuredTargets(bool mounted)
        {
            int n = 0;
            foreach (var hook in Hooks)
            {
                bool present = false;
                foreach (var registration in All(hook.Target))
                {
                    if (registration.owner != "mod." + Force && registration.owner != "mod." + Plus) continue;
                    var method = registration.PatchMethod;
                    var type = method.DeclaringType;
                    if (type == null || registration.owner != "mod." + type.Namespace) continue;
                    var entries = new[] { hook.Prefix, hook.Postfix, hook.Transpiler, hook.Finalizer, hook.Receipt };
                    if (!entries.Any(p => p != null && p.method.Name == method.Name && p.method.DeclaringType.Name == type.Name)) continue;
                    if (!mounted || !hook.Owns(registration)) throw new InvalidOperationException("unexpected product hook on " + hook.Target.Name);
                    present = true;
                }
                if (present) n++;
            }
            foreach (var getter in new[] { GridGetter, BaseGetter, UidGetter })
            {
                var receipts = All(getter).Where(p => (p.owner == "mod." + Force || p.owner == "mod." + Plus) &&
                    p.PatchMethod.Name == nameof(ReceiptTranspiler)).ToArray();
                int expected = mounted && !getter.IsAbstract ? 1 : 0;
                if (receipts.Length != expected || receipts.Any(p => p.owner != HarmonyId || p.PatchMethod != Receipt))
                    throw new InvalidOperationException("benchmark getter registrations differ on " + getter.Name);
            }
            if (mounted ? !AllRegistered() || n != Hooks.Length : n != 0 || HasResidual())
                throw new InvalidOperationException("benchmark product registrations differ from requested mode");
            return n;
        }
#endif

        private static bool Detach(IEnumerable<Hook> attempted)
        {
            var harmony = new Harmony(HarmonyId);
            bool clean = true;
            foreach (var hook in attempted)
            {
                if (hook.Target == null) continue;
                try
                {
                    var owned = All(hook.Target).Where(p => p.owner == HarmonyId).ToArray();
                    if (!owned.Any(hook.Owns)) continue;
                    if (hook.Transpiler != null)
                        harmony.CreateClassProcessor(hook.Transpiler.method.DeclaringType).Unpatch();
                    else if (owned.All(hook.Owns))
                        harmony.Unpatch(hook.Target, HarmonyPatchType.All, HarmonyId);
                    else
                        foreach (var patch in owned.Where(hook.Owns)) harmony.Unpatch(hook.Target, patch.PatchMethod);
                    if (All(hook.Target).Any(hook.Owns)) clean = false;
                }
                catch (Exception e)
                {
                    clean = false;
                    UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "removing performance hook: " + e.Message);
                }
            }
            foreach (var getter in ObservedGetters)
            {
                try
                {
                    if (Registered(getter, Receipt)) harmony.Unpatch(getter, Receipt);
                    if (Registered(getter, Receipt)) clean = false;
                }
                catch (Exception e)
                {
                    clean = false;
                    UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "removing getter receipt: " + e.Message);
                }
            }
            try
            {
                if (Registered(Anchor, AnchorPrefix)) harmony.Unpatch(Anchor, AnchorPrefix);
                if (Registered(Anchor, AnchorPrefix)) clean = false;
            }
            catch (Exception e)
            {
                clean = false;
                UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "removing the ownership sentinel: " + e.Message);
            }
            return clean;
        }

        private static void Mount()
        {
            var table = Table();
            if (table.ContainsKey("owner") || table.ContainsKey("blocked") || installing) return;
            if (HasResidual())
            {
                table["blocked"] = new Func<bool>(HasResidual);
                return;
            }
            installing = true;
            shapeMiss = false;
            var attempted = new List<Hook>();
            try
            {
                // Exact module and per-method identity plus decoded IL shape for Steam build 26525552.
                var module = new Guid("911508a6-e0eb-4cc0-91e8-e14b16ea28d7");
                foreach (var hook in Hooks)
                    if (hook.Target == null || hook.Target.Module.ModuleVersionId != module ||
                        hook.Target.MetadataToken != hook.Token || PatchProcessor.GetOriginalInstructions(hook.Target).Count != hook.Count)
                        throw new InvalidOperationException("unsupported game IL for " + hook.Token.ToString());
                if (GridGetter.Module.ModuleVersionId != module || GridGetter.MetadataToken != 100675111 ||
                    BaseGetter.MetadataToken != 100675271 || !BaseGetter.IsAbstract ||
                    UidGetter.MetadataToken != 100675607 || PatchProcessor.GetOriginalInstructions(UidGetter).Count != 3)
                    throw new InvalidOperationException("unsupported inventory or UID getters");
                var harmony = new Harmony(HarmonyId);
                foreach (var getter in ObservedGetters)
                    harmony.CreateProcessor(getter).AddTranspiler(Receipt).Patch();
                foreach (var hook in Hooks)
                {
                    if (All(hook.Target).Any(hook.Owns))
                    {
                        table["blocked"] = new Func<bool>(HasResidual);
                        throw new InvalidOperationException("unexpected existing performance hook on " + hook.Target.Name);
                    }
                    attempted.Add(hook);
                    // The SDK's single-method processor has one transpiler slot. A
                    // manually selected class batches both transpilers in one wrapper.
                    if (hook.Transpiler != null)
                        harmony.CreateClassProcessor(hook.Transpiler.method.DeclaringType).Patch();
                    else
                        harmony.CreateProcessor(hook.Target).AddPrefix(hook.Prefix).AddPostfix(hook.Postfix)
                            .AddFinalizer(hook.Finalizer).AddTranspiler(hook.Receipt).Patch();
                    var expected = new[] { hook.Prefix, hook.Postfix, hook.Transpiler, hook.Finalizer, hook.Receipt }.Where(p => p != null);
                    var actual = All(hook.Target).Where(hook.Owns).ToArray();
                    if (expected.Any(h => actual.Count(p => p.PatchMethod == h.method) != 1))
                        throw new InvalidOperationException("incomplete registration on " + hook.Target.Name);
                    if (shapeMiss) throw new InvalidOperationException("changed IL in " + hook.Target.Name);
                }
                harmony.Patch(Anchor, prefix: new HarmonyMethod(AnchorPrefix));
                if (!AllRegistered()) throw new InvalidOperationException("incomplete performance registration");
                mainThread = Thread.CurrentThread.ManagedThreadId;
                table["owner"] = Role;
                table["refresh"] = new Action(ReadSettings);
                table["invalidate"] = new Action(Invalidate);
                table["healthy"] = new Func<bool>(AllRegistered);
                table["detach"] = new Func<bool>(ReleasePhysical);
                table["residue"] = new Func<bool>(HasResidual);
                ReadSettings();
            }
            catch (Exception e)
            {
                effective = 0;
                table[Role] = null;
                if (!Detach(attempted)) table["blocked"] = new Func<bool>(HasResidual);
                UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "performance hooks unavailable: " + e);
            }
            finally { installing = false; }
        }
    }
}
