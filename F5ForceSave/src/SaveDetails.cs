using System;
using System.Collections.Generic;
using System.Globalization;

namespace F5ForceSave
{
    // The second line under an F5 save on the Load Game screen (from lin-and-tree's pull request #1): the state of the shop
    // when it was saved (before opening, open, after closing), the number of waiting customers while open, and whether the
    // player had gone out that night after closing. 1.8.0 writes these values at the F5 save into one record of the save
    // index (IndexKey), by the save time with its mark (QuickMark), so a copy of a slot shows them as well and the save
    // files are not opened (the pull request read them from the files, which the game's mod scan counts as the files
    // capability). A detail stays as long as any active preview or history entry still references its exact timestamp.
    // Verified old saves can supply missing details in the same format.
    internal static class SaveDetails
    {
        internal const string IndexKey = "f5_quick_details";
        private const string Version = "v1";
        private static bool seenDetailsKey;
        private static readonly HashSet<long> knownDetailAnchors = new HashSet<long>();
        private static readonly HashSet<long> lastLive = new HashSet<long>();

        internal static void ObserveLive(HashSet<long> live)
        {
            lastLive.Clear();
            lastLive.UnionWith(live);
        }

        // Remember positive observations. A missing read alone cannot invalidate them.
        internal static void ObserveDetails(string raw)
        {
            if (raw == null) return;
            seenDetailsKey = true;
            knownDetailAnchors.Clear();
            foreach (long ticks in lastLive)
                if (QuickMark.Has(new DateTime(ticks))) knownDetailAnchors.Add(ticks);
            if (!raw.StartsWith("v1;", StringComparison.Ordinal)) return;
            for (int start = 3; start < raw.Length; )
            {
                int comma = raw.IndexOf(',', start);
                if (comma < 0) break;
                if (long.TryParse(raw.Substring(start, comma - start), NumberStyles.Integer, CultureInfo.InvariantCulture,
                    out long key) && ValidTime(key)) knownDetailAnchors.Add(key);
                int next = raw.IndexOf(';', comma);
                if (next < 0) break;
                start = next + 1;
            }
        }

        internal static void ObserveIndex()
        {
            try
            {
                if (LegacyIndex.TryString(IndexKey, out var raw) && raw != null && LegacyIndex.TrySnapshot(out _))
                    ObserveDetails(raw);
            }
            catch (Exception e) { Reject(e.GetType().Name); }
        }

        internal static bool SeenDetailsKey { get { return seenDetailsKey; } }

        internal static bool CanInitialize(IndexSnapshot snapshot, Dictionary<long, Record> updates, bool confirmed,
            int? expectedSlot = null)
        {
            if (!confirmed || seenDetailsKey || snapshot == null || !snapshot.HistoriesConfirmed) return false;
            foreach (var item in snapshot.Items)
            {
                if (!QuickMark.Has(item.Time)) continue;
                if (expectedSlot.HasValue && (!item.IsPreview || item.Slot != expectedSlot.Value)) return false;
                if (!updates.ContainsKey(item.OriginalTicks)) return false;
            }
            return true;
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
            var single = new Dictionary<long, Record> { { saved.Ticks, record } };
            UpsertMany(single, null, out int written);
        }

        internal static void AddLatest(int slot, SavePreviewData preview, Record record)
        {
            var single = new Dictionary<long, Record> { { preview.lastSaveDateTime.Ticks, record } };
            Merge(single, null, slot, preview, out _);
        }

        internal static bool Valid(Record record)
        {
            if (record == null) return false;
            switch (record.State)
            {
                case 0: return record.Waiting == -1 && (record.WentOut == 0 || record.WentOut == 1);
                case 1: return record.Waiting >= -1 && record.WentOut == -1;
                case 2: return record.Waiting == -1 && record.WentOut == -1;
                default: return false;
            }
        }

        internal static bool Same(Record a, Record b)
        {
            return a != null && b != null && a.State == b.State && a.Waiting == b.Waiting && a.WentOut == b.WentOut;
        }

        private static bool ValidTime(long time)
        {
            return time >= 0 && time <= DateTime.MaxValue.Ticks && new DateTime(time).Year > 1;
        }

        internal static bool TryCollectLive(out HashSet<long> live)
        {
            return TryCollectLive(out live, out _);
        }

        internal static bool TryCollectLive(out HashSet<long> live, out IndexSnapshot snapshot)
        {
            bool complete = LegacyIndex.TrySnapshot(out snapshot);
            live = snapshot?.Live ?? new HashSet<long>();
            return complete;
        }

        // The tolerant display reader below may skip damaged records. A writer must account for every row.
        internal static bool TryReadForUpdate(out string raw, out Dictionary<long, Record> all)
        {
            return TryReadForUpdate(out raw, out all, out _);
        }

