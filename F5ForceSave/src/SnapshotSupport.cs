using System;
using UnityEngine;

namespace F5ForceSave
{
    internal static class SnapshotSupport
    {
        private static bool? usable;
        private static bool pending, checkedPlus;
        internal static string Error { get; private set; }

        internal static bool Available()
        {
            if (!usable.HasValue)
            {
                try { SnapshotSchema.CheckGame(); usable = true; }
                catch (Exception e)
                {
                    usable = false;
                    pending = true;
                    Error = e.Message;
                    Debug.LogWarning(F5ForceSaveMod.LogPrefix + "customer snapshots disabled: " + e.Message);
                }
            }
            return usable.Value;
        }

        internal static void Tick()
        {
            if (SaveSettings.Snapshots && !usable.HasValue) Available();
            if (checkedPlus && !pending) return;
            try { ShowPending(); }
            catch (Exception e)
            {
                checkedPlus = true;
                pending = false;
                Debug.LogWarning(F5ForceSaveMod.LogPrefix + "snapshot notice: " + e.Message);
            }
        }

        private static void ShowPending()
        {
            var ui = CustomUIManager.Instance;
            var menu = MainMenuUIController.Instance;
            string layer = StoreUIManager.Instance != null ? "meta" : "menu";
            if (ui == null || ui.GetLayerRoot(layer) == null || (menu == null && layer == "menu") ||
                (menu != null && menu.welcomePanel != null && menu.welcomePanel.activeInHierarchy) ||
                !UnityEngine.Localization.Settings.LocalizationSettings.InitializationOperation.IsDone) return;
            bool plus = !checkedPlus && ModHelper.IsModRunning("F5SnapshotSave") &&
                ModLoader.Mods.Exists(m => m?.Manifest?.ID == "F5SnapshotSave" && m.Manifest.ModVersion?.StartsWith("0.", StringComparison.Ordinal) == true);
            checkedPlus = true;
            if (!plus && !pending) return;
            string message = (plus ? Text.OldPlus() : "") + (plus && pending ? "\n\n" : "") + (pending ? Text.SnapshotDisabled() : "");
            pending = false;
            try
            {
                const string id = "f5force_snapshot_notice";
                var b = ui.CreateWindow(id, Text.SnapshotLabel(), layer);
                b.SetSize(820, 360).Center().SetCloseOnEscape(true);
                b.AddLabel(message, "notice");
                b.Last.text.enableWordWrapping = true;
                b.Last.SetPreferredSize(760, 230);
                b.AddButton(Text.GotItButton(), () => ui.CloseWindow(id), "ok");
                b.Show().BringToFront();
            }
            catch (Exception e)
            {
                Debug.LogWarning(F5ForceSaveMod.LogPrefix + message + " " + e.Message);
                if (StoreUIManager.Instance != null) StoreUIManager.Instance.Notify(message, "default");
            }
        }
    }
}
