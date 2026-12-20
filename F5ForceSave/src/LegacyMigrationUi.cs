using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace F5ForceSave
{
    internal static class LegacyMigrationUi
    {
        private const string WindowId = "f5forcesave_legacy_migration";
        private static readonly string[] explanation = { "purpose", "reason", "experimental", "limits" };
        private static bool refreshPending;
        private static int refreshScene;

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
                SaveSettingsControls.RememberAction(b.Last);
                RefreshOwner(b.Last);
            }
            finally { b.End(); }
        }

        internal static void RefreshOwner(CustomUIElement action)
        {
            if (action == null || !action.IsAlive) return;
            bool plus = QuickHistory.HandledByPlus();
            action.SetText(plus ? MigrationText.PlusButton() : MigrationText.OpenButton());
            action.SetInteractable(!plus && QuickHistory.Handles());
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
                AddLabel(b, "notice", "", width);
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

        internal static void Render(MigrationSession session)
        {
            var window = session.Window;
            var n = session.Stats;
            bool ready = session.Phase == MigrationPhase.Ready;
            bool done = session.Finished;
            foreach (string id in explanation) window.Get(id).SetVisible(ready);
            window.Get("start").SetVisible(ready).SetInteractable(ready);
            window.Get("cancel").SetVisible(!done);
            window.Get("close").SetVisible(done);

            string status = null;
            switch (session.Phase)
            {
                case MigrationPhase.Enumerating:
                    status = MigrationText.Enumerating(session.SlotCursor, session.Source?.Ids.Count ?? 0);
                    break;
                case MigrationPhase.Scanning:
                    status = MigrationText.Scanning(n.Checked, n.Total, session.CurrentSlot);
                    break;
                case MigrationPhase.Validating: status = MigrationText.Validating(); break;
                case MigrationPhase.Writing:
                    status = MigrationText.Writing(session.WriteCursor, session.WriteTotal);
                    break;
                case MigrationPhase.Completed:
                    status = MigrationText.Completed() + (session.NoCandidates ? "\n" + MigrationText.NoCandidates() : "");
                    break;
                case MigrationPhase.Cancelled: status = MigrationText.Cancelled(); break;
                case MigrationPhase.Interrupted: status = MigrationText.Interrupted(); break;
            }
            float width = window.Rect.sizeDelta.x;
            SetLabel(window.Get("status"), status, width);
            string summary = done ? MigrationText.Summary(n.Checked, n.Total, n.Marked, n.Details) + "\n" +
                MigrationText.Skipped(n.Skipped, n.Conflict, n.Failed, n.AlreadyComplete) : null;
            SetLabel(window.Get("summary"), summary, width);
            SetLabel(window.Get("notice"), session.Notice, width);
            RenderProgress(window.Get("progress"), session);
        }

        private static void RenderProgress(CustomUIElement element, MigrationSession session)
        {
            bool running = session.Phase >= MigrationPhase.Enumerating && !session.Finished;
            element.SetVisible(running);
            if (!running) return;
            float progress = 0f;
            if (session.Phase == MigrationPhase.Validating || session.Phase == MigrationPhase.Writing) progress = 1f;
            else if (session.Phase == MigrationPhase.Scanning && session.Stats.Total > 0)
                progress = Mathf.Clamp01((float)session.Stats.Checked / session.Stats.Total);
            element.SetProgress(progress);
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

        internal static bool Editing()
        {
            var type = typeof(LoadGameUI);
            if (ModReflect.GetStatic(type, "renamingPlate") != null ||
                ModReflect.GetStatic(type, "dialogConfirmAction") != null) return true;
            var frame = ModReflect.GetStatic<LoadGameFrame>(type, "frame");
            return frame != null && frame.dialogRoot != null && frame.dialogRoot.activeInHierarchy;
        }

        internal static void SceneLeft(int scene)
        {
            if (refreshPending && scene == refreshScene) refreshPending = false;
        }

        internal static void PollRefresh()
        {
            if (!refreshPending) return;
            if (refreshScene != SceneManager.GetActiveScene().handle) { refreshPending = false; return; }
            if (!Editing() && !RefreshLoadGame())
            {
                var s = LegacyMigration.Current;
                if (s == null || !s.Finished) return;
                s.Notice = string.IsNullOrEmpty(s.Notice) ? MigrationText.Reopen() : s.Notice + "\n" + MigrationText.Reopen();
                Render(s);
            }
        }

        internal static void InvalidateOnly()
        {
            refreshPending = false;
            try { SaveUIManager.InvalidateCache(); }
            catch (Exception e) { Debug.LogWarning(F5ForceSaveMod.LogPrefix + "cache invalidation: " + e.GetType().Name); }
        }

        internal static bool RefreshLoadGame()
        {
            bool refreshed = false;
            if (LegacyIndex.WithoutHealing(() => refreshed = RefreshNow()) && refreshed) return true;
            InvalidateOnly();
            return false;
        }

        private static bool RefreshNow()
        {
            refreshPending = false;
            try
            {
                SaveUIManager.InvalidateCache();
                var type = typeof(LoadGameUI);
                var window = ModReflect.GetStatic<CustomUIWindow>(type, "window");
                if (window == null || !window.IsAlive) return true;
                if (Editing())
                {
                    refreshScene = SceneManager.GetActiveScene().handle;
                    refreshPending = true;
                    return true;
                }
                var entries = ModReflect.GetStatic<List<int>>(type, "entries");
                int index = ModReflect.GetStatic<int>(type, "expandedIndex");
                var previous = ModReflect.GetStatic<List<SaveHistoryEntry>>(type, "expandedHistory");
                int slot = index >= 0 && index < entries.Count ? entries[index] : -1;
                var frame = ModReflect.GetStatic<LoadGameFrame>(type, "frame");
                if (frame == null) throw new InvalidOperationException("missing load frame");
                var content = frame.scroll != null ? frame.scroll.content : null;
                var position = content == null ? Vector2.zero : content.anchoredPosition;
                bool hasSlot = slot >= 0 && SaveUIManager.GetOrderedSlotIds().Contains(slot);
                if (LegacyIndex.IndirectFailure) return false;
                if (hasSlot)
                {
                    var history = Expanded(slot, previous);
                    if (history == null) throw new InvalidOperationException("could not verify expanded history");
                    ModReflect.CallStatic(type, "SetExpandedState", index, history);
                }
                else ModReflect.CallStatic(type, "SetExpandedState", new object[] { -1, null });
                if (LegacyIndex.IndirectFailure) return false;
                ModReflect.CallStatic(type, "RebuildList");
                if (content != null) content.anchoredPosition = position;
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning(F5ForceSaveMod.LogPrefix + "load list refresh: " + e.GetType().Name);
                return false;
            }
        }

        private static List<SaveHistoryEntry> Expanded(int slot, List<SaveHistoryEntry> previous)
        {
            // Reuse the membership of the already filtered view only after a fully verified batch.
            var s = LegacyMigration.Current;
            if (s != null && s.Phase == MigrationPhase.Completed && previous != null && s.Plan != null &&
                s.Plan.Before.Slots.TryGetValue(slot, out var before) && s.Plan.After.Slots.TryGetValue(slot, out var after))
            {
                var indices = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int i = 0; i < before.History.Count; i++) indices.Add(before.History[i].file, i);
                var updated = new List<SaveHistoryEntry>();
                foreach (var h in previous)
                {
                    if (h == null || !indices.TryGetValue(h.file, out int row) ||
                        !LegacyIndex.SameRow(h, before.History[row])) break;
                    updated.Add(after.History[row]);
                    indices.Remove(h.file);
                }
                if (updated.Count == previous.Count)
                {
                    updated.Sort((a, b) => b.saveDateTime.CompareTo(a.saveDateTime));
                    return SlotImage.CopyHistory(updated);
                }
            }
            return LegacyIndex.TryFilteredHistory(slot, out var visible) ? visible : null;
        }
    }
}
