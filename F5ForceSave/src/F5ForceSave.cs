using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;

[assembly: System.Reflection.AssemblyTitle("F5ForceSave")]
[assembly: System.Reflection.AssemblyVersion("2.0.1.0")]

namespace F5ForceSave
{
    // Entry point found by the game's ModLoader, which loads mods once per launch and applies the
    // Harmony patches in this assembly (Harmony ID "mod.<manifest ID>") before calling Init and OnEnable.
    public sealed class F5ForceSaveMod : IMod
    {
        internal const string ModId = "F5ForceSave";
        internal const string LogPrefix = "[F5ForceSave] ";
        private static UnityEngine.GameObject host;
        private static SaveInput activeListener;
        internal static bool ListenerActive { get { return activeListener != null && activeListener.isActiveAndEnabled; } }

        public void Init(ModManifest manifest)
        {
            UnityEngine.Debug.Log(LogPrefix + "v" + manifest.ModVersion + " loaded");
            try
            {
                SaveKey.Load();
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(LogPrefix + "reading the additional save key failed: " + e);
            }
            try
            {
                LoadKey.Load();
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(LogPrefix + "reading the load key from the mod settings failed; the key is F8: " + e);
            }
            try
            {
                F5LoadKey.Load();
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(LogPrefix + "reading the F5 save load key from the mod settings failed; the key is F7: " + e);
            }
            try
            {
                SaveSettings.Load();
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(LogPrefix + "reading the save history settings failed; keeping all saves: " + e);
            }
        }

        public void OnEnable()
        {
            Performance.Starting = true;
            try
            {
                Performance.Enable();
                SaveSettings.Expose();
                ExitSave.Resume();
                ModHook.OnGameLoadedLate -= ExitSave.Loaded;
                ModHook.OnGameLoadedLate += ExitSave.Loaded;
                UnityEngine.Application.wantsToQuit -= ExitSave.BeforeQuit;
                UnityEngine.Application.wantsToQuit += ExitSave.BeforeQuit;
                ModHook.OnGameLoadedLate -= Restore.OnGameLoaded;
                ModHook.OnGameLoadedLate += Restore.OnGameLoaded;
                ModHook.OnGameLoadedLate -= QuickLoad.OnGameLoaded;
                ModHook.OnGameLoadedLate += QuickLoad.OnGameLoaded;
                if (host != null)
                    return;
                host = new UnityEngine.GameObject("F5ForceSave");
                UnityEngine.Object.DontDestroyOnLoad(host);
                activeListener = host.AddComponent<SaveInput>();
            }
            catch
            {
                OnDisable();
                throw;
            }
            finally { Performance.Starting = false; }
        }

        internal static void SaveHotkey() { if (ListenerActive) activeListener.SaveHotkey(); }

        internal static void CancelInput(SaveInput source)
        {
            if (!ReferenceEquals(activeListener, source)) return;
            LegacyMigration.Shutdown();
            QuickLoad.Reset();
        }

        internal static void HostDestroyed(SaveInput source)
        {
            if (!ReferenceEquals(activeListener, source)) return;
            activeListener = null;
            host = null;
            StopServices();
        }

        private static void StopServices()
        {
            LegacyMigration.Shutdown();
            QuickLoad.Reset();
            SaveSettings.Withdraw();
            Performance.Disable();
            UnityEngine.Application.wantsToQuit -= ExitSave.BeforeQuit;
            ModHook.OnGameLoadedLate -= ExitSave.Loaded;
            ExitSave.Disable();
            Restore.ResetPending();
            ShutterRestore.Reset();
            ModHook.OnGameLoadedLate -= Restore.OnGameLoaded;
            ModHook.OnGameLoadedLate -= QuickLoad.OnGameLoaded;
        }

        public void OnDisable()
        {
            activeListener = null;
            StopServices();
            if (host == null)
                return;
            UnityEngine.Object.Destroy(host);
            host = null;
        }
    }

    // The old Plus takeover looks for a component named F5Listener.
    public sealed class SaveInput : UnityEngine.MonoBehaviour
    {
        private float nextAllowedTime;

