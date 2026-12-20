using System;
using System.Collections.Generic;
using System.Globalization;

namespace F5SnapshotSave
{
    // The second line under an F5 save on the Load Game screen (from lin-and-tree's pull request #1): the state of the shop
    // when it was saved (before opening, open, after closing), the number of waiting customers while open, and whether the
    // player had gone out that night after closing. 0.7.0, as F5ForceSave 1.8.0, writes these values at the F5 save into one record of the save
    // index by full timestamp. Copies share one record. Reclaim it at the next write after its last index reference
    // disappears. Reading the list itself never preloads a save.
    internal static class SaveDetails
    {
        internal const string IndexKey = "f5_quick_details";
        private const string Version = "v1";
        private static bool seenDetailsKey;
        internal static bool SeenDetailsKey { get { return seenDetailsKey; } }
        private static readonly HashSet<long> knownDetailAnchors = new HashSet<long>();
        private static string observedText;

        internal static void ObserveText(string raw, IndexSnapshot snapshot)
        {
            if (raw == null) return;
            seenDetailsKey = true;
            if (snapshot != null) ObserveLive(snapshot);
            if (raw == observedText) return;
            observedText = raw;
            if (snapshot == null)
            {
                LegacyIndex.TrySnapshot(out var current);
                ObserveLive(current);
            }
            // Include valid ticks from the table even after a partial snapshot.
            RememberTicks(raw);
        }

        internal static void RememberTicks(string raw)
        {
            if (raw == null) return;
            seenDetailsKey = true;
            if (!raw.StartsWith("v1;", StringComparison.Ordinal)) return;
            foreach (string row in raw.Split(';'))
            {
                int comma = row.IndexOf(',');
                if (comma > 0 && long.TryParse(row.Substring(0, comma), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out long ticks) && ValidTicks(ticks))
                    knownDetailAnchors.Add(ticks);
            }
        }

        private static void ObserveLive(IndexSnapshot snapshot)
        {
            foreach (var item in snapshot.Items)
                if (QuickMark.Has(item.Time)) knownDetailAnchors.Add(item.OriginalTicks);
        }

        internal static void ObserveOnEnable()
        {
            try
            {
                observedText = null;
                LegacyIndex.TryString(IndexKey, out _);
            }
            catch (Exception) { UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "could not observe save details"); }
        }

        internal static bool CanInitialize(IndexSnapshot snapshot, Dictionary<long, Record> updates, bool confirmed)
        {
            if (!confirmed || seenDetailsKey || snapshot == null) return false;
            // Both a first save and a full rebuild must account for all existing marked records.
            return !snapshot.Items.Exists(item => QuickMark.Has(item.Time) && !updates.ContainsKey(item.OriginalTicks));
        }

        internal sealed class Record
        {
            internal int State = -1;     // PlayerStore.StoreState: CLOSED 0, OPEN 1, MORNING 2
            internal int Waiting = -1;   // waiting customers while open
            internal int WentOut = -1;   // after closing: 1 gone out that night, 0 not
        }

        internal static Record Make(PlayerStore store, StoreStation station, int waiting)
        {
            var record = new Record { State = (int)store.storeState };
            if (store.storeState == PlayerStore.StoreState.OPEN)
                record.Waiting = Math.Max(0, waiting);
            if (store.storeState == PlayerStore.StoreState.CLOSED)
                record.WentOut = store.lastAfterhourOutingDay == station.dayCounter ? 1 : 0;
            return record;
        }

        internal static void Add(DateTime saved, Record record)
        {
            if (saved.Year <= 1 || !Valid(record)) return;
            UpsertMany(new Dictionary<long, Record> { { saved.Ticks, record } }, null, out int _);
        }

        internal static void AddLatest(int slot, SavePreviewData saved, Record record)
        {
            if (saved == null || !Valid(record)) return;
            Update(new Dictionary<long, Record> { { saved.lastSaveDateTime.Ticks, record } }, null, slot, saved, out int _);
        }

        internal static bool Same(Record a, Record b)
        {
            return a != null && b != null && a.State == b.State && a.Waiting == b.Waiting && a.WentOut == b.WentOut;
        }

        internal static bool KeepWaiting(Record old, Record update)
        {
            return old != null && old.State == update.State && old.WentOut == update.WentOut &&
                old.Waiting >= 0 && update.Waiting < 0;
        }