        internal static bool TryReadForUpdate(out string raw, out Dictionary<long, Record> all, out bool detailsMissingConfirmed)
        {
            all = new Dictionary<long, Record>();
            if (!LegacyIndex.TryString(IndexKey, out raw, out detailsMissingConfirmed)) return false;
            if (string.IsNullOrEmpty(raw)) return true;
            string[] parts = raw.Split(';');
            if (parts[0] != Version) return false;
            var culture = CultureInfo.InvariantCulture;
            for (int i = 1; i < parts.Length; i++)
            {
                if (parts[i].Length == 0) continue;
                string[] fields = parts[i].Split(',');
                if (fields.Length != 4 || !long.TryParse(fields[0], NumberStyles.Integer, culture, out long time) ||
                    !ValidTime(time) || !int.TryParse(fields[1], NumberStyles.Integer, culture, out int state) ||
                    !int.TryParse(fields[2], NumberStyles.Integer, culture, out int waiting) ||
                    !int.TryParse(fields[3], NumberStyles.Integer, culture, out int wentOut)) return false;
                var record = new Record { State = state, Waiting = waiting, WentOut = wentOut };
                if (!Valid(record) || (all.TryGetValue(time, out var previous) && !Same(previous, record))) return false;
                all[time] = record;
            }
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

        internal static bool UpsertMany(Dictionary<long, Record> updates, MigrationPlan plan, out int written)
        {
            return Merge(updates, plan, null, null, out written);
        }

        private static bool Unchanged(Dictionary<long, Record> original, Dictionary<long, Record> updates)
        {
            foreach (var update in updates)
                if (!original.TryGetValue(update.Key, out var previous) || !Same(previous, update.Value))
                    return Reject("incomplete index, retaining all details");
            return true;
        }

        private static bool Merge(Dictionary<long, Record> updates, MigrationPlan plan, int? expectedSlot,
            SavePreviewData expectedPreview, out int written)
        {
            written = 0;
            try
            {
                if (updates == null) return false;
                foreach (var update in updates)
                    if (!ValidTime(update.Key) || !Valid(update.Value)) return false;
                if (plan != null)
                {
                    foreach (var change in plan.Changes)
                        if (!change.Confirmed) return false;
                    if (updates.Count != plan.Updates.Count) return false;
                    foreach (var pair in updates)
                        if (!plan.Updates.TryGetValue(pair.Key, out var requested) || !Same(requested, pair.Value)) return false;
                    if (updates.Count == 0 && plan.Changes.Count == 0) return true;
                }

                bool complete = TryCollectLive(out var live, out var snapshot);
                if (expectedSlot.HasValue && (!complete || !snapshot.Slots.TryGetValue(expectedSlot.Value, out var actual) ||
                    !LegacyIndex.SamePreview(actual.Preview, expectedPreview))) complete = false;
                if (!complete && expectedSlot.HasValue) SaveUIManager.InvalidateCache();
                if (!TryReadForUpdate(out string raw, out var original, out bool detailsMissingConfirmed) ||
                    (plan != null && raw != plan.RawDetails)) return Reject("unreadable or changed detail records");
                if (raw == null && seenDetailsKey) return Reject("details key unexpectedly missing");
                if (!complete) return Unchanged(original, updates);
                if (plan != null && !plan.After.SameAs(snapshot)) return Reject("index changed");
                if (raw == null)
                {
                    if (plan != null) detailsMissingConfirmed &= plan.DetailsMissingConfirmed;
                    if (!CanInitialize(snapshot, updates, detailsMissingConfirmed, expectedSlot))
                        return Reject("cannot establish a complete initial details table");
                }
                var all = new Dictionary<long, Record>(original);
                bool checkedAgain = false;
                foreach (long key in original.Keys)
                {
                    if (live.Contains(key) || updates.ContainsKey(key)) continue;
                    if (!checkedAgain)
                    {
                        if (!LegacyIndex.TrySnapshot(out var second) || !snapshot.SameAs(second))
                        {
                            if (expectedSlot.HasValue) SaveUIManager.InvalidateCache();
                            return Unchanged(original, updates);
                        }
                        checkedAgain = true;
                    }
                    all.Remove(key);
                }

                int added = 0;
                foreach (var update in updates)
                {
                    long key = update.Key;
                    if (plan != null && !live.Contains(key)) return Reject("missing marked save");
                    bool exists = all.TryGetValue(key, out var previous);
                    if (exists && (Same(previous, update.Value) ||
                        (previous.State == update.Value.State && previous.WentOut == update.Value.WentOut &&
                        previous.Waiting >= 0 && update.Value.Waiting < 0))) continue;
                    if (plan != null && exists) return Reject("conflicting migration details");
                    if (plan == null && snapshot.Owners.TryGetValue(key, out var owners) &&
                        (owners.Count != 1 || !owners[0].IsPreview ||
                        (expectedSlot.HasValue && owners[0].Slot != expectedSlot.Value)))
                    {
                        UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "unverified detail owner, keeping existing details");
                        continue;
                    }
                    all[key] = update.Value;
                    added++;
                }
                if (added == 0 && all.Count == original.Count)
                    return plan != null || LegacyExclusions.Prune(snapshot);
                string expected = Serialize(all);
                if (!LegacyIndex.TryString(IndexKey, out string latest, out bool confirmed) || latest != raw ||
                    (latest == null && !CanInitialize(snapshot, updates, confirmed && detailsMissingConfirmed, expectedSlot)))
                    return Reject("details changed before writing");
                if (plan != null)
                {
                    if (!plan.CanCommit()) return Reject("index changed before writing");
                    plan.DetailsAttempted = true;
                }
                if (!LegacyIndex.TryWrite(IndexKey, expected) || !LegacyIndex.TryString(IndexKey, out string read) ||
                    read != expected) return Reject("could not verify the detail write");
                written = added;
                if (plan == null) LegacyExclusions.Prune(snapshot);
                return true;
            }
            catch (Exception e) { return Reject(e.GetType().Name); }
        }

        private static bool Reject(string reason)
        {
            UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "save details: " + reason);
            return false;
        }

        // By save time in ticks (with the mark).
        internal static Dictionary<long, Record> Load()
        {
            var all = new Dictionary<long, Record>();
            if (!LegacyIndex.TryString(IndexKey, out string text) || text == null) return all;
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
