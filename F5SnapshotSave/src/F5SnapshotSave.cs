using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Localization.Settings;

[assembly: System.Reflection.AssemblyTitle("F5SnapshotSave")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace F5SnapshotSave
{
    public sealed class F5SnapshotSaveMod : IMod
    {
        private const string ModId = "F5SnapshotSave";
        private const string ForceId = "F5ForceSave";
        private const string WindowId = "f5snapshotsave_merge";
        private const string Dismissed = "merge-notice-dismissed.txt";
        private const string Workshop = "https://steamcommunity.com/sharedfiles/filedetails/?id=3828962908";
        private static bool shown;
        private GameObject pending;

        public void Init(ModManifest manifest)
        {
            UnityEngine.Debug.Log("[F5SnapshotSave] v" + manifest.ModVersion + " loaded");
        }

        public void OnEnable()
        {
            if (shown || pending != null || ModHelper.ModDataFileExists(ModId, Dismissed)) return;
            pending = new GameObject("F5SnapshotSave.MergeNotice");
            UnityEngine.Object.DontDestroyOnLoad(pending);
            pending.AddComponent<MenuWait>();
        }

        public void OnDisable()
        {
            if (pending != null) UnityEngine.Object.Destroy(pending);
            pending = null;
            Close();
        }

        internal static void ShowOnce()
        {
            if (shown) return;
            shown = true;
            try { Show(CustomUIManager.Instance); }
            catch (Exception e) { UnityEngine.Debug.LogWarning("[F5SnapshotSave] Cannot show the merger notice: " + e); }
        }

        private static Func<Dictionary<string, string>, bool> FindService()
        {
            return ModHelper.IsModRunning(ForceId)
                ? ModHelper.Lookup<Func<Dictionary<string, string>, bool>>(ForceId, "EnableCustomerSnapshot.v1")
                : null;
        }

        private static Dictionary<string, string> PreviousSettings()
        {
            // ModConfig.Get only sees entries defined in this session. Read just our
            // stored keys without registering obsolete controls or saving defaults.
            var raw = ModReflect.Get<Dictionary<string, string>>(ModHelper.GetConfig(ModId), "rawValues");
            var settings = new Dictionary<string, string>();
            foreach (string key in new[] {
                "save_key", "save_key_modifier", "load_key", "load_key_modifier", "f5_load_key", "f5_load_key_modifier",
                "save_before_sleep", "save_on_exit", "limit_manual_saves", "manual_limit_match_game", "manual_save_limit",
                "opt_sold_load", "opt_sold_compact", "opt_skip_unchanged_options", "opt_grid_slot_lookup" })
            {
                string value;
                if (raw.TryGetValue(key, out value)) settings.Add(key, value);
            }
            return settings;
        }

        private static void Show(CustomUIManager manager)
        {
            bool available = FindService() != null;
            var b = manager.CreateWindow(WindowId, Text.Title, "menu");
            b.SetSize(920f, 450f).Center().SetCloseOnEscape(true);
            Label(b, "body", Text.Body(available, Workshop), 228f);
            var status = Label(b, "status", "", 72f);
            b.BeginRow(12f, TextAnchor.MiddleCenter);
            b.AddFlexibleSpace();
            if (available)
            {
                CustomUIElement enable = null;
                b.AddButton(Text.Enable, () => Apply(enable, status), "enable");
                enable = b.Last.SetFixedWidth(376f);
            }
            else
            {
                b.AddButton(Text.Copy, () => CopyLink(status), "copy");
                b.Last.SetFixedWidth(280f);
            }
            b.AddButton(Text.Dismiss, () => Dismiss(status), "dismiss");
            b.Last.SetFixedWidth(272f);
            b.AddButton(Text.Close, Close, "close");
            b.Last.SetFixedWidth(146f);
            b.AddFlexibleSpace();
            b.End();
            b.Show().BringToFront();
        }

        private static CustomUIElement Label(CustomUIBuilder b, string id, string text, float height)
        {
            b.AddLabel(text, id);
            var label = b.Last;
            label.text.enableAutoSizing = false;
            label.text.fontSize = 21f;
            label.text.enableWordWrapping = true;
            return label.SetPreferredSize(842f, height);
        }

        private static void Apply(CustomUIElement button, CustomUIElement status)
        {
            try
            {
                var enable = FindService();
                if (enable != null && enable(PreviousSettings()))
                {
                    button.SetInteractable(false);
                    status.SetText(Text.Applied);
                    return;
                }
            }
            catch (Exception e) { UnityEngine.Debug.LogWarning("[F5SnapshotSave] Cannot apply settings: " + e); }
            status.SetText(Text.ApplyFailed);
        }

        private static void CopyLink(CustomUIElement status)
        {
            try
            {
                GUIUtility.systemCopyBuffer = Workshop;
                status.SetText(Text.Copied);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning("[F5SnapshotSave] Cannot copy the Workshop link: " + e);
                status.SetText(Text.CopyFailed);
            }
        }

        private static void Dismiss(CustomUIElement status)
        {
            try { ModHelper.WriteModDataFileText(ModId, Dismissed, "1"); }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning("[F5SnapshotSave] Cannot save the reminder preference: " + e);
                status.SetText(Text.DismissFailed);
                return;
            }
            Close();
        }

        private static void Close()
        {
            var manager = CustomUIManager.Instance;
            if (manager != null && manager.IsOpen(WindowId))
                manager.CloseWindow(WindowId);
        }
    }

    public sealed class MenuWait : MonoBehaviour
    {
        private IEnumerator Start()
        {
            while (MainMenuUIController.Instance == null)
                yield return null;
            yield return LocalizationSettings.InitializationOperation;
            // The first-launch welcome panel opens after localization.
            yield return null;
            while (MainMenuUIController.Instance == null || CustomUIManager.Instance == null
                || (MainMenuUIController.Instance.welcomePanel != null && MainMenuUIController.Instance.welcomePanel.activeInHierarchy))
                yield return null;

            F5SnapshotSaveMod.ShowOnce();
            Destroy(gameObject);
        }
    }
}
