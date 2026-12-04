using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.ExceptionServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace F5SnapshotSave
{
    // A selected file is loaded into newly constructed singletons. Keep writes closed from the
    // first reset through both native return points. A missing file can otherwise delete the slot.
    internal static class LoadIntegrity
    {
        private enum Phase { Idle, ChangingScene, Reading, Restoring, Failed }
        internal const string WarningId = "f5_incomplete_load";
        internal const string PreloadWarningId = "f5_preload_warning";
        private static Phase phase;
        private static int slot, expectedDay, validatedDay, originScene, sceneFrame = -1;
        private static bool preloadNoticePending;
        private static string file;
        private static bool inStart, preloaded, late, returned, mark, warned;
        private static bool inventoryRead, counterRead, showcaseRead;
        private static StoreStation readStation;
        [ThreadStatic] private static IndexRead currentIndexRead;
        private static PlayerStore.StoreState? savedState;
        internal static EmporiumEntry ReadyEntry { get; private set; }
        internal static bool BlockWrites { get { return phase != Phase.Idle; } }
        internal static bool Restoring { get { return phase == Phase.Restoring; } }
        internal static bool Failed { get { return phase == Phase.Failed; } }
        internal static int CurrentSlot(PlayerStore store) { return Failed ? slot : (store != null ? store.saveSlotId : -1); }

        internal static bool SuppressReport
        {
            get { return inStart && (Failed || (savedState.HasValue && savedState != PlayerStore.StoreState.MORNING)); }
        }

        internal static void Enable()
        {
            SceneManager.sceneLoaded -= SceneLoaded;
            SceneManager.sceneLoaded += SceneLoaded;
            Application.logMessageReceivedThreaded -= OnIndexLog;
            Application.logMessageReceivedThreaded += OnIndexLog;
        }

        internal static void Disable()
        {
            Application.logMessageReceivedThreaded -= OnIndexLog;
            SceneManager.sceneLoaded -= SceneLoaded;
            Reset();
        }

        private static void Reset()
        {
            phase = Phase.Idle;
            sceneFrame = -1;
            ReadyEntry = null;
            readStation = null;
            preloadNoticePending = false;
            inStart = late = returned = mark = warned = false;
            savedState = null;
        }

        private static void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "EmporiumMenu") { Reset(); return; }
            if (scene.name != "InventoryScene" || !QuickHistory.Handles()) return;
            NewGameData data = NewGameData.Instance;
            if (data == null || data.saveSlot < 0) return;
            if (phase != Phase.ChangingScene) Select(data.saveSlot, data.saveFile);
            originScene = -1;
            sceneFrame = Time.frameCount;
        }

        private sealed class IndexRead
        {
            internal readonly string LockedMessagePrefix;
            internal Exception Failure;

            internal IndexRead(string key)
            {
                LockedMessagePrefix = "[SaveFiles] Index read of '" + key + "' skipped, file stayed locked: ";
            }
        }

        internal static bool ReadingIndex { get { return currentIndexRead != null; } }

        internal static T ReadIndex<T>(string key, T fallback)
        {
            var outer = currentIndexRead;
            var read = new IndexRead(key);
            currentIndexRead = read;
            try
            {
                T value = SaveFiles.IndexLoad(key, fallback);
                if (read.Failure != null) ExceptionDispatchInfo.Capture(read.Failure).Throw();
                return value;
            }
            finally { currentIndexRead = outer; }
        }

        // IndexLoad reports an exhausted file lock before returning its fallback. Individual retries log warnings.
        private static void OnIndexLog(string message, string stackTrace, LogType type)
        {
            var read = currentIndexRead;
            if (read != null && type == LogType.Error && message != null &&
                message.StartsWith(read.LockedMessagePrefix, StringComparison.Ordinal))
                read.Failure = new IOException(message);
        }

        [HarmonyPatch(typeof(SaveFiles), "TryHealIndex")]
        private static class IndexRepairPatch
        {
            [HarmonyPrefix, HarmonyPriority(Priority.First)]
            private static bool AllowRepair(Exception cause)
            {
                if (!ReadingIndex) return !BlockWrites;
                currentIndexRead.Failure = cause;
                return false;
            }

            // A competing prefix can skip AllowRepair. Its caller still needs the original cause.
            private static void Postfix(Exception cause)
            {
                if (ReadingIndex && currentIndexRead.Failure == null) currentIndexRead.Failure = cause;
            }
        }

        internal static bool HistoryName(int id, string name)
        {
            if (string.IsNullOrEmpty(name) || name != Path.GetFileName(name) ||
                !name.EndsWith(".es3", StringComparison.OrdinalIgnoreCase)) return false;
            int owner, day;
            DateTime stamp;
            return SaveFiles.TryParseHistoryName(Path.GetFileNameWithoutExtension(name), out owner, out day, out stamp) && owner == id;
        }

        private static void Select(int id, string selected)
        {
            slot = id;
            file = string.IsNullOrEmpty(selected) ? SaveFiles.Slot(id) : selected;
            expectedDay = validatedDay = -1;
            readStation = null;
            preloaded = late = returned = mark = false;
            inventoryRead = counterRead = showcaseRead = false;
            savedState = null;
            phase = Phase.ChangingScene;
            warned = preloadNoticePending = false;
        }

        // Use the same bounded file probe as the Load Game screen. The game decodes the two ES3 objects during the scene load.
        // Read the exact selected name before ResolveLoadFile has an opportunity to substitute the slot.
        private static bool CheckFile(int id, string selected, out string reason)
        {
            try
            {
                string target = string.IsNullOrEmpty(selected) ? SaveFiles.Slot(id) : selected;
                if (target != SaveFiles.Slot(id) && !HistoryName(id, target))
                    throw new InvalidDataException("invalid history file name");
                return SaveFiles.IsSaveFileIntact(SaveFiles.AbsolutePath(target), out reason);
            }
            catch (Exception error)
            {
                reason = error.Message;
                return false;
            }
        }

        // Before resetting the scene, a rejected file changes neither the live shop nor an existing write lock.
        internal static bool PreloadCheck(int id, string selected)
        {
            string reason;
            if (CheckFile(id, selected, out reason)) return true;
            PreloadReject(id, selected, reason);
            return false;
        }

        internal static void PreloadReject(int id, string selected, string reason)
        {
            Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "load cancelled before reset: slot " + id + ", file " +
                (selected ?? SaveFiles.Slot(id)) + ": " + reason);
            preloadNoticePending = !ShowWarning(true);
        }

        internal static void Changing(int id, string selected)
        {
            Select(id, selected);
            ReadyEntry = null;
            originScene = SceneManager.GetActiveScene().handle;
            sceneFrame = Time.frameCount;
        }

        internal static bool BeginStart()
        {
            if (!QuickHistory.Handles()) return true;
            ReadyEntry = null;
            var data = NewGameData.Instance;
            if (data == null || data.saveSlot < 0)
            {
                if (phase == Phase.ChangingScene) Fail("the selected slot was lost during the scene change");
                return !BlockWrites;
            }
            inStart = true;
            if (phase != Phase.ChangingScene) Select(data.saveSlot, data.saveFile);
            return BeginRead(data);
        }

        private static bool BeginRead(NewGameData data)
        {
            string actual = string.IsNullOrEmpty(data.saveFile) ? SaveFiles.Slot(data.saveSlot) : data.saveFile;
            if (data.saveSlot != slot || actual != file) { Fail("the selected file changed"); return false; }
            string reason;
            if (!CheckFile(slot, file, out reason)) { Fail(reason); return false; }
            if (phase == Phase.Reading) return true;
            phase = Phase.Reading;
            try
            {
                int owner, day;
                DateTime stamp;
                if (SaveFiles.TryParseHistoryName(Path.GetFileNameWithoutExtension(file), out owner, out day, out stamp))
                    expectedDay = day;
                else
                    expectedDay = ReadIndex<SavePreviewData>("preview_" + slot, null)?.dayCount ?? -1;
            }
            catch (Exception e) { Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "no day in the save index: " + e.Message); }
            return true;
        }

        internal static bool BeginLoad()
        {
            if (!QuickHistory.Handles()) return true;
            var data = NewGameData.Instance;
            if (data == null || data.saveSlot < 0) { Fail("LoadGame has no target"); return false; }
            if (!inStart) Select(data.saveSlot, data.saveFile);
            readStation = null;
            return !Failed && BeginRead(data);
        }

        internal static StoreStation StationDestination(string source)
        {
            return phase == Phase.Reading && source == file ? StoreStation.Instance : null;
        }

        // Keep the original destination so replacing the singleton during the read is detectable.
        internal static void StationRead(string source, StoreStation destination)
        {
            if (phase != Phase.Reading || source != file || destination == null) return;
            readStation = destination;
            validatedDay = destination.dayCounter;
        }

        private static bool StationMatches(StoreStation station)
        {
            return station != null && ReferenceEquals(readStation, station) && station.dayCounter == validatedDay;
        }

        internal static void Preloaded(PlayerStore store)
        {
            if (!inStart || phase != Phase.Reading || store == null) return;
            preloaded = true;
            savedState = store.storeState;
        }

        internal static void BeforeLate()
        {
            if (phase != Phase.Reading || !PlayerStore.HasInstance) return;
            if (savedState.HasValue && savedState != PlayerStore.StoreState.MORNING) PlayerStore.Instance.storeState = savedState.Value;
            else savedState = PlayerStore.Instance.storeState;
        }

        internal static void Late(bool ran) { if (phase == Phase.Reading) late = ran; }
        internal static void LostItem(string id, int count, string context)
        {
            if (phase == Phase.Reading && context == "load: target inventory refused a saved item")
                Fail("unable to restore " + count + " of " + id);
        }

        internal static void MarkWhenComplete() { if (phase == Phase.Reading) mark = true; }

        internal static void InventoryRead(GameInventory inventory)
        {
            if (phase != Phase.Reading || inventory == null) return;
            var entry = EmporiumEntry.Instance;
            if (entry == null) return;
            if (inventory == entry.invElement) inventoryRead = true;
            if (inventory == entry.backInvinvElement) counterRead = true;
            if (inventory == entry.showcaseElement) showcaseRead = true;
        }

        internal static void EndLoad(PlayerStore store, bool ran, Exception error)
        {
            if (phase != Phase.Reading) return;
            if (error != null) { Fail(error.ToString()); return; }
            var data = NewGameData.Instance;
            var entry = EmporiumEntry.Instance;
            var station = StoreStation.Instance;
            if (!ran || !late || (inStart && !preloaded) || !inventoryRead || !counterRead || !showcaseRead || data == null || data.saveSlot != slot ||
                (string.IsNullOrEmpty(data.saveFile) ? SaveFiles.Slot(slot) : data.saveFile) != file ||
                !PlayerStore.HasInstance || !ReferenceEquals(PlayerStore.Instance, store) || store.saveSlotId != slot ||
                entry == null || entry.invElement == null || entry.backInvinvElement == null || entry.showcaseElement == null ||
                store.storeClientManager == null || station == null || station.storeEventManager == null || station.storeOperationManager == null || store.nightLogs == null)
            {
                Fail("the load did not finish restoring the selected shop");
                return;
            }
            try
            {
                // A rebuilt preview can report day zero for a later day. Use the selected save's decoded value.
                if (!StationMatches(station))
                    throw new InvalidDataException(readStation == null ? "the selected station was not read" :
                        "shop station changed after reading: loaded day " + station.dayCounter + ", file day " + validatedDay);
                PlayerStore.StoreState state = store.storeState;
                if (state != PlayerStore.StoreState.MORNING && state != PlayerStore.StoreState.CLOSED && state != PlayerStore.StoreState.OPEN)
                    throw new InvalidDataException("invalid shop state " + (int)state);
                returned = true;
                if (!inStart) Complete(entry);
            }
            catch (Exception e) { Fail(e.ToString()); }
        }

        internal static void EndStart(EmporiumEntry entry, bool ran, Exception error)
        {
            if (!QuickHistory.Handles()) return;
            bool loading = inStart;
            inStart = false;
            if (loading && phase == Phase.Reading)
            {
                if (!ran || !returned || error != null) Fail(error == null ? "EmporiumEntry.Start did not finish the load" : error.ToString());
                else if (Restore.PendingOpenShutter || Restore.PendingShowFrontArea || Restore.PendingSnapshot != null || Restore.PendingLegacyQueue != null)
                {
                    phase = Phase.Restoring;
                    sceneFrame = Time.frameCount;
                }
                else Complete(entry);
            }
            else if (!BlockWrites && ran && error == null) ReadyEntry = entry;
        }

        private static void Complete(EmporiumEntry entry)
        {
            if (entry == null || !PlayerStore.HasInstance || !StationMatches(StoreStation.Instance))
            {
                Fail("the loaded shop or day changed before scene initialization finished");
                return;
            }
            try
            {
                var store = PlayerStore.Instance;
                if (entry.invElement == null || entry.backInvinvElement == null || entry.showcaseElement == null ||
                    (StockEmpty(entry) && LostSavedStock(store, entry)))
                {
                    Fail("the shop inventories did not retain the saved stock");
                    return;
                }
            }
            catch (Exception e) { Fail("checking the loaded stock: " + e.Message); return; }
            if (savedState.HasValue && savedState != PlayerStore.StoreState.MORNING)
                PlayerStore.Instance.storeState = savedState.Value;
            phase = Phase.Idle;
            sceneFrame = -1;
            readStation = null;
            ReadyEntry = entry;
            warned = false;
            try
            {
                if (mark) QuickMark.EnsureMarked(slot, file == SaveFiles.Slot(slot) ? null : file);
                var ui = CustomUIManager.Instance;
                if (ui != null && ui.IsOpen(WarningId)) ui.CloseWindow(WarningId);
                if (ui != null && ui.IsOpen(PreloadWarningId)) ui.CloseWindow(PreloadWarningId);
            }
            catch (Exception e) { Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "after loading: " + e.Message); }
        }

        private static bool StockEmpty(EmporiumEntry entry)
        {
            return !QuickSave.HasItems(entry.invElement) && !QuickSave.HasItems(entry.backInvinvElement) &&
                !QuickSave.HasItems(entry.showcaseElement) && !QuickSave.HasItems(entry.hiddenElement) &&
                !QuickSave.HasItems(entry.soldElement) && !QuickSave.HasItems(entry.hirelingInv) &&
                !QuickSave.HasItems(entry.vendingMachineElement) && !QuickSave.HasItems(entry.vendingFountainElement);
        }

        // Empty shops are valid. Only inspect the saved item graphs when the live stock areas are empty.
        // A mod may legitimately move these items to another inventory during its load callback.
        private static bool LostSavedStock(PlayerStore store, EmporiumEntry entry)
        {
            var expected = new HashSet<int>();
            foreach (string json in new[] { store.mainInvJSON, store.backInvJSON, store.showcaseInvJSON, store.hiddenInvJSON,
                store.soldInvJSON, store.hirelingInvJSON, store.vendingMachineInvJSON, store.vendingFountainInvJSON })
            {
                if (string.IsNullOrEmpty(json)) continue;
                var nodes = JsonUtility.FromJson<SaveState>(json)?.saveItems;
                if (nodes == null) continue;
                for (int i = 1; i < nodes.Count; i++)
                    if (nodes[i] != null && nodes[i].unitCount > 0) expected.Add(nodes[i].uniqueId);
                if (expected.Count > 0) break;
            }
            if (expected.Count == 0) return false;
            foreach (var item in entry.GetAllItems())
                if (item != null && expected.Contains(item.uniqueId)) return false;
            return true;
        }

        internal static void Fail(string reason)
        {
            if (phase == Phase.Failed) return;
            phase = Phase.Failed;
            ReadyEntry = null;
            Debug.LogError(F5SnapshotSaveMod.LogPrefix + "incomplete load: slot " + slot + ", file " + file + ", expected day " + expectedDay + ": " + reason);
        }

        internal static void Update()
        {
            if (phase == Phase.ChangingScene && sceneFrame >= 0 && Time.frameCount > sceneFrame + 10)
            {
                if (originScene < 0 || SceneManager.GetActiveScene().handle == originScene)
                    Fail("the shop scene did not start loading the selected slot");
            }
            if (Restoring && Time.frameCount > sceneFrame + 10 && StoreShutterButton.Instance == null) Fail("saved shop contents were not restored");
            if (Failed && !warned) warned = ShowWarning(false);
            if (preloadNoticePending) preloadNoticePending = !ShowWarning(true);
        }

        private static bool ShowWarning(bool beforeLoad)
        {
            string id = beforeLoad ? PreloadWarningId : WarningId;
            string description = beforeLoad ? "preflight warning" : "load warning";
            Exception windowError = null;
            try
            {
                var manager = CustomUIManager.Instance;
                if (manager != null)
                {
                    if (manager.IsOpen(id))
                    {
                        manager.GetWindow(id).BringToFront();
                        return true;
                    }
                    string message = beforeLoad ? Text.PreloadWarning() : Text.LoadWarning();
                    string layer = SceneManager.GetActiveScene().name == "EmporiumMenu" ? "menu" : "meta";
                    var b = manager.CreateWindow(id, beforeLoad ? Text.PreloadWarningTitle() : Text.LoadWarningTitle(), layer);
                    const float width = 760f, textWidth = 680f;
                    b.SetSize(width, 300f).SetCloseOnEscape(true);
                    b.AddLabel(message, "message");
                    var label = b.Last;
                    label.text.enableWordWrapping = true;
                    float height = Mathf.Max(80f, Mathf.Ceil(label.text.GetPreferredValues(message, textWidth - 24f, Mathf.Infinity).y) + 16f);
                    label.SetPreferredSize(textWidth, height);
                    b.AddSpace(12f);
                    b.AddButton(Text.ConfirmButton(), () => manager.CloseWindow(id), "ok");
                    b.Last.SetPreferredSize(180f, 46f);
                    b.SetSize(width, height + 158f).Center();
                    b.Show().BringToFront();
                    Debug.Log(F5SnapshotSaveMod.LogPrefix + description + " shown");
                    return true;
                }
            }
            catch (Exception e) { windowError = e; }
            try
            {
                var ui = StoreUIManager.Instance;
                if (ui == null || ReputationUIManager.Instance == null) return false;
                ui.Notify(beforeLoad ? Text.PreloadWarning() : Text.LoadWarning(), "default");
                Debug.Log(F5SnapshotSaveMod.LogPrefix + description + " shown in notifier" + (windowError == null ? "" : ": " + windowError.Message));
                return true;
            }
            catch (Exception) { return false; }
        }

        internal static void ContentsFinished()
        {
            if (!Restoring) return;
            Complete(EmporiumEntry.Instance);
            MorningReport.RestoreDisplay();
        }
    }

    // Find the station callback by its save key. The compiler numbers the enclosing display class.
    [HarmonyPatch]
    internal static class NativeStationReadPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            var load = AccessTools.DeclaredMethod(typeof(PlayerStore), nameof(PlayerStore.LoadGame));
            foreach (var op in PatchProcessor.GetOriginalInstructions(load))
            {
                if (op.opcode != OpCodes.Ldftn || !(op.operand is MethodInfo callback) ||
                    callback.DeclaringType?.DeclaringType != typeof(PlayerStore)) continue;
                if (PatchProcessor.GetOriginalInstructions(callback).Exists(i => i.opcode == OpCodes.Ldstr && Equals(i.operand, "storeStation")))
                    yield return callback;
            }
        }

        [HarmonyPriority(Priority.Last)]
        private static void Prefix(string ___loadFile, out StoreStation __state)
        {
            __state = LoadIntegrity.StationDestination(___loadFile);
        }

        [HarmonyPriority(Priority.First)]
        private static void Postfix(string ___loadFile, StoreStation __state, bool __runOriginal)
        {
            if (__runOriginal) LoadIntegrity.StationRead(___loadFile, __state);
        }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.PreLoadStore))]
    internal static class InspectPreloadPatch
    {
        private static void Postfix(PlayerStore __result, bool __runOriginal) { if (__runOriginal) LoadIntegrity.Preloaded(__result); }
    }

    [HarmonyPatch(typeof(ModHook), "FireOnGameLoadedLate")]
    internal static class LoadCompletionPatch
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix() { LoadIntegrity.BeforeLate(); }
        private static void Postfix(bool __runOriginal) { LoadIntegrity.Late(__runOriginal); }
    }

    [HarmonyPatch]
    internal static class ProtectSaveFilesPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.SaveGame));
            yield return AccessTools.Method(typeof(PlayerStore), "WriteSlotFile");
            yield return AccessTools.Method(typeof(SaveFiles), nameof(SaveFiles.DeleteSlot));
            yield return AccessTools.Method(typeof(SaveFiles), nameof(SaveFiles.RotateIntoHistory));
            yield return AccessTools.Method(typeof(SaveFiles), "TrimHistory");
            yield return AccessTools.Method(typeof(SaveFiles), "RestoreHistoryFromDisk");
            yield return AccessTools.Method(typeof(SaveFiles), "SaveHistory");
            yield return AccessTools.Method(typeof(SaveFiles), nameof(SaveFiles.RestoreFromHistory));
        }

        [HarmonyPriority(Priority.First)]
        private static bool Prefix() { return !LoadIntegrity.BlockWrites; }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.DecodeSaveItem))]
    internal static class InventoryReadPatch
    {
        private static void Postfix(GameInventory gameInventory, bool __runOriginal)
        {
            if (__runOriginal) LoadIntegrity.InventoryRead(gameInventory);
        }
    }

    [HarmonyPatch(typeof(GraphUtils), "ReportUnplaced")]
    internal static class UnplacedLoadItemPatch
    {
        private static void Prefix(string __0, int __1, string __2) { LoadIntegrity.LostItem(__0, __1, __2); }
    }

    [HarmonyPatch(typeof(LoadGameUI), "OnLoadClicked")]
    internal static class MenuFileCheckPatch
    {
        private static bool Prefix(int slotId, string file)
        {
            return slotId < 0 || !QuickHistory.Handles() || LoadIntegrity.PreloadCheck(slotId, file);
        }
    }

    [HarmonyPatch(typeof(SaveSlotElement), "OnLoadClick")]
    internal static class SlotFileCheckPatch
    {
        private static bool Prefix(int ___slotId) { return !QuickHistory.Handles() || LoadIntegrity.PreloadCheck(___slotId, null); }
    }
}
