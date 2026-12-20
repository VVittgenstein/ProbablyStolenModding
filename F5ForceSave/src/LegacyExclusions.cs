using System;
using System.Collections.Generic;
using System.Globalization;

namespace F5ForceSave
{
    internal enum SaveKind { Automatic, Quick, Unclassified }

    // A legacy second is sufficient only while it identifies a unique unmarked timestamp.
    internal static class LegacyExclusions
    {
        private static bool seenExcludedKey;
        private static readonly HashSet<long> knownExcluded = new HashSet<long>();

        // A pending timestamp protects both kinds of save while their index keys are being separated.
        private sealed class Table
        {
            internal readonly HashSet<long> Excluded = new HashSet<long>();
            internal readonly HashSet<long> Pending = new HashSet<long>();

            internal void Retain(HashSet<long> live)
            {
                Excluded.IntersectWith(live);
                Pending.IntersectWith(live);
            }

            internal string Serialize()
            {
                var sorted = new List<long>(Excluded);
                sorted.AddRange(Pending);
                sorted.Sort();
                var text = new System.Text.StringBuilder("v1");
                foreach (long key in sorted)
                {
                    text.Append(';');
                    if (Pending.Contains(key)) text.Append('?');
                    text.Append(key.ToString(CultureInfo.InvariantCulture));
                }
                return text.ToString();
            }
        }

        internal static void ObserveIndex()
        {
            try { Read(out _, out _); }
            catch (Exception e) { UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "exclusion lookup: " + e.GetType().Name); }
        }

        private static bool Read(out string raw, out Table table)
        {
            table = null;
            if (!LegacyIndex.TryString(QuickHistory.ExcludedKey, out raw) || (raw == null && seenExcludedKey) ||
                !Parse(raw, out var parsed)) return false;
            if (raw != null)
            {
                seenExcludedKey = true;
                knownExcluded.Clear();
                knownExcluded.UnionWith(parsed.Excluded);
            }
            table = parsed;
            return true;
        }

        internal static bool Matches(string expected)
        {
            return Read(out var raw, out _) && raw == expected;
        }

        // A local view for one list binding, copy, retention pass or F7 lookup.
        internal sealed class Seconds : HashSet<long>
        {
            internal bool ReadFailed;
            internal List<SaveHistoryEntry> Pending;
            internal int RotatingSlot = -1;
            internal SaveHistoryEntry InFlight;
            private Table table;
            private readonly Dictionary<long, long> unique = new Dictionary<long, long>();
            private bool tableRead, initialized, complete;

            internal bool ClassificationReliable
            {
                get { return !ReadFailed && (!tableRead || table != null) && (!initialized || complete); }
            }

            private void Include(long ticks)
            {
                long second = ticks / TimeSpan.TicksPerSecond;
                if (!Contains(second) || table.Excluded.Contains(ticks)) return;
                if (ticks % TimeSpan.TicksPerSecond == QuickMark.Code ||
                    (unique.TryGetValue(second, out long other) && other != ticks)) unique[second] = -1;
                else unique[second] = ticks;
            }

            internal SaveKind Resolve(long ticks)
            {
                if (ReadFailed) return SaveKind.Unclassified;
                if (knownExcluded.Contains(ticks)) return SaveKind.Automatic;
                if (!tableRead)
                {
                    tableRead = true;
                    if (!Read(out _, out table)) return SaveKind.Unclassified;
                }
                if (table == null || table.Pending.Contains(ticks)) return SaveKind.Unclassified;
                if (table.Excluded.Contains(ticks)) return SaveKind.Automatic;
                long second = ticks / TimeSpan.TicksPerSecond;
                if (!Contains(second))
                    return ticks % TimeSpan.TicksPerSecond == 0 ? SaveKind.Unclassified : SaveKind.Automatic;
                if (!initialized)
                {
                    initialized = true;
                    bool loaded = false;
                    bool safe = LegacyIndex.WithoutHealing(() =>
                    {
                        IndexSnapshot snapshot;
                        bool valid = RotatingSlot >= 0 && InFlight != null
                            ? LegacyIndex.TrySnapshotForRotation(RotatingSlot, InFlight, out snapshot)
                            : LegacyIndex.TrySnapshot(out snapshot);
                        if (!valid) return;
                        foreach (long time in snapshot.Live) Include(time);
                        if (Pending != null)
                            foreach (var row in Pending) if (row != null) Include(row.saveDateTime.Ticks);
                        loaded = true;
                    });
                    complete = safe && loaded;
                }
                if (!complete || !unique.TryGetValue(second, out long only) || only != ticks)
                    return SaveKind.Unclassified;
                return SaveKind.Quick;
            }
        }

        internal static SaveKind Classify(DateTime saved, HashSet<long> legacy)
        {
            if (QuickMark.Has(saved)) return SaveKind.Quick;
            var view = legacy as Seconds;
            if (view == null)
            {
                view = new Seconds();
                if (legacy != null) view.UnionWith(legacy);
            }
            return view.Resolve(saved.Ticks);
        }

