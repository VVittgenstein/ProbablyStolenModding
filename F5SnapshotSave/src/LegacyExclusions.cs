using System;
using System.Collections.Generic;
using System.Globalization;

namespace F5SnapshotSave
{
    // Negative evidence for an exact timestamp in the older whole-second table.
    internal sealed class LegacyExclusions
    {
        private static bool seenExcludedKey;
        private static readonly HashSet<long> knownExcluded = new HashSet<long>();
        private string legacy, expected, first, last;
        private HashSet<long> seconds, excluded, pending;
        internal bool Attempted;
        internal int KeyCount { get { return (first == null ? 0 : 1) + (last == null ? 0 : 1); } }
        internal bool PrecommitRequired { get { return first != null; } }
        internal bool FinalizeRequired { get { return last != null; } }

        internal static bool Known(long ticks) { return knownExcluded.Contains(ticks); }
        internal bool Pending(long ticks) { return pending.Contains(ticks); }
        internal bool Listed(long ticks) { return seconds.Contains(ticks / TimeSpan.TicksPerSecond); }

        internal static void ObserveIndex()
        {
            try { Read(out _, out _); }
            catch (Exception) { UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "could not observe save exclusions"); }
        }

        internal static bool Read(out string raw, out HashSet<long> values)
        {
            return ReadSets(out raw, out values, out _);
        }

