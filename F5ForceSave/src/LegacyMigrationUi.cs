using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace F5ForceSave
{
    internal static class LegacyMigrationUi
    {
        private const string WindowId = "f5forcesave_legacy_migration";
        private static readonly string[] explanation = { "purpose", "reason", "experimental", "limits" };
        internal static void AppendRow(CustomUIBuilder b, ModConfig config)
        {
            string key = SaveSettings.MigrationActionId;
            string link = "modcfg:" + config.ModId + ":" + key;
            TMPIconHover.CustomLinks[link] = MigrationText.Tooltip;
            string title = MigrationText.Label() + " <link=\"" + link + "\"><sprite name=\"info\" tint=1></link>";
            b.BeginRow(4f, TextAnchor.MiddleLeft);
            try
            {
                b.AddLabel(title, "label_" + key);
                b.AddFlexibleSpace();
                b.AddButton(MigrationText.OpenButton(), Open, key);
                b.Last.SetFixedWidth(245f);
                b.Last.SetInteractable(QuickHistory.Handles());
            }
            finally { b.End(); }
        }

        private static void Open()
        {
            var manager = CustomUIManager.Instance;
            if (manager == null) return;
            var parent = manager.GetWindow("mod_config:" + F5ForceSaveMod.ModId);
            if (parent == null || !parent.IsVisible) return;
            var existing = manager.GetWindow(WindowId);
            if (existing != null && existing.IsAlive) { existing.BringToFront(); return; }
            LegacyMigration.Open(parent);
        }

        internal static CustomUIWindow Show(MigrationSession session)
        {
            var manager = CustomUIManager.Instance;
            var layer = manager.GetLayerRoot(session.Layer);
            if (layer == null || !session.Parent.IsVisible || session.Parent.root.transform.parent != layer)
                throw new InvalidOperationException("migration window layer");
            float width = Mathf.Min(880f, layer.rect.width - 32f);
            float height = Mathf.Min(540f, layer.rect.height - 32f);
            if (width <= 0 || height <= 0) throw new InvalidOperationException("migration window size");
            float buttonWidth = Mathf.Min(210f, (width - 104f) / 2f);
            var events = EventSystem.current;
            if (events != null)
            {
                session.Selection = events.currentSelectedGameObject;
                events.SetSelectedGameObject(null);
            }
            // The blocker shares the dialog's canvas. It must also intercept clicks outside the dialog.
            var blocker = session.Blocker = new GameObject(WindowId + "_blocker", typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)blocker.transform;
            rect.SetParent(layer, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var image = blocker.GetComponent<Image>();
            image.color = new Color(0f, 0f, 0f, 0.48f);
            image.raycastTarget = true;

            var b = manager.CreateWindow(WindowId, MigrationText.Title(), session.Layer);
            session.Window = manager.GetWindow(WindowId);
            b.SetSize(width, height).Center().SetCloseOnEscape(true).OnClose(() => LegacyMigration.Closed(session));
            b.BeginScrollFlexible(120f);
            try
            {
                AddLabel(b, "purpose", MigrationText.Purpose(), width);
                var layout = b.Last.root.transform.parent.GetComponent<VerticalLayoutGroup>();
                if (layout != null)
                {
                    layout.spacing = 8f;
                    layout.childControlWidth = layout.childControlHeight = true;
                    layout.childForceExpandHeight = false;
                }
                AddLabel(b, "reason", MigrationText.Reason(), width);
                AddLabel(b, "experimental", MigrationText.Experimental(), width);
                AddLabel(b, "limits", MigrationText.Limits(), width);
                AddLabel(b, "status", "", width);
                AddLabel(b, "summary", "", width);
            }
            finally { b.End(); }
            AddProgress(b);
            b.BeginRow(12f, TextAnchor.MiddleCenter);
            try
            {
                b.AddFlexibleSpace();
                b.AddButton(MigrationText.StartButton(), () => LegacyMigration.Start(session), "start");
                SizeButton(b.Last, buttonWidth);
                b.AddButton(Text.CancelButton(), () => LegacyMigration.Cancel(session), "cancel");
                SizeButton(b.Last, buttonWidth);
                b.AddButton(MigrationText.CloseButton(), () => LegacyMigration.Cancel(session), "close");
                SizeButton(b.Last, buttonWidth);
                b.AddFlexibleSpace();
            }
            finally { b.End(); }
            var window = b.Show();
            if (window.root.transform.parent != layer) throw new InvalidOperationException("migration window parent");
            rect.SetAsLastSibling();
            window.BringToFront();
            return window;
        }

        private static void AddProgress(CustomUIBuilder b)
        {
            var track = new GameObject("progressbar_progress");
            var rect = track.AddComponent<RectTransform>();
            rect.SetParent(b.CurrentContainer, false);
            var background = track.AddComponent<Image>();
            background.color = new Color(0.10f, 0.15f, 0.16f, 0.94f);
            background.raycastTarget = false;
            var layout = track.AddComponent<LayoutElement>();
            layout.minHeight = layout.preferredHeight = 16f;
            layout.flexibleWidth = 1f;
            var bar = track.AddComponent<CustomUIProgressBar>();
            var fill = new GameObject("fill");
            var bounds = fill.AddComponent<RectTransform>();
            bounds.SetParent(rect, false);
            bounds.pivot = new Vector2(0f, 0.5f);
            bounds.anchorMin = Vector2.zero;
            bounds.anchorMax = Vector2.one;
            bounds.offsetMin = bounds.offsetMax = Vector2.zero;
            var image = fill.AddComponent<Image>();
            image.raycastTarget = false;
            image.color = new Color(0.43f, 0.84f, 0.71f, 1f);
            bar.fillImage = image;
            var element = CustomUIElement.Bind(track, "progress");
            element.progressBar = bar;
            b.Handle.RegisterElement(element);
            element.SetProgress(0f);
        }

        private static void SizeButton(CustomUIElement element, float width)
        {
            element.SetFixedWidth(width);
            element.text.enableAutoSizing = true;
            element.text.fontSizeMin = 14;
            element.text.fontSizeMax = 21;
            // Do not navigate into the parent settings while the dialog is up.
            element.button.navigation = new Navigation { mode = Navigation.Mode.None };
        }

        private static void AddLabel(CustomUIBuilder builder, string id, string value, float width)
        {
            builder.AddLabel(value, id);
            var label = builder.Last;
            label.text.enableAutoSizing = false;
            label.text.fontSize = 21;
            label.text.enableWordWrapping = true;
            label.text.alignment = TextAlignmentOptions.TopLeft;
            label.text.overflowMode = TextOverflowModes.Overflow;
            var layout = label.root.GetComponent<LayoutElement>() ?? label.root.AddComponent<LayoutElement>();
            layout.minWidth = 0;
            layout.flexibleWidth = 1;
            layout.flexibleHeight = 0;
            SetLabel(label, value, width);
        }

        private static void SetLabel(CustomUIElement label, string value, float width)
        {
            label.SetVisible(!string.IsNullOrEmpty(value));
            if (string.IsNullOrEmpty(value)) return;
            label.SetText(value);
            float available = Mathf.Max(1f, width - 112f);
            float preferred = label.text.GetPreferredValues(value, available, Mathf.Infinity).y;
            var layout = label.root.GetComponent<LayoutElement>();
            layout.minHeight = layout.preferredHeight = Mathf.Ceil(preferred) + 4f;
        }

        internal static void Render(MigrationSession s)
        {
            var window = s.Window;
            foreach (string id in explanation) window.Get(id).SetVisible(!s.Started);
            window.Get("start").SetVisible(!s.Started);
            window.Get("cancel").SetVisible(!s.Finished);
            window.Get("close").SetVisible(s.Finished);
            window.Get("progress").SetVisible(s.Started && !s.Finished);
            if (s.Started)
            {
                window.Get("progress").SetProgress((float)s.Done / Math.Max(1, s.Items.Count));
                SetLabel(window.Get("status"), MigrationText.Status(s.Done, s.Items.Count, s.Updated, s.Failed), 760f);
                if (s.Finished) SetLabel(window.Get("summary"), MigrationText.Completed(), 760f);
            }
        }

        internal static void Release(MigrationSession session)
        {
            if (session.Blocker != null)
            {
                session.Blocker.SetActive(false);
                UnityEngine.Object.Destroy(session.Blocker);
                session.Blocker = null;
            }
            var previous = session.Selection;
            session.Selection = null;
            if (EventSystem.current != null && previous != null && previous.activeInHierarchy)
                EventSystem.current.SetSelectedGameObject(previous);
        }

    }
}
