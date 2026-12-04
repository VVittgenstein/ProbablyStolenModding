using System;
using System.Collections;

namespace F5SnapshotSave
{
    // The load key, F8 unless the player changes it (the same handling as in F5ForceSave 1.5.0, with this mod's own
    // value). It is kept like the save key (see SaveKey): an entry of the game's mod configuration ("load_key" in
    // ModConfigs\F5SnapshotSave.json), a row in the Key Binds section of the game options, where the game refuses a key
    // that another row uses, and an entry in this mod's settings window.
    internal static class LoadKey
    {
        internal const string ConfigKey = "load_key";
        internal const string OptionId = "load_key";
        private const string Section = "按键 / Key / Клавиши";
        private static ConfigEntry<string> entry;

        internal static UnityEngine.KeyCode Current = UnityEngine.KeyCode.F8;
        // The modifier of a key combination (KeyModifier.cs).
        internal static readonly ModifierSetting Modifier = new ModifierSetting("load_key_modifier", Text.LoadModifierSettingLabel, Text.LoadModifierOptionLabel);

        internal static void Load()
        {
            ModConfig config = ModHelper.GetConfig(F5SnapshotSaveMod.ModId);
            entry = config.Define(ConfigKey, UnityEngine.KeyCode.F8.ToString(), Section, Text.LoadKeySettingLabel, SaveKey.Choices(), Text.KeySettingTooltip);
            Apply(entry.Value);
            entry.OnChanged += name =>
            {
                Apply(name);
                UnityEngine.Debug.Log(F5SnapshotSaveMod.LogPrefix + "load key set to " + Current);
            };
            config.Save();
            UnityEngine.Debug.Log(F5SnapshotSaveMod.LogPrefix + "load key " + Current + " (" + config.FilePath + ", entry " + ConfigKey + ")");
            Modifier.Load();
        }

        internal static bool Pressed()
        {
            return Modifier.Pressed(Current);
        }

        private static void Apply(string name)
        {
            UnityEngine.KeyCode key;
            if (SaveKey.TryParse(name, out key))
            {
                Current = key;
                return;
            }
            Current = UnityEngine.KeyCode.F8;
            UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "'" + name + "' is not a key this mod accepts; the load key is F8");
        }

        private static void Set(UnityEngine.KeyCode key)
        {
            if (!SaveKey.Bindable(key))
                return;
            if (entry != null)
                entry.Set(key.ToString()); // OnChanged applies it; the game writes the file
            else
                Current = key;
        }

        // Added after the save key row (see SaveKey.AddOption).
        internal static void AddOption()
        {
            GameOptionRegistry.EnsureVanilla();
            ModHelper.AddGameOptionKeyBind(F5SnapshotSaveMod.ModId, GameOptionRegistry.SECTION_KEYBIND, OptionId, Text.LoadKeyOptionLabel, () => Current, Set, Text.ClearKeyHint);
            Modifier.AddOption();
        }