        internal static bool Valid(Record r)
        {
            return r != null && ((r.State == 0 && r.Waiting == -1 && (r.WentOut == 0 || r.WentOut == 1)) ||
                (r.State == 1 && r.Waiting >= -1 && r.WentOut == -1) ||
                (r.State == 2 && r.Waiting == -1 && r.WentOut == -1));
        }

        private static bool ValidTicks(long ticks)
        {
            return ticks >= new DateTime(2, 1, 1).Ticks && ticks <= DateTime.MaxValue.Ticks;
        }

        internal static bool TryCollectLive(out HashSet<long> live)
        {
            return TryCollectLive(out live, out IndexSnapshot _);
        }

        internal static bool TryCollectLive(out HashSet<long> live, out IndexSnapshot snapshot)
        {
            bool complete = LegacyIndex.TrySnapshot(out snapshot);
            live = snapshot.Live;
            return complete;
        }

        // Load is deliberately tolerant for display. Only a losslessly decoded table is writable.
        internal sealed class Table : Dictionary<long, Record>
        {
            internal string Raw;
            internal bool MissingConfirmed;
        }

        internal static bool TryReadForUpdate(out string raw, out Dictionary<long, Record> all)
        {
            return TryReadForUpdate(out raw, out all, out _);
        }

        internal static bool TryReadForUpdate(out string raw, out Dictionary<long, Record> all, out bool detailsMissingConfirmed)
        {
            return ReadTable(null, out raw, out all, out detailsMissingConfirmed);
        }

