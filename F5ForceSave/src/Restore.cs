using System;
using System.Collections.Generic;
using HarmonyLib;

namespace F5ForceSave
{
    internal static class Restore
    {
        internal static bool PendingFront;
        internal static Snapshot.Restored PendingSnapshot;
        // 0.8.0: the F5ForceSave-format queue (the customer at the counter first, then the waiting customers, by
        // identifier). Its customers are created on the first shutter update when no snapshot is put back: there is none,
        // it could not be read, or its extra data could not be given back. Up to 0.7.1 they were created in OnGameLoaded.
        internal static List<CustomerQueue.Entry> PendingLegacyQueue;
        internal static bool PendingBackup;
        internal static string PendingNotice;
        // 0.5.1: the key-conflict sentence of the load key (QuickLoad.OnGameLoaded) when this load also has a notice of
        // its own; the two are shown together, as Notice.Show does for the other messages of that key.
        internal static string PendingConflict;

        internal static bool AnythingPending
        {
            get { return PendingFront || PendingSnapshot != null || PendingLegacyQueue != null || PendingNotice != null; }
        }

        internal static EmporiumEntry PendingEntry;
        internal static void ResetPending()
        {
            pendingGeneration++;
            PendingEntry = null;
            PendingFront = false;
            PendingSnapshot?.Stock?.Dispose();
            PendingSnapshot = null;
            PendingLegacyQueue = null;
            PendingBackup = false;
            PendingNotice = null;
            PendingConflict = null;
        }

        private static long pendingGeneration;
        private sealed class PendingBatch
        {
            internal bool Front;
            internal List<CustomerQueue.Entry> Queue;
            internal bool Backup;
            internal Snapshot.Restored Exact;
            internal string Notice;
        }

        internal static void OnGameLoaded()
        {
            ResetPending();
            long request = pendingGeneration;
            try
            {
                var entry = EmporiumEntry.Instance;
                if (entry == null) return;
                var batch = new PendingBatch();
                ReadBatch(entry, batch);
                if (request != pendingGeneration || !ReferenceEquals(entry, EmporiumEntry.Instance))
                {
                    batch.Exact?.Stock?.Dispose();
                    return;
                }
                PendingFront = batch.Front;
                PendingLegacyQueue = batch.Queue;
                PendingBackup = batch.Backup;
                PendingSnapshot = batch.Exact;
                PendingNotice = batch.Notice;
                PendingConflict = null;
                PendingEntry = entry;
            }
            catch (Exception e)
            {
                if (request == pendingGeneration) ResetPending();
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "reading the F5 data failed: " + e);
            }
        }