        internal void SaveHotkey()
        {
            if (KeyBindHelper.SuppressHotkeys ||
                QuickLoad.Pending || LegacyMigration.Active || UnityEngine.Time.unscaledTime < nextAllowedTime ||
                ExitSave.Leaving || AutosaveHelper.IsSaveUnderWay) return;
            nextAllowedTime = UnityEngine.Time.unscaledTime + 1f;
            try { QuickSave.TrySave(); }
            catch (Exception e) { UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "save key: " + e); }
        }

        // The game checks only the primary key. Both input paths must agree before
        // either can save. Only Update runs a load, regardless of Unity's update order.
        internal static bool GameKeyLoads(out bool latest)
        {
            var key = SaveKey.GameKey;
            latest = LoadKey.Current == key && LoadKey.Modifier.Current != KeyModifier.None && LoadKey.Pressed();
            return latest || (F5LoadKey.Current == key && F5LoadKey.Modifier.Current != KeyModifier.None && F5LoadKey.Pressed());
        }

        private void OnEnable()
        {
            try
            {
                SaveKey.AddOption();
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "adding the save key to the game options failed; it can still be set in the mod settings: " + e);
            }
            try
            {
                LoadKey.AddOption();
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "adding the load key to the game options failed; it can still be set in the mod settings: " + e);
            }
            try
            {
                F5LoadKey.AddOption();
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "adding the F5 save load key to the game options failed; it can still be set in the mod settings: " + e);
            }
        }

        private void OnDisable()
        {
            F5ForceSaveMod.CancelInput(this);
            try
            {
                SaveKey.RemoveOption();
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "removing the save key from the game options failed: " + e);
            }
            try
            {
                LoadKey.RemoveOption();
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "removing the load key from the game options failed: " + e);
            }
            try
            {
                F5LoadKey.RemoveOption();
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "removing the F5 save load key from the game options failed: " + e);
            }
        }

        private void OnDestroy() { F5ForceSaveMod.HostDestroyed(this); }

        private void OnApplicationQuit()
        {
            LegacyMigration.Shutdown();
            ExitSave.TrySave("application quit");
        }

        private void Update()
        {
            ExitSave.ContinueInShop(EmporiumEntry.Instance, UnityEngine.Time.frameCount);
            SnapshotSupport.Tick();
            if (LegacyMigration.Tick()) return;
            // SuppressHotkeys is true while the game options wait for a key to bind and in the frame that ends the
            // wait, so pressing either key there binds it without saving or loading.
            if (KeyBindHelper.SuppressHotkeys || UnityEngine.Time.unscaledTime < nextAllowedTime || QuickLoad.Pending)
                return;
            bool loadLatest;
            if (SaveKey.GamePressed)
            {
                if (!GameKeyLoads(out loadLatest)) return;
            }
            else
            {
                if (SaveKey.Pressed()) { SaveHotkey(); return; }
                loadLatest = LoadKey.Pressed();
                if (!loadLatest && !F5LoadKey.Pressed()) return;
            }
            nextAllowedTime = UnityEngine.Time.unscaledTime + 1f;
            try
            {
                if (loadLatest)
                    QuickLoad.TryLoad(this);
                else
                    QuickLoad.TryLoadLastF5(this);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "load key handling failed: " + e);
            }
        }
    }

    // The game owns the primary binding. The save_key entry in ModConfigs\F5ForceSave.json
    // is an optional additional shortcut, editable from either settings screen.
    internal static class SaveKey
    {
        internal const string ConfigKey = "save_key";
        internal const string OptionId = "save_key";
        private const string Section = "按键 / Key / Клавиши";
        private static ConfigEntry<string> entry;

        internal static UnityEngine.KeyCode Current = UnityEngine.KeyCode.None;
        // 1.8.0: the modifier of a key combination (KeyModifier.cs).
        internal static readonly ModifierSetting Modifier = new ModifierSetting("save_key_modifier", Text.SaveModifierSettingLabel, Text.SaveModifierOptionLabel);

        internal static void Load()
        {
            ModConfig config = ModHelper.GetConfig(F5ForceSaveMod.ModId);
            entry = config.Define(ConfigKey, UnityEngine.KeyCode.None.ToString(), Section, Text.KeySettingLabel, Choices(), Text.SaveKeyTooltip);
            Apply(entry.Value);
            entry.OnChanged += name =>
            {
                Apply(name);
                UnityEngine.Debug.Log(F5ForceSaveMod.LogPrefix + "save key set to " + Current);
            };
            // Written at every start, so the file exists and shows the key in effect for players who edit it by hand.
            config.Save();
            UnityEngine.Debug.Log(F5ForceSaveMod.LogPrefix + "save key " + Current + " (" + config.FilePath + ", entry " + ConfigKey + ")");
            Modifier.Load();
        }

        private static void Apply(string name)
        {
            UnityEngine.KeyCode key;
            if (TryParse(name, out key))
            {
                Current = key;
                return;
            }
            Current = UnityEngine.KeyCode.None;
            UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "invalid additional save key '" + name + "', using None");
        }

        internal static bool TryParse(string name, out UnityEngine.KeyCode key)
        {
            key = UnityEngine.KeyCode.None;
            UnityEngine.KeyCode parsed;
            if (string.IsNullOrEmpty(name) || !Enum.TryParse(name, false, out parsed)
                || !Enum.IsDefined(typeof(UnityEngine.KeyCode), parsed) || !Bindable(parsed))
                return false;
            key = parsed;
            return true;
        }

        // None disables the shortcut. Other choices are taken from the game's key capture (KeyBindHelper.CaptureKeys): every keyboard key (above None and below
        // Mouse0) except Escape, which cancels the capture, and the mouse's side buttons Mouse3 to Mouse6, which the capture
        // also returns since the game 1.0.0.12 and which the game's rows show as "Mouse 4" to "Mouse 7". The left button is
        // reserved by the game and its own rows use the right button and the wheel button; those three are not taken.
        internal static bool Bindable(UnityEngine.KeyCode key)
        {
            if (key >= UnityEngine.KeyCode.Mouse3 && key <= UnityEngine.KeyCode.Mouse6)
                return true;
            return key >= UnityEngine.KeyCode.None && key < UnityEngine.KeyCode.Mouse0 && key != UnityEngine.KeyCode.Escape;
        }

        // In KeyCode order. Names that share a value (RightMeta, RightCommand and RightApple, for example) appear
        // once, as KeyCode.ToString gives them; the row in the game options stores the same text.
        internal static string[] Choices()
        {
            var names = new List<string>();
            foreach (UnityEngine.KeyCode key in Enum.GetValues(typeof(UnityEngine.KeyCode)))
            {
                string name = key.ToString();
                if (Bindable(key) && !names.Contains(name))
                    names.Add(name);
            }
            return names.ToArray();
        }

        private static void Set(UnityEngine.KeyCode key)
        {
            if (!Bindable(key))
                return;
            if (entry != null)
                entry.Set(key.ToString()); // OnChanged applies it; the game writes the file
            else
                Current = key;
        }

        internal static void ClearLegacyDuplicate()
        {
            if (Current != UnityEngine.KeyCode.None && Modifier.Current == KeyModifier.None && Current == GameKey)
                Set(UnityEngine.KeyCode.None);
        }

        internal static UnityEngine.KeyCode GameKey { get { return KeyBindHelper.Get(KeyBindHelper.SAVE_GAME); } }
        internal static bool GamePressed { get { return KeyBindHelper.GetKeyDown(KeyBindHelper.SAVE_GAME); } }
        private static bool UseGameKey { get { return Current == UnityEngine.KeyCode.None || (GamePressed && !Pressed()); } }
        internal static UnityEngine.KeyCode Trigger { get { return UseGameKey ? GameKey : Current; } }
        internal static string Name()
        {
            return UseGameKey ? KeyBindHelper.KeyName(GameKey) : Modifier.Name(Current);
        }

        internal static bool Pressed()
        {
            return Modifier.Pressed(Current);
        }

        // The game's own options are registered first (GameOptionRegistry.EnsureVanilla, otherwise run when the
        // options window first opens), so the Key Binds section stays after the other sections and this row comes
        // after the game's own key rows.
        internal static void AddOption()
        {
            GameOptionRegistry.EnsureVanilla();
            ModHelper.AddGameOptionKeyBind(F5ForceSaveMod.ModId, GameOptionRegistry.SECTION_KEYBIND, OptionId, Text.KeyOptionLabel, () => Current, Set, Text.ClearKeyHint);
            Modifier.AddOption();
        }

        internal static void RemoveOption()
        {
            ModHelper.RemoveGameOption(F5ForceSaveMod.ModId, OptionId);
            Modifier.RemoveOption();
        }
    }

    [HarmonyPatch(typeof(EscapeUIManager), nameof(EscapeUIManager.OnSaveHotkey))]
    internal static class SaveHotkeyPatch
    {
        private static bool Prefix(bool __runOriginal, bool ___isPendingTransition)
        {
            if (!__runOriginal || !F5ForceSaveMod.ListenerActive) return __runOriginal;
            if (!___isPendingTransition && !SaveInput.GameKeyLoads(out _)) F5ForceSaveMod.SaveHotkey();
            return false;
        }
    }

    internal static class QuickSave
    {
        [ThreadStatic] internal static PlayerStore Writing;
        [ThreadStatic] internal static int RequestedSlot;
        [ThreadStatic] internal static SaveDetails.Record Details;
        [ThreadStatic] internal static bool Committed;
        internal static bool InProgress { get { return Writing != null; } }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static bool AcceptSlot(int currentSlot, int writtenSlot) { return currentSlot == writtenSlot; }

        internal static void TrySave()
        {
            if (InProgress || !QuickHistory.Handles()) return;
            PlayerStore store = PlayerStore.HasInstance ? PlayerStore.Instance : null;
            StoreUIManager ui = StoreUIManager.Instance;
            StoreStation station = StoreStation.Instance;
            EmporiumEntry entry = EmporiumEntry.Instance;
            if (store == null || ui == null || station == null || entry == null)
                return;
            if (StoreUIManager.IsAnyTyping())
                return;

            bool saved;
            List<string> mods;
            string message = Save(store, ui, station, entry, false, out saved, out mods);
            if (saved && QuickHistory.NeedsCountNotice(store.saveSlotId))
                message += "\n" + Text.CountNotice();
            Report(ui, message, saved);
            if (mods != null)
                IncompatibleNotice.After(mods, saved);
        }

        // T-031: the save before sleeping (SleepSave), with the same checks and the same save as the key. The message and
        // the mods for IncompatibleNotice are returned for SleepSave to show on the next morning; the message is null when
        // the store is not there. No key was pressed, so a text field with the focus does not stop it, and a refusal leaves
        // out the sentence about the save a quit would return to: the game saves the next morning right after.
        internal static string SaveBeforeSleep(out bool saved, out List<string> mods)
        {
            saved = false;
            mods = null;
            if (InProgress) return null;
            PlayerStore store = PlayerStore.HasInstance ? PlayerStore.Instance : null;
            StoreUIManager ui = StoreUIManager.Instance;
            StoreStation station = StoreStation.Instance;
            EmporiumEntry entry = EmporiumEntry.Instance;
            if (store == null || ui == null || station == null || entry == null)
                return null;
            return Save(store, ui, station, entry, true, out saved, out mods);
        }

        // mods: the mods for IncompatibleNotice after the message (a refused snapshot or a save), otherwise null.
        internal static string SaveOnExit(out bool saved)
        {
            saved = false;
            if (InProgress || !PlayerStore.HasInstance || StoreStation.Instance == null || EmporiumEntry.Instance == null || StoreUIManager.Instance == null) return Text.OutsideStore();
            List<string> mods;
            return Save(PlayerStore.Instance, StoreUIManager.Instance, StoreStation.Instance, EmporiumEntry.Instance, false, out saved, out mods, true);
        }

        private static string Save(PlayerStore store, StoreUIManager ui, StoreStation station, EmporiumEntry entry, bool beforeSleep,
            out bool saved, out List<string> mods, bool onExit = false)
        {
            saved = false;
            mods = null;
            Snapshot.Captured cap = null;
            bool counter = store.IsClientPresent();
            bool fallback = false;
            string refusal = null;
            if (SaveSettings.Snapshots && SnapshotSupport.Available())
            {
                try
                {
                    refusal = SnapshotRefusal(store, ui, entry, !beforeSleep && !onExit, out bool withCounter, out string dialog);
                    if (refusal == null)
                    {
                        var outcome = Snapshot.CaptureOutcome(store, entry, withCounter, dialog);
                        cap = outcome.Snapshot;
                        mods = outcome.Mods;
                        if (cap == null)
                        {
                            UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "snapshot skipped: " + outcome.Error);
                            if (counter)
                            {
                                var last = Last(store, !beforeSleep && !onExit);
                                refusal = outcome.Refused == Snapshot.Refusal.Feedback ? Text.FeedbackNotStorable(last)
                                    : outcome.Refused == Snapshot.Refusal.Queue ? Text.QueueNotStorable(last)
                                    : Text.CounterNotStorable(last);
                            }
                            else fallback = true;
                        }
                    }
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "snapshot capture: " + e);
                    fallback = true;
                }
            }

            var previous = new SlotKeys(store, Legacy.ModId, Legacy.Keys);
            previous.Capture(Snapshot.ModId, Snapshot.Keys);
            bool accepted = false;
            int waiting = CustomerQueue.Count(store.storeClientManager);
            List<CustomerQueue.Required> required = null;
            try
            {
                previous.Clear();
                if (cap != null)
                {
                    try { Snapshot.WriteKeys(store, cap, station.dayCounter, store.storeState); }
                    catch (Exception e)
                    {
                        UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "snapshot encoding: " + e);
                        Snapshot.ClearKeys(store);
                        cap = null;
                        fallback = true;
                    }
                }
                if (cap == null && refusal == null)
                {
                    refusal = Refusal(store, entry, !beforeSleep && !onExit);
                    if (refusal == null) required = CustomerQueue.RequiredCustomers(store.storeClientManager);
                }
                if (required != null)
                {
                    if (mods == null) mods = new List<string>();
                    string problem = Snapshot.WriteRequired(store, entry, station.dayCounter, required, mods);
                    if (problem != null)
                        refusal = QueueRefusal(required, problem, station.dayCounter, Last(store, !beforeSleep && !onExit));
                }
                if (refusal != null) return beforeSleep ? Text.SleepNotSaved(refusal) : refusal;

                var queue = new List<StoreClient>();
                if (counter) queue.Add(store.currentClientInstance.GetClientBlueprint());
                if (store.storeClientManager?.clientStack != null) queue.AddRange(store.storeClientManager.clientStack);
                Legacy.Write(store, station, queue);
                Writing = store;
                RequestedSlot = store.saveSlotId;
                Details = SaveDetails.Make(store, station, waiting);
                Committed = false;
                store.SaveGame();
                accepted = Committed && store.LastSaveWritten && AcceptSlot(RequestedSlot, store.saveSlotId);
            }
            catch (Exception e)
            {
                // SlotKeys restores both sets of keys, including a partially written snapshot.
                if (Writing == null && required != null)
                {
                    refusal = QueueRefusal(required, e.ToString(), station.dayCounter, Last(store, !beforeSleep && !onExit));
                    return beforeSleep ? Text.SleepNotSaved(refusal) : refusal;
                }
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "SaveGame threw: " + e);
            }
            finally
            {
                Writing = null;
                Details = null;
                if (accepted) previous.Clear();
                else previous.Restore();
            }

            if (!accepted) return beforeSleep ? Text.SleepFailed() : Text.Failed();
            saved = true;
            if (required != null)
                foreach (var customer in required) customer.Log(station.dayCounter);
            string extra = fallback ? Text.BasicSaved() : cap != null && cap.Excluded > 0 ? Text.SavedRegenerated(cap.Excluded) : "";
            return beforeSleep ? Text.SleepSaved(station.dayCounter, store.storeState, DateTime.Now, extra)
                : Text.Saved(station.dayCounter, store.storeState, DateTime.Now, counter, waiting) + extra;
        }

        // withReturnPoint: the refusals that name the save a quit would return to (the newest save of the slot) do so.
        private static string Refusal(PlayerStore store, EmporiumEntry entry, bool withReturnPoint)
        {
            string blocked = CommonRefusal(entry);
            if (blocked != null) return blocked;
            // The customer being served is not part of the save (ES3NonSerializable in PlayerStore). IsClientPresent
            // is the game's own check (currentClientInstance, cleared by DismissCurrentClient); isClientArrived is not
            // used because the game leaves it true after the customer has gone.
            if (store.IsClientPresent() || store.isClientBeingArrested || store.isHandlingShootout)
                return Text.CustomerPresent(Last(store, withReturnPoint));

            return null;
        }

        private static string QueueRefusal(List<CustomerQueue.Required> required, string problem, int day, SavePreviewData last)
        {
            // A schema or key failure affects every required customer. Otherwise name the ones that failed.
            bool specific = required.Exists(c => c.Error != null);
            var waiting = new List<CustomerQueue.Required>();
            bool feedback = false;
            foreach (var customer in required)
            {
                if (specific && customer.Error == null) continue;
                customer.Log(day, customer.Error ?? problem);
                if (customer.Feedback) feedback = true;
                else waiting.Add(customer);
            }
            if (waiting.Count == 0) return Text.FeedbackNotStorable(last);
            return Text.QueueNotStorable(waiting, feedback ? null : last) + (feedback ? "\n" + Text.FeedbackNotStorable(last) : "");
        }

        private static SavePreviewData Last(PlayerStore store, bool wanted)
        {
            return wanted ? SaveUIManager.GetPreview(store.saveSlotId) : null;
        }

        private static string CommonRefusal(EmporiumEntry entry)
        {
            if (ShutterRestore.Busy())
                return Text.ShutterMoving();
            if (ModHelper.IsOutsideStore())
                return Text.OutsideStore();

            GameOverUIManager gameOver = GameOverUIManager.Instance;
            if (gameOver != null && gameOver.uiPanel != null && gameOver.uiPanel.activeSelf)
                return Text.GameOver();

            ItemMouseDragHandler drag = ItemMouseDragHandler.current;
            ItemMultiSelectHandler groupDrag = ItemMultiSelectHandler.current;
            if ((drag != null && drag.IsDraggingItem) || (groupDrag != null && groupDrag.IsGroupDragging))
                return Text.Dragging();

            if (HasItems(entry.backInvinvElementCounter) || HasItems(entry.afterhourInventory)
                || HasItems(entry.responseInventory) || HasItems(entry.responseInventoryClosable)
                || HasItems(entry.swapBufferElement))
                return Text.TemporaryNotEmpty();

            return null;
        }

        private static string SnapshotRefusal(PlayerStore store, StoreUIManager ui, EmporiumEntry entry, bool withReturnPoint, out bool withCounter, out string dialogState)
        {
            withCounter = false;
            dialogState = Snapshot.DialogNone;
            string blocked = CommonRefusal(entry);
            if (blocked != null) return blocked;
            if (store.isClientBeingArrested || store.isHandlingShootout || ui.isShot || ui.isShootingMode || !ui.CanShoot()
                || Active(ui.secGameObject) || Active(ui.secGameObject2))
                return Text.Security();

            InspectionUIManager inspection = InspectionUIManager.Instance;
            if (inspection != null && ((inspection.panel != null && inspection.panel.activeInHierarchy) || (inspection.confrontPanel != null && inspection.confrontPanel.activeInHierarchy)))
                return Text.Inspecting();

            DialoguePhoneUIManager phone = DialoguePhoneUIManager.Instance;
            if (phone != null && phone.currentDialog != null)
                return Text.Phone();

            if (!store.IsClientPresent())
                return null;
            if (store.storeState != PlayerStore.StoreState.OPEN)
                return Text.CounterNotStorable(withReturnPoint ? SaveUIManager.GetPreview(store.saveSlotId) : null);
            string busy = Stability.Check(store, ui, out dialogState);
            if (busy != null)
            {
                UnityEngine.Debug.Log(F5ForceSaveMod.LogPrefix + "not saved, customer at the counter: " + busy);
                return Text.Busy();
            }
            withCounter = true;
            return null;
        }

        private static bool Active(GenericClientMono mono)
        {
            return mono != null && mono.gameObject.activeInHierarchy;
        }

        internal static bool HasItems(GameInventory inventory)
        {
            if (inventory == null)
                return false;
            List<GameItem> items = inventory.childItems;
            return items != null && items.Count > 0;
        }

        // ReputationUIManager.Notify has one text: a second call would replace this message, so the key conflict is
        // added to it.
        private static void Report(StoreUIManager ui, string message, bool saved)
        {
            if (KeyConflict.WithHighlight(SaveKey.Trigger))
                message = Notice.Show(ui, message, Text.HighlightConflict());
            else
                ui.Notify(message, "default");
            UnityEngine.Debug.Log(F5ForceSaveMod.LogPrefix + (saved ? "saved: " : "not saved: ") + message);
        }
    }

}