        private static bool ReadTable(IndexSnapshot snapshot, out string raw, out Dictionary<long, Record> all,
            out bool detailsMissingConfirmed)
        {
            var table = new Table();
            all = table;
            if (!LegacyIndex.ReadText(IndexKey, snapshot, out raw, out detailsMissingConfirmed)) return false;
            table.Raw = raw;
            table.MissingConfirmed = detailsMissingConfirmed;
            if (raw == null) return detailsMissingConfirmed && !seenDetailsKey;
            if (raw.Length == 0) return true;
            string[] parts = raw.Split(';');
            if (parts[0] != Version) return false;
            for (int i = 1; i < parts.Length; i++)
            {
                if (parts[i].Length == 0) continue;
                string[] fields = parts[i].Split(',');
                if (fields.Length != 4 ||
                    !long.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks) ||
                    !ValidTicks(ticks) ||
                    !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int state) ||
                    !int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int waiting) ||
                    !int.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int wentOut)) return false;
                var value = new Record { State = state, Waiting = waiting, WentOut = wentOut };
                if (!Valid(value) || (all.TryGetValue(ticks, out var old) && !Same(old, value))) return false;
                all[ticks] = value;
            }
            return true;
        }

        internal static bool UpsertMany(Dictionary<long, Record> updates, MigrationPlan plan, out int written)
        {
            return Update(updates, plan, null, null, out written);
        }

        private static bool Update(Dictionary<long, Record> updates, MigrationPlan plan, int? expectedSlot,
            SavePreviewData expectedPreview, out int written)
        {
            written = 0;
            try
            {
                if (Merge(updates, plan, expectedSlot, expectedPreview, out written)) return true;
            }
            catch (Exception) { written = 0; }
            UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "save detail update could not be verified");
            return false;
        }

        private static bool Reject(string reason)
        {
            UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + reason);
            return false;
        }

        private static bool Merge(Dictionary<long, Record> updates, MigrationPlan plan, int? expectedSlot,
            SavePreviewData expectedPreview, out int written)
        {
            written = 0;
            if (updates == null) return false;
            if (updates.Count == 0) return true;
            foreach (var pair in updates)
                if (!ValidTicks(pair.Key) || !Valid(pair.Value)) return false;

            bool complete = TryCollectLive(out var live, out var snapshot);
            if (plan != null && (!complete || !plan.After.SameAs(snapshot))) return false;
            if (expectedSlot.HasValue && (!complete || !snapshot.Slots.TryGetValue(expectedSlot.Value, out var image) ||
                !SlotImage.SamePreview(image.Preview, expectedPreview))) complete = false;
            if (!complete)
            {
                if (expectedSlot.HasValue) SaveUIManager.InvalidateCache();
                return Reject("incomplete save index, keeping all previous details");
            }
            if (!ReadTable(snapshot, out var raw, out var original, out bool confirmed) ||
                (plan != null && plan.Raw != raw)) return false;
            if (plan != null) confirmed &= plan.MissingConfirmed;
            if (raw == null && !CanInitialize(snapshot, updates, confirmed))
                return Reject("save details could not be reconstructed safely");

            // Reclamation needs two independent, concordant sets of verified history references.
            bool reclaim = snapshot.HistoriesConfirmed && (plan == null || plan.Before.HistoriesConfirmed);
            foreach (long time in original.Keys)
            {
                if (live.Contains(time) || updates.ContainsKey(time)) continue;
                if (!LegacyIndex.TrySnapshot(out var second) || !snapshot.SameAs(second))
                {
                    if (expectedSlot.HasValue) SaveUIManager.InvalidateCache();
                    return Reject("save index changed, keeping all previous details");
                }
                reclaim &= second.HistoriesConfirmed;
                break;
            }
            var all = new Dictionary<long, Record>(original);
            if (reclaim)
                foreach (long time in original.Keys)
                    if (!live.Contains(time) && !updates.ContainsKey(time)) all.Remove(time);

            int added = 0;
            foreach (var pair in updates)
            {
                if (plan != null && !live.Contains(pair.Key)) return false;
                bool exists = all.TryGetValue(pair.Key, out var old);
                if (exists && (Same(old, pair.Value) || KeepWaiting(old, pair.Value))) continue;
                if (plan != null && exists) return false;
                if (plan == null && snapshot.Owners.TryGetValue(pair.Key, out var owners) &&
                    (owners.Count != 1 || !owners[0].IsPreview || (expectedSlot.HasValue && owners[0].Slot != expectedSlot.Value)))
                {
                    UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "conflicting save details, keeping the previous record");
                    continue;
                }
                all[pair.Key] = pair.Value;
                added++;
            }
            if (added == 0 && all.Count == original.Count)
            {
                if (plan == null) LegacyExclusions.Prune(snapshot);
                return true;
            }
            string text = Serialize(all);
            if (!LegacyIndex.ReadText(IndexKey, snapshot, out var latest, out bool rechecked) || latest != raw ||
                (latest == null && !CanInitialize(snapshot, updates, rechecked && confirmed))) return false;
            if (plan != null && ((plan.Exclusions != null && !plan.Exclusions.Unchanged()) || !plan.CanWrite())) return false;
            if (plan != null) plan.DetailsAttempted = true;
            if (!LegacyIndex.TryWrite(IndexKey, text) || !LegacyIndex.ReadText(IndexKey, snapshot, out var observed, out _) ||
                !string.Equals(text, observed, StringComparison.Ordinal)) return false;
            written = added;
            if (reclaim) knownDetailAnchors.IntersectWith(live);
            if (plan == null) LegacyExclusions.Prune(snapshot);
            return true;
        }

        internal static string Serialize(Dictionary<long, Record> all)
        {
            var times = new List<long>(all.Keys);
            times.Sort();
            var parts = new List<string>(times.Count + 1) { Version };
            foreach (long time in times)
            {
                Record r = all[time];
                parts.Add(string.Join(",", new[]
                {
                    time.ToString(CultureInfo.InvariantCulture),
                    r.State.ToString(CultureInfo.InvariantCulture),
                    r.Waiting.ToString(CultureInfo.InvariantCulture),
                    r.WentOut.ToString(CultureInfo.InvariantCulture),
                }));
            }
            return string.Join(";", parts.ToArray());
        }

        // By save time in ticks (with the mark).
        internal static Dictionary<long, Record> Load()
        {
            var all = new Dictionary<long, Record>();
            if (!LegacyIndex.TryString(IndexKey, out string text) || string.IsNullOrEmpty(text)) return all;
            string[] parts = text.Split(';');
            if (parts.Length == 0 || parts[0] != Version)
                return all;
            for (int i = 1; i < parts.Length; i++)
            {
                string[] fields = parts[i].Split(',');
                long time;
                if (fields.Length < 4 || !long.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out time))
                    continue;
                all[time] = new Record { State = Int(fields[1]), Waiting = Int(fields[2]), WentOut = Int(fields[3]) };
            }
            return all;
        }

        private static int Int(string value)
        {
            int result;
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result) ? result : -1;
        }

        internal static string Format(Record record)
        {
            var parts = new List<string> { Text.DetailState(record.State) };
            if (record.State == (int)PlayerStore.StoreState.OPEN && record.Waiting >= 0)
                parts.Add(Text.DetailWaiting(record.Waiting));
            if (record.State == (int)PlayerStore.StoreState.CLOSED && record.WentOut >= 0)
                parts.Add(Text.DetailWentOut(record.WentOut == 1));
            return string.Join(" · ", parts.ToArray());
        }
    }
}