        internal static void RemoveOption()
        {
            ModHelper.RemoveGameOption(F5SnapshotSaveMod.ModId, OptionId);
            Modifier.RemoveOption();
        }
    }

    // The key that loads the last F5 save of the current slot, F7 unless the player changes it. The load key always takes
    // the newest save, which after a night is the game's own morning save with the night's result in it; this key takes
    // the save the player made with F5. It is kept like the load key: "f5_load_key" in ModConfigs\F5SnapshotSave.json, a row in the
    // Key Binds section of the game options, and an entry in this mod's settings window.
    internal static class F5LoadKey
    {
        internal const string ConfigKey = "f5_load_key";
        internal const string OptionId = "f5_load_key";
        private const string Section = "按键 / Key / Клавиши";
        private static ConfigEntry<string> entry;

        internal static UnityEngine.KeyCode Current = UnityEngine.KeyCode.F7;
        // The modifier of a key combination (KeyModifier.cs).
        internal static readonly ModifierSetting Modifier = new ModifierSetting("f5_load_key_modifier", Text.F5LoadModifierSettingLabel, Text.F5LoadModifierOptionLabel);

        internal static void Load()
        {
            ModConfig config = ModHelper.GetConfig(F5SnapshotSaveMod.ModId);
            entry = config.Define(ConfigKey, UnityEngine.KeyCode.F7.ToString(), Section, Text.F5LoadKeySettingLabel, SaveKey.Choices(), Text.KeySettingTooltip);
            Apply(entry.Value);
            entry.OnChanged += name =>
            {
                Apply(name);
                UnityEngine.Debug.Log(F5SnapshotSaveMod.LogPrefix + "F5 save load key set to " + Current);
            };
            config.Save();
            UnityEngine.Debug.Log(F5SnapshotSaveMod.LogPrefix + "F5 save load key " + Current + " (" + config.FilePath + ", entry " + ConfigKey + ")");
            Modifier.Load();
        }

        internal static bool Pressed()
        {
            return Modifier.Pressed(Current);
        }

        private static void Apply(string name)
        {
            UnityEngine.KeyCode key;
            if (SaveKey.TryParse(name, out key))
            {
                Current = key;
                return;
            }
            Current = UnityEngine.KeyCode.F7;
            UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "'" + name + "' is not a key this mod accepts; the F5 save load key is F7");
        }

        private static void Set(UnityEngine.KeyCode key)
        {
            if (!SaveKey.Bindable(key))
                return;
            if (entry != null)
                entry.Set(key.ToString()); // OnChanged applies it; the game writes the file
            else
                Current = key;
        }

        internal static string Name()
        {
            return Modifier.Name(Current);
        }

        // Added after the load key row.
        internal static void AddOption()
        {
            GameOptionRegistry.EnsureVanilla();
            ModHelper.AddGameOptionKeyBind(F5SnapshotSaveMod.ModId, GameOptionRegistry.SECTION_KEYBIND, OptionId, Text.F5LoadKeyOptionLabel, () => Current, Set, Text.ClearKeyHint);
            Modifier.AddOption();
        }

        internal static void RemoveOption()
        {
            ModHelper.RemoveGameOption(F5SnapshotSaveMod.ModId, OptionId);
            Modifier.RemoveOption();
        }
    }

    // The load key loads the newest save of the current slot, as "Load latest" on the Load Game screen does, with the
    // same steps as F5ForceSave 1.5.0. In the game that takes two steps. Leaving to the main menu
    // (EscapeUIManager.MainMenuWithAnalytics) resets PlayerStore, EmporiumEntry and StoreStation and loads the scene
    // EmporiumMenu, whose MainMenuUIController.Awake replaces NewGameData with a new one (NewGameData.HardReset). A Load
    // button of the Load Game screen (LoadGameUI.LoadSlot) then sets NewGameData.saveSlot and saveFile and starts the
    // store scene InventoryScene, where EmporiumEntry.Start loads that slot because saveSlot is not -1. The same steps
    // are taken here in one go, without the main menu. saveFile stays empty, so SaveFiles.ResolveLoadFile takes the
    // slot file, the newest save of the slot, F5 or the game's own; the snapshot in it is restored as after any load.
    //
    // 0.4.1, as in F5ForceSave 1.5.1: the steps run at the end of the frame, because objects that update later in the
    // frame of the key press used to meet the emptied PlayerStore.Instance and StoreStation.Instance, which create blank
    // ones (at the dumping ground DumpingGroundLocation.Tick threw a NullReferenceException). Interactable.isPaused and
    // TooltipContainer.isPaused are cleared: a response window sets them (EmporiumEntry.ShowResponseWindow, for example
    // the window that picks a backpack before going out), and nothing but closing that window clears
    // Interactable.isPaused, so loading with it open left the door and the other Interactables in the store ignoring
    // clicks until the game was restarted.
    // 0.4.2, as in F5ForceSave 1.5.2: away from the store the game's own way back runs first, so that the mods listening
    // to ModHook.OnAfterhourLeave and OnReturningStore are told about coming back as well as about going out.
    internal static class QuickLoad
    {
        private const string StoreScene = "InventoryScene";
        private const float GiveUpSeconds = 3f;
        private static bool pending;
        private static string pendingNote;

        internal static bool Pending
        {
            get { return pending; }
        }

        // host runs the coroutine; it has to survive the scene change.
        internal static void TryLoad(UnityEngine.MonoBehaviour host)
        {
            if (pending || (!LoadIntegrity.Failed && (LoadIntegrity.BlockWrites || LoadIntegrity.ReadyEntry == null)))
                return;
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != StoreScene || (!PlayerStore.HasInstance && !LoadIntegrity.Failed) || NewGameData.Instance == null)
                return;
            if (StoreUIManager.IsAnyTyping() || QuickSave.InProgress || (ExitSave.Leaving && !LoadIntegrity.Failed))
                return;

            PlayerStore store = PlayerStore.HasInstance ? PlayerStore.Instance : null;
            int slot = LoadIntegrity.CurrentSlot(store);
            if (slot < 0)
            {
                string message = Text.NothingToLoad();
                if (StoreUIManager.Instance != null)
                    StoreUIManager.Instance.Notify(message, "default");
                UnityEngine.Debug.Log(F5SnapshotSaveMod.LogPrefix + "not loaded: slot " + slot + " has no save");
                return;
            }

            pendingNote = null;
            if (!LoadIntegrity.PreloadCheck(slot, null)) return;
            UnityEngine.Debug.Log(F5SnapshotSaveMod.LogPrefix + "quick load: slot " + slot);
            pending = true;
            host.StartCoroutine(LoadAtEndOfFrame(store, slot, null));
        }

        // The last save made with the save key: the slot file when that is the newest save of the slot, otherwise the history
        // file (LoadGameUI.LoadSlot takes the same file name for a row of the Load Game screen). A slot without a recorded F5
        // save stays as it is. F5 saves made before 1.4.0 are not recorded and do not count.
        internal static void TryLoadLastF5(UnityEngine.MonoBehaviour host)
        {
            if (pending || (!LoadIntegrity.Failed && (LoadIntegrity.BlockWrites || LoadIntegrity.ReadyEntry == null)))
                return;
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != StoreScene || (!PlayerStore.HasInstance && !LoadIntegrity.Failed) || NewGameData.Instance == null)
                return;
            if (StoreUIManager.IsAnyTyping() || QuickSave.InProgress || (ExitSave.Leaving && !LoadIntegrity.Failed))
                return;

            PlayerStore store = PlayerStore.HasInstance ? PlayerStore.Instance : null;
            int slot = LoadIntegrity.CurrentSlot(store);
            string conflict = KeyConflict.WithAlwaysHighlight(F5LoadKey.Current) ? Text.AlwaysHighlightConflict() : null;
            string file = null;
            bool found;
            try { found = slot >= 0 && QuickHistory.FindLastQuick(slot, out file); }
            catch (Exception e) { LoadIntegrity.PreloadReject(slot, null, "reading the F5 history: " + e.Message); return; }
            if (!found)
            {
                if (StoreUIManager.Instance != null)
                {
                    if (conflict != null)
                        Notice.Show(StoreUIManager.Instance, Text.NoF5Save(), conflict);
                    else
                        StoreUIManager.Instance.Notify(Text.NoF5Save(), "default");
                }
                UnityEngine.Debug.Log(F5SnapshotSaveMod.LogPrefix + "not loaded: slot " + slot + " has no F5 save");
                return;
            }

            UnityEngine.Debug.Log(F5SnapshotSaveMod.LogPrefix + "load last F5 save: slot " + slot + ", " + (file ?? "the slot file"));
            if (!LoadIntegrity.PreloadCheck(slot, file)) return;
            pendingNote = conflict;
            pending = true;
            host.StartCoroutine(LoadAtEndOfFrame(store, slot, file));
        }

        // The message of a key that loads would go with the old scene, so it waits for the new one.
        internal static void OnGameLoaded()
        {
            string note = pendingNote;
            pendingNote = null;
            if (note == null)
                return;
            // 0.5.1: Restore.OnGameLoaded runs first. When this load has a notice of its own (the snapshot could not be
            // rebuilt), the sentence is shown with that notice on the first shutter update (ShutterUpdatePatch); shown
            // here, the later notice would replace it. 0.8.0: the same when the snapshot can still be dropped on the first
            // shutter update (extra data to give back), which brings a notice of its own.
            if (Restore.PendingNotice != null || (Restore.PendingSnapshot != null && Restore.PendingSnapshot.Extras.Count > 0))
            {
                Restore.PendingConflict = note;
                return;
            }
            try
            {
                if (StoreUIManager.Instance != null)
                    StoreUIManager.Instance.Notify(note, "default");
                UnityEngine.Debug.Log(F5SnapshotSaveMod.LogPrefix + note);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "showing the key conflict after the load failed: " + e);
            }
        }

        // The transit map closes at once (MapUIManager.CloseUI). From a location MapUIManager.ReturnNow fades to black and
        // comes back inside that fade; while another transition runs it does nothing and that transition is waited for.
        // 0.5.1: the game 1.0.0.12 (buildid 26496118) replaced CloseUI() with CloseUI(bool restoreStoreUI = true), which
        // with true also shows again the store windows and panels hidden when the map opened. 0.5.0 was built against
        // CloseUI(), which no longer exists. true is the value the map's own close button (TransitUI.OnCloseClicked)
        // passes, and ReturnNow restores those windows as well (MapUIManager.OnReturning).
        private static bool GoBackToStore()
        {
            MapUIManager map = MapUIManager.Instance;
            if (map == null)
                return false;
            if (map.IsOutside)
            {
                map.ReturnNow();
                return true;
            }
            if (TransitUI.IsOpen)
                map.CloseUI(true);
            return false;
        }

        private static IEnumerator LoadAtEndOfFrame(PlayerStore store, int slot, string file)
        {
            try
            {
                yield return new UnityEngine.WaitForEndOfFrame();
                bool wait = false;
                bool returnFailed = false;
                try
                {
                    wait = GoBackToStore();
                }
                catch (Exception e)
                {
                    returnFailed = true;
                    UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "quick load cancelled while returning to the shop: " + e);
                }
                if (returnFailed) yield break;
                if (wait)
                {
                    float giveUp = UnityEngine.Time.realtimeSinceStartup + GiveUpSeconds;
                    while (MapUIManager.Instance != null && MapUIManager.Instance.IsOutside && UnityEngine.Time.realtimeSinceStartup < giveUp)
                        yield return null;
                    if (MapUIManager.Instance != null && MapUIManager.Instance.IsOutside)
                    {
                        UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "quick load cancelled because the trip back to the shop is still in progress");
                        yield break;
                    }
                    yield return new UnityEngine.WaitForEndOfFrame();
                }
                if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != StoreScene ||
                    (store != null && (!PlayerStore.HasInstance || !ReferenceEquals(store, PlayerStore.Instance))) || NewGameData.Instance == null ||
                    !LoadIntegrity.PreloadCheck(slot, file)) yield break;
                LoadScene(store, slot, file);
            }
            finally { pending = false; }
        }

        private static void LoadScene(PlayerStore store, int slot, string file)
        {
            LoadIntegrity.Changing(slot, file);
            try
            {
                Interactable.isPaused = false;
                TooltipContainer.isPaused = false;
                store?.Reset();
                EmporiumEntry.ResetData();
                PlayerStore.ResetData();
                StoreStation.ResetData();
                NewGameData.HardReset();
                NewGameData.Instance.saveSlot = slot;
                NewGameData.Instance.saveFile = file;
                EmporiumEntry.sceneLoadStartTime = UnityEngine.Time.realtimeSinceStartup;
                UnityEngine.SceneManagement.SceneManager.LoadScene(StoreScene, UnityEngine.SceneManagement.LoadSceneMode.Single);
            }
            catch (Exception e) { LoadIntegrity.Fail("changing shop scene: " + e); }
        }
    }
}
