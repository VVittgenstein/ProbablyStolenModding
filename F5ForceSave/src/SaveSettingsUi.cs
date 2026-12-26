using System;
using System.Globalization;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace F5ForceSave
{
    [HarmonyPatch(typeof(ModConfigWindow), "BuildEntry")]
    internal static class SaveSettingsCountRowPatch
    {
        private static bool Prefix(CustomUIBuilder b, ModConfig config, ConfigEntry entry, bool __runOriginal)
        {
            if (!__runOriginal) return false;
            if (config.ModId != F5ForceSaveMod.ModId || entry.Key != SaveSettings.CountKey) return true;
            string label = entry.Label();
            if (entry.Tooltip != null)
            {
                string link = "modcfg:" + config.ModId + ":" + entry.Key;
                TMPIconHover.CustomLinks[link] = entry.Tooltip;
                label += " <link=\"" + link + "\"><sprite name=\"info\" tint=1></link>";
            }
            b.BeginRow(4f, TextAnchor.MiddleLeft);
            b.AddLabel(label, "label_" + entry.Key);
            b.AddFlexibleSpace();
            b.AddLabel(ConfigEntry.Format(entry.BoxedValue), "value_" + entry.Key);
            b.Last.SetFixedWidth(148f);
            b.Last.text.alignment = TextAlignmentOptions.Right;
            b.Last.text.enableWordWrapping = false;
            b.AddSlider(entry.Min, entry.Max, Convert.ToSingle(entry.BoxedValue, CultureInfo.InvariantCulture), null, true, entry.Key);
            b.Last.SetFixedWidth(220f);
            b.End();
            return false;
        }

        private static void Postfix(CustomUIBuilder b, ModConfig config, ConfigEntry entry, bool __runOriginal)
        {
            if (!__runOriginal || config?.ModId != F5ForceSaveMod.ModId || entry?.Key != SaveSettings.ExitKey ||
                entry.Section != SaveSettings.Section) return;
            try { LegacyMigrationUi.AppendRow(b, config); }
            catch (Exception e) { Debug.LogWarning(F5ForceSaveMod.LogPrefix + "migration settings row: " + e.GetType().Name); }
        }
    }

    internal sealed class SaveSettingsControls
    {
        private const string ConfirmWindowId = "f5forcesave_confirm_limit";
        private static WeakReference<SaveSettingsControls> active;
        private readonly CustomUIWindow window;
        private readonly CustomUIElement slider, value;
        private bool confirmed;

        private SaveSettingsControls(CustomUIWindow window)
        {
            this.window = window;
            slider = window.Get(SaveSettings.CountKey);
            value = window.Get("value_" + SaveSettings.CountKey);
        }

        internal static void Attach(CustomUIWindow window)
        {
            if (window == null || window.id != "mod_config:" + F5ForceSaveMod.ModId) return;
            // The game uses the full section string for grouping and for the header ID.
            // Change only the visible text, resolving the locale anew on each open.
            window.SetTitle(Text.T("F5 存档", "F5 Quick Save", "Быстрое сохранение F5"));
            foreach (string section in ModConfig.Find(F5ForceSaveMod.ModId).Sections)
            {
                string[] names = section.Split(new[] { " / " }, StringSplitOptions.None);
                if (names.Length == 3)
                    window.Get("section_" + section)?.SetText(Text.T(names[0], names[1], names[2]));
            }
            KeyBindingUi.LocalizeNone(window, SaveKey.ConfigKey);
            KeyBindingUi.LocalizeNone(window, LoadKey.ConfigKey);
            KeyBindingUi.LocalizeNone(window, F5LoadKey.ConfigKey);
            var view = new SaveSettingsControls(window);
            active = new WeakReference<SaveSettingsControls>(view);
            view.slider.OnSlider(v => view.Refresh());
            view.Refresh();
        }

        internal static SaveSettingsControls For(CustomUIWindow window)
        {
            SaveSettingsControls view;
            return active != null && active.TryGetTarget(out view) && ReferenceEquals(view.window, window) ? view : null;
        }

        private int PendingLimit() { return Mathf.RoundToInt(slider.GetFloat()); }
        internal void Refresh()
        {
            int total = PendingLimit();
            value.SetText(total == 0 ? Text.Unlimited() : total.ToString(CultureInfo.InvariantCulture));
        }

        internal bool AskBeforeApply()
        {
            if (confirmed)
            {
                confirmed = false;
                return false;
            }
            int before = SaveSettings.CurrentLimit();
            int after = PendingLimit();
            if (after <= 0 || (before > 0 && after >= before))
                return false;
            try
            {
                ShowQuestion(after);
                Debug.Log(F5ForceSaveMod.LogPrefix + "lowering the F5 save limit from " + (before > 0 ? before.ToString(CultureInfo.InvariantCulture) : "no limit")
                    + " to " + after + ": asking for confirmation");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning(F5ForceSaveMod.LogPrefix + "the confirmation could not be shown; the settings are applied: " + e);
                return false;
            }
        }

        private void ShowQuestion(int after)
        {
            CustomUIManager manager = CustomUIManager.Instance;
            if (manager == null)
                throw new InvalidOperationException("no CustomUIManager");
            if (manager.IsOpen(ConfirmWindowId))
                manager.CloseWindow(ConfirmWindowId);
            // The layer of the settings window (ModConfigWindow.Open): the main menu has no StoreUIManager.
            string layer = StoreUIManager.Instance != null ? "meta" : "menu";
            CustomUIBuilder b = manager.CreateWindow(ConfirmWindowId, Text.LowerLimitTitle(), layer);
            b.SetSize(850f, 270f).Center().SetCloseOnEscape(true);
            b.AddLabel(Text.LowerLimitLine1(after), "line1");
            b.AddLabel(Text.LowerLimitLine2(), "line2");
            b.AddLabel(Text.LowerLimitLine3(), "line3");
            b.Last.text.enableWordWrapping = true;
            b.Last.SetPreferredSize(790f, 60f);
            b.AddSpace(8f);
            b.BeginRow(12f, TextAnchor.MiddleCenter);
            b.AddFlexibleSpace();
            b.AddButton(Text.CancelButton(), () => Answer(false), "cancel");
            b.Last.SetFixedWidth(180f);
            b.AddButton(Text.ConfirmButton(), () => Answer(true), "confirm");
            b.Last.SetFixedWidth(180f);
            b.AddFlexibleSpace();
            b.End();
            CustomUIWindow question = b.Show();
            question.BringToFront();
        }

        private void Answer(bool yes)
        {
            CustomUIManager manager = CustomUIManager.Instance;
            if (manager != null && manager.IsOpen(ConfirmWindowId))
                manager.CloseWindow(ConfirmWindowId);
            Debug.Log(F5ForceSaveMod.LogPrefix + "lowering the F5 save limit " + (yes ? "confirmed" : "cancelled; nothing changed"));
            if (!yes || !window.IsAlive)
                return;
            CustomUIElement apply = window.Get("apply");
            if (apply == null || !apply.IsAlive || apply.button == null)
            {
                Debug.LogWarning(F5ForceSaveMod.LogPrefix + "the Apply button of the settings window was not found; nothing changed");
                return;
            }
            confirmed = true;
            apply.button.onClick.Invoke();
            confirmed = false;
        }
    }

    [HarmonyPatch(typeof(ModConfigWindow), nameof(ModConfigWindow.Open))]
    internal static class SaveSettingsOpenPatch
    {
        private static void Prefix() { }
        private static void Postfix(CustomUIWindow __result, bool __runOriginal)
        {
            if (!__runOriginal) return;
            try { SaveSettingsControls.Attach(__result); }
            catch (Exception e) { Debug.LogWarning(F5ForceSaveMod.LogPrefix + "settings UI: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(ModConfigWindow), "Apply")]
    internal static class SaveSettingsApplyPatch
    {
        private static bool Prefix(CustomUIWindow window, bool __runOriginal)
        {
            return __runOriginal && (window == null || !window.IsAlive || SaveSettingsControls.For(window)?.AskBeforeApply() != true);
        }
    }

    [HarmonyPatch(typeof(ModConfigWindow), "ResetWidgets")]
    internal static class SaveSettingsResetPatch
    {
        private static void Prefix() { }
        private static void Postfix(CustomUIWindow window, bool __runOriginal) { if (__runOriginal) SaveSettingsControls.For(window)?.Refresh(); }
    }

}
