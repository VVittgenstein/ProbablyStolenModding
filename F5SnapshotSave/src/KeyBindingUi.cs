using HarmonyLib;
using UnityEngine;

namespace F5SnapshotSave
{
    internal static class KeyBindingUi
    {
        internal static bool OwnRow(string id)
        {
            const string prefix = F5SnapshotSaveMod.ModId + ":";
            return id == prefix + SaveKey.OptionId || id == prefix + LoadKey.OptionId || id == prefix + F5LoadKey.OptionId;
        }

        // The configuration window maps the dropdown index to the original Choices string on Apply.
        internal static void LocalizeNone(CustomUIWindow window, string id)
        {
            var dropdown = window.Get(id)?.dropdown;
            if (dropdown == null) return;
            foreach (var option in dropdown.options)
                if (option.text == KeyCode.None.ToString()) option.text = Text.NoKey();
            dropdown.RefreshShownValue();
        }
    }

    [HarmonyPatch(typeof(KeyBindHelper), nameof(KeyBindHelper.PollCapture))]
    internal static class ClearCapturedKeyPatch
    {
        private static void Prefix() { }
        private static void Postfix(ref KeyCode key, KeyBindHelper.CaptureResult __result, bool __runOriginal)
        {
            if (!__runOriginal) return;
            if (__result == KeyBindHelper.CaptureResult.Key && (key == KeyCode.Backspace || key == KeyCode.Delete) &&
                KeyBindingUi.OwnRow(KeyBindHelper.CapturingOptionId)) key = KeyCode.None;
        }
    }

    [HarmonyPatch(typeof(GameOptionUIManager), "FindPendingKeyOwner")]
    internal static class UnboundKeyOwnerPatch
    {
        private static bool Prefix(KeyCode key, string exceptOptionId, ref string __result, bool __runOriginal)
        {
            if (!__runOriginal) return false;
            if (key != KeyCode.None || !KeyBindingUi.OwnRow(exceptOptionId)) return true;
            __result = null;
            return false;
        }
    }

    [HarmonyPatch(typeof(GameOptionUIManager), "SetKeyBindStatus")]
    internal static class ClearKeyHintPatch
    {
        private static void Prefix(ref string text, bool __runOriginal)
        {
            if (!__runOriginal) return;
            if (!string.IsNullOrEmpty(text) && KeyBindingUi.OwnRow(KeyBindHelper.CapturingOptionId))
                text += " " + Text.ClearKeyHint();
        }
    }
}
