using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;

namespace F5ForceSave
{
    internal sealed class IndexedSave
    {
        internal int Slot, SourceRow, DayCount, Credit;
        internal bool IsPreview;
        internal NewGameData.StartType StartType;
        internal string StartScenarioId;
        internal bool HasPreviewIdentity, VerifiedNonF5, PreviewCollision;
        internal string File, Version;
        internal DateTime Time;
        internal long OriginalTicks { get { return Time.Ticks; } }
        internal long TargetTicks { get { return QuickMark.Apply(Time).Ticks; } }
        internal ProbeStatus Status = ProbeStatus.Skipped;
        internal SaveDetails.Record Detail;

        internal bool Matches(PlayerStore store, int day)
        {
            return day > 0 && day == DayCount && store != null && store.playerCash == Credit &&
                (!IsPreview || !HasPreviewIdentity || (store.startType == StartType &&
                    (store.startScenarioId ?? "") == (StartScenarioId ?? "")));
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
            var rows = new List<SaveHistoryEntry>(source.Count);
            foreach (var row in source)
                rows.Add(new SaveHistoryEntry { file = row.file, dayCount = row.dayCount, credit = row.credit,
                    saveDateTime = row.saveDateTime, version = row.version });
            return rows;
        }

        internal SlotImage Copy()
        {
            return new SlotImage { Slot = Slot, Preview = Preview.CloneForSlot(Slot), History = CopyHistory(History),
                PreviewMissing = PreviewMissing, HistoryMissing = HistoryMissing, HistoryMissingConfirmed = HistoryMissingConfirmed };
        }
    }

    internal sealed class IndexSnapshot
    {
        // Keep the original active list as well as the scan order so even a reorder is detected.
        internal readonly List<int> Active, Ids;
        internal readonly Dictionary<int, SlotImage> Slots = new Dictionary<int, SlotImage>();
        internal readonly List<IndexedSave> Items = new List<IndexedSave>();
        internal readonly HashSet<long> Live = new HashSet<long>();
        internal readonly Dictionary<long, List<IndexedSave>> Owners = new Dictionary<long, List<IndexedSave>>();
        internal string RawDetails, RawLegacy, RawExcluded;
        internal HashSet<long> PendingExclusions;
        internal bool DetailsMissingConfirmed;

        internal bool HistoriesConfirmed
        {
            get
            {
                if (Slots.Count != Active.Count) return false;
                foreach (var image in Slots.Values)
                    if (image.HistoryMissing && !image.HistoryMissingConfirmed) return false;
                return true;
            }
        }

        internal IndexSnapshot(List<int> ids)
        {
            Active = new List<int>(ids);
            Ids = new List<int>(ids);
            Ids.Sort();
        }

        internal void Add(SlotImage image)
        {
            int slot = image.Slot;
            Slots.Add(slot, image);
            var p = image.Preview;
            if (p != null && p.slotId == slot && p.lastSaveDateTime.Year > 1)
                Track(new IndexedSave { Slot = slot, IsPreview = true, SourceRow = -1, DayCount = p.dayCount,
                    Credit = p.credit, Version = p.version, Time = p.lastSaveDateTime,
                    HasPreviewIdentity = true, StartType = p.startType, StartScenarioId = p.startScenarioId,
                    PreviewCollision = PreviewCollides(slot) });
            if (image.History == null) return;
            for (int i = 0; i < image.History.Count; i++)
            {
                var h = image.History[i];
                if (h != null && h.saveDateTime.Year > 1)
                    Track(new IndexedSave { Slot = slot, SourceRow = i, File = h.file, DayCount = h.dayCount,
                        Credit = h.credit, Version = h.version, Time = h.saveDateTime });
            }
        }

        private void Track(IndexedSave item)
        {
            Items.Add(item);
            long key = item.OriginalTicks;
            if (Live.Add(key)) Owners.Add(key, new List<IndexedSave>());
            Owners[key].Add(item);
        }

        internal bool PreviewCollides(int slot)
        {
            var image = Slots[slot];
            var p = image.Preview;
            if (p == null || image.History == null) return false;
            long second = QuickMark.WholeSeconds(p.lastSaveDateTime).Ticks;
            foreach (var h in image.History)
                if (h != null && h.dayCount == p.dayCount && QuickMark.WholeSeconds(h.saveDateTime).Ticks == second)
                    return true;
            return false;
        }

