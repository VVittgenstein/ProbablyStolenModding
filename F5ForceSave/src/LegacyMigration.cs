using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace F5ForceSave
{
    internal enum MigrationPhase { Idle, Ready, Enumerating, Scanning, Validating, Writing, Completed, Cancelled, Interrupted }

    internal sealed class MigrationStats
    {
        internal int Total, Checked, Marked, Details, Skipped, Conflict, Failed, AlreadyComplete;
    }

    internal sealed class MigrationSession
    {
        internal CustomUIWindow Parent, Window;
        internal GameObject Blocker, Selection;
        internal NewGameData Data;
        internal string Layer, Notice;
        internal int SceneHandle, LastFrame, SlotCursor, ScanCursor, WriteCursor, WriteTotal, CurrentSlot;
        internal MigrationPhase Phase;
        internal readonly MigrationStats Stats = new MigrationStats();
        internal bool CancelRequested, Invalidated, Closing, Refreshed, NoCandidates, IndexFailed;
        internal IndexSnapshot Source;
        internal List<IndexedSave> Candidates;
        internal Dictionary<long, SaveDetails.Record> Details;
        internal MigrationPlan Plan;
        internal bool Finished { get { return Phase >= MigrationPhase.Completed; } }

        internal void ClearWork()
        {
            Source = null;
            Candidates = null;
            Details = null;
            Plan = null;
            Data = null;
        }
    }

    // Plan all collisions before changing any timestamps. A marked timestamp is shared across slots.
    internal sealed class MigrationPlan
    {
        internal readonly List<IndexChange> Changes = new List<IndexChange>();
        internal readonly Dictionary<long, SaveDetails.Record> Updates = new Dictionary<long, SaveDetails.Record>();
        internal IndexSnapshot Before, After;
        internal string RawDetails, RawLegacy, RawExcluded, BeforeMarks, AfterMarks;
        internal Func<bool> MayWrite;
        internal bool NeedsDetails, DetailsAttempted, ExclusionAttempted;
        internal bool DetailsMissingConfirmed;

        internal bool Attempted
        {
            get
            {
                if (DetailsAttempted || ExclusionAttempted) return true;
                foreach (var change in Changes) if (change.Attempted) return true;
                return false;
            }
        }

        internal static MigrationPlan Build(IndexSnapshot source, Dictionary<long, SaveDetails.Record> details,
            List<IndexedSave> checkedItems, MigrationStats stats)
        {
            var plan = new MigrationPlan { Before = new IndexSnapshot(source.Active), After = new IndexSnapshot(source.Active),
                RawDetails = source.RawDetails, RawLegacy = source.RawLegacy, RawExcluded = source.RawExcluded,
                DetailsMissingConfirmed = source.DetailsMissingConfirmed };
            var groups = new Dictionary<long, List<IndexedSave>>();
            foreach (var item in checkedItems)
            {
                if (item.Status != ProbeStatus.Matched || !SaveDetails.Valid(item.Detail)) continue;
                if (!groups.TryGetValue(item.TargetTicks, out var group))
                    groups.Add(item.TargetTicks, group = new List<IndexedSave>());
                group.Add(item);
            }

            var accepted = new HashSet<IndexedSave>();
            foreach (var pair in groups)
                plan.Resolve(pair.Key, pair.Value, source, details, accepted, stats);

            var bySlot = new Dictionary<int, List<int>>();
            foreach (var item in accepted)
            {
                if (item.TargetTicks == item.OriginalTicks) continue;
                if (!bySlot.TryGetValue(item.Slot, out var rows)) bySlot.Add(item.Slot, rows = new List<int>());
                rows.Add(item.SourceRow);
            }
            foreach (int slot in source.Ids)
            {
                var before = source.Slots[slot].Copy();
                plan.Before.Add(before);
                var after = before.Copy();
                if (bySlot.TryGetValue(slot, out var rows))
                {
                    rows.Sort();
                    var prior = before;
                    if (rows[0] == -1)
                    {
                        after.Preview.lastSaveDateTime = QuickMark.Apply(after.Preview.lastSaveDateTime);
                        var preview = new IndexChange { Slot = slot, IsPreview = true, Active = plan.Before.Active,
                            Before = before, After = after.Copy() };
                        preview.Rows.Add(-1);
                        plan.Changes.Add(preview);
                        prior = preview.After;
                        rows.RemoveAt(0);
                    }
                    if (rows.Count != 0)
                    {
                        var history = new IndexChange { Slot = slot, Active = plan.Before.Active, Before = prior, After = after };
                        foreach (int row in rows)
                        {
                            var h = after.History[row];
                            h.saveDateTime = QuickMark.Apply(h.saveDateTime);
                            history.Rows.Add(row);
                        }
                        plan.Changes.Add(history);
                    }
                }
                plan.After.Add(after);
            }
            plan.NeedsDetails = plan.Updates.Count != 0;
            LegacyExclusions.Plan(source, plan.After, out plan.BeforeMarks, out plan.AfterMarks);
            foreach (var change in plan.Changes) change.MayWrite = plan.CanCommit;
            return plan;
        }

        internal bool CheckDetails(IndexSnapshot current)
        {
            if (!LegacyIndex.TryString(SaveDetails.IndexKey, out var raw, out var confirmed) || raw != RawDetails) return false;
            if (raw != null) return true;
            DetailsMissingConfirmed &= confirmed;
            return !SaveDetails.SeenDetailsKey && (!NeedsDetails ||
                SaveDetails.CanInitialize(current, Updates, DetailsMissingConfirmed));
        }

        // Include the intermediate image when a preview has committed and the history is still pending.
        internal bool CanCommit()
        {
            if (!LegacyIndex.TrySnapshot(out var current) || !LegacyIndex.SameIds(Before.Active, current.Active)) return false;
            if (Changes.TrueForAll(change => change.Confirmed))
            {
                if (!After.SameAs(current)) return false;
            }
            else
            {
                var expected = new Dictionary<int, SlotImage>(Before.Slots);
                foreach (var change in Changes)
                    if (change.Confirmed) expected[change.Slot] = change.After;
                foreach (int id in current.Ids)
                    if (!LegacyIndex.SameSlot(expected[id], current.Slots[id])) return false;
            }
            return LegacyIndex.TryString(QuickHistory.LegacyKey, out string legacy) && legacy == RawLegacy &&
                LegacyExclusions.Matches(RawExcluded) && CheckDetails(current) && (MayWrite == null || MayWrite());
        }

        internal bool CommitExclusions(bool afterMarks)
        {
            string update = afterMarks ? AfterMarks : BeforeMarks;
            if (update == null) return true;
            foreach (var change in Changes)
                if (change.Confirmed != afterMarks) return false;
            if (!CanCommit()) return false;
            ExclusionAttempted = true;
            if (!LegacyExclusions.Store(update)) return false;
            RawExcluded = update;
            return true;
        }

        internal static bool SameMetadata(IndexedSave a, IndexedSave b)
        {
            return a.DayCount == b.DayCount && a.Credit == b.Credit && a.Version == b.Version;
        }

        private void Resolve(long key, List<IndexedSave> candidates, IndexSnapshot source,
            Dictionary<long, SaveDetails.Record> details, HashSet<IndexedSave> accepted, MigrationStats stats)
        {
            details.TryGetValue(key, out var existing);
            bool occupied = source.Owners.TryGetValue(key, out var owners);
            IndexedSave first = occupied ? owners[0] : candidates[0];
            SaveDetails.Record expected = existing;
            if (occupied)
            {
                // Every marked copy has veto power. An unreadable copy cannot supply shared details.
                if (existing == null)
                {
                    var verified = new HashSet<IndexedSave>(candidates);
                    foreach (var owner in owners)
                    {
                        if (!verified.Contains(owner) || !SameMetadata(first, owner) ||
                            !SaveDetails.Same(first.Detail, owner.Detail))
                        { stats.Conflict += candidates.Count; return; }
                    }
                    expected = first.Detail;
                }
                else
                    foreach (var owner in owners)
                        if (!SameMetadata(first, owner)) { stats.Conflict += candidates.Count; return; }
            }
            else
            {
                // Do not pick a winner by scan order, including when an orphaned detail already occupies the key.
                expected = existing ?? first.Detail;
                foreach (var item in candidates)
                    if (item.OriginalTicks != first.OriginalTicks || !SameMetadata(first, item) ||
                        !SaveDetails.Same(expected, item.Detail))
                    { stats.Conflict += candidates.Count; return; }
            }

            bool any = false;
            foreach (var item in candidates)
            {
                if ((item.IsPreview && !QuickMark.Has(item.Time) && source.PreviewCollides(item.Slot)) ||
                    !SameMetadata(first, item) || !SaveDetails.Same(expected, item.Detail) ||
                    (details.TryGetValue(item.OriginalTicks, out var old) && !SaveDetails.Same(old, item.Detail)))
                { stats.Conflict++; continue; }
                accepted.Add(item);
                any = true;
            }
            if (any && existing == null) Updates.Add(key, expected);
        }
    }

    internal static class LegacyMigration
    {
        [ThreadStatic] internal static int SaveDepth;
        internal static MigrationSession Current { get; private set; }
        private static int closedFrame = -1;
        private static MainMenuUIController startingMenu;

        private static bool Available()
        {
            if (!F5ForceSaveMod.ListenerActive || !QuickHistory.Handles() || LegacyProbe.Current != null ||
                LegacyIndex.Current != null || NewGameData.Instance == null || QuickSave.InProgress ||
                SaveDepth != 0 || QuickLoad.Pending || QuickLoad.Crossing || LoadGamePatch.Loading ||
                ExitSave.EnteringCurrent() || ExitSave.Leaving || LegacyMigrationUi.Editing()) return false;
            if (StoreUIManager.Instance == null)
                return MainMenuUIController.Instance != null && !ReferenceEquals(MainMenuUIController.Instance, startingMenu);
            var entry = EmporiumEntry.Instance;
            return SceneManager.GetActiveScene().name == "InventoryScene" && entry != null && PlayerStore.HasInstance &&
                ExitSave.Ready(entry, PlayerStore.Instance.saveSlotId) && !ShutterRestore.Busy() &&
                !SaveExtras.PendingOpenShutter && !SaveExtras.PendingShowFrontArea && SaveExtras.PendingQueue == null;
        }

        private static bool WindowValid(MigrationSession s)
        {
            return s != null && ReferenceEquals(Current, s) && !s.Closing &&
                s.SceneHandle == SceneManager.GetActiveScene().handle && s.Parent != null && s.Parent.IsVisible &&
                s.Window != null && s.Window.IsVisible && s.Window.root.activeInHierarchy && s.Parent.root.activeInHierarchy &&
                s.Window.layerId == s.Layer && s.Parent.layerId == s.Layer &&
                s.Layer == (StoreUIManager.Instance == null ? "menu" : "meta") && CustomUIManager.Instance != null &&
                ReferenceEquals(s.Parent, CustomUIManager.Instance.GetWindow(s.Parent.id)) &&
                ReferenceEquals(s.Window, CustomUIManager.Instance.GetWindow(s.Window.id));
        }

        private static bool Ready(MigrationSession s)
        {
            return WindowValid(s) && !s.Invalidated && ReferenceEquals(s.Data, NewGameData.Instance) && Available();
        }

        internal static bool CanStart(out string reason)
        {
            reason = null;
            try
            {
                var session = Current;
                if (session == null)
                {
                    var manager = CustomUIManager.Instance;
                    var parent = manager == null ? null : manager.GetWindow("mod_config:" + F5ForceSaveMod.ModId);
                    if (parent == null || !parent.IsVisible || parent.layerId != (StoreUIManager.Instance == null ? "menu" : "meta")
                        || !Available()) reason = MigrationText.Busy();
                }
                else if (session.Phase != MigrationPhase.Ready || !Ready(session)) reason = MigrationText.Busy();
                if (reason == null && (!LegacyIndex.GuardsReady() || !LegacyProbe.GuardsReady()))
                    reason = MigrationText.Unavailable();
            }
            catch (Exception) { reason = MigrationText.Unavailable(); }
            return reason == null;
        }

        internal static void Open(CustomUIWindow parent)
        {
            if (parent == null || !parent.IsVisible || parent.id != "mod_config:" + F5ForceSaveMod.ModId) return;
            try
            {
                if (WindowValid(Current))
                {
                    Current.Window.BringToFront();
                    return;
                }
                Shutdown();
                if (!QuickHistory.Handles() || !F5ForceSaveMod.ListenerActive || CustomUIManager.Instance == null ||
                    !ReferenceEquals(parent, CustomUIManager.Instance.GetWindow(parent.id))) return;
                bool available = CanStart(out var reason);
                var s = new MigrationSession { Parent = parent, Layer = parent.layerId, Data = NewGameData.Instance,
                    SceneHandle = SceneManager.GetActiveScene().handle, Phase = MigrationPhase.Ready, LastFrame = Time.frameCount };
                Current = s;
                s.Window = LegacyMigrationUi.Show(s);
                if (!available) Finish(s, MigrationPhase.Interrupted, reason);
                else LegacyMigrationUi.Render(s);
            }
            catch (Exception e)
            {
                Warn("open", e);
                Shutdown();
            }
        }

        internal static void Start(MigrationSession session)
        {
            if (session == null || !ReferenceEquals(Current, session) || session.Phase != MigrationPhase.Ready) return;
            try
            {
                if (!CanStart(out string reason)) { Finish(session, MigrationPhase.Interrupted, reason); return; }
                session.Phase = MigrationPhase.Enumerating;
                session.LastFrame = Time.frameCount;
                session.Candidates = new List<IndexedSave>();
                LegacyMigrationUi.Render(session);
            }
            catch (Exception e) { Warn("start", e); Shutdown(); }
        }

        internal static void Cancel(MigrationSession session)
        {
            if (session == null || !ReferenceEquals(Current, session)) return;
            if (session.Phase == MigrationPhase.Ready || session.Finished) Shutdown();
            else session.CancelRequested = true;
        }

        internal static void InvalidateRun()
        {
            var s = Current;
            if (s != null && !s.Finished) s.Invalidated = true;
        }

        internal static void StartingGame()
        {
            startingMenu = MainMenuUIController.Instance;
            InvalidateRun();
        }

        internal static void SceneLeft(int handle)
        {
            if (Current != null && Current.SceneHandle == handle) Shutdown();
            if (startingMenu == null || startingMenu.gameObject.scene.handle == handle) startingMenu = null;
            LegacyMigrationUi.SceneLeft(handle);
        }

        internal static bool Tick()
        {
            var s = Current;
            try
            {
                int frame = Time.frameCount;
                LegacyMigrationUi.PollRefresh();
                if (s == null) return frame == closedFrame;
                if (!WindowValid(s) || !F5ForceSaveMod.ListenerActive || !QuickHistory.Handles())
                {
                    Shutdown();
                    return true;
                }
                if (s.LastFrame == frame || s.Finished) return true;
                s.LastFrame = frame;
                if (s.CancelRequested) Finish(s, MigrationPhase.Cancelled);
                else if (!Ready(s)) Finish(s, MigrationPhase.Interrupted, MigrationText.Busy());
                else if (s.Phase != MigrationPhase.Ready)
                {
                    if (!LegacyIndex.GuardsReady() || !LegacyProbe.GuardsReady())
                        Finish(s, MigrationPhase.Interrupted);
                    else
                    {
                        Advance(s);
                        if (ReferenceEquals(s, Current) && !s.Finished) LegacyMigrationUi.Render(s);
                    }
                }
                return true;
            }
            catch (Exception e)
            {
                Warn("tick", e);
                if (s == null) return false;
                s.IndexFailed = true;
                try { Finish(s, MigrationPhase.Interrupted); }
                catch (Exception) { Shutdown(); }
                return true;
            }
        }

        private static void Advance(MigrationSession s)
        {
            switch (s.Phase)
            {
                case MigrationPhase.Enumerating: Enumerate(s); break;
                case MigrationPhase.Scanning: Scan(s); break;
                case MigrationPhase.Validating: Validate(s); break;
                case MigrationPhase.Writing: Write(s); break;
            }
        }

        private static void Enumerate(MigrationSession s)
        {
            if (s.Source == null)
            {
                if (!LegacyIndex.TryActive(out var active) ||
                    !SaveDetails.TryReadForUpdate(out string raw, out s.Details, out bool confirmed))
                { IndexProblem(s); return; }
                s.Source = new IndexSnapshot(active) { RawDetails = raw, DetailsMissingConfirmed = confirmed };
                if (!LegacyExclusions.ReadTables(s.Source)) IndexProblem(s);
                return;
            }

            if (s.SlotCursor < s.Source.Ids.Count)
            {
                int slot = s.Source.Ids[s.SlotCursor++];
                if (!LegacyIndex.TrySlot(slot, out var image))
                {
                    s.Stats.Skipped++;
                    IndexProblem(s);
                    return;
                }
                int first = s.Source.Items.Count;
                s.Source.Add(image);
                var visible = new HashSet<string>(StringComparer.Ordinal);
                if (image.History.Count != 0)
                {
                    if (!LegacyIndex.TryFilteredHistory(slot, out var rows)) { IndexProblem(s); return; }
                    var original = new Dictionary<string, SaveHistoryEntry>(StringComparer.Ordinal);
                    foreach (var row in image.History) original.Add(row.file, row);
                    foreach (var row in rows)
                    {
                        if (!original.TryGetValue(row.file, out var expected) || !LegacyIndex.SameRow(row, expected))
                        { IndexProblem(s); return; }
                        visible.Add(row.file);
                    }
                }
                for (int i = first; i < s.Source.Items.Count; i++)
                {
                    var item = s.Source.Items[i];
                    if (!item.IsPreview && !visible.Contains(item.File)) s.Stats.Skipped++;
                    else if (item.DayCount <= 0) s.Stats.Skipped++;
                    else if (IsCandidate(s, item)) s.Candidates.Add(item);
                    else s.Stats.AlreadyComplete++;
                }
                return;
            }
            if (!LegacyIndex.TryActive(out var ids) || !LegacyIndex.SameIds(ids, s.Source.Active) ||
                !LegacyIndex.ConfirmHistory(s.Source) ||
                (s.Source.RawDetails == null && SaveDetails.SeenDetailsKey))
            { IndexProblem(s); return; }
            SaveDetails.ObserveLive(s.Source.Live);
            if (s.Source.RawDetails != null) SaveDetails.ObserveDetails(s.Source.RawDetails);
            s.Stats.Total = s.Candidates.Count;
            if (s.Stats.Total == 0)
            {
                s.NoCandidates = true;
                // Even skipped rows can share a legacy second with a completed save.
                if (s.Source.RawExcluded == null && string.IsNullOrEmpty(s.Source.RawLegacy)) Finish(s, MigrationPhase.Completed);
                else { s.Phase = MigrationPhase.Validating; s.SlotCursor = 0; }
                return;
            }
            s.CurrentSlot = s.Candidates[0].Slot;
            s.Phase = MigrationPhase.Scanning;
        }

        private static bool IsCandidate(MigrationSession s, IndexedSave item)
        {
            // Every unmarked position is probed again, including pending splits from an interrupted run.
            return !QuickMark.Has(item.Time) || !s.Details.ContainsKey(item.OriginalTicks);
        }

        private static void Scan(MigrationSession s)
        {
            if (s.ScanCursor == s.Stats.Total)
            {
                s.Phase = MigrationPhase.Validating;
                s.SlotCursor = 0;
                return;
            }
            var item = s.Candidates[s.ScanCursor++];
            s.CurrentSlot = item.Slot;
            item.Status = LegacyProbe.Read(item, out item.Detail);
            s.Stats.Checked++;
            if (item.Status == ProbeStatus.Skipped) s.Stats.Skipped++;
            else if (item.Status == ProbeStatus.Failed) s.Stats.Failed++;
            else if (item.Status == ProbeStatus.Unsafe)
            {
                s.Stats.Failed++;
                Finish(s, MigrationPhase.Interrupted);
                return;
            }
            if (!Ready(s)) Finish(s, MigrationPhase.Interrupted);
        }

        private static void Validate(MigrationSession s)
        {
            if (s.Plan == null)
            {
                s.Plan = MigrationPlan.Build(s.Source, s.Details, s.Candidates, s.Stats);
                s.Plan.MayWrite = () => !s.CancelRequested && Ready(s) && LegacyIndex.GuardsReady() && LegacyProbe.GuardsReady();
            }
            if (s.SlotCursor < s.Source.Ids.Count)
            {
                int slot = s.Source.Ids[s.SlotCursor++];
                if (!LegacyIndex.TrySlot(slot, out var image) || !LegacyIndex.SameSlot(s.Plan.Before.Slots[slot], image))
                    IndexProblem(s);
                return;
            }
            if (!LegacyIndex.TryActive(out var active) || !LegacyIndex.SameIds(s.Source.Active, active) ||
                !LegacyIndex.TryString(QuickHistory.LegacyKey, out var legacy) || legacy != s.Plan.RawLegacy ||
                !LegacyExclusions.Matches(s.Plan.RawExcluded) || !s.Plan.CheckDetails(s.Source))
            { IndexProblem(s); return; }
            s.WriteTotal = s.Plan.Changes.Count + (s.Plan.NeedsDetails ? 1 : 0) +
                (s.Plan.BeforeMarks == null ? 0 : 1) + (s.Plan.AfterMarks == null ? 0 : 1);
            if (s.WriteTotal == 0) Finish(s, MigrationPhase.Completed);
            else s.Phase = MigrationPhase.Writing;
        }

        private static void Write(MigrationSession s)
        {
            var plan = s.Plan;
            int position = s.WriteCursor - (plan.BeforeMarks == null ? 0 : 1);
            if (position < 0)
            {
                if (!plan.CommitExclusions(false)) { IndexProblem(s, plan.ExclusionAttempted); return; }
                s.WriteCursor++;
                return;
            }
            if (position < plan.Changes.Count)
            {
                var change = plan.Changes[position];
                if (!LegacyIndex.TryCommitKey(change, out int rows))
                { IndexProblem(s, change.Attempted); return; }
                s.Stats.Marked += rows;
                s.WriteCursor++;
                return;
            }
            if (position == plan.Changes.Count && plan.AfterMarks != null)
            {
                if (!plan.CommitExclusions(true)) { IndexProblem(s, plan.ExclusionAttempted); return; }
                s.WriteCursor++;
                return;
            }
            if (plan.NeedsDetails)
            {
                if (!SaveDetails.UpsertMany(plan.Updates, plan, out int written))
                { IndexProblem(s, plan.DetailsAttempted); return; }
                s.Stats.Details += written;
                if (plan.DetailsAttempted) s.WriteCursor++;
            }
            Finish(s, MigrationPhase.Completed);
        }

        private static void IndexProblem(MigrationSession s, bool attempted = false)
        {
            s.IndexFailed = true;
            if (attempted) s.Stats.Failed++;
            if (s.CancelRequested) Finish(s, MigrationPhase.Cancelled);
            else Finish(s, MigrationPhase.Interrupted, MigrationText.IndexProblem());
        }

        private static void Finish(MigrationSession s, MigrationPhase phase, string notice = null)
        {
            if (!ReferenceEquals(s, Current) || s.Closing) return;
            s.Phase = phase;
            s.Notice = notice;
            if (s.Plan != null && s.Plan.Attempted && phase != MigrationPhase.Completed)
                s.Notice = Join(s.Notice, MigrationText.Partial());
            Refresh(s);
            s.ClearWork();
            Log(s);
            LegacyMigrationUi.Render(s);
        }

        private static void Refresh(MigrationSession s)
        {
            if (s.Refreshed) return;
            if (s.IndexFailed)
            {
                s.Refreshed = true;
                LegacyMigrationUi.InvalidateOnly();
                s.Notice = Join(s.Notice, MigrationText.Reopen());
                return;
            }
            if (s.Plan == null || !s.Plan.Attempted) return;
            s.Refreshed = true;
            if (!LegacyMigrationUi.RefreshLoadGame()) s.Notice = Join(s.Notice, MigrationText.Reopen());
        }

        private static string Join(string left, string right)
        {
            return string.IsNullOrEmpty(left) ? right : left + "\n" + right;
        }

        internal static void Closed(MigrationSession s)
        {
            if (ReferenceEquals(Current, s)) Close(s, false);
        }

        internal static void Shutdown()
        {
            if (Current != null) Close(Current, true);
        }

        private static void Close(MigrationSession s, bool closeWindow)
        {
            if (s.Closing) return;
            s.Closing = true;
            try
            {
                closedFrame = Time.frameCount;
                if (!s.Finished)
                {
                    s.Phase = MigrationPhase.Cancelled;
                    Refresh(s);
                    Log(s);
                }
            }
            catch (Exception e) { Warn("closing", e); }
            finally
            {
                s.ClearWork();
                Current = null;
                try { LegacyMigrationUi.Release(s); }
                catch (Exception e) { Warn("release", e); }
                try
                {
                    if (closeWindow && s.Window != null && s.Window.IsAlive) s.Window.Close();
                }
                catch (Exception e) { Warn("window", e); }
                s.Window = null;
                s.Parent = null;
            }
        }

        private static void Log(MigrationSession s)
        {
            var n = s.Stats;
            Debug.Log(F5ForceSaveMod.LogPrefix + "migration " + s.Phase + ", checked " + n.Checked + "/" + n.Total +
                ", marked " + n.Marked + ", details " + n.Details + ", skipped " + n.Skipped + ", conflicts " + n.Conflict +
                ", failed " + n.Failed + ", complete before scan " + n.AlreadyComplete);
        }

        private static void Warn(string stage, Exception e)
        {
            Debug.LogWarning(F5ForceSaveMod.LogPrefix + "migration " + stage + ": " + e.GetType().Name);
        }

        // The late load callback still has the original compatibility keys. This path never preloads another save.
        internal static DateTime? RepairLoaded(PlayerStore store, int loadedDay)
        {
            MigrationPlan plan = null;
            bool verified = false;
            try
            {
                if (store == null || loadedDay <= 0 || !QuickHistory.Handles() || LegacyProbe.Current != null ||
                    LegacyIndex.Current != null || ModReflect.GetStatic<StoreStation>(typeof(StoreStation), "instance")?.dayCounter != loadedDay)
                    return null;
                var data = NewGameData.Instance;
                if (data == null || data.saveSlot < 0 || data.saveSlot != store.saveSlotId) return null;
                int slot = data.saveSlot;
                string file = data.saveFile;
                bool preview = string.IsNullOrEmpty(file) || string.Equals(file, SaveFiles.Slot(slot), StringComparison.OrdinalIgnoreCase);
                if (!LegacyIndex.TrySnapshot(out var source) || !LegacyExclusions.ReadTables(source)) return null;
                IndexedSave target = null;
                foreach (var item in source.Items)
                {
                    if (item.Slot != slot || item.IsPreview != preview || (!preview && item.File != file)) continue;
                    if (target != null) return null;
                    target = item;
                }
                if (target == null || !target.Matches(store, loadedDay)) return null;
                if (!QuickMark.Has(target.Time) && source.PendingExclusions.Contains(target.OriginalTicks))
                {
                    Debug.LogWarning(F5ForceSaveMod.LogPrefix +
                        "save classification is pending. Run the full legacy save migration in settings.");
                    return null;
                }
                if (!QuickMark.Has(target.Time) && source.Owners.TryGetValue(target.OriginalTicks, out var coOwners) &&
                    coOwners.Count > 1)
                {
                    Debug.LogWarning(F5ForceSaveMod.LogPrefix +
                        "multiple saves share this timestamp. Run the full legacy save migration in settings.");
                    return null;
                }
                bool matched = LegacyEvidence.TryRead(store, loadedDay, target.Time, out target.Detail);
                if (!matched)
                {
                    if (QuickMark.Has(target.Time) || target.PreviewCollision || !source.HistoriesConfirmed ||
                        !LegacyEvidence.ConfirmedNonQuick(store, loadedDay) ||
                        !source.Owners.TryGetValue(target.OriginalTicks, out var owners) || owners.Count != 1 ||
                        !LegacyExclusions.ParseLegacy(source.RawLegacy).Contains(target.OriginalTicks / TimeSpan.TicksPerSecond))
                        return null;
                    target.VerifiedNonF5 = true;
                }
                if (!SaveDetails.TryReadForUpdate(out source.RawDetails, out var details, out source.DetailsMissingConfirmed))
                {
                    Debug.LogWarning(F5ForceSaveMod.LogPrefix + "loaded save details could not be verified");
                    return target.Time;
                }
                if (matched && QuickMark.Has(target.Time) && details.ContainsKey(target.OriginalTicks)) return target.Time;
                if (matched)
                {
                    foreach (var item in source.Items)
                    {
                        if (ReferenceEquals(item, target) || item.TargetTicks != target.TargetTicks) continue;
                        if (QuickMark.Has(item.Time) && details.ContainsKey(item.OriginalTicks)) continue;
                        if (item.OriginalTicks != target.OriginalTicks || !MigrationPlan.SameMetadata(item, target))
                            return target.Time;
                    }
                    target.Status = ProbeStatus.Matched;
                }

                plan = MigrationPlan.Build(source, details, new List<IndexedSave> { target }, new MigrationStats());
                if (plan.Changes.Count == 0 && !plan.NeedsDetails && plan.BeforeMarks == null && plan.AfterMarks == null)
                    return matched ? (DateTime?)target.Time : null;
                plan.MayWrite = () => QuickHistory.Handles() && data != null && ReferenceEquals(data, NewGameData.Instance) &&
                    data.saveSlot == slot && data.saveFile == file && store.saveSlotId == slot;
                if (!plan.CheckDetails(source) || !plan.CommitExclusions(false)) return null;
                foreach (var change in plan.Changes)
                {
                    if (!LegacyIndex.TryCommitKey(change, out _))
                    {
                        Debug.LogWarning(F5ForceSaveMod.LogPrefix + "loaded save mark unconfirmed for slot " + slot);
                        return null;
                    }
                }
                verified = plan.CommitExclusions(true) &&
                    (!plan.NeedsDetails || SaveDetails.UpsertMany(plan.Updates, plan, out _));
                if (!verified)
                    Debug.LogWarning(F5ForceSaveMod.LogPrefix + "loaded save detail repair unconfirmed for slot " + slot);
                if (!matched) return null;
                return plan.Changes.Count == 0 ? target.Time : QuickMark.Apply(target.Time);
            }
            catch (Exception e) { Warn("loaded save", e); return null; }
            finally
            {
                if (plan != null && plan.Attempted)
                {
                    if (verified) LegacyMigrationUi.RefreshLoadGame();
                    else LegacyMigrationUi.InvalidateOnly();
                }
            }
        }
    }
}
