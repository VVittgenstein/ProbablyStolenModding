using System;
using System.Collections;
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
        private static IEnumerator menuIterator;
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

        internal static PlayerStore BeginLoad(PlayerStore store)
        {
            var previous = activeLoadStore;
            activeLoadStore = EnteringCurrent() ? store : null;
            if (previous == null && activeLoadStore != null) completedSlot = -1;
            return previous;
        }

        internal static void EndLoad(PlayerStore previous, Exception error)
        {
            activeLoadStore = previous;
            if (error != null) Reset();
        }

        internal static void Loaded()
        {
            if (activeLoadStore == null || !EnteringCurrent() || !PlayerStore.HasInstance) return;
            var store = PlayerStore.Instance;
            if (ReferenceEquals(activeLoadStore, store) && requestedSlot >= 0 && store.saveSlotId == requestedSlot)
                completedSlot = requestedSlot;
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
            menuIterator = null;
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
            if (menuIterator == null && menuEndFrame != frame && ReferenceEquals(menuEntry, entry)) menuEntry = null;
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
            if (RunningOrDetach()) AttemptSave("application quit", null);
            return true;
        }

        internal static IEnumerator MenuTransition(IEnumerator original, string source)
        {
            return original == null ? null : new Transition(original, source);
        }

        internal static void IteratorEnded(object iterator)
        {
            if (iterator == null || !ReferenceEquals(menuIterator, iterator)) return;
            menuIterator = null;
            menuEndFrame = Time.frameCount;
        }

        private sealed class Transition : IEnumerator, IDisposable
        {
            private readonly IEnumerator original;
            private readonly string source;
            private bool started;
            internal Transition(IEnumerator original, string source) { this.original = original; this.source = source; }
            public object Current { get { return original.Current; } }
            public bool MoveNext()
            {
                if (!started)
                {
                    started = true;
                    if (RunningOrDetach()) AttemptSave(source, original);
                }
                try
                {
                    bool more = original.MoveNext();
                    if (!more) IteratorEnded(original);
                    return more;
                }
                catch { IteratorEnded(original); throw; }
            }
            public void Reset() { original.Reset(); }
            public void Dispose()
            {
                try { (original as IDisposable)?.Dispose(); }
                finally { IteratorEnded(original); }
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
                        menuEntry = entry;
                        menuIterator = iterator;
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
        private static void Prefix(PlayerStore __instance, out PlayerStore __state) { __state = ExitSave.BeginLoad(__instance); }

        [HarmonyPriority(Priority.Last)]
        private static void Finalizer(PlayerStore __state, Exception __exception) { ExitSave.EndLoad(__state, __exception); }
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.InitialSave))]
    internal static class ExitInitialSaveCompleted
    {
        [HarmonyPriority(Priority.Last)]
        private static void Finalizer(PlayerStore __instance, bool __runOriginal, Exception __exception)
        {
            if (__exception != null) ExitSave.Reset();
            else if (__runOriginal) ExitSave.InitialSaved(__instance);
        }
    }

    // These iterator factories run only after the menu accepted the transition, before it resets
    // the store or waits for analytics. Application.wantsToQuit runs before window teardown.
    [HarmonyPatch(typeof(EscapeUIManager), "MainMenuWithAnalytics")]
    internal static class SaveOnMenuPatch
    {
        private static void Postfix(ref IEnumerator __result) { __result = ExitSave.MenuTransition(__result, "main menu"); }
    }

    [HarmonyPatch(typeof(EscapeUIManager), "MainMenuWithAnalytics", MethodType.Enumerator)]
    internal static class MenuDispatchFinished
    {
        private static void Finalizer(object __instance, bool __result, Exception __exception)
        {
            if (!__result || __exception != null) ExitSave.IteratorEnded(__instance);
        }
    }

    [HarmonyPatch(typeof(EscapeUIManager), "QuitWithAnalytics", MethodType.Enumerator)]
    internal static class QuitDispatchFinished
    {
        private static void Finalizer(object __instance, bool __result, Exception __exception)
        {
            if (!__result || __exception != null) ExitSave.IteratorEnded(__instance);
        }
    }

    [HarmonyPatch(typeof(EscapeUIManager), "QuitWithAnalytics")]
    internal static class SaveOnQuitPatch
    {
        private static void Postfix(ref IEnumerator __result) { __result = ExitSave.MenuTransition(__result, "quit menu"); }
    }
}
