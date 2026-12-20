using System;
using System.Collections.Generic;
using System.Globalization;

namespace F5SnapshotSave
{
    // F5 saves and the game's own saves (at the start of each day and for a new game) share the slot's history
    // (SaveFiles.LoadHistory). Before every save the game moves the slot file into the history (RotateIntoHistory)
    // and then keeps "Saved days per run" (EmporiumOption.SaveHistoryDays) saves in all, the slot file included,
    // deleting the oldest history entries (TrimHistory). Here the two kinds are counted apart: the game's saves keep
    // SaveHistoryDays places, the slot file included; the F5 saves keep the number set in this mod's settings
    // (SaveSettings, by default also SaveHistoryDays, or no limit).
    // 0.7.0, as F5ForceSave 1.8.0 (from lin-and-tree's pull request #1, which first counted the kinds with their own limits): a new F5 save deletes
    // at most the oldest F5 save, so F5 saves already kept are not deleted because the limit was lowered; the game's own saves
    // and the listing of history files found on disk do not delete F5 saves.
    // An F5 save is told by the mark in its save time (QuickMark). F5 saves made before 0.7.0 (and before F5ForceSave 1.8.0)
    // have no mark; for them the list of 0.3.0 to 0.6.1 and F5ForceSave 1.4.0 to 1.7.0 under LegacyKey (the save times in
    // whole seconds of the F5 saves of all slots) is read, and no longer written. LegacyMigration verifies old saves
    // before marking them. F5 Quick Save (F5ForceSave) 1.8.0 marks and counts in the same way and leaves this
    // work to this mod while this mod runs. On the Load Game screen the day and money of every save end with " | F5" or
    // " | Auto", and an F5 save made since 0.7.0 shows a second line (SaveDetails).
    internal static class QuickHistory
    {
        internal const string LegacyKey = "f5_quick_saves";

        internal const string ExcludedKey = "f5_quick_not_f5";
        [ThreadStatic] private static SlotCommit recording;

        [ThreadStatic] private static int rotatingSlot = -1;
        [ThreadStatic] private static bool trimming;
        [ThreadStatic] private static bool newQuickSave;
        [ThreadStatic] private static bool latestIsAuto;
        private static Queue<DateTime> pendingLabels = new Queue<DateTime>();
        private static HashSet<long> labelLegacy;
        private static Dictionary<long, SaveDetails.Record> labelDetails;

        // True when this mod handles F5 saves and the save history. When the arrangement with F5ForceSave fails, this mod
        // does not save and F5ForceSave does this work.
        internal static bool Handles()
        {
            return ModHelper.IsModRunning(F5SnapshotSaveMod.ModId) && !Coexist.Failed;
        }

        internal struct RotationState
        {
            internal bool Entered, Trimming, Quick, Auto;
            internal int Slot;
        }

        internal static RotationState SaveRotation()
        {
            return new RotationState
            {
                Entered = true, Trimming = trimming, Quick = newQuickSave, Auto = latestIsAuto,
                Slot = trimming ? rotatingSlot : -1
            };
        }

        internal static void RestoreRotation(RotationState state)
        {
            if (!state.Entered) return;
            rotatingSlot = state.Slot;
            trimming = state.Trimming;
            newQuickSave = state.Quick;
            latestIsAuto = state.Auto;
        }

        internal sealed class LabelState
        {
            internal Queue<DateTime> Labels;
            internal HashSet<long> Legacy;
            internal Dictionary<long, SaveDetails.Record> Details;
        }

        internal static LabelState SaveLabels()
        {
            var previous = new LabelState { Labels = pendingLabels, Legacy = labelLegacy, Details = labelDetails };
            pendingLabels = new Queue<DateTime>();
            return previous;
        }

        internal static void RestoreLabels(LabelState previous)
        {
            if (previous == null) return;
            pendingLabels = previous.Labels;
            labelLegacy = previous.Legacy;
            labelDetails = previous.Details;
        }

        internal static void BeginRotation(bool quick)
        {
            BeginSlotRotation(-1, quick);
        }

        internal static void BeginSlotRotation(int slotId, bool quick)
        {
            rotatingSlot = slotId;
            trimming = Handles();
            newQuickSave = quick;
            latestIsAuto = !quick;
        }

        // SaveFiles.RestoreHistoryFromDisk (the game 1.0.0.12): the slot file is already in place and takes one place of
        // its kind, as the save being made does in RotateIntoHistory; a slot file whose kind is not known (a record in whole
        // seconds, RebuiltPreviewPatch) takes none. No save is being made, so no F5 save is deleted.
        internal static void BeginRestore(int slotId)
        {
            rotatingSlot = -1;
            bool auto = false;
            try
            {
                LegacyIndex.TryRead<SavePreviewData>("preview_" + slotId, null, out var preview);
                HashSet<long> legacy = preview == null || QuickMark.Has(preview.lastSaveDateTime) ? null : LoadLegacy();
                auto = preview != null && Classify(preview.lastSaveDateTime, legacy) == Kind.Auto;
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "reading the slot file of slot " + slotId + " before listing its history failed; it takes no place: " + e);
            }
            trimming = Handles();
            newQuickSave = false;
            latestIsAuto = auto;
        }

