using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace F5SnapshotSave
{
    internal sealed class IndexedSave
    {
        internal int Slot, SourceRow, DayCount, Credit;
        internal bool IsPreview;
        internal string File, Version;
        internal NewGameData.StartType? StartType;
        internal string StartScenarioId;
        internal bool VerifiedNonQuick;
        internal DateTime Time;
        internal long OriginalTicks { get { return Time.Ticks; } }
        internal long TargetTicks { get { return QuickMark.Apply(Time).Ticks; } }
        internal ProbeStatus Status = ProbeStatus.Skipped;
        internal SaveDetails.Record Detail;

        internal bool MatchesStore(PlayerStore store, int day)
        {
            if (day <= 0 || DayCount != day || store == null || store.playerCash != Credit) return false;
            if (!IsPreview || (!StartType.HasValue && StartScenarioId == null)) return true;
            return (!StartType.HasValue || store.startType == StartType.Value) &&
                (store.startScenarioId ?? "") == (StartScenarioId ?? "");
        }

        internal bool SameMetadata(IndexedSave other)
        {
            return DayCount == other.DayCount && Credit == other.Credit && Version == other.Version;
        }
    }

    internal sealed class SlotImage
    {
        internal int Slot;
        internal SavePreviewData Preview;
        internal List<SaveHistoryEntry> History;
        internal bool PreviewMissing, HistoryMissing, HistoryMissingConfirmed;

        internal static List<SaveHistoryEntry> CopyHistory(List<SaveHistoryEntry> source)
        {
            var copy = new List<SaveHistoryEntry>(source.Count);
            foreach (var h in source)
                copy.Add(new SaveHistoryEntry
                {
                    file = h.file, dayCount = h.dayCount, credit = h.credit,
                    saveDateTime = h.saveDateTime, version = h.version
                });
            return copy;
        }

        internal SlotImage Copy()
        {
            return new SlotImage
            {
                Slot = Slot, Preview = Preview?.CloneForSlot(Slot), History = CopyHistory(History),
                PreviewMissing = PreviewMissing, HistoryMissing = HistoryMissing,
                HistoryMissingConfirmed = HistoryMissingConfirmed
            };
        }

        internal static bool SamePreview(SavePreviewData a, SavePreviewData b)
        {
            return SameGeneration(a, b) && a.lastSaveDateTime.Ticks == b.lastSaveDateTime.Ticks;
        }

        internal static bool SameGeneration(SavePreviewData a, SavePreviewData b)
        {
            return a != null && b != null && a.slotId == b.slotId && a.credit == b.credit &&
                a.dayCount == b.dayCount && QuickMark.WholeSeconds(a.lastSaveDateTime) == QuickMark.WholeSeconds(b.lastSaveDateTime) &&
                a.startName == b.startName && a.version == b.version && a.startType == b.startType &&
                a.startScenarioId == b.startScenarioId && a.startLocale == b.startLocale && a.customName == b.customName;
        }

        internal static bool SameEntry(SaveHistoryEntry a, SaveHistoryEntry b)
        {
            return a != null && b != null && a.file == b.file && a.dayCount == b.dayCount &&
                a.credit == b.credit && a.version == b.version && a.saveDateTime.Ticks == b.saveDateTime.Ticks;
        }

        internal bool Matches(SlotImage other)
        {
            if (other == null || Slot != other.Slot || HistoryMissing != other.HistoryMissing ||
                PreviewMissing != other.PreviewMissing || !SamePreview(Preview, other.Preview) ||
                History == null || other.History == null || History.Count != other.History.Count) return false;
            for (int i = 0; i < History.Count; i++)
                if (!SameEntry(History[i], other.History[i])) return false;
            return true;
        }
    }

    internal sealed class IndexSnapshot
    {
        // Preserve the active table order for drift checks. Enumerate positions in slot order.
        internal readonly List<int> Active = new List<int>();
        internal readonly List<int> Ids = new List<int>();
        internal readonly Dictionary<int, SlotImage> Slots = new Dictionary<int, SlotImage>();
        internal readonly List<IndexedSave> Items = new List<IndexedSave>();
        internal readonly HashSet<long> Live = new HashSet<long>();
        internal readonly Dictionary<long, List<IndexedSave>> Owners = new Dictionary<long, List<IndexedSave>>();
        internal bool HistoriesConfirmed
        {
            get { return Slots.Count == Ids.Count && Slots.Values.All(s => !s.HistoryMissing || s.HistoryMissingConfirmed); }
        }

        internal void SetActive(List<int> ids)
        {
            Active.AddRange(ids);
            Ids.AddRange(ids);
            Ids.Sort();
        }

        internal void Add(SlotImage image)
        {
            Slots.Add(image.Slot, image);
            var p = image.Preview;
            if (p != null && p.slotId == image.Slot && p.lastSaveDateTime.Year > 1)
                AddPosition(new IndexedSave
                {
                    Slot = image.Slot, IsPreview = true, SourceRow = -1, Time = p.lastSaveDateTime,
                    StartType = p.startType, StartScenarioId = p.startScenarioId,
                    DayCount = p.dayCount, Credit = p.credit, Version = p.version
                });
            if (image.History == null) return;
            for (int i = 0; i < image.History.Count; i++)
            {
                var h = image.History[i];
                if (h == null || h.saveDateTime.Year <= 1) continue;
                AddPosition(new IndexedSave
                {
                    Slot = image.Slot, SourceRow = i, Time = h.saveDateTime, File = h.file,
                    DayCount = h.dayCount, Credit = h.credit, Version = h.version
                });
            }
        }

        private void AddPosition(IndexedSave item)
        {
            Items.Add(item);
            if (Live.Add(item.OriginalTicks)) Owners.Add(item.OriginalTicks, new List<IndexedSave>());
            Owners[item.OriginalTicks].Add(item);
        }

        internal bool PreviewCollision(IndexedSave item)
        {
            if (!item.IsPreview || QuickMark.Has(item.Time)) return false;
            var image = Slots[item.Slot];
            return image.History.Exists(h => h.dayCount == item.DayCount &&
                QuickMark.WholeSeconds(h.saveDateTime) == QuickMark.WholeSeconds(item.Time));
        }

        internal bool SameAs(IndexSnapshot other)
        {
            if (other == null || !Active.SequenceEqual(other.Active) || Slots.Count != other.Slots.Count) return false;
            foreach (int id in Ids)
                if (!other.Slots.TryGetValue(id, out var image) || !Slots[id].Matches(image)) return false;
            return true;
        }
    }

    internal sealed class IndexChange
    {
        internal int Slot;
        internal bool IsPreview, Attempted;
        internal List<int> Active;
        internal SlotImage Before, After;
        internal List<int> Rows;
        internal Func<bool> Check;
        internal DateTime? VerifiedTime;
        internal bool Confirmed;
    }

    internal static class LegacyIndex
    {
        internal sealed class IndexCall
        {
            internal string Key;
            internal object Sentinel;
            internal int Slot;
            internal bool Failed, FilteringHistory;
            internal bool ReadExecuted { get; private set; }
            internal void MarkReadExecuted() { ReadExecuted = true; }
            internal bool Success { get { return !Failed; } }
        }

        // IndexLoad and IndexSave report exhausted IO retries through Unity's logger.
        // Only the calling thread owns the current operation. Retry warnings can precede success.
        internal sealed class MonitorLogHandler : UnityEngine.ILogHandler
        {
            private readonly UnityEngine.ILogHandler _inner;
            private readonly IndexCall _call;

            internal MonitorLogHandler(UnityEngine.ILogHandler inner, IndexCall call)
            {
                _inner = inner;
                _call = call;
            }

            public void LogFormat(UnityEngine.LogType logType, UnityEngine.Object context, string format, params object[] args)
            {
                if (logType == UnityEngine.LogType.Error || logType == UnityEngine.LogType.Exception) Fail();
                if (suppressHeal && logType == UnityEngine.LogType.Warning && args != null &&
                    args.Length > 0 && args[0] is string message &&
                    message.StartsWith("[SaveFiles] Could not list the earlier days of slot ", StringComparison.Ordinal))
                    healBlocked = true;
                try { _inner?.LogFormat(logType, context, format, args); }
                catch { }
            }

            public void LogException(Exception exception, UnityEngine.Object context)
            {
                Fail();
                try { _inner?.LogException(exception, context); }
                catch { }
            }

            private void Fail()
            {
                if (_call == null)
                {
                    if (suppressHeal) healBlocked = true;
                }
                else if (ReferenceEquals(current, _call)) _call.Failed = true;
            }
        }

        [ThreadStatic] private static IndexCall current;
        [ThreadStatic] private static bool suppressHeal, healBlocked;
        private static readonly HashSet<int> knownHistory = new HashSet<int>();
        private static readonly HashSet<int> pendingHistoryDelete = new HashSet<int>();
        internal static IndexCall Current { get { return current; } }
        internal static bool SuppressingHeal { get { return suppressHeal; } }
        internal static bool HealingBlocked { get { return suppressHeal && healBlocked; } }

        internal static void BlockHeal()
        {
            if (current != null) current.Failed = true;
            if (suppressHeal) healBlocked = true;
        }

        internal static bool Registered(MethodBase target, Type patch)
        {
            if (target == null) return false;
            var info = Harmony.GetPatchInfo(target);
            if (info == null) return false;
            // These patch classes declare exactly one method per callback name. Check the actual registered
            // methods and their declaring types, which also distinguishes the other edition's patches.
            return info.Prefixes.Count(p => p.PatchMethod?.DeclaringType == patch && p.PatchMethod.Name == "Prefix") == 1;
        }

        internal static bool RegisteredPostfix(MethodBase target, Type patch)
        {
            var info = target == null ? null : Harmony.GetPatchInfo(target);
            return info != null && info.Postfixes.Count(p => p.PatchMethod?.DeclaringType == patch &&
                p.PatchMethod.Name == "Postfix") == 1;
        }

        internal static bool GuardsReady()
        {
            try
            {
                var history = AccessTools.DeclaredMethod(typeof(SaveFiles), "SaveHistory");
                var delete = AccessTools.DeclaredMethod(typeof(SaveFiles), "IndexDeleteKey");
                return UnityEngine.Debug.unityLogger != null
                    && Registered(LegacyIndexReaderPatch.Reader, typeof(LegacyIndexReaderPatch))
                    && RegisteredPostfix(LegacyIndexReaderPatch.Reader, typeof(LegacyIndexReaderPatch))
                    && Registered(delete, typeof(LegacyIndexDeletePatch))
                    && RegisteredPostfix(delete, typeof(LegacyIndexDeletePatch))
                    && Registered(AccessTools.DeclaredMethod(typeof(SaveFiles), "TryHealIndex"), typeof(LegacyHealPatch))
                    && Registered(history, typeof(LegacyHistoryFilterPatch))
                    && RegisteredPostfix(history, typeof(LegacyHistoryFilterPatch));
            }
            catch (Exception) { return false; }
        }

        // A UI refresh can include both native reads and multiple individually monitored reads.
        internal static bool WithoutHealing(Action operation)
        {
            if (!GuardsReady()) return false;
            bool previous = suppressHeal;
            if (!previous) healBlocked = false;
            suppressHeal = true;
            try
            {
                if (previous) operation();
                else Logged(null, operation);
                return !healBlocked;
            }
            catch (Exception) { healBlocked = true; return false; }
            finally
            {
                suppressHeal = previous;
                if (!previous) healBlocked = false;
            }
        }

        private static void Logged(IndexCall call, Action operation)
        {
            var logger = UnityEngine.Debug.unityLogger;
            var prevHandler = logger.logHandler;
            bool prevEnabled = logger.logEnabled;
            var prevFilter = logger.filterLogType;
            try
            {
                logger.logHandler = new MonitorLogHandler(prevHandler, call);
                logger.filterLogType = UnityEngine.LogType.Log;
                logger.logEnabled = true;
                operation();
            }
            finally
            {
                logger.logHandler = prevHandler;
                logger.logEnabled = prevEnabled;
                logger.filterLogType = prevFilter;
            }
        }

        internal static bool Monitored(IndexCall call, Action operation)
        {
            var previous = current;
            if (previous != null)
            {
                previous.Failed = true;
                return false;
            }
            if (!GuardsReady()) return false;
            try
            {
                current = call;
                Logged(call, operation);
                return ReferenceEquals(current, call) && call.Success;
            }
            catch (Exception)
            {
                call.Failed = true;
                return false;
            }
            finally { current = previous; }
        }

        internal static bool TryRead<T>(string key, T missing, out T value)
        {
            return TryRead(key, missing, out value, out _);
        }

        internal static bool TryRead<T>(string key, T missing, out T value, out bool readConfirmed)
        {
            T result = default;
            var call = new IndexCall { Key = key, Sentinel = missing };
            bool ok = Monitored(call, () => result = SaveFiles.IndexLoad<T>(key, missing));
            readConfirmed = ok && (!ReferenceEquals(result, missing) || call.ReadExecuted);
            value = readConfirmed ? result : default;
            return readConfirmed;
        }

        // A successful return only confirms the call. Every writer must verify the stored value.
        internal static bool TryWrite<T>(string key, T value)
        {
            if (!Monitored(new IndexCall(), () => SaveFiles.IndexSave<T>(key, value))) return false;
            if (key == SaveDetails.IndexKey && value is string text) SaveDetails.RememberTicks(text);
            return true;
        }

        internal static bool TryString(string key, out string value)
        {
            return ReadText(key, null, out value, out _);
        }

        internal static bool ReadText(string key, IndexSnapshot snapshot, out string value, out bool missingConfirmed)
        {
            // Missing and an explicitly stored null have different meanings.
            missingConfirmed = false;
            var missing = new string('\u001f', 3);
            if (!TryRead(key, missing, out value, out bool confirmed) || value == null) return false;
            if (ReferenceEquals(missing, value))
            {
                value = null;
                missingConfirmed = confirmed;
            }
            else if (key == SaveDetails.IndexKey) SaveDetails.ObserveText(value, snapshot);
            return true;
        }

        internal static bool TryActive(out List<int> ids)
        {
            var missing = new List<int>();
            if (!TryRead("activeSaveSlotId", missing, out ids) || ids == null || ReferenceEquals(ids, missing))
                return false;
            var seen = new HashSet<int>();
            foreach (int id in ids)
                if (id < 0 || !seen.Add(id)) return false;
            return true;
        }

        internal static bool StillActive(List<int> expected)
        {
            if (!TryActive(out var ids) || !expected.SequenceEqual(ids)) return false;
            knownHistory.IntersectWith(ids);
            pendingHistoryDelete.IntersectWith(ids);
            return true;
        }

        internal static void HistoryDeleteRequested(int slot)
        {
            // A deletion can be vetoed or fail inside SaveHistory. Confirm it on the next full read.
            if (knownHistory.Contains(slot)) pendingHistoryDelete.Add(slot);
        }

        internal static bool ValidHistoryName(int slot, string file, int day, DateTime time)
        {
            if (slot < 0 || day < 0 || time.Year <= 1 || string.IsNullOrEmpty(file) ||
                !file.EndsWith(".es3", StringComparison.Ordinal) || file.IndexOf('/') >= 0 ||
                file.IndexOf('\\') >= 0 || file.IndexOf(':') >= 0) return false;
            try
            {
                return SaveFiles.TryParseHistoryName(file.Substring(0, file.Length - 4), out int owner,
                    out int storedDay, out DateTime stamp) && owner == slot && storedDay == day &&
                    stamp.Year > 1 && stamp.Ticks == QuickMark.WholeSeconds(time).Ticks &&
                    file == string.Format(CultureInfo.InvariantCulture, "save_{0}_day{1}_{2:yyyyMMdd-HHmmss}.es3", slot, day, stamp);
            }
            catch (Exception) { return false; }
        }

        private static bool ReadPreview(SlotImage image)
        {
            var missing = new SavePreviewData();
            if (!TryRead("preview_" + image.Slot, missing, out var p)) return false;
            image.PreviewMissing = ReferenceEquals(p, missing);
            image.Preview = image.PreviewMissing ? null : p;
            return !image.PreviewMissing && p != null && p.slotId == image.Slot && p.lastSaveDateTime.Year > 1;
        }

        private static bool ReadHistory(SlotImage image, SaveHistoryEntry inFlight)
        {
            var missing = new List<SaveHistoryEntry>();
            if (!TryRead("history_" + image.Slot, missing, out var history) || history == null) return false;
            image.History = history;
            image.HistoryMissing = ReferenceEquals(missing, history);
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in history)
                if (entry == null || !ValidHistoryName(image.Slot, entry.file, entry.dayCount, entry.saveDateTime) ||
                    !names.Add(entry.file)) return false;
            return CheckHistory(image, names, inFlight);
        }

        private static bool CheckHistory(SlotImage image, HashSet<string> names, SaveHistoryEntry inFlight)
        {
            int slot = image.Slot;
            // A directory error is reported as a warning with an empty list.
            bool complete = false;
            if (!WithoutHealing(() =>
            {
                var disk = ModReflect.CallStatic(typeof(SaveFiles), "FindHistoryFilesOnDisk", slot)
                    as System.Collections.ICollection;
                if (disk == null) return;
                bool moved = false;
                foreach (var entry in disk)
                {
                    string file = ModReflect.Get<string>(entry, "file");
                    if (names.Contains(file)) continue;
                    // RotateIntoHistory moves the slot file before persisting the new history row.
                    if (moved || inFlight == null || file != inFlight.file ||
                        !ValidHistoryName(slot, file, inFlight.dayCount, inFlight.saveDateTime) ||
                        image.PreviewMissing || image.Preview == null || image.Preview.dayCount != inFlight.dayCount ||
                        QuickMark.WholeSeconds(image.Preview.lastSaveDateTime) != QuickMark.WholeSeconds(inFlight.saveDateTime))
                        return;
                    moved = true;
                }
                complete = true;
            }) || !complete) return false;

            if (!image.HistoryMissing)
            {
                pendingHistoryDelete.Remove(slot);
                if (image.History.Count > 0) knownHistory.Add(slot);
                else knownHistory.Remove(slot);
                return true;
            }
            if (pendingHistoryDelete.Remove(slot)) knownHistory.Remove(slot);
            if (knownHistory.Contains(slot)) return false;
            image.HistoryMissingConfirmed = true;
            return true;
        }

        internal static bool TrySlot(int slot, out SlotImage image)
        {
            return ReadSlot(slot, null, out image);
        }

        private static bool ReadSlot(int slot, SaveHistoryEntry inFlight, out SlotImage image)
        {
            image = new SlotImage { Slot = slot };
            if (slot < 0) return false;
            bool previewOk = ReadPreview(image);
            return ReadHistory(image, inFlight) && previewOk;
        }

        internal static bool TryFilteredHistory(int slot, out List<SaveHistoryEntry> visible)
        {
            visible = null;
            var image = new SlotImage { Slot = slot };
            return slot >= 0 && ReadHistory(image, null) && Filter(image, out visible);
        }

        // LoadHistory checks file presence and sorts. Its view is never the source for a write.
        internal static bool Filter(SlotImage image, out List<SaveHistoryEntry> visible)
        {
            visible = new List<SaveHistoryEntry>();
            if (image.History.Count == 0) return true;
            var raw = new Dictionary<string, SaveHistoryEntry>(StringComparer.Ordinal);
            foreach (var h in image.History) raw.Add(h.file, h);
            var call = new IndexCall { FilteringHistory = true, Slot = image.Slot };
            List<SaveHistoryEntry> filtered = null;
            if (!Monitored(call, () => filtered = SaveFiles.LoadHistory(image.Slot)) || filtered == null)
                return false;
            foreach (var h in filtered)
            {
                if (h == null || h.file == null || !raw.TryGetValue(h.file, out var match) ||
                    !SlotImage.SameEntry(h, match)) return false;
                raw.Remove(h.file);
            }
            visible = filtered;
            return true;
        }

        internal static bool TrySnapshot(out IndexSnapshot snapshot)
        {
            return ReadSnapshot(-1, null, out snapshot);
        }

        internal static bool TrySnapshotForRotation(int rotatingSlot, SaveHistoryEntry inFlight, out IndexSnapshot snapshot)
        {
            snapshot = null;
            return rotatingSlot >= 0 && inFlight != null && ReadSnapshot(rotatingSlot, inFlight, out snapshot);
        }

        private static bool ReadSnapshot(int rotatingSlot, SaveHistoryEntry inFlight, out IndexSnapshot snapshot)
        {
            snapshot = new IndexSnapshot();
            if (!TryActive(out var ids) || (rotatingSlot >= 0 && !ids.Contains(rotatingSlot))) return false;
            snapshot.SetActive(ids);
            bool complete = true;
            foreach (int slot in snapshot.Ids)
            {
                if (!ReadSlot(slot, slot == rotatingSlot ? inFlight : null, out var image)) complete = false;
                snapshot.Add(image);
            }
            return StillActive(snapshot.Active) && complete && (rotatingSlot < 0 || snapshot.Slots.ContainsKey(rotatingSlot));
        }

        // Normal F5 saves already hold a slot write receipt. Verify the disk preview separately.
        internal static bool Latest(int slot, SavePreviewData expected, out SavePreviewData saved)
        {
            saved = null;
            var image = new SlotImage { Slot = slot };
            if (slot < 0 || !ReadPreview(image) || (expected != null && !SlotImage.SameGeneration(image.Preview, expected)))
                return false;
            if (!QuickMark.Has(image.Preview.lastSaveDateTime))
            {
                if (!TrySnapshot(out var snapshot) || !snapshot.Slots.TryGetValue(slot, out var fresh) ||
                    !SlotImage.SamePreview(image.Preview, fresh.Preview) ||
                    !SaveDetails.TryReadForUpdate(out _, out _) ||
                    fresh.History.Exists(h => h.dayCount == fresh.Preview.dayCount &&
                        QuickMark.WholeSeconds(h.saveDateTime) == QuickMark.WholeSeconds(fresh.Preview.lastSaveDateTime))) return false;
                var copy = fresh.Preview.CloneForSlot(slot);
                copy.lastSaveDateTime = QuickMark.Apply(copy.lastSaveDateTime);
                if (!TryWrite("preview_" + slot, copy) || !ReadPreview(image) || !SlotImage.SamePreview(image.Preview, copy))
                {
                    SaveUIManager.InvalidateCache();
                    return false;
                }
                SaveUIManager.UpdateCacheEntry(slot, image.Preview);
            }
            saved = image.Preview;
            return QuickMark.Has(saved.lastSaveDateTime);
        }

        internal static bool TryCommitKey(IndexChange change, out int changedRows)
        {
            changedRows = 0;
            if (change == null || change.Rows == null || change.Rows.Count == 0 || change.Attempted ||
                !StillActive(change.Active) || !change.Active.Contains(change.Slot) ||
                !TrySlot(change.Slot, out var fresh) || !change.Before.Matches(fresh)) return false;

            int slot = change.Slot;
            var verified = new SlotImage { Slot = slot };
            if (change.IsPreview)
            {
                var copy = fresh.Preview.CloneForSlot(slot);
                copy.lastSaveDateTime = QuickMark.Apply(copy.lastSaveDateTime);
                if (!SlotImage.SamePreview(copy, change.After.Preview)) return false;
                if (change.Check != null && !change.Check()) return false;
                change.Attempted = true;
                if (!TryWrite("preview_" + slot, copy) || !ReadPreview(verified) ||
                    !SlotImage.SamePreview(verified.Preview, change.After.Preview)) return false;
                change.VerifiedTime = verified.Preview.lastSaveDateTime;
                try { SaveUIManager.UpdateCacheEntry(slot, verified.Preview); }
                catch (Exception) { UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "preview cache update failed"); }
            }
            else
            {
                var copy = SlotImage.CopyHistory(fresh.History);
                foreach (int row in change.Rows)
                    copy[row].saveDateTime = QuickMark.Apply(copy[row].saveDateTime);
                fresh.History = copy;
                if (!change.After.Matches(fresh)) return false;
                if (change.Check != null && !change.Check()) return false;
                change.Attempted = true;
                if (!TryWrite("history_" + slot, copy) || !TrySlot(slot, out verified) ||
                    !change.After.Matches(verified)) return false;
                if (change.Rows.Count == 1) change.VerifiedTime = verified.History[change.Rows[0]].saveDateTime;
            }
            changedRows = change.Rows.Count;
            change.Confirmed = true;
            return true;
        }
    }
}