        internal static bool ReadSets(out string raw, out HashSet<long> values, out HashSet<long> unresolved)
        {
            values = unresolved = null;
            if (!LegacyIndex.TryString(QuickHistory.ExcludedKey, out raw)) return false;
            var parsed = new HashSet<long>();
            var waiting = new HashSet<long>();
            if (raw == null)
            {
                if (seenExcludedKey) return false;
            }
            else
            {
                string[] fields = raw.Split(';');
                if (fields[0] != "v1") return false;
                long previous = 0;
                for (int i = 1; i < fields.Length; i++)
                {
                    string field = fields[i];
                    bool deferred = field.StartsWith("?", StringComparison.Ordinal);
                    string digits = deferred ? field.Substring(1) : field;
                    if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out long ticks) ||
                        ticks < new DateTime(2, 1, 1).Ticks || ticks > DateTime.MaxValue.Ticks ||
                        ticks <= previous || digits != ticks.ToString(CultureInfo.InvariantCulture) ||
                        QuickMark.Has(new DateTime(ticks))) return false;
                    (deferred ? waiting : parsed).Add(ticks);
                    previous = ticks;
                }
                seenExcludedKey = true;
                knownExcluded.Clear();
                knownExcluded.UnionWith(parsed);
            }
            values = parsed;
            unresolved = waiting;
            return true;
        }

        private static string Encode(HashSet<long> values, HashSet<long> unresolved)
        {
            var keys = new List<long>(values);
            keys.AddRange(unresolved);
            keys.Sort();
            var fields = new List<string>(keys.Count + 1) { "v1" };
            foreach (long ticks in keys)
                fields.Add((unresolved.Contains(ticks) ? "?" : "") + ticks.ToString(CultureInfo.InvariantCulture));
            return string.Join(";", fields.ToArray());
        }

        internal static bool Capture(out LegacyExclusions table)
        {
            table = new LegacyExclusions();
            return QuickHistory.TryLegacy(out table.legacy, out table.seconds) &&
                ReadSets(out table.expected, out table.excluded, out table.pending);
        }

        internal void Plan(IndexSnapshot before, IndexSnapshot after)
        {
            // Count distinct ticks before changing any exclusions. A confirmed automatic
            // save can otherwise make an unresolved companion look unique in its second.
            var sourceCounts = new Dictionary<long, int>();
            foreach (long ticks in before.Live)
            {
                if (excluded.Contains(ticks)) continue;
                long second = ticks / TimeSpan.TicksPerSecond;
                sourceCounts.TryGetValue(second, out int count);
                sourceCounts[second] = count + 1;
            }
            var confirm = new List<long>();
            excluded.RemoveWhere(t => !before.Live.Contains(t));
            pending.RemoveWhere(t => !before.Live.Contains(t));
            foreach (var group in after.Owners)
            {
                long ticks = group.Key;
                if ((!Listed(ticks) && !Pending(ticks)) || QuickMark.Has(new DateTime(ticks)) ||
                    !before.Owners.TryGetValue(ticks, out var previous)) continue;
                int verified = 0;
                foreach (var position in group.Value)
                    if (previous.Exists(p => p.Slot == position.Slot && p.SourceRow == position.SourceRow &&
                        p.File == position.File && p.Status == ProbeStatus.Skipped &&
                        p.VerifiedNonQuick && !before.PreviewCollision(p))) verified++;

                bool allVerifiedAuto = verified == group.Value.Count;
                bool splitOccurred = previous.Count > group.Value.Count;
                bool otherInSecond = sourceCounts.TryGetValue(ticks / TimeSpan.TicksPerSecond, out int count) &&
                    count > (excluded.Contains(ticks) ? 0 : 1);
                if (!splitOccurred && allVerifiedAuto)
                {
                    pending.Remove(ticks);
                    excluded.Add(ticks);
                }
                else if (splitOccurred || pending.Contains(ticks) || verified > 0 || otherInSecond)
                {
                    excluded.Remove(ticks);
                    pending.Add(ticks);
                    if (splitOccurred && allVerifiedAuto) confirm.Add(ticks);
                }
            }
            string prepared = Encode(excluded, pending);
            if (prepared != (expected ?? "v1")) first = prepared;
            var remainingPending = new HashSet<long>(pending);
            foreach (long ticks in confirm)
            {
                remainingPending.Remove(ticks);
                excluded.Add(ticks);
            }
            remainingPending.RemoveWhere(t => !after.Live.Contains(t));
            excluded.RemoveWhere(t => !after.Live.Contains(t));
            string final = Encode(excluded, remainingPending);
            if (final != prepared) last = final;
        }

        internal bool Unchanged()
        {
            return LegacyIndex.TryString(QuickHistory.LegacyKey, out var currentLegacy) && legacy == currentLegacy &&
                Read(out var raw, out _) && expected == raw;
        }

        internal bool Commit(MigrationPlan plan, bool beforeMarks, out bool attempted)
        {
            attempted = false;
            string next = beforeMarks ? first : last;
            if (next == null) return true;
            var snapshot = beforeMarks ? plan.Before : plan.After;
            if (!plan.CanWrite() || !LegacyIndex.TrySnapshot(out var now) || !now.HistoriesConfirmed ||
                !snapshot.SameAs(now) || !plan.DetailsUnchanged(now) || !Unchanged() || !plan.CanWrite()) return false;
            // A successful write can be followed by a failed readback. Drop any stale
            // automatic classification before publishing a pending identity.
            if (beforeMarks) knownExcluded.ExceptWith(pending);
            attempted = Attempted = true;
            if (!Write(next)) return false;
            expected = next;
            return true;
        }

        private static bool Write(string text)
        {
            return LegacyIndex.TryWrite(QuickHistory.ExcludedKey, text) &&
                Read(out var actual, out _) && actual == text;
        }

        internal static void Prune(IndexSnapshot snapshot)
        {
            if (!snapshot.HistoriesConfirmed || !ReadSets(out var raw, out var keys, out var waiting)) return;
            int removed = keys.RemoveWhere(t => !snapshot.Live.Contains(t));
            removed += waiting.RemoveWhere(t => !snapshot.Live.Contains(t));
            if (removed == 0 || !LegacyIndex.TrySnapshot(out var current) || !current.HistoriesConfirmed ||
                !snapshot.SameAs(current) || !Read(out var observed, out _) || raw != observed) return;
            if (!Write(Encode(keys, waiting))) SaveUIManager.InvalidateCache();
        }
    }
}
