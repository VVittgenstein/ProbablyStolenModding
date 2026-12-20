using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace F5SnapshotSave
{
    internal static class LegacyMigrationUi
    {
        internal const string WindowId = "f5snapshotsave_legacy_migration";
        private const string ParentId = "mod_config:" + F5SnapshotSaveMod.ModId;
        private static bool pending;
        private static int pendingScene;

        internal static void AppendRow(CustomUIBuilder b, ModConfig config)
        {
            const string key = SaveSettings.MigrationActionId;
            string link = "modcfg:" + config.ModId + ":" + key;
            TMPIconHover.CustomLinks[link] = MigrationText.Tooltip;
            string label = MigrationText.Label() + " <link=\"" + link + "\"><sprite name=\"info\" tint=1></link>";
            b.BeginRow(4f, TextAnchor.MiddleLeft);
            try
            {
                b.AddLabel(label, "label_" + key);
                b.AddFlexibleSpace();
                b.AddButton(MigrationText.OpenButton(), Open, key);
                var action = b.Last.SetFixedWidth(245f);
                SaveSettingsControls.RememberAction(action);
                RefreshOwner(action);
            }
            finally { b.End(); }
        }

        internal static void RefreshOwner(CustomUIElement action)
        {
            if (action == null || !action.IsAlive) return;
            bool own = QuickHistory.Handles();
            action.SetText(own ? MigrationText.OpenButton() : MigrationText.ForceButton());
            action.SetInteractable(own);
        }

        private static void Open()
        {
            var manager = CustomUIManager.Instance;
            if (manager == null || !QuickHistory.Handles()) return;
            var parent = manager.GetWindow(ParentId);
            if (!ParentOpen(parent)) return;
            var existing = manager.GetWindow(WindowId);
            if (existing != null && existing.IsAlive) { existing.BringToFront(); return; }
            LegacyMigration.Open(parent);
        }

        internal static bool ParentOpen(CustomUIWindow parent)
        {
            var manager = CustomUIManager.Instance;
            return manager != null && parent != null && parent.IsAlive && parent.IsVisible &&
                parent.root.activeInHierarchy && parent.id == ParentId &&
                parent.layerId == (StoreUIManager.Instance != null ? "meta" : "menu") &&
                ReferenceEquals(manager.GetWindow(ParentId), parent);
        }

        internal static bool Alive(MigrationSession s)
        {
            return ParentOpen(s.Parent) && s.Parent.layerId == s.Layer && s.Window != null &&
                s.Window.IsAlive && s.Window.IsVisible && s.Window.root.activeInHierarchy && s.Window.layerId == s.Layer &&
                ReferenceEquals(CustomUIManager.Instance.GetWindow(WindowId), s.Window) &&
                s.Blocker != null && s.Blocker.activeInHierarchy && s.Blocker.transform.parent == s.Window.Rect.parent &&
                s.Parent.Rect.parent == s.Window.Rect.parent;
        }

        internal static CustomUIWindow Show(MigrationSession session)
        {
            if (!ParentOpen(session.Parent)) throw new InvalidOperationException();
            var manager = CustomUIManager.Instance;
            var layer = session.Parent.Rect.parent as RectTransform;
            if (layer == null) throw new InvalidOperationException();
            var area = layer.rect;
            float width = Mathf.Min(880f, area.width - 32f);
            float height = Mathf.Min(540f, area.height - 32f);
            float button = Mathf.Min(210f, (width - 92f) / 2f);
            if (button <= 0 || height <= 0) throw new InvalidOperationException();

            var events = EventSystem.current;
            if (events != null)
            {
                session.Selection = events.currentSelectedGameObject;
                events.SetSelectedGameObject(null);
            }
            session.Blocker = new GameObject("F5SnapshotSave migration", typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)session.Blocker.transform;
            rect.SetParent(layer, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var shade = session.Blocker.GetComponent<Image>();
            shade.color = new Color(0f, 0f, 0f, .55f);
            shade.raycastTarget = true;

            var b = manager.CreateWindow(WindowId, MigrationText.Title(), session.Layer);
            session.Window = b.Handle;
            b.SetSize(width, height).Center().SetCloseOnEscape(true).OnClose(() => LegacyMigration.Closed(session));
            Label(b, "status", "", width);
            b.BeginScrollFlexible(120f);
            var layout = b.CurrentContainer.GetComponent<VerticalLayoutGroup>();
            if (layout != null) layout.spacing = 8f;
            Label(b, "purpose", MigrationText.Purpose(), width);
            Label(b, "reason", MigrationText.Reason(), width);
            Label(b, "experimental", MigrationText.Experimental(), width);
            Label(b, "limits", MigrationText.Limits(), width);
            Label(b, "summary", "", width);
            Label(b, "notice", "", width);
            b.End();
            AddProgress(b);
            b.BeginRow(12f, TextAnchor.MiddleCenter);
            b.AddFlexibleSpace();
            Button(b, "start", MigrationText.StartButton(), () => LegacyMigration.Start(session), button);
            Button(b, "cancel", Text.CancelButton(), () => LegacyMigration.Cancel(session), button);
            Button(b, "close", MigrationText.CloseButton(), () =>
            {
                if (ReferenceEquals(LegacyMigration.Current, session) && session.Finished) LegacyMigration.Shutdown();
            }, button);
            b.AddFlexibleSpace();
            b.End();

            var window = b.Show();
            rect.SetAsLastSibling();
            window.BringToFront();
            if (!Alive(session)) throw new InvalidOperationException();
            return window;
        }

        private static void AddProgress(CustomUIBuilder b)
        {
            var track = new GameObject("progressbar_progress");
            var rect = track.AddComponent<RectTransform>();
            rect.SetParent(b.CurrentContainer, false);
            var background = track.AddComponent<Image>();
            background.color = new Color(.11f, .16f, .18f, 1f);
            background.raycastTarget = false;
            var layout = track.AddComponent<LayoutElement>();
            layout.minHeight = layout.preferredHeight = 16f;
            layout.flexibleWidth = 1f;
            layout.flexibleHeight = 0f;
            var bar = track.AddComponent<CustomUIProgressBar>();

            var fill = new GameObject("fill");
            var fillRect = fill.AddComponent<RectTransform>();
            fillRect.SetParent(rect, false);
            fillRect.pivot = new Vector2(0f, .5f);
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = fillRect.offsetMax = Vector2.zero;
            var fillImage = fill.AddComponent<Image>();
            fillImage.color = new Color(.35f, .82f, .69f, 1f);
            fillImage.raycastTarget = false;
            bar.fillImage = fillImage;
            var el = CustomUIElement.Bind(track, "progress");
            el.progressBar = bar;
            b.Handle.RegisterElement(el);
            el.SetProgress(0f);
        }

        private static void UpdateProgress(CustomUIElement element, MigrationPhase phase, MigrationStats stats)
        {
            bool running = phase >= MigrationPhase.Enumerating && phase <= MigrationPhase.Writing;
            element.SetVisible(running);
            if (!running) return;
            float progress = phase == MigrationPhase.Validating || phase == MigrationPhase.Writing
                ? 1f : stats.Total == 0 ? 0f : Mathf.Clamp01((float)stats.Checked / stats.Total);
            element.SetProgress(progress);
        }

        private static void Button(CustomUIBuilder b, string id, string title, Action click, float width)
        {
            b.AddButton(title, click, id);
            var element = b.Last.SetFixedWidth(width);
            element.button.navigation = new Navigation { mode = Navigation.Mode.None };
            if (element.text != null)
            {
                element.text.enableAutoSizing = true;
                element.text.fontSizeMin = 13f;
                element.text.fontSizeMax = 21f;
            }
        }

        private static void Label(CustomUIBuilder b, string id, string text, float width)
        {
            b.AddLabel(text, id);
            var label = b.Last;
            label.text.enableAutoSizing = false;
            label.text.fontSize = 21f;
            label.text.alignment = TextAlignmentOptions.TopLeft;
            label.text.enableWordWrapping = true;
            label.text.overflowMode = TextOverflowModes.Overflow;
            Fit(label, width);
        }

        private static void Fit(CustomUIElement label, float width)
        {
            var layout = label.root.GetComponent<LayoutElement>() ?? label.root.AddComponent<LayoutElement>();
            float available = Mathf.Max(1f, width - 110f);
            float actual = label.text.rectTransform.rect.width;
            if (actual > 0.5f * available) available = Mathf.Min(available, actual);
            float height = Mathf.Ceil(label.text.GetPreferredValues(label.text.text, available, Mathf.Infinity).y) + 4f;
            layout.minHeight = layout.preferredHeight = Mathf.Max(28f, height);
            layout.flexibleHeight = 0;
            layout.flexibleWidth = 1;
        }

        private static void SetLabel(CustomUIWindow window, string id, string text)
        {
            var label = window.Get(id);
            label.SetVisible(!string.IsNullOrEmpty(text));
            if (string.IsNullOrEmpty(text)) return;
            label.SetText(text);
            Fit(label, window.Rect.rect.width);
        }

        internal static void Render(MigrationSession session)
        {
            var window = session.Window;
            if (window == null || !window.IsAlive) return;
            var stats = session.Stats;
            bool ready = session.Phase == MigrationPhase.Ready;
            bool finished = session.Finished;
            string status = null;
            switch (session.Phase)
            {
                case MigrationPhase.Enumerating: status = MigrationText.Enumerating(session.Enumerated, session.Source?.Ids.Count ?? 0); break;
                case MigrationPhase.Scanning: status = MigrationText.Scanning(stats.Checked, stats.Total, session.CurrentSlot); break;
                case MigrationPhase.Validating: status = MigrationText.Validating(); break;
                case MigrationPhase.Writing: status = MigrationText.Writing(session.WritesDone, session.WritesTotal); break;
                case MigrationPhase.Completed: status = MigrationText.Completed(); break;
                case MigrationPhase.Cancelled: status = MigrationText.Cancelled(); break;
                case MigrationPhase.Interrupted: status = MigrationText.Interrupted(); break;
            }
            SetLabel(window, "status", status);
            window.Get("purpose").SetVisible(!finished);
            window.Get("reason").SetVisible(!finished);
            window.Get("experimental").SetVisible(!finished);
            window.Get("limits").SetVisible(!finished);
            SetLabel(window, "summary", finished ? MigrationText.Summary(stats.Checked, stats.Total, stats.Marked, stats.Details) +
                "\n" + MigrationText.Skipped(stats.Skipped, stats.Conflict, stats.Failed, stats.AlreadyComplete) : null);
            SetLabel(window, "notice", session.Notice);
            UpdateProgress(window.Get("progress"), session.Phase, stats);
            window.Get("start").SetVisible(ready).SetInteractable(ready);
            window.Get("cancel").SetVisible(!finished);
            window.Get("close").SetVisible(finished);
        }

        internal static void Release(MigrationSession s)
        {
            var blocker = s.Blocker;
            s.Blocker = null;
            if (blocker != null)
            {
                blocker.SetActive(false);
                UnityEngine.Object.Destroy(blocker);
            }
            var window = s.Window;
            s.Window = null;
            try { if (window != null && window.IsAlive) window.Close(); }
            finally
            {
                var selection = s.Selection;
                s.Selection = null;
                s.Parent = null;
                if (selection != null && selection.activeInHierarchy && EventSystem.current != null)
                    EventSystem.current.SetSelectedGameObject(selection);
            }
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
            if (pending && scene == pendingScene) pending = false;
        }

        internal static void RefreshPending()
        {
            SaveSettingsControls.RefreshAction();
            if (!pending) return;
            if (pendingScene != SceneManager.GetActiveScene().handle || !QuickHistory.Handles()) pending = false;
            else if (!Editing() && !RefreshLoadGame() && LegacyMigration.Current != null && LegacyMigration.Current.Finished)
            {
                var s = LegacyMigration.Current;
                s.Notice = string.IsNullOrEmpty(s.Notice) ? MigrationText.Reopen() : s.Notice + "\n" + MigrationText.Reopen();
                Render(s);
            }
        }

        private static bool DisplayHistory(int slot, List<SaveHistoryEntry> old, out List<SaveHistoryEntry> history)
        {
            history = null;
            var s = LegacyMigration.Current;
            if (s == null || s.Phase != MigrationPhase.Completed || s.Plan == null || old == null ||
                !s.Plan.After.Slots.TryGetValue(slot, out var image))
                return LegacyIndex.TryFilteredHistory(slot, out history);

            var files = new HashSet<string>(StringComparer.Ordinal);
            foreach (var h in old)
                if (h == null || !files.Add(h.file)) return LegacyIndex.TryFilteredHistory(slot, out history);
            var updated = image.History.FindAll(h => files.Contains(h.file));
            if (updated.Count != old.Count) return LegacyIndex.TryFilteredHistory(slot, out history);
            history = SlotImage.CopyHistory(updated);
            history.Sort((a, b) => b.saveDateTime.CompareTo(a.saveDateTime));
            return true;
        }

        internal static void InvalidateOnly()
        {
            pending = false;
            try { SaveUIManager.InvalidateCache(); }
            catch (Exception) { Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "save cache invalidation failed"); }
        }

        internal static bool RefreshLoadGame()
        {
            if (LegacyIndex.WithoutHealing(RefreshList)) return true;
            InvalidateOnly();
            Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "reopen Load Game to refresh save details");
            return false;
        }

        private static void RefreshList()
        {
            SaveUIManager.InvalidateCache();
            pending = false;
            var type = typeof(LoadGameUI);
            var window = ModReflect.GetStatic<CustomUIWindow>(type, "window");
            if (window == null || !window.IsAlive) return;
            if (Editing())
            {
                pendingScene = SceneManager.GetActiveScene().handle;
                pending = true;
                return;
            }

            var entries = ModReflect.GetStatic<List<int>>(type, "entries");
            int index = ModReflect.GetStatic<int>(type, "expandedIndex");
            var previous = ModReflect.GetStatic<List<SaveHistoryEntry>>(type, "expandedHistory");
            int slot = index >= 0 && index < entries.Count ? entries[index] : -1;
            bool active = slot >= 0 && SaveUIManager.GetOrderedSlotIds().Contains(slot);
            if (LegacyIndex.HealingBlocked) return;
            if (active)
            {
                if (!DisplayHistory(slot, previous, out var history)) throw new InvalidOperationException();
                ModReflect.CallStatic(type, "SetExpandedState", index, history);
            }
            else ModReflect.CallStatic(type, "SetExpandedState", new object[] { -1, null });
            if (!LegacyIndex.HealingBlocked) ModReflect.CallStatic(type, "RebuildList");
        }
    }
}