        internal bool SameAs(IndexSnapshot other)
        {
            if (other == null || !LegacyIndex.SameIds(Active, other.Active)) return false;
            foreach (int id in Ids)
                if (!LegacyIndex.SameSlot(Slots[id], other.Slots[id])) return false;
            return true;
        }
    }

    internal sealed class IndexChange
    {
        internal int Slot;
        internal bool IsPreview;
        internal SlotImage Before, After;
        internal List<int> Active;
        internal readonly List<int> Rows = new List<int>();
        internal bool Attempted, Confirmed;
        internal Func<bool> MayWrite;
    }

    internal static class LegacyIndex
    {
        internal sealed class IndexCall
        {
            internal int Slot;
            internal string Key;
            internal object Sentinel;
            internal bool Failed, FilteringHistory, ListingHistory;
            internal bool ReadExecuted { get; private set; }
            internal void MarkReadExecuted() { ReadExecuted = true; }
            internal bool Success { get { return !Failed; } }
        }

        [ThreadStatic] private static IndexCall current;
        [ThreadStatic] private static bool suppressHeal;
        [ThreadStatic] private static IndexCall indirect;
        private static readonly HashSet<int> knownHistory = new HashSet<int>();
        private static readonly HashSet<int> pendingHistoryDelete = new HashSet<int>();
        internal static IndexCall Current { get { return current; } }
        internal static bool SuppressingHeal { get { return suppressHeal; } }
        internal static bool IndirectFailure { get { return indirect != null && indirect.Failed; } }

        internal static void BlockedHeal()
        {
            if (current != null) current.Failed = true;
            if (indirect != null) indirect.Failed = true;
        }

        internal static bool Registered(MethodBase target, Type patch)
        {
            if (target == null) return false;
            var info = Harmony.GetPatchInfo(target);
            if (info == null) return false;
            int before = 0;
            foreach (var entry in info.Prefixes)
                if (entry.PatchMethod.DeclaringType == patch && entry.PatchMethod.Name == "Prefix") before++;
            return before == 1;
        }

        private static bool RegisteredPostfix(MethodBase target, Type patch)
        {
            if (target == null) return false;
            var info = Harmony.GetPatchInfo(target);
            if (info == null) return false;
            int count = 0;
            foreach (var entry in info.Postfixes)
                if (entry.PatchMethod.DeclaringType == patch && entry.PatchMethod.Name == "Postfix") count++;
            return count == 1;
        }

        internal static bool GuardsReady()
        {
            try
            {
                var history = AccessTools.DeclaredMethod(typeof(SaveFiles), "SaveHistory");
                return UnityEngine.Debug.unityLogger != null
                    && Registered(LegacyIndexReaderPatch.Reader, typeof(LegacyIndexReaderPatch))
                    && RegisteredPostfix(LegacyIndexReaderPatch.Reader, typeof(LegacyIndexReaderPatch))
                    && RegisteredPostfix(AccessTools.DeclaredMethod(typeof(SaveFiles), "IndexDeleteKey"), typeof(LegacyIndexDeletePatch))
                    && Registered(AccessTools.DeclaredMethod(typeof(SaveFiles), "TryHealIndex"), typeof(LegacyHealPatch))
                    && Registered(history, typeof(LegacyHistoryFilterPatch))
                    && RegisteredPostfix(history, typeof(LegacyHistoryFilterPatch));
            }
            catch (Exception) { return false; }
        }

        // The game logs a warning on each retry and an error when the index stays locked.
        // Only the thread executing this synchronous call may mark it as failed.
        private sealed class MonitorLogHandler : UnityEngine.ILogHandler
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
                if ((ReferenceEquals(current, _call) || ReferenceEquals(indirect, _call)) &&
                    (logType == UnityEngine.LogType.Error || logType == UnityEngine.LogType.Exception ||
                    (_call.ListingHistory && logType == UnityEngine.LogType.Warning)))
                    _call.Failed = true;
                try { _inner?.LogFormat(logType, context, format, args); }
                catch { }
            }

