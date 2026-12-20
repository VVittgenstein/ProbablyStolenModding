using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace F5SnapshotSave
{
    internal enum MigrationPhase
    {
        Idle, Ready, Enumerating, Scanning, Validating, Writing, Completed, Cancelled, Interrupted
    }

    internal sealed class MigrationStats
    {
        internal int Total, Checked, Marked, Details, Skipped, Conflict, Failed, AlreadyComplete;
    }

    internal sealed class MigrationSession
    {
        internal CustomUIWindow Parent, Window;
        internal string Layer, Notice;
        internal NewGameData Data;
        internal int Scene, LastFrame, Enumerated, CurrentSlot, WritesDone, WritesTotal;
        internal bool CancelRequested, Invalidated, Incomplete, IndexFailed;
        internal MigrationPhase Phase;
        internal readonly MigrationStats Stats = new MigrationStats();
        internal IndexSnapshot Source;
        internal Dictionary<long, SaveDetails.Record> Baseline;
        internal List<IndexedSave> Candidates;
        internal MigrationPlan Plan;
        internal LegacyExclusions Exclusions;
        internal int Validated;
        internal GameObject Blocker, Selection;

        internal bool Finished { get { return Phase >= MigrationPhase.Completed; } }

        internal void ReleaseData()
        {
            Source = null;
            Baseline = null;
            Candidates = null;
            Plan = null;
            Exclusions = null;
            Data = null;
        }
    }

    internal sealed class MigrationPlan
    {
        internal readonly List<IndexChange> Changes = new List<IndexChange>();
        internal readonly Dictionary<long, SaveDetails.Record> Updates = new Dictionary<long, SaveDetails.Record>();
        internal IndexSnapshot Before, After;
        internal string Raw;
        internal bool MissingConfirmed;
        internal LegacyExclusions Exclusions;
        internal bool DetailsAttempted;
        internal bool DetailsChanged { get { return Updates.Count > 0; } }
        internal Func<bool> Check;
        internal bool CanWrite() { return Check == null || Check(); }
        internal bool Attempted { get { return DetailsAttempted || Changes.Exists(c => c.Attempted) || Exclusions?.Attempted == true; } }
        internal int KeyCount { get { return Changes.Count + (DetailsChanged ? 1 : 0) + (Exclusions?.KeyCount ?? 0); } }

        internal void SetExclusions(LegacyExclusions table)
        {
            Exclusions = table;
            table.Plan(Before, After);
        }

        // Both migration entry points use the same order. A frame commits at most one key.
        internal bool CommitKey(int index, out int marks, out int details, out bool attempted)
        {
            marks = details = 0;
            attempted = false;
            if (index < 0 || index >= KeyCount || !CanWrite()) return false;
            if (Exclusions.PrecommitRequired)
            {
                if (index == 0) return Exclusions.Commit(this, true, out attempted);
                index -= 1;
            }
            if (index < Changes.Count)
            {
                var change = Changes[index];
                bool ok = LegacyIndex.TryCommitKey(change, out marks);
                attempted = change.Attempted;
                return ok;
            }
            if (Exclusions.FinalizeRequired && index == Changes.Count)
                return Exclusions.Commit(this, false, out attempted);
            bool saved = SaveDetails.UpsertMany(Updates, this, out details);
            attempted = DetailsAttempted;
            return saved;
        }

        private bool MayMark()
        {
            if (!CanWrite() || !LegacyIndex.TrySnapshot(out var now) || !Before.Active.SequenceEqual(now.Active))
                return false;
            var expected = new Dictionary<int, SlotImage>(Before.Slots);
            // A slot may have a confirmed preview while its history is still pending.
            foreach (var change in Changes)
                if (change.Confirmed) expected[change.Slot] = change.After;
            foreach (int slot in Before.Ids)
                if (!expected[slot].Matches(now.Slots[slot])) return false;
            return (Exclusions == null || Exclusions.Unchanged()) && DetailsUnchanged(now) && CanWrite();
        }

        internal bool DetailsUnchanged(IndexSnapshot snapshot)
        {
            if (!LegacyIndex.ReadText(SaveDetails.IndexKey, snapshot, out var raw, out bool confirmed) || raw != Raw) return false;
            if (raw != null) return true;
            MissingConfirmed &= confirmed;
            return MissingConfirmed && !SaveDetails.SeenDetailsKey && (!DetailsChanged ||
                SaveDetails.CanInitialize(snapshot, Updates, MissingConfirmed));
        }

        internal static MigrationPlan Build(IndexSnapshot source, Dictionary<long, SaveDetails.Record> details,
            List<IndexedSave> checkedItems, MigrationStats stats)
        {
            var table = details as SaveDetails.Table;
            var plan = new MigrationPlan { Before = source, After = new IndexSnapshot(), Raw = table?.Raw,
                MissingConfirmed = table != null && table.MissingConfirmed };
            plan.After.SetActive(source.Active);
            var accepted = new HashSet<IndexedSave>();
            // Evidence belongs to a specific index position, including the original row and timestamp.
            var positions = source.Items.ToDictionary(p => (p.Slot, p.SourceRow));
            var matches = new Dictionary<IndexedSave, SaveDetails.Record>();
            foreach (var item in checkedItems)
            {
                if (item.Status != ProbeStatus.Matched || !SaveDetails.Valid(item.Detail)) continue;
                if (!positions.TryGetValue((item.Slot, item.SourceRow), out var position) ||
                    position.IsPreview != item.IsPreview || position.File != item.File ||
                    position.OriginalTicks != item.OriginalTicks || !position.SameMetadata(item))
                    throw new InvalidOperationException("save position changed");
                if (source.PreviewCollision(position))
                {
                    stats.Conflict++;
                    continue;
                }
                // Resolve compares the probed record with any detail at the original time.
                // Only information recoverable from the save survives an interrupted mark.
                matches.Add(position, item.Detail);
            }
            foreach (var group in matches.Keys.GroupBy(p => p.TargetTicks))
                plan.Resolve(group.Key, group.ToList(), matches, details, accepted, stats);

            // Each change sees the prior confirmed preview in this slot. Never sort the original history.
            foreach (int slot in source.Ids)
            {
                var old = source.Slots[slot];
                var next = old.Copy();
                if (accepted.Contains(positions[(slot, -1)]))
                {
                    next.Preview.lastSaveDateTime = QuickMark.Apply(next.Preview.lastSaveDateTime);
                    plan.Change(old, next.Copy(), true, new List<int> { -1 });
                    old = next.Copy();
                }
                var rows = new List<int>();
                for (int i = 0; i < next.History.Count; i++)
                {
                    if (!accepted.Contains(positions[(slot, i)])) continue;
                    var row = next.History[i];
                    row.saveDateTime = QuickMark.Apply(row.saveDateTime);
                    rows.Add(i);
                }
                if (rows.Count != 0) plan.Change(old, next, false, rows);
                plan.After.Add(next);
            }
            return plan;
        }

        private void Change(SlotImage before, SlotImage after, bool preview, List<int> rows)
        {
            Changes.Add(new IndexChange
            {
                Before = before, After = after, Slot = before.Slot, IsPreview = preview,
                Rows = rows, Active = Before.Active, Check = MayMark
            });
        }

        private void Resolve(long target, List<IndexedSave> group, Dictionary<IndexedSave, SaveDetails.Record> matches,
            Dictionary<long, SaveDetails.Record> details, HashSet<IndexedSave> accepted, MigrationStats stats)
        {
            bool occupied = Before.Owners.TryGetValue(target, out var owners);
            bool recorded = details.TryGetValue(target, out var prior);
            IndexedSave first = occupied ? owners[0] : group[0];
            SaveDetails.Record value;
            if (occupied)
            {
                // A shared marked position without a detail requires independent evidence for every copy.
                value = prior;
                foreach (var owner in owners)
                {
                    if (!first.SameMetadata(owner) || (!recorded && (!matches.TryGetValue(owner, out var found) ||
                        (value != null && !SaveDetails.Same(value, found)))))
                    {
                        stats.Conflict += group.Count;
                        return;
                    }
                    if (!recorded) value = matches[owner];
                }
            }
            else
            {
                value = matches[first];
                // Without a marked owner there is no preferred winner among different saves in one second.
                if ((recorded && !SaveDetails.Same(prior, value)) || group.Any(p =>
                    p.OriginalTicks != first.OriginalTicks || !first.SameMetadata(p) || !SaveDetails.Same(matches[p], value)))
                {
                    stats.Conflict += group.Count;
                    return;
                }
            }

            bool used = false;
            foreach (var item in group)
            {
                if (!first.SameMetadata(item) || !SaveDetails.Same(matches[item], value) ||
                    (details.TryGetValue(item.OriginalTicks, out var original) && !SaveDetails.Same(original, value)))
                {
                    stats.Conflict++;
                    continue;
                }
                if (item.OriginalTicks != target) accepted.Add(item);
                used = true;
            }
            if (used && !recorded) Updates.Add(target, value);
        }
    }

    internal static class LegacyMigration
    {
        [ThreadStatic] internal static int SaveDepth;
        internal static MigrationSession Current { get; private set; }
        private static int closedFrame = -1;
        private static int departingScene = -1;

        internal static void MenuTransition()
        {
            InvalidateRun();
            if (Current != null) departingScene = Current.Scene;
            else if (MainMenuUIController.Instance != null) departingScene = SceneManager.GetActiveScene().handle;
        }

        internal static void SceneLeft(int handle)
        {
            if (departingScene == handle) departingScene = -1;
            if (Current?.Scene == handle) Shutdown();
            LegacyMigrationUi.SceneLeft(handle);
        }

        internal static void InvalidateRun()
        {
            var s = Current;
            if (s != null && !s.Finished) s.Invalidated = true;
        }

        internal static bool CanStart(out string reason)
        {
            var s = Current;
            if (s != null && s.Phase != MigrationPhase.Ready)
            {
                reason = MigrationText.Busy();
                return false;
            }
            return Available(s, out reason);
        }

        private static bool Available(MigrationSession s, out string reason)
        {
            reason = null;
            try
            {
                if (!ReferenceEquals(Current, s) || !F5SnapshotSaveMod.ListenerActive || !QuickHistory.Handles() ||
                    LegacyProbe.Current != null || LegacyIndex.Current != null || NewGameData.Instance == null ||
                    QuickSave.InProgress || SaveDepth != 0 || QuickLoad.Pending || QuickLoad.Crossing ||
                    LoadGamePatch.Loading || ExitSave.EnteringCurrent() || ExitSave.Leaving || LegacyMigrationUi.Editing())
                    return Busy(out reason);

                var scene = SceneManager.GetActiveScene();
                if (s != null && (s.Invalidated || s.CancelRequested || s.Scene != scene.handle ||
                    !ReferenceEquals(s.Data, NewGameData.Instance) || !LegacyMigrationUi.Alive(s)))
                    return Busy(out reason);
                if (StoreUIManager.Instance == null)
                {
                    if (MainMenuUIController.Instance == null || departingScene == scene.handle) return Busy(out reason);
                }
                else
                {
                    var entry = EmporiumEntry.Instance;
                    if (scene.name != "InventoryScene" || entry == null || !PlayerStore.HasInstance ||
                        !ExitSave.Ready(entry, PlayerStore.Instance.saveSlotId) || Restore.AnythingPending ||
                        ShutterRestore.Busy()) return Busy(out reason);
                }
                if (LegacyIndex.GuardsReady() && LegacyProbe.GuardsReady()) return true;
            }
            catch (Exception) { }
            reason = MigrationText.Unavailable();
            return false;
        }

        private static bool Busy(out string reason)
        {
            reason = MigrationText.Busy();
            return false;
        }

        internal static void Open(CustomUIWindow parent)
        {
            try
            {
                if (Current != null)
                {
                    if (LegacyMigrationUi.Alive(Current))
                    {
                        Current.Window.BringToFront();
                        return;
                    }
                    Shutdown();
                }
                if (!LegacyMigrationUi.ParentOpen(parent) || !QuickHistory.Handles() ||
                    !F5SnapshotSaveMod.ListenerActive) return;
                bool ready = CanStart(out var reason);
                var s = new MigrationSession
                {
                    Parent = parent, Layer = parent.layerId, Data = NewGameData.Instance, Notice = reason,
                    Scene = SceneManager.GetActiveScene().handle, Phase = MigrationPhase.Ready, LastFrame = Time.frameCount
                };
                Current = s;
                s.Window = LegacyMigrationUi.Show(s);
                if (!ready) Finish(s, MigrationPhase.Interrupted, reason);
                else LegacyMigrationUi.Render(s);
            }
            catch (Exception)
            {
                Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "migration dialog unavailable");
                Shutdown();
            }
        }

        internal static void Start(MigrationSession session)
        {
            if (session == null || !ReferenceEquals(session, Current) || session.Phase != MigrationPhase.Ready) return;
            if (!CanStart(out string reason))
            {
                Finish(session, MigrationPhase.Interrupted, reason);
                return;
            }
            session.LastFrame = Time.frameCount;
            session.Phase = MigrationPhase.Enumerating;
            LegacyMigrationUi.Render(session);
        }

        internal static void Cancel(MigrationSession session)
        {
            if (session == null || !ReferenceEquals(session, Current)) return;
            if (session.Phase == MigrationPhase.Ready) Shutdown();
            else if (!session.Finished) session.CancelRequested = true;
        }

        internal static bool Tick()
        {
            var s = Current;
            try
            {
                int frame = Time.frameCount;
                LegacyMigrationUi.RefreshPending();
                if (s == null) return Current != null || closedFrame == frame;
                if (!ReferenceEquals(s, Current)) return true;
                if (!QuickHistory.Handles() || !F5SnapshotSaveMod.ListenerActive ||
                    SceneManager.GetActiveScene().handle != s.Scene || !LegacyMigrationUi.Alive(s))
                {
                    Shutdown();
                    return true;
                }
                if (s.Finished || frame == s.LastFrame) return true;
                s.LastFrame = frame;
                if (s.CancelRequested) Finish(s, MigrationPhase.Cancelled, null);
                else if (!Available(s, out string reason)) Finish(s, MigrationPhase.Interrupted, reason);
                else if (s.Phase != MigrationPhase.Ready)
                {
                    switch (s.Phase)
                    {
                        case MigrationPhase.Enumerating: Enumerate(s); break;
                        case MigrationPhase.Scanning: Scan(s); break;
                        case MigrationPhase.Validating: Validate(s); break;
                        case MigrationPhase.Writing: Write(s); break;
                    }
                    if (ReferenceEquals(Current, s) && !s.Finished) LegacyMigrationUi.Render(s);
                }
            }
            catch (Exception)
            {
                Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "migration interrupted");
                if (s != null && ReferenceEquals(s, Current))
                {
                    try
                    {
                        if (s.Finished) Shutdown();
                        else IndexProblem(s);
                    }
                    catch (Exception) { Shutdown(); }
                }
            }
            return s != null;
        }

        private static void Enumerate(MigrationSession s)
        {
            if (s.Source == null)
            {
                if (!LegacyIndex.TryActive(out var ids) || !LegacyExclusions.Capture(out s.Exclusions) ||
                    !SaveDetails.TryReadForUpdate(out string _, out s.Baseline))
                {
                    IndexProblem(s);
                    return;
                }
                s.Source = new IndexSnapshot();
                s.Source.SetActive(ids);
                s.Candidates = new List<IndexedSave>();
            }
            if (s.Enumerated < s.Source.Ids.Count)
            {
                int slot = s.Source.Ids[s.Enumerated++];
                if (!LegacyIndex.TrySlot(slot, out var image) || !LegacyIndex.Filter(image, out var visible))
                {
                    s.Incomplete = true;
                    s.Stats.Skipped += 1 + (image.History?.Count ?? 0);
                    return;
                }
                var files = new HashSet<string>(visible.Select(h => h.file), StringComparer.Ordinal);
                int first = s.Source.Items.Count;
                s.Source.Add(image);
                for (int i = first; i < s.Source.Items.Count; i++)
                {
                    var item = s.Source.Items[i];
                    if (QuickMark.Has(item.Time) && s.Baseline.ContainsKey(item.OriginalTicks))
                        s.Stats.AlreadyComplete++;
                    else if (item.DayCount <= 0 || (!item.IsPreview && !files.Contains(item.File)))
                        s.Stats.Skipped++;
                    else s.Candidates.Add(item);
                }
            }
            if (s.Enumerated != s.Source.Ids.Count) return;
            s.Stats.Total = s.Candidates.Count;
            if (s.Incomplete || !LegacyIndex.StillActive(s.Source.Active)) { IndexProblem(s); return; }
            if (s.Stats.Total == 0) { s.Phase = MigrationPhase.Validating; return; }
            s.CurrentSlot = s.Candidates[0].Slot;
            s.Phase = MigrationPhase.Scanning;
        }

        private static void Scan(MigrationSession s)
        {
            if (s.Stats.Checked == s.Stats.Total)
            {
                s.Phase = MigrationPhase.Validating;
                return;
            }
            var item = s.Candidates[s.Stats.Checked];
            s.CurrentSlot = item.Slot;
            item.Status = LegacyProbe.Read(item, out item.Detail);
            if (!ReferenceEquals(Current, s)) return;
            s.Stats.Checked++;
            if (item.Status == ProbeStatus.Skipped) s.Stats.Skipped++;
            if (item.Status == ProbeStatus.Failed || item.Status == ProbeStatus.Unsafe)
            {
                s.Stats.Failed++;
                Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "migration probe " + item.Status +
                    " slot " + item.Slot + " row " + item.SourceRow);
                if (item.Status == ProbeStatus.Unsafe) Finish(s, MigrationPhase.Interrupted, null);
            }
        }

        private static void Validate(MigrationSession s)
        {
            if (s.Plan == null)
            {
                if (!LegacyIndex.StillActive(s.Source.Active)) { IndexProblem(s); return; }
                s.Plan = MigrationPlan.Build(s.Source, s.Baseline, s.Candidates, s.Stats);
                s.Plan.SetExclusions(s.Exclusions);
                s.Plan.Check = () => Available(s, out string _);
            }
            if (s.Validated < s.Source.Ids.Count)
            {
                int slot = s.Source.Ids[s.Validated++];
                if (!LegacyIndex.TrySlot(slot, out var now) || !s.Source.Slots[slot].Matches(now))
                {
                    IndexProblem(s);
                    return;
                }
                if (s.Validated < s.Source.Ids.Count) return;
            }
            if (!s.Plan.DetailsUnchanged(s.Source) || !s.Exclusions.Unchanged() ||
                !LegacyIndex.StillActive(s.Source.Active)) { IndexProblem(s); return; }
            s.WritesTotal = s.Plan.KeyCount;
            if (s.WritesTotal == 0) Finish(s, MigrationPhase.Completed, s.Stats.Total == 0 ? MigrationText.NoCandidates() : null);
            else s.Phase = MigrationPhase.Writing;
        }

        private static void Write(MigrationSession s)
        {
            var plan = s.Plan;
            if (!plan.CommitKey(s.WritesDone, out int rows, out int details, out bool attempted))
            {
                IndexProblem(s, attempted);
                return;
            }
            s.Stats.Marked += rows;
            s.Stats.Details += details;
            s.WritesDone++;
            if (s.WritesDone < plan.KeyCount) return;
            Finish(s, MigrationPhase.Completed, s.Stats.Total == 0 ? MigrationText.NoCandidates() : null);
        }

        private static void IndexProblem(MigrationSession s, bool writeFailed = false)
        {
            s.IndexFailed = true;
            if (writeFailed) s.Stats.Failed++;
            Finish(s, s.CancelRequested ? MigrationPhase.Cancelled : MigrationPhase.Interrupted,
                s.CancelRequested ? null : MigrationText.IndexProblem());
        }

        private static void Finish(MigrationSession s, MigrationPhase phase, string notice, bool show = true)
        {
            if (s.Finished) return;
            s.Phase = phase;
            s.Notice = notice;
            bool touched = s.Plan != null && s.Plan.Attempted;
            if (touched && phase != MigrationPhase.Completed) s.Notice = Join(s.Notice, MigrationText.Partial());
            if (s.IndexFailed || (touched && phase != MigrationPhase.Completed))
            {
                LegacyMigrationUi.InvalidateOnly();
                s.Notice = Join(s.Notice, MigrationText.Reopen());
            }
            else if (touched && !LegacyMigrationUi.RefreshLoadGame()) s.Notice = Join(s.Notice, MigrationText.Reopen());
            s.ReleaseData();
            var stats = s.Stats;
            Debug.Log(F5SnapshotSaveMod.LogPrefix + "migration " + phase + " checked " + stats.Checked + "/" +
                stats.Total + " marked " + stats.Marked + " details " + stats.Details + " skipped " + stats.Skipped +
                " conflicts " + stats.Conflict + " failed " + stats.Failed + " complete " + stats.AlreadyComplete);
            if (show && ReferenceEquals(Current, s)) LegacyMigrationUi.Render(s);
        }

        private static string Join(string message, string line)
        {
            return string.IsNullOrEmpty(message) ? line : message + "\n" + line;
        }

        internal static void Closed(MigrationSession session)
        {
            if (session == null || !ReferenceEquals(Current, session)) return;
            // The window is already closing. Its callback must not call Close a second time.
            session.Window = null;
            Shutdown();
        }

        internal static void Shutdown()
        {
            var s = Current;
            if (s == null) return;
            Current = null;
            try
            {
                closedFrame = Time.frameCount;
                if (!s.Finished)
                    Finish(s, s.Invalidated ? MigrationPhase.Interrupted : MigrationPhase.Cancelled, null, false);
            }
            catch (Exception) { Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "migration cleanup failed"); }
            finally
            {
                s.ReleaseData();
                try { LegacyMigrationUi.Release(s); }
                catch (Exception) { Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "migration window cleanup failed"); }
            }
        }

        // The official load has already supplied the only store we may inspect in this path.
        internal static DateTime? RepairLoaded(PlayerStore store, int dayCount)
        {
            return RepairLoaded(store, dayCount, out _);
        }

        private static DateTime? Unavailable(out bool indexFaulted)
        {
            indexFaulted = true;
            return null;
        }

        internal static DateTime? RepairLoaded(PlayerStore store, int dayCount, out bool indexFaulted)
        {
            indexFaulted = false;
            MigrationPlan plan = null;
            bool verified = false;
            try
            {
                var data = NewGameData.Instance;
                if (data == null || store == null || dayCount <= 0 || !QuickHistory.Handles() ||
                    LegacyProbe.Current != null || LegacyIndex.Current != null || data.saveSlot < 0 ||
                    data.saveSlot != store.saveSlotId) return null;
                if (!LegacyExclusions.Capture(out var exclusions)) return Unavailable(out indexFaulted);
                int slot = data.saveSlot;
                string file = data.saveFile;
                if (!LegacyIndex.TrySnapshot(out var source) || !source.HistoriesConfirmed) return Unavailable(out indexFaulted);
                bool preview = string.IsNullOrEmpty(file) || string.Equals(file, SaveFiles.Slot(slot), StringComparison.OrdinalIgnoreCase);
                var item = source.Items.SingleOrDefault(p => p.Slot == slot && p.IsPreview == preview &&
                    (preview || string.Equals(p.File, file, StringComparison.Ordinal)));
                if (item == null) return Unavailable(out indexFaulted);
                if (!item.MatchesStore(store, dayCount)) return null;
                bool matched = LegacyEvidence.TryRead(store, dayCount, item.Time, out item.Detail);
                DateTime? observed = matched ? item.Time : (DateTime?)null;
                if (!QuickMark.Has(item.Time) && (exclusions.Pending(item.OriginalTicks) ||
                    (source.Owners.TryGetValue(item.OriginalTicks, out var coOwners) && coOwners.Count > 1)))
                {
                    Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "shared or pending save time, run full legacy migration in settings");
                    return observed;
                }
                if (source.PreviewCollision(item)) return null;
                if (!matched)
                {
                    if (QuickMark.Has(item.Time) || !LegacyEvidence.ConfirmedNonQuick(store, dayCount) ||
                        !source.Owners.TryGetValue(item.OriginalTicks, out var owners) || owners.Count != 1) return null;
                    if (!exclusions.Listed(item.OriginalTicks)) return null;
                    item.VerifiedNonQuick = true;
                }
                item.Status = matched ? ProbeStatus.Matched : ProbeStatus.Skipped;
                if (!SaveDetails.TryReadForUpdate(out string _, out var details)) return Unavailable(out indexFaulted);
                if (QuickMark.Has(item.Time) && details.ContainsKey(item.OriginalTicks)) return observed;
                if (matched)
                {
                    foreach (var other in source.Items)
                    {
                        if (ReferenceEquals(other, item) || other.TargetTicks != item.TargetTicks) continue;
                        if (QuickMark.Has(other.Time))
                        {
                            if (!details.ContainsKey(other.OriginalTicks)) return observed;
                        }
                        else if (other.OriginalTicks != item.OriginalTicks || !other.SameMetadata(item)) return observed;
                    }
                }
                plan = MigrationPlan.Build(source, details, new List<IndexedSave> { item }, new MigrationStats());
                plan.SetExclusions(exclusions);
                if (plan.KeyCount == 0) return observed;
                plan.Check = () => QuickHistory.Handles() && data != null && ReferenceEquals(NewGameData.Instance, data) &&
                    data.saveSlot == slot && data.saveFile == file && store.saveSlotId == slot;
                if (!plan.CanWrite() || !plan.DetailsUnchanged(source)) return Unavailable(out indexFaulted);
                for (int key = 0; key < plan.KeyCount; key++)
                    if (!plan.CommitKey(key, out _, out _, out _)) return Unavailable(out indexFaulted);
                if (plan.Changes.Count != 0) observed = plan.Changes[0].VerifiedTime;
                verified = true;
                return observed;
            }
            catch (Exception)
            {
                Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "loaded save index repair interrupted");
                return Unavailable(out indexFaulted);
            }
            finally
            {
                if (indexFaulted) LegacyMigrationUi.InvalidateOnly();
                else if (verified && plan.Attempted && !LegacyMigrationUi.RefreshLoadGame()) indexFaulted = true;
            }
        }
    }
}