        // SaveFiles.TrimHistory as RotateIntoHistory calls it: history holds the entries newest first (the slot file
        // that was just moved in comes first) and keepCount is SaveHistoryDays - 1. The entries to keep are put first
        // and keepCount is set to their number, so the game removes the others and deletes their files as usual.
        internal static void Trim(List<SaveHistoryEntry> history, ref int keepCount)
        {
            if (!trimming || history == null)
                return;
            try
            {
                int perKind = Math.Max(1, keepCount + 1);
                HashSet<long> legacy = null;
                int quickLimit = SaveSettings.LimitManual ? SaveSettings.ManualLimit : 0;
                keepCount = ApplyRetention(history, latestIsAuto, newQuickSave, perKind, quickLimit,
                    entry => entry != null && (QuickMark.Has(entry.saveDateTime) ||
                        IsQuick(entry.saveDateTime, legacy ?? (legacy = RetentionView(history)))),
                    entry => entry != null && IsRelisted(entry.saveDateTime, legacy),
                    () => (legacy as LegacyTimes)?.ClassificationReliable ?? true);
                if (history.Count == keepCount)
                    return;
                var names = new List<string>();
                foreach (SaveHistoryEntry entry in history.GetRange(keepCount, history.Count - keepCount))
                {
                    if (entry != null)
                        names.Add(entry.file);
                }
                UnityEngine.Debug.Log(F5SnapshotSaveMod.LogPrefix + "save history: " + perKind + " of the game's saves kept, F5 saves "
                    + (quickLimit > 0 ? "limited to " + quickLimit.ToString(CultureInfo.InvariantCulture) : "not limited")
                    + "; removed " + string.Join(", ", names.ToArray()));
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "keeping F5 saves and the game's saves apart in the history failed; the game's own trimming applies: " + e);
            }
        }

        // Puts the entries to keep first and returns their number; the game deletes the rest and saves the history index.
        // history is newest first. latestIsAuto: the slot file (the save being made, or the slot file in place) is one of the
        // game's saves and takes one of their places; an F5 save there takes a place of its own kind, and a slot file whose
        // kind is not known takes none. newQuick: an F5 save is being made. quickLimit 0 means no limit. With more F5
        // saves than the limit (the limit was lowered), a new F5 save deletes only the oldest one. isRelisted: an entry whose
        // kind is not known (IsRelisted); it is kept and takes no place.
        internal static int OrderForRetention(List<SaveHistoryEntry> history, bool latestIsAuto, bool newQuick, int autoLimit,
            int quickLimit, Func<SaveHistoryEntry, bool> isQuick, Func<SaveHistoryEntry, bool> isRelisted)
        {
            return ApplyRetention(history, latestIsAuto, newQuick, autoLimit, quickLimit, isQuick, isRelisted, null);
        }

        private static int ApplyRetention(List<SaveHistoryEntry> history, bool latestIsAuto, bool newQuick, int autoLimit,
            int quickLimit, Func<SaveHistoryEntry, bool> isQuick, Func<SaveHistoryEntry, bool> isRelisted,
            Func<bool> classificationReliable)
        {
            var quick = new List<bool>(history.Count);
            var relisted = new List<bool>(history.Count);
            int quickCount = 0;
            int lastQuickIndex = -1;
            foreach (SaveHistoryEntry entry in history)
            {
                bool q = isQuick(entry);
                quick.Add(q);
                relisted.Add(!q && isRelisted(entry));
                if (q)
                {
                    quickCount++;
                    lastQuickIndex = quick.Count - 1;
                }
            }
            // Legacy lookups are lazy. Decide whether the oldest manual save is known after classifying every row.
            bool uncertainOldestManual = false;
            if (lastQuickIndex >= 0)
            {
                uncertainOldestManual = classificationReliable != null && !classificationReliable();
                var oldest = history[lastQuickIndex];
                for (int j = 0; j < history.Count && !uncertainOldestManual; j++)
                    if (relisted[j] && (j > lastQuickIndex || (history[j] != null && oldest != null &&
                        history[j].saveDateTime <= oldest.saveDateTime))) uncertainOldestManual = true;
            }
            int quickRoom = quickLimit > 0 && newQuick && !uncertainOldestManual
                ? Math.Max(quickLimit - 1, quickCount - 1) : int.MaxValue;
            int autoRoom = Math.Max(1, autoLimit) - (latestIsAuto ? 1 : 0);
            var keep = new List<SaveHistoryEntry>();
            var drop = new List<SaveHistoryEntry>();
            for (int i = 0; i < history.Count; i++)
            {
                if (relisted[i])
                    keep.Add(history[i]);
                else if (quick[i] ? quickRoom > 0 : autoRoom > 0)
                {
                    keep.Add(history[i]);
                    if (quick[i])
                        quickRoom--;
                    else
                        autoRoom--;
                }
                else
                    drop.Add(history[i]);
            }
            history.Clear();
            history.AddRange(keep);
            history.AddRange(drop);
            return keep.Count;
        }

        // After an F5 save: the record of the slot holds the mark (QuickMarkPatch); its time is the key of the details shown on
        // the Load Game screen.
        internal static void RecordCommitted(SlotCommit commit, SaveDetails.Record details)
        {
            var previous = recording;
            try
            {
                recording = commit;
                RecordLatest(commit.Slot, details);
            }
            finally { recording = previous; }
        }

        internal static void RecordLatest(int slotId, SaveDetails.Record details)
        {
            try
            {
                if (!Handles()) return;
                var commit = recording ?? QuickSave.Writing;
                var expected = commit?.ExpectedPreview;
                if ((commit != null && expected == null) || !LegacyIndex.Latest(slotId, expected, out var saved))
                {
                    SaveUIManager.InvalidateCache();
                    return;
                }
                SaveDetails.AddLatest(slotId, saved, details);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "recording the details of the F5 save failed; the Load Game screen shows it without them: " + e);
            }
        }

        // The last F5 save of a slot. file is null when that is the slot file, otherwise the name of its history file;
        // false when the slot has no F5 save. SaveFiles.LoadHistory lists the entries whose files exist, newest first.
        internal static bool FindLastQuick(int slotId, out string file)
        {
            file = null;
            SavePreviewData preview = SaveUIManager.GetPreview(slotId);
            HashSet<long> legacy = null;
            if (preview != null)
            {
                if (QuickMark.Has(preview.lastSaveDateTime))
                    return true;
                legacy = LoadLegacy();
                if (IsQuick(preview.lastSaveDateTime, legacy))
                    return true;
            }
            List<SaveHistoryEntry> history = SaveFiles.LoadHistory(slotId);
            if (history == null)
                return false;
            foreach (SaveHistoryEntry entry in history)
            {
                if (entry == null)
                    continue;
                if (QuickMark.Has(entry.saveDateTime))
                {
                    file = entry.file;
                    return true;
                }
                if (legacy == null)
                    legacy = LoadLegacy();
                if (IsQuick(entry.saveDateTime, legacy))
                {
                    file = entry.file;
                    return true;
                }
            }
            return false;
        }

        internal static bool IsQuick(DateTime saved)
        {
            return QuickMark.Has(saved) || Classify(saved, LoadLegacy()) == Kind.Quick;
        }

        internal static bool IsQuick(DateTime saved, HashSet<long> legacy)
        {
            return Classify(saved, legacy) == Kind.Quick;
        }

        internal static bool IsRelisted(DateTime saved, HashSet<long> legacy)
        {
            return Classify(saved, legacy) == Kind.Unresolved;
        }

        private enum Kind { Auto, Quick, Unresolved }

        private static HashSet<long> RetentionView(List<SaveHistoryEntry> history)
        {
            var table = (LegacyTimes)LoadLegacy();
            table.Pending = history;
            table.RotatingSlot = rotatingSlot;
            table.InFlight = history != null && history.Count > 0 ? history[0] : null;
            return table;
        }

        // Each listing, trim or copy operation gets its own view of legacy seconds.
        private sealed class LegacyTimes : HashSet<long>
        {
            internal bool Unreadable;
            internal List<SaveHistoryEntry> Pending;
            internal int RotatingSlot = -1;
            internal SaveHistoryEntry InFlight;
            private HashSet<long> excluded, pendingTicks;
            private bool exclusionsRead;
            private Dictionary<long, long> unique;
            private bool complete;

            internal bool ClassificationReliable
            {
                get { return !Unreadable && (!exclusionsRead || excluded != null) && (unique == null || complete); }
            }

            private void Include(DateTime time)
            {
                long second = Seconds(time);
                if (excluded.Contains(time.Ticks)) return;
                bool ambiguous = QuickMark.Has(time) ||
                    (unique.TryGetValue(second, out long previous) && previous != time.Ticks);
                unique[second] = ambiguous ? -1 : time.Ticks;
            }

            internal Kind Lookup(DateTime saved, bool legacySecond)
            {
                if (Unreadable) return Kind.Unresolved;
                if (LegacyExclusions.Known(saved.Ticks)) return Kind.Auto;
                if (!exclusionsRead)
                {
                    exclusionsRead = true;
                    if (!LegacyExclusions.ReadSets(out _, out excluded, out pendingTicks)) excluded = null;
                }
                if (excluded == null) return Kind.Unresolved;
                if (pendingTicks.Contains(saved.Ticks)) return Kind.Unresolved;
                if (excluded.Contains(saved.Ticks)) return Kind.Auto;
                if (!legacySecond)
                    return saved.Ticks % TimeSpan.TicksPerSecond == 0 ? Kind.Unresolved : Kind.Auto;
                if (unique == null)
                {
                    unique = new Dictionary<long, long>();
                    bool loaded = false;
                    bool safe = LegacyIndex.WithoutHealing(() =>
                    {
                        IndexSnapshot snapshot;
                        bool completeIndex = RotatingSlot >= 0 && InFlight != null
                            ? LegacyIndex.TrySnapshotForRotation(RotatingSlot, InFlight, out snapshot)
                            : LegacyIndex.TrySnapshot(out snapshot);
                        if (!completeIndex || !snapshot.HistoriesConfirmed) return;
                        foreach (var position in snapshot.Items) Include(position.Time);
                        // During rotation the newest history row may still exist only in memory.
                        if (Pending != null)
                            foreach (var row in Pending) if (row != null) Include(row.saveDateTime);
                        loaded = true;
                    });
                    complete = safe && loaded;
                }
                if (!complete || !unique.TryGetValue(Seconds(saved), out long ticks) || ticks != saved.Ticks)
                    return Kind.Unresolved;
                return Kind.Quick;
            }
        }

        private static Kind Classify(DateTime saved, HashSet<long> legacy)
        {
            if (QuickMark.Has(saved)) return Kind.Quick;
            var table = legacy as LegacyTimes ?? new LegacyTimes();
            return table.Lookup(saved, legacy != null && legacy.Contains(Seconds(saved)));
        }

        // LoadGameUI.Bind fills a slot plate with the newest save of the slot (its preview); LoadGameUI.BuildExpanded
        // fills one row per history entry, in the order of the list. Both call LoadGameUI.DayAndMoney once per save,
        // in that order.
        internal static void BeginPlate(int index, List<int> slots)
        {
            EndLabels();
            if (slots == null || index < 0 || index >= slots.Count || !Handles())
                return;
            SavePreviewData preview = SaveUIManager.GetPreview(slots[index]);
            if (preview != null)
                pendingLabels.Enqueue(preview.lastSaveDateTime);
        }

        internal static void BeginRows(List<SaveHistoryEntry> history)
        {
            EndLabels();
            if (history == null || !Handles())
                return;
            foreach (SaveHistoryEntry entry in history)
                pendingLabels.Enqueue(entry != null ? entry.saveDateTime : DateTime.MinValue);
        }

        internal static void EndLabels()
        {
            pendingLabels.Clear();
            labelLegacy = null;
            labelDetails = null;
        }

        internal static string Label(string dayAndMoney)
        {
            if (pendingLabels.Count == 0)
                return dayAndMoney;
            DateTime saved = pendingLabels.Dequeue();
            try
            {
                if (!QuickMark.Has(saved) && labelLegacy == null)
                    labelLegacy = LoadLegacy();
                bool quick = IsQuick(saved, labelLegacy);
                string title = dayAndMoney + Text.SaveKind(quick);
                if (!quick)
                    return title;
                if (labelDetails == null)
                    labelDetails = SaveDetails.Load();
                SaveDetails.Record details;
                return labelDetails.TryGetValue(saved.Ticks, out details) ? SaveDetailsUi.Describe(title, details) : title;
            }
            catch (Exception)
            {
                return dayAndMoney;
            }
        }

        private static long Seconds(DateTime time)
        {
            return time.Ticks / TimeSpan.TicksPerSecond;
        }

        internal static HashSet<long> LoadLegacy()
        {
            TryLegacy(out _, out var seconds);
            return seconds;
        }

        internal static bool TryLegacy(out string raw, out HashSet<long> seconds)
        {
            seconds = LegacyIndex.TryString(LegacyKey, out raw) ? ParseLegacy(raw) : new LegacyTimes { Unreadable = true };
            return !((LegacyTimes)seconds).Unreadable;
        }

        internal static HashSet<long> ParseLegacy(string text)
        {
            var marks = new LegacyTimes();
            if (string.IsNullOrEmpty(text)) return marks;
            foreach (string part in text.Split(','))
            {
                if (!long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out long value) ||
                    value <= 0 || part.IndexOf('\0') >= 0) return new LegacyTimes { Unreadable = true };
                marks.Add(value);
            }
            return marks;
        }
    }
}
