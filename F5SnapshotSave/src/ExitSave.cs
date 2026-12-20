using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace F5SnapshotSave
{
    internal static class ExitSave
    {
        internal static EmporiumEntry ReadyEntry { get; private set; }
        private static int readySlot = -1;
        private static EmporiumEntry entering, menuEntry, systemEntry;
        [ThreadStatic] private static PlayerStore activeLoadStore;
        [ThreadStatic] private static InitialFrame initial;
        private static readonly HashSet<IEnumerator> menuIterators = new HashSet<IEnumerator>();
        private static int requestedSlot, completedSlot = -1, menuEndFrame, systemFrame;
        private static bool enabled;

        internal static void BeginEntry(EmporiumEntry entry)
        {
            Reset();
            entering = entry;
            var target = NewGameData.Instance;
            requestedSlot = target != null ? target.saveSlot : -1;
        }

        internal static bool EnteringCurrent()
        {
            return entering != null && ReferenceEquals(entering, EmporiumEntry.Instance);
        }

        internal struct LoadFrame
        {
            internal bool Entered;
            internal PlayerStore Previous;
            internal int PreviousSlot;
        }

        internal static LoadFrame BeginLoad(PlayerStore store)
        {
            var frame = new LoadFrame { Entered = true, Previous = activeLoadStore, PreviousSlot = completedSlot };
            activeLoadStore = EnteringCurrent() ? store : null;
            if (frame.Previous == null && activeLoadStore != null) completedSlot = -1;
            return frame;
        }

        internal static void EndLoad(LoadFrame frame, Exception error)
        {
            if (!frame.Entered) return;
            activeLoadStore = frame.Previous;
            if (error == null) return;
            if (frame.Previous == null) Reset();
            else completedSlot = frame.PreviousSlot;
        }

        internal static void Loaded()
        {
            if (activeLoadStore == null || !EnteringCurrent() || !PlayerStore.HasInstance) return;
            var store = PlayerStore.Instance;
            if (ReferenceEquals(activeLoadStore, store) && requestedSlot >= 0 && store.saveSlotId == requestedSlot)
                completedSlot = requestedSlot;
        }

        internal sealed class InitialFrame : SlotCommit
        {
            internal readonly InitialFrame Previous;
            internal InitialFrame(PlayerStore store, InitialFrame previous) : base(store) { Previous = previous; }
        }

        internal static InitialFrame EnterInitial(PlayerStore store)
        {
            return initial = new InitialFrame(store, initial);
        }

        internal static void ObserveWrite(PlayerStore store, int slot)
        {
            initial?.Record(store, slot);
        }

        internal static void LeaveInitial(InitialFrame frame)
        {
            if (frame != null && ReferenceEquals(initial, frame)) initial = frame.Previous;
        }

        internal static void InitialSaved(PlayerStore store)
        {
            if (EnteringCurrent() && requestedSlot < 0 && PlayerStore.HasInstance &&
                ReferenceEquals(store, PlayerStore.Instance) && store.saveSlotId >= 0)
                completedSlot = store.saveSlotId;
        }

        internal static void FinishEntry(EmporiumEntry entry, bool success)
        {
            if (!success || entry == null || !ReferenceEquals(entering, entry) || !ReferenceEquals(entry, EmporiumEntry.Instance))
            { Reset(); return; }
            bool confirmed = completedSlot >= 0 && PlayerStore.HasInstance && PlayerStore.Instance.saveSlotId == completedSlot;
            ReadyEntry = confirmed ? entry : null;
            readySlot = confirmed ? completedSlot : -1;
            activeLoadStore = null;
            entering = null;
            completedSlot = -1;
        }

        internal static bool Ready(EmporiumEntry entry, int slot)
        {
            return entry != null && ReferenceEquals(entry, ReadyEntry) && readySlot == slot && slot >= 0;
        }

        internal static void Suspend()
        {
            entering = null;
            completedSlot = -1;
            activeLoadStore = null;
            menuEntry = systemEntry = null;
            menuIterators.Clear();
        }

        internal static void Disable()
        {
            enabled = false;
            Suspend();
            // A disabled mod retains only the unload notification for an already confirmed shop.
            if (ReadyEntry == null) SceneManager.sceneUnloaded -= SceneUnloaded;
        }

        internal static void Resume()
        {
            enabled = true;
            SceneManager.sceneUnloaded -= SceneUnloaded;
            SceneManager.sceneUnloaded += SceneUnloaded;
            if (!ReferenceEquals(ReadyEntry, null) && (!PlayerStore.HasInstance || !Ready(EmporiumEntry.Instance, PlayerStore.Instance.saveSlotId)))
                Reset();
        }
        internal static void Reset() { Suspend(); ReadyEntry = null; readySlot = -1; }
        internal static void SceneUnloaded(Scene scene)
        {
            LegacyMigration.SceneLeft(scene.handle);
            QuickLoad.SceneLeft(scene);
            SceneLeft(scene.name);
        }
        internal static void SceneLeft(string name)
        {
            if (name != "InventoryScene") return;
            Reset();
            if (!enabled) SceneManager.sceneUnloaded -= SceneUnloaded;
            Restore.ResetPending();
            ShutterRestore.Reset();
        }

        private static bool AttemptActive(EmporiumEntry entry)
        {
            return entry != null && (ReferenceEquals(menuEntry, entry) || ReferenceEquals(systemEntry, entry));
        }

        internal static bool Leaving { get { return AttemptActive(EmporiumEntry.Instance); } }

        internal static void ContinueInShop(EmporiumEntry entry, int frame)
        {
            if (systemFrame != frame && ReferenceEquals(systemEntry, entry)) systemEntry = null;
            if (menuIterators.Count == 0 && menuEndFrame != frame && ReferenceEquals(menuEntry, entry)) menuEntry = null;
        }

        private static bool RunningOrDetach()
        {
            if (ModHelper.IsModRunning(F5SnapshotSaveMod.ModId)) return true;
            Application.wantsToQuit -= BeforeQuit;
            SceneManager.sceneUnloaded -= SceneUnloaded;
            enabled = false;
            Reset();
            return false;
        }

        internal static bool BeforeQuit()
        {
            LegacyMigration.Shutdown();
            if (RunningOrDetach()) AttemptSave("application quit", null);
            return true;
        }

        [ThreadStatic] private static Transition advancing;

        internal static void EnterMenuBody(string source)
        {
            LegacyMigration.Shutdown();
            advancing?.EnterBody(source);
        }

        internal static IEnumerator MenuTransition(IEnumerator original, string source)
        {
            return original == null ? null : new Transition(original, source);
        }

        internal static void IteratorEnded(IEnumerator iterator)
        {
            if (!menuIterators.Remove(iterator) || menuIterators.Count != 0) return;
            menuEndFrame = Time.frameCount;
        }

        private sealed class Transition : IEnumerator, IDisposable
        {
            private readonly IEnumerator original;
            private readonly string source;
            private bool started, attempted, ended, disposed;
            internal Transition(IEnumerator original, string source) { this.original = original; this.source = source; }
            public object Current
            {
                get
                {
                    try { return original.Current; }
                    catch { if (started) End(); throw; }
                }
            }
            public bool MoveNext()
            {
                if (ended) return false;
                var previous = advancing;
                advancing = this;
                started = true;
                try
                {
                    bool more = original.MoveNext();
                    if (!more) End();
                    return more;
                }
                catch { End(); throw; }
                finally { advancing = previous; }
            }
            internal void EnterBody(string operation)
            {
                if (ended || attempted || source != operation) return;
                attempted = true;
                if (RunningOrDetach()) AttemptSave(source, this);
            }
            private void End()
            {
                if (ended) return;
                ended = true;
                IteratorEnded(this);
            }
            public void Reset()
            {
                if (disposed) throw new ObjectDisposedException(nameof(Transition));
                try { original.Reset(); }
                finally { End(); }
                started = attempted = ended = false;
            }
            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                try { (original as IDisposable)?.Dispose(); }
                finally { End(); }
            }
        }

        internal static void TrySave(string source)
        {
            if (RunningOrDetach()) AttemptSave(source, null);
        }

        private static void AttemptSave(string source, IEnumerator iterator)
        {
            try
            {
                if (!QuickHistory.Handles()) return;
                var entry = EmporiumEntry.Instance;
                bool alreadyAttempted = AttemptActive(entry);
                string reason;
                if (SceneManager.GetActiveScene().name != "InventoryScene" || entry == null)
                    reason = "outside the shop scene";
                else
                {
                    if (iterator != null)
                    {
                        if (!ReferenceEquals(menuEntry, entry)) menuIterators.Clear();
                        menuEntry = entry;
                        menuIterators.Add(iterator);
                    }
                    else
                    {
                        systemEntry = entry;
                        systemFrame = Time.frameCount;
                    }
                    if (alreadyAttempted || !SaveSettings.SaveOnExit) return;
                    if (QuickLoad.Pending || QuickSave.InProgress ||
                        !PlayerStore.HasInstance || !Ready(entry, PlayerStore.Instance.saveSlotId) || StoreUIManager.Instance == null || StoreStation.Instance == null)
                        reason = "shop unavailable or load incomplete";
                    else
                    {
                        bool saved;
                        reason = QuickSave.SaveOnExit(out saved);
                        if (saved)
                        {
                            Debug.Log(F5SnapshotSaveMod.LogPrefix + "saved on exit (" + source + "): " + reason);
                            return;
                        }
                    }
                }
                if (!SaveSettings.SaveOnExit) return;
                Debug.Log(F5SnapshotSaveMod.LogPrefix + "exit save skipped (" + source + "): " + reason);
            }
            catch (Exception e) { Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "exit save failed (" + source + "): " + e); }
        }
    }

    // These two observers only corroborate exit-save readiness. The loading and saving methods always run normally.
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.LoadGame))]
    internal static class ExitLoadCompleted
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(PlayerStore __instance, bool __runOriginal, out ExitSave.LoadFrame __state)
        {
            __state = __runOriginal ? ExitSave.BeginLoad(__instance) : default;
        }

        [HarmonyPriority(Priority.Last)]
        private static void Finalizer(ExitSave.LoadFrame __state, Exception __exception)
        {
            ExitSave.EndLoad(__state, __exception);
        }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.InitialSave))]
    internal static class ExitInitialSaveCompleted
    {
        private static void Prefix(PlayerStore __instance, bool __runOriginal, out ExitSave.InitialFrame __state)
        {
            __state = __runOriginal ? ExitSave.EnterInitial(__instance) : null;
        }

        [HarmonyPriority(Priority.Last)]
        private static void Finalizer(PlayerStore __instance, ExitSave.InitialFrame __state, bool __runOriginal, Exception __exception)
        {
            try
            {
                if (__state == null) return;
                if (__exception == null && __runOriginal && __state.CommittedFor(__instance, __instance.saveSlotId))
                    ExitSave.InitialSaved(__instance);
                else if (__exception != null && __state.Previous == null) ExitSave.Reset();
            }
            finally { ExitSave.LeaveInitial(__state); }
        }
    }

    // These iterator factories run only after the menu accepted the transition, before it resets
    // the store or waits for analytics. Application.wantsToQuit runs before window teardown.
    [HarmonyPatch(typeof(EscapeUIManager), "MainMenuWithAnalytics")]
    internal static class SaveOnMenuPatch
    {
        private static void Prefix() { }

        [HarmonyPriority(Priority.Last)]
        private static void Postfix(ref IEnumerator __result, bool __runOriginal)
        {
            if (!__runOriginal) return;
            __result = ExitSave.MenuTransition(__result, "main menu");
        }
    }

    [HarmonyPatch(typeof(EscapeUIManager), "QuitWithAnalytics")]
    internal static class SaveOnQuitPatch
    {
        private static void Prefix() { }

        [HarmonyPriority(Priority.Last)]
        private static void Postfix(ref IEnumerator __result, bool __runOriginal)
        {
            if (!__runOriginal) return;
            __result = ExitSave.MenuTransition(__result, "quit menu");
        }
    }

    [HarmonyPatch]
    internal static class ExitIteratorStarted
    {
        private static readonly List<MethodBase> targets = FindTargets();
        private static bool Prepare() { return targets.Count != 0; }
        private static IEnumerable<MethodBase> TargetMethods() { return targets; }

        private static List<MethodBase> FindTargets()
        {
            var result = new List<MethodBase>();
            foreach (var name in new[] { "MainMenuWithAnalytics", "QuitWithAnalytics" })
            {
                var factory = AccessTools.DeclaredMethod(typeof(EscapeUIManager), name);
                var state = factory?.GetCustomAttribute<IteratorStateMachineAttribute>();
                var type = state?.StateMachineType;
                if (type == null || type.DeclaringType != typeof(EscapeUIManager) || !typeof(IEnumerator).IsAssignableFrom(type)) continue;
                var map = type.GetInterfaceMap(typeof(IEnumerator));
                for (int i = 0; i < map.InterfaceMethods.Length; i++)
                    if (map.InterfaceMethods[i].Name == nameof(IEnumerator.MoveNext)) result.Add(map.TargetMethods[i]);
            }
            return result;
        }

        private static void MainMenuStarted() { ExitSave.EnterMenuBody("main menu"); }
        private static void QuitStarted() { ExitSave.EnterMenuBody("quit menu"); }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var main = new Action(EmporiumAnalytics.TrackLeaveToMainMenu).Method;
            var quit = new Action(EmporiumAnalytics.TrackGameExit).Method;
            int index = code.FindIndex(op => op.Calls(main) || op.Calls(quit));
            if (index < 0 || code[index].blocks.Count != 0 ||
                index != code.FindLastIndex(op => op.Calls(main) || op.Calls(quit))) return code;
            // Both native iterators reach this call before they can yield or tear down the shop.
            var start = new CodeInstruction(OpCodes.Call, code[index].Calls(main)
                ? new Action(MainMenuStarted).Method : new Action(QuitStarted).Method);
            start.MoveLabelsFrom(code[index]);
            code.Insert(index, start);
            return code;
        }
    }
}