        private static void ReadBatch(EmporiumEntry entry, PendingBatch batch)
        {
            PlayerStore store = PlayerStore.HasInstance ? PlayerStore.Instance : null;
            StoreStation station = StoreStation.Instance;
            if (store == null || station == null || entry == null)
                return;
            try
            {
                // Timed and Esc saves can carry stale modData from a session without F5.
                // Skip both restoration and relabelling, but still clear the keys below.
                if (store.savedByAutosave) return;
                MorningReport.ReadLegacy(store, station.dayCounter);
                if (!Legacy.Present()) return;
                if (!Legacy.Apply(store, entry, station, out batch.Queue)) return;
                // Start hides the front window in every state. Only OPEN has a native reopen.
                batch.Front = store.storeState != PlayerStore.StoreState.OPEN && QuickSave.HasItems(entry.frontInvinvElement);
                QuickHistory.RepairLoaded(store, station.dayCounter);
                try
                {
                    // A missing field table has its own notice. Still count any losses in the backup.
                    batch.Backup = Snapshot.Present();
                    if (!batch.Backup || !SnapshotSupport.Available()) return;
                    if (!Snapshot.BelongsToLoadedSave(store, station, out string reason))
                    {
                        batch.Notice = Text.FellBack();
                        UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "snapshot skipped: " + reason);
                        return;
                    }
                    batch.Exact = Snapshot.Read(out var errors);
                    if (batch.Exact == null)
                    {
                        UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "snapshot read: " + string.Join(", ", errors));
                        batch.Notice = Text.FellBack();
                    }
                }
                catch (Exception e)
                {
                    batch.Notice = Text.FellBack();
                    UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "snapshot read: " + e);
                }
            }
            finally
            {
                Legacy.Clear(store);
                Snapshot.ClearKeys(store);
            }
        }
    }

    // A loaded game must not retrigger the display case tutorial.
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.LoadGame))]
    internal static class LoadGamePatch
    {
        [ThreadStatic] private static int depth;
        internal static bool Loading { get { return depth != 0; } }

        private static void Prefix(bool __runOriginal, out int __state)
        {
            __state = 0;
            if (!__runOriginal) return;
            __state = ++depth;
            LegacyMigration.Shutdown();
            Performance.Refresh();
        }

        private static void Finalizer(int __state)
        {
            if (__state != 0 && depth == __state) depth--;
        }
    }

    [HarmonyPatch(typeof(PlayerStore), "ShowDisplayCaseTimingTipOnce")]
    internal static class DisplayCaseTipPatch
    {
        private static bool Prefix(bool __runOriginal)
        {
            return __runOriginal && !LoadGamePatch.Loading;
        }
    }
    [HarmonyPatch(typeof(EmporiumEntry), "Start")]
    internal static class EmporiumStartPatch
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(EmporiumEntry __instance, bool __runOriginal, out bool __state)
        {
            __state = __runOriginal;
            if (!__state) return;
            Restore.ResetPending();
            ExitSave.BeginEntry(__instance);
            Performance.Refresh();
            ShutterRestore.Reset();
        }

        [HarmonyPriority(Priority.Last)]
        private static Exception Finalizer(EmporiumEntry __instance, bool __runOriginal, bool __state, Exception __exception)
        {
            if (!__state) return __exception;
            bool success = __runOriginal && __exception == null;
            ExitSave.FinishEntry(__instance, success);
            if (!success) Restore.ResetPending();
            return __exception;
        }
    }

    [HarmonyPatch(typeof(MetaHelper), nameof(MetaHelper.WaitAndDo))]
    internal static class WaitAndDoPatch
    {
        private static void Prefix(float duration, bool __runOriginal)
        {
            if (__runOriginal) Timers.Note(duration);
        }
    }

    // Other mods reconcile their customers after this first shutter update.
    [HarmonyPatch(typeof(StoreShutterButton), "Update")]
    internal static class ShutterUpdatePatch
    {
        private static void Prefix() { }
        private static void Postfix(StoreShutterButton __instance, bool ___isClosed, bool __runOriginal)
        {
            if (!__runOriginal) return;
            if (!ReferenceEquals(__instance, StoreShutterButton.Instance)) return;
            if (!Restore.AnythingPending)
                return;
            if (Restore.PendingEntry == null || !ReferenceEquals(Restore.PendingEntry, EmporiumEntry.Instance))
            {
                Restore.ResetPending();
                return;
            }
            if (!QuickHistory.Handles() || !PlayerStore.HasInstance) return;
            bool showFront = Restore.PendingFront;
            Snapshot.Restored exact = Restore.PendingSnapshot;
            Restore.PendingSnapshot = null; // the local batch now owns the staged stock
            List<CustomerQueue.Entry> legacyQueue = Restore.PendingLegacyQueue;
            bool backup = Restore.PendingBackup;
            string notice = Restore.PendingNotice;
            string conflict = Restore.PendingConflict;
            Restore.ResetPending();
            PlayerStore store = PlayerStore.Instance;

            // Set up the open counter before restoring customers. The game's coroutine
            // reapplies the view and validates the layout next frame.
            if (store.storeState == PlayerStore.StoreState.OPEN && ___isClosed)
            {
                try
                {
                    __instance.ForceImmediateOpen();
                    EmporiumEntry.Instance.ShowFrontArea();
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "opening the shop view before customer restoration failed: " + e);
                }
            }

            // 0.8.0, in this order (plan 3.6 and 3.9, spec 4.4): the extra data of the snapshot goes back to the mods that
            // wrote it; then the rebuilt waiting customers are put back and the customer at the counter
            // is put back; then the customers that were left out of the snapshot are created and put in their places in the
            // line, so that their factories see the restored customers in the store. When the extra data cannot be given
            // back, the snapshot is not used and the customers are created once from the F5ForceSave-format queue. Every
            // customer factory runs once per load.
            List<StoreClient> queue = null;
            if (exact != null)
            {
                string problem = null;
                bool given;
                try
                {
                    given = Snapshot.GiveExtraBack(exact, out problem);
                    if (given) queue = Snapshot.RebuiltWaiting(exact);
                    if (given && exact.Stock != null) exact.Stock.Install(exact.Counter.GetClientBlueprint());
                }
                catch (Exception e)
                {
                    given = false;
                    problem = e.ToString();
                }
                if (!given)
                {
                    UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "giving the extra data back failed; the snapshot is not used and the customers are re-created by identifier: " + problem);
                    exact.Stock?.Dispose();
                    exact = null;
                    queue = null;
                    notice = Text.FellBack();
                }
            }
            List<StoreClient> feedback = null;
            Snapshot.Restored counter = null;
            if (exact != null)
            {
                feedback = exact.Feedback.Count > 0 ? exact.Feedback : null;
                counter = exact.Counter != null ? exact : null;
            }
            else if (legacyQueue != null && legacyQueue.Count > 0)
            {
                int failed;
                queue = CustomerQueue.CreateAll(legacyQueue, out failed);
                if (backup && failed > 0) notice = Text.MissingCustomers(failed);
                UnityEngine.Debug.Log(F5ForceSaveMod.LogPrefix + "customers re-created by identifier: " + queue.Count + (failed > 0 ? ", " + failed + " could not be created" : ""));
            }
            try
            {
                StoreClientManager manager = store.storeClientManager;
                if (queue != null && manager != null)
                {
                    if (manager.clientStack == null)
                        manager.clientStack = new List<StoreClient>();
                    manager.clientStack.InsertRange(0, queue);
                    var names = new List<string>();
                    foreach (StoreClient c in queue)
                        names.Add(c.identifier);
                    UnityEngine.Debug.Log(F5ForceSaveMod.LogPrefix + "put back " + queue.Count + " waiting customer(s): " + string.Join(", ", names.ToArray()));
                }
                if (feedback != null && manager != null)
                {
                    if (manager.chemicalFeedbackStack == null)
                        manager.chemicalFeedbackStack = new List<StoreClient>();
                    manager.chemicalFeedbackStack.InsertRange(0, feedback);
                }
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "putting the waiting customers back failed: " + e);
            }
            if (showFront && store.storeState != PlayerStore.StoreState.OPEN)
                EmporiumEntry.Instance.ShowFrontArea();
            if (counter != null)
            {
                try
                {
                    Snapshot.ApplyCounter(counter);
                    UnityEngine.Debug.Log(F5ForceSaveMod.LogPrefix + "customer at the counter put back: '" + counter.Counter.GetClientBlueprint().identifier
                        + "', conversation " + counter.DialogState + (counter.Dialog != null ? " (" + Short(counter.Dialog.plainText) + ")" : ""));
                }
                catch (Exception e)
                {
                    if (counter.Stock != null) StockPageHelper.Clear();
                    UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "putting the customer at the counter back failed: " + e);
                }
            }
            if (exact != null)
            {
                try
                {
                    StoreClientManager manager = store.storeClientManager;
                    if (manager != null)
                    {
                        if (manager.clientStack == null)
                            manager.clientStack = new List<StoreClient>();
                        int created = Snapshot.CreateLeftOut(exact, manager.clientStack);
                        if (created > 0)
                        {
                            var names = new List<string>();
                            foreach (StoreClient c in manager.clientStack)
                                names.Add(c != null ? c.identifier : "null");
                            UnityEngine.Debug.Log(F5ForceSaveMod.LogPrefix + "waiting line with the customers created again: " + string.Join(", ", names.ToArray()));
                        }
                    }
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "creating the customers left out of the snapshot failed: " + e);
                }
            }
            if (StoreUIManager.Instance != null && (notice != null || conflict != null))
            {
                // A load-key conflict sentence waited for this update because the snapshot could still be dropped here
                // (QuickLoad.OnGameLoaded); without a notice of its own it is shown alone.
                string shown = notice ?? conflict;
                if (notice != null && conflict != null)
                    shown = Notice.Show(StoreUIManager.Instance, notice, conflict);
                else
                    StoreUIManager.Instance.Notify(shown, "default");
                UnityEngine.Debug.Log(F5ForceSaveMod.LogPrefix + "notice: " + shown);
            }
        }

        private static string Short(string s)
        {
            if (string.IsNullOrEmpty(s))
                return "";
            return s.Length > 40 ? s.Substring(0, 40) + "…" : s;
        }
    }
}