            public void LogException(Exception exception, UnityEngine.Object context)
            {
                if (ReferenceEquals(current, _call) || ReferenceEquals(indirect, _call)) _call.Failed = true;
                try { _inner?.LogException(exception, context); }
                catch { }
            }
        }

        private static bool Monitored(IndexCall call, Action operation)
        {
            var previous = current;
            if (previous != null) { previous.Failed = true; return false; }
            if (!GuardsReady()) return false;
            current = call;
            try { return RunLogged(call, operation); }
            finally { current = previous; }
        }

        // A list refresh can make direct game reads and nested monitored reads.
        internal static bool WithoutHealing(Action operation)
        {
            if (suppressHeal)
            {
                try { operation(); }
                catch (Exception) { indirect.Failed = true; }
                return !indirect.Failed;
            }
            if (!GuardsReady()) return false;
            indirect = new IndexCall();
            suppressHeal = true;
            try { return RunLogged(indirect, operation); }
            finally { suppressHeal = false; indirect = null; }
        }

        private static bool RunLogged(IndexCall call, Action operation)
        {
            try
            {
                var logger = UnityEngine.Debug.unityLogger;
                var prevHandler = logger.logHandler;
                bool prevEnabled = logger.logEnabled;
                var prevFilter = logger.filterLogType;
                try
                {
                    logger.logEnabled = true;
                    logger.filterLogType = UnityEngine.LogType.Log;
                    logger.logHandler = new MonitorLogHandler(prevHandler, call);
                    operation();
                    return call.Success;
                }
                finally
                {
                    logger.logHandler = prevHandler;
                    logger.logEnabled = prevEnabled;
                    logger.filterLogType = prevFilter;
                }
            }
            catch (Exception) { call.Failed = true; return false; }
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

        internal static bool TryWrite<T>(string key, T value)
        {
            bool ok = Monitored(new IndexCall(), () => SaveFiles.IndexSave<T>(key, value));
            if (ok && key == SaveDetails.IndexKey && value is string raw) SaveDetails.ObserveDetails(raw);
            return ok;
        }

        internal static bool TryString(string key, out string raw)
        {
            return TryString(key, out raw, out _);
        }

        // A sentinel needs a separate read witness. An explicitly stored null is invalid.
        internal static bool TryString(string key, out string raw, out bool missingConfirmed)
        {
            raw = null;
            missingConfirmed = false;
            var missing = new string('\u0001', 1);
            if (!TryRead(key, missing, out string value, out var executed) || value == null) return false;
            if (!ReferenceEquals(value, missing)) raw = value;
            else missingConfirmed = executed;
            if (key == SaveDetails.IndexKey && raw != null) SaveDetails.ObserveDetails(raw);
            return true;
        }

        internal static bool TryActive(out List<int> ids)
        {
            var missing = new List<int>();
            if (!TryRead("activeSaveSlotId", missing, out ids) || ids == null || ReferenceEquals(ids, missing))
                return false;
            var unique = new HashSet<int>();
            foreach (int id in ids)
                if (id < 0 || !unique.Add(id)) return false;
            return true;
        }

        internal static bool SameIds(List<int> left, List<int> right)
        {
            if (left == null || right == null || left.Count != right.Count) return false;
            for (int i = 0; i < left.Count; i++)
                if (left[i] != right[i]) return false;
            return true;
        }

        internal static bool TryPreview(int slot, out SavePreviewData preview, out bool missing)
        {
            var sentinel = new SavePreviewData();
            bool ok = TryRead("preview_" + slot, sentinel, out preview);
            missing = ok && ReferenceEquals(preview, sentinel);
            if (!ok || missing) preview = null;
            return preview != null && preview.slotId == slot && preview.lastSaveDateTime.Year > 1;
        }

        private static bool TryHistory(int slot, out List<SaveHistoryEntry> history, out bool missing, out bool executed)
        {
            var sentinel = new List<SaveHistoryEntry>();
            bool ok = TryRead("history_" + slot, sentinel, out history, out executed);
            missing = ok && ReferenceEquals(history, sentinel);
            if (!ok || history == null) { history = null; return false; }
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in history)
                if (row == null || !ValidHistoryName(slot, row.file, row.dayCount, row.saveDateTime) ||
                    !names.Add(row.file)) return false;
            return true;
        }

        internal static bool ValidHistoryName(int slot, string file, int day, DateTime time)
        {
            if (string.IsNullOrEmpty(file) || slot < 0 || day < 0 || time.Year <= 1 ||
                !file.EndsWith(".es3", StringComparison.Ordinal) ||
                file.IndexOf('/') >= 0 || file.IndexOf('\\') >= 0 || file.IndexOf(':') >= 0) return false;
            try
            {
                return SaveFiles.TryParseHistoryName(file.Substring(0, file.Length - 4),
                    out int id, out int parsedDay, out DateTime stamp) && id == slot && day == parsedDay &&
                    stamp.Year > 1 && stamp.Ticks == QuickMark.WholeSeconds(time).Ticks &&
                    file == string.Format(CultureInfo.InvariantCulture, "save_{0}_day{1}_{2:yyyyMMdd-HHmmss}.es3", slot, day, stamp);
            }
            catch (OverflowException) { return false; }
            catch (FormatException) { return false; }
        }

        internal static bool TrySlot(int slot, out SlotImage image)
        {
            return ReadSlot(slot, null, out image);
        }

        private static bool ReadSlot(int slot, SaveHistoryEntry inFlight, out SlotImage image)
        {
            image = new SlotImage { Slot = slot };
            if (slot < 0) return false;
            bool preview = TryPreview(slot, out image.Preview, out image.PreviewMissing);
            if (!TryHistory(slot, out image.History, out image.HistoryMissing, out _)) return false;

            // The game reports a failed directory listing as a warning and an empty list.
            System.Collections.ICollection files = null;
            if (!Monitored(new IndexCall { ListingHistory = true }, () =>
                files = ModReflect.CallStatic(typeof(SaveFiles), "FindHistoryFilesOnDisk", slot) as System.Collections.ICollection)
                || files == null) return false;
            if (!image.HistoryMissing)
            {
                pendingHistoryDelete.Remove(slot);
                if (image.History.Count > 0) knownHistory.Add(slot);
            }
            // Rotation moves the slot file before TrimHistory and persists its new row afterwards.
            // Only the matching first row of that rotation can account for one extra file.
            if (files.Count != 0)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var row in image.History) names.Add(row.file);
                try
                {
                    foreach (object file in files)
                    {
                        string name = ModReflect.Get<string>(file, "file");
                        if (names.Contains(name)) continue;
                        if (inFlight == null || name != inFlight.file ||
                            !ValidHistoryName(slot, name, inFlight.dayCount, inFlight.saveDateTime) ||
                            !preview || image.PreviewMissing || image.Preview.dayCount != inFlight.dayCount ||
                            QuickMark.WholeSeconds(image.Preview.lastSaveDateTime) != QuickMark.WholeSeconds(inFlight.saveDateTime))
                            return false;
                        inFlight = null;
                    }
                }
                catch (Exception) { return false; }
            }
            if (!image.HistoryMissing)
            {
                if (image.History.Count == 0) knownHistory.Remove(slot);
                return preview;
            }
            if (pendingHistoryDelete.Remove(slot)) knownHistory.Remove(slot);
            else if (knownHistory.Contains(slot)) return false;
            image.HistoryMissingConfirmed = true;
            return preview;
        }

        internal static bool TrySnapshot(out IndexSnapshot snapshot)
        {
            if (!ReadSnapshot(-1, null, out snapshot)) return false;
            SaveDetails.ObserveLive(snapshot.Live);
            return true;
        }

        internal static bool TrySnapshotForRotation(int rotatingSlot, SaveHistoryEntry inFlight, out IndexSnapshot snapshot)
        {
            snapshot = null;
            return rotatingSlot >= 0 && inFlight != null && ReadSnapshot(rotatingSlot, inFlight, out snapshot);
        }

        private static bool ReadSnapshot(int rotatingSlot, SaveHistoryEntry inFlight, out IndexSnapshot snapshot)
        {
            snapshot = null;
            if (!TryActive(out List<int> ids) || (rotatingSlot >= 0 && !ids.Contains(rotatingSlot))) return false;
            snapshot = new IndexSnapshot(ids);
            bool complete = true;
            foreach (int slot in snapshot.Ids)
            {
                SlotImage image;
                bool valid = slot == rotatingSlot ? ReadSlot(slot, inFlight, out image) : TrySlot(slot, out image);
                if (!valid) complete = false;
                else snapshot.Add(image);
            }
            if (!TryActive(out List<int> check) || !SameIds(snapshot.Active, check)) return false;
            return ConfirmHistory(snapshot) && complete;
        }

        // An empty SaveHistory call can return after a vetoed or failed inner deletion.
        // Only a subsequent verified slot read can retire the previous observation.
        internal static void HistoryDeleted(int slot)
        {
            if (knownHistory.Contains(slot)) pendingHistoryDelete.Add(slot);
        }

        internal static bool ConfirmHistory(IndexSnapshot snapshot)
        {
            knownHistory.IntersectWith(snapshot.Active);
            pendingHistoryDelete.IntersectWith(snapshot.Active);
            return snapshot.HistoriesConfirmed;
        }

        internal static bool TryFilteredHistory(int slot, out List<SaveHistoryEntry> visible)
        {
            visible = null;
            if (slot < 0 || !TryHistory(slot, out var raw, out _, out _)) return false;
            visible = new List<SaveHistoryEntry>();
            if (raw.Count == 0) return true;
            List<SaveHistoryEntry> rows = null;
            var call = new IndexCall { FilteringHistory = true, Slot = slot };
            if (!Monitored(call, () => rows = SaveFiles.LoadHistory(slot)) || rows == null) return false;
            var byFile = new Dictionary<string, SaveHistoryEntry>(StringComparer.Ordinal);
            foreach (var h in raw) byFile.Add(h.file, h);
            foreach (var h in rows)
            {
                if (h?.file == null || !byFile.TryGetValue(h.file, out var expected) || !SameRow(h, expected)) return false;
                byFile.Remove(h.file);
            }
            visible = rows;
            return true;
        }

        internal static bool SameRow(SaveHistoryEntry a, SaveHistoryEntry b)
        {
            return a != null && b != null && a.file == b.file && a.dayCount == b.dayCount && a.credit == b.credit &&
                a.saveDateTime.Ticks == b.saveDateTime.Ticks && a.version == b.version;
        }

        private static bool SameHistory(List<SaveHistoryEntry> a, List<SaveHistoryEntry> b)
        {
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (!SameRow(a[i], b[i])) return false;
            return true;
        }

        internal static bool SamePreview(SavePreviewData a, SavePreviewData b)
        {
            return a != null && b != null && a.slotId == b.slotId && a.credit == b.credit && a.dayCount == b.dayCount &&
                a.lastSaveDateTime.Ticks == b.lastSaveDateTime.Ticks && a.startName == b.startName && a.version == b.version &&
                a.startType == b.startType && a.startScenarioId == b.startScenarioId && a.startLocale == b.startLocale &&
                a.customName == b.customName;
        }

        internal static bool SameSlot(SlotImage a, SlotImage b)
        {
            return a.Slot == b.Slot && a.PreviewMissing == b.PreviewMissing && a.HistoryMissing == b.HistoryMissing &&
                SamePreview(a.Preview, b.Preview) && SameHistory(a.History, b.History);
        }

        internal static bool TryCommitKey(IndexChange change, out int changedRows)
        {
            changedRows = 0;
            if (change == null || change.Attempted || change.Rows.Count == 0 ||
                !TryActive(out var active) || !SameIds(change.Active, active) || !active.Contains(change.Slot) ||
                !TrySlot(change.Slot, out var actual) || !SameSlot(change.Before, actual)) return false;
            int slot = change.Slot;
            if (change.IsPreview)
            {
                var copy = actual.Preview.CloneForSlot(slot);
                if (change.Rows.Count != 1 || change.Rows[0] != -1 || QuickMark.Has(copy.lastSaveDateTime)) return false;
                copy.lastSaveDateTime = QuickMark.Apply(copy.lastSaveDateTime);
                if (!SamePreview(copy, change.After.Preview) || (change.MayWrite != null && !change.MayWrite())) return false;
                change.Attempted = true;
                if (!TryWrite("preview_" + slot, copy) || !TryPreview(slot, out var read, out _) ||
                    !SamePreview(read, change.After.Preview)) return false;
                try { SaveUIManager.UpdateCacheEntry(slot, read); }
                catch (Exception) { UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "preview cache refresh failed"); }
            }
            else
            {
                var copy = SlotImage.CopyHistory(actual.History);
                foreach (int index in change.Rows)
                {
                    if (index < 0 || index >= copy.Count || QuickMark.Has(copy[index].saveDateTime)) return false;
                    copy[index].saveDateTime = QuickMark.Apply(copy[index].saveDateTime);
                }
                if (!SameHistory(copy, change.After.History) || (change.MayWrite != null && !change.MayWrite())) return false;
                change.Attempted = true;
                if (!TryWrite("history_" + slot, copy) || !TryHistory(slot, out var read, out bool missing, out _) ||
                    missing || !SameHistory(read, change.After.History)) return false;
            }
            change.Confirmed = true;
            changedRows = change.Rows.Count;
            return true;
        }
    }
}
