using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace F5SnapshotSave
{
    internal static class ExitSave
    {
        private static EmporiumEntry attempted;
        internal static bool Leaving { get { return attempted != null && ReferenceEquals(attempted, EmporiumEntry.Instance); } }

        internal static bool BeforeQuit()
        {
            TrySave("application quit");
            return true;
        }

        internal static void TrySave(string source)
        {
            try
            {
                if (!QuickHistory.Handles() || !SaveSettings.SaveOnExit) return;
                var entry = EmporiumEntry.Instance;
                if (entry != null && ReferenceEquals(attempted, entry)) return;
                string reason;
                if (SceneManager.GetActiveScene().name != "InventoryScene" || entry == null)
                    reason = "outside the shop scene";
                else
                {
                    attempted = entry;
                    if (LoadIntegrity.BlockWrites || QuickLoad.Pending || QuickSave.InProgress ||
                        !ReferenceEquals(entry, LoadIntegrity.ReadyEntry) || !PlayerStore.HasInstance ||
                        PlayerStore.Instance.saveSlotId < 0 || StoreUIManager.Instance == null || StoreStation.Instance == null)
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
                Debug.Log(F5SnapshotSaveMod.LogPrefix + "exit save skipped (" + source + "): " + reason);
            }
            catch (Exception e) { Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "exit save failed (" + source + "): " + e); }
        }
    }

    // These iterator factories run only after the menu accepted the transition, before it resets
    // the store or waits for analytics. Application.wantsToQuit runs before window teardown.
    [HarmonyPatch(typeof(EscapeUIManager), "MainMenuWithAnalytics")]
    internal static class SaveOnMenuPatch
    {
        private static void Prefix() { ExitSave.TrySave("main menu"); }
    }

    [HarmonyPatch(typeof(EscapeUIManager), "QuitWithAnalytics")]
    internal static class SaveOnQuitPatch
    {
        private static void Prefix() { ExitSave.TrySave("quit menu"); }
    }
}