        internal static Seconds ParseLegacy(string raw)
        {
            var result = new Seconds();
            if (string.IsNullOrEmpty(raw)) return result;
            foreach (string part in raw.Split(','))
            {
                if (!long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out long value) ||
                    value <= 0 || part.IndexOf('\0') >= 0)
                    return new Seconds { ReadFailed = true };
                result.Add(value);
            }
            return result;
        }

        private static bool Parse(string raw, out Table table)
        {
            table = new Table();
            if (raw == null) return true;
            string[] fields = raw.Split(';');
            if (fields[0] != "v1") return false;
            long last = 0;
            for (int i = 1; i < fields.Length; i++)
            {
                string field = fields[i];
                bool pending = field.StartsWith("?", StringComparison.Ordinal);
                if (pending) field = field.Substring(1);
                if (!long.TryParse(field, NumberStyles.None, CultureInfo.InvariantCulture, out long ticks) ||
                    ticks <= last || ticks > DateTime.MaxValue.Ticks || new DateTime(ticks).Year <= 1 ||
                    field != ticks.ToString(CultureInfo.InvariantCulture) ||
                    ticks % TimeSpan.TicksPerSecond == QuickMark.Code) return false;
                (pending ? table.Pending : table.Excluded).Add(ticks);
                last = ticks;
            }
            return true;
        }

        internal static bool ReadTables(IndexSnapshot source)
        {
            if (!LegacyIndex.TryString(QuickHistory.LegacyKey, out source.RawLegacy) ||
                ParseLegacy(source.RawLegacy).ReadFailed || !Read(out source.RawExcluded, out var table)) return false;
            source.PendingExclusions = table.Pending;
            return true;
        }

        private static int VerifiedAutomatic(List<IndexedSave> original, List<IndexedSave> remaining)
        {
            int verified = 0;
            foreach (var item in remaining)
            {
                var owner = original.Find(o => o.Slot == item.Slot && o.SourceRow == item.SourceRow);
                if (owner != null && owner.VerifiedNonF5 && owner.Status == ProbeStatus.Skipped && !owner.PreviewCollision)
                    verified++;
            }
            return verified;
        }

        internal static void Plan(IndexSnapshot source, IndexSnapshot after, out string beforeMarks, out string afterMarks)
        {
            var old = ParseLegacy(source.RawLegacy);
            if (old.ReadFailed || !source.HistoriesConfirmed || !after.HistoriesConfirmed || !Parse(source.RawExcluded, out var table))
                throw new InvalidOperationException("incomplete exclusion data");
            // Count distinct unexcluded timestamps before any change to this second. A negative value means several.
            var originalTicks = new Dictionary<long, long>();
            foreach (long ticks in source.Live)
            {
                if (table.Excluded.Contains(ticks)) continue;
                long second = ticks / TimeSpan.TicksPerSecond;
                originalTicks[second] = originalTicks.ContainsKey(second) ? -1 : ticks;
            }
            // Retire stale exclusions before marking. A pending owner stays protected until its mark is confirmed.
            table.Excluded.IntersectWith(after.Live);
            table.Pending.IntersectWith(source.Live);
            var split = new List<long>();
            foreach (var pair in after.Owners)
            {
                long ticks = pair.Key;
                long second = ticks / TimeSpan.TicksPerSecond;
                if (ticks % TimeSpan.TicksPerSecond == QuickMark.Code ||
                    (!old.Contains(second) && !table.Pending.Contains(ticks)) ||
                    !source.Owners.TryGetValue(ticks, out var original)) continue;
                int verified = VerifiedAutomatic(original, pair.Value);
                bool allVerifiedAuto = verified == pair.Value.Count;
                bool splitOccurred = original.Count > pair.Value.Count;
                bool otherInSecond = originalTicks.TryGetValue(second, out long prior) && prior != ticks;
                if (!splitOccurred && allVerifiedAuto)
                {
                    table.Pending.Remove(ticks);
                    table.Excluded.Add(ticks);
                }
                else if (splitOccurred || table.Pending.Contains(ticks) || verified > 0 || otherInSecond)
                {
                    // Excluding a neighbour or moving a peer can make an unresolved save look like a unique F5.
                    table.Excluded.Remove(ticks);
                    table.Pending.Add(ticks);
                    if (splitOccurred && allVerifiedAuto) split.Add(ticks);
                }
            }
            string first = table.Serialize();
            beforeMarks = first == (source.RawExcluded ?? "v1") ? null : first;
            foreach (long ticks in split)
            {
                table.Pending.Remove(ticks);
                table.Excluded.Add(ticks);
            }
            // A resumed migration may move the final remaining owner of a pending timestamp.
            table.Pending.IntersectWith(after.Live);
            string last = table.Serialize();
            afterMarks = last == first ? null : last;
        }

        internal static bool Store(string expected)
        {
            if (expected == null || !Parse(expected, out var table)) return false;
            knownExcluded.IntersectWith(table.Excluded);
            return LegacyIndex.TryWrite(QuickHistory.ExcludedKey, expected) && Matches(expected);
        }

        internal static bool Prune(IndexSnapshot snapshot)
        {
            if (!Read(out var raw, out var table)) return false;
            if (!snapshot.HistoriesConfirmed ||
                (table.Excluded.IsSubsetOf(snapshot.Live) && table.Pending.IsSubsetOf(snapshot.Live))) return true;
            if (!LegacyIndex.TrySnapshot(out var fresh) || !snapshot.SameAs(fresh) || !Matches(raw)) return false;
            table.Retain(fresh.Live);
            return Store(table.Serialize());
        }
    }
}
