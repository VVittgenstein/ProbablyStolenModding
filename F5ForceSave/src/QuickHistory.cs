using System;
using System.Collections.Generic;
using HarmonyLib;
using Newtonsoft.Json;

namespace F5ForceSave
{
    // The game owns the files. The Load Game list supplies history names, order and count.
    internal static class QuickHistory
    {
        internal sealed class Row
        {
            public long Ticks;
            public int Day, Credit;
            public string File;
            public bool Auto, Quick;
            public SaveDetails.Record Details;

            internal string HistoryName(int slot)
            {
                return string.Format("save_{0}_day{1}_{2:yyyyMMdd-HHmmss}.es3", slot, Day, new DateTime(Ticks));
            }

            internal Row CopyTo(int slot)
            {
                var copy = (Row)MemberwiseClone();
                if (!string.IsNullOrEmpty(File)) copy.File = HistoryName(slot);
                return copy;
            }

            internal bool Matches(SavePreviewData preview)
            {
                return preview != null && Ticks == preview.lastSaveDateTime.Ticks && Day == preview.dayCount &&
                    Credit == preview.credit && Auto == preview.isAutosave;
            }

            internal static Row Latest(SavePreviewData p)
            {
                return new Row { Ticks = p.lastSaveDateTime.Ticks, Day = p.dayCount, Credit = p.credit,
                    Quick = QuickMark.Has(p.lastSaveDateTime), Auto = p.isAutosave };
            }
        }

        internal sealed class Run
        {
            public int Version = 1;
            public bool Complete;
            public List<Row> Rows = new List<Row>();
            internal Row Head { get { return Rows.Count == 0 ? null : Rows[0]; } }

            internal void Advance(int slot, Row next, bool replace, int total)
            {
                if (Head != null)
                {
                    if (replace) Rows.RemoveAt(0);
                    else
                    {
                        var old = Head;
                        old.File = old.HistoryName(slot);
                        // The game's history filenames have one-second resolution.
                        Rows.RemoveAll(r => r != old && r.File == old.File);
                    }
                }
                Rows.Insert(0, next);
                if (Rows.Count > total) Rows.RemoveRange(total, Rows.Count - total);
            }
        }

        private const string Id = F5ForceSaveMod.ModId;
        private static readonly Dictionary<int, Run> runs = new Dictionary<int, Run>();
        private static readonly HashSet<int> notifiedSlots = new HashSet<int>();
        internal static bool Handles() { return F5ForceSaveMod.ListenerActive; }
        private static string Path(int slot) { return "history-" + slot + ".json"; }

        // Called only after a successful hotkey save, once Advance has included the new row.
        internal static bool NeedsCountNotice(int slot)
        {
            int limit = SaveSettings.CurrentLimit();
            return limit > 0 && runs.TryGetValue(slot, out var run) && !run.Complete &&
                run.Rows.Count > limit && notifiedSlots.Add(slot);
        }

        internal static void Warn(Exception e)
        {
            UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "save list: " + e.Message);
        }

        private static Run Read(int slot)
        {
            if (runs.TryGetValue(slot, out var cached)) return cached;
            try
            {
                if (ModHelper.ModDataFileExists(Id, Path(slot)))
                {
                    var run = JsonConvert.DeserializeObject<Run>(ModHelper.ReadModDataFileText(Id, Path(slot)));
                    if (run != null && run.Version == 1 && run.Rows != null && run.Rows.Count > 0)
                    {
                        for (int i = 0; i < run.Rows.Count; i++)
                        {
                            var row = run.Rows[i];
                            if (row == null || row.Ticks <= 0 || row.Ticks > DateTime.MaxValue.Ticks ||
                                (i == 0 ? !string.IsNullOrEmpty(row.File) : row.File != row.HistoryName(slot)))
                                throw new FormatException("invalid history row");
                        }
                        return runs[slot] = run;
                    }
                }
            }
            catch (Exception e) { Warn(e); }
            return runs[slot] = new Run();
        }

        internal static bool Persist(int slot, Run run)
        {
            runs[slot] = run;
            try
            {
                ModHelper.WriteModDataFileText(Id, Path(slot), JsonConvert.SerializeObject(run));
                return true;
            }
            catch (Exception e) { Warn(e); return false; }
        }

        internal static Run Current(int slot)
        {
            var p = SaveUIManager.GetPreview(slot);
            var run = Read(slot);
            if (run.Head != null && run.Head.Matches(p)) return run;
            var fresh = new Run();
            if (p != null) fresh.Rows.Add(Row.Latest(p));
            return runs[slot] = fresh;
        }

        // CloneForSlot preserves the save times, but the native copy has a distinct set of filenames.
        internal static void Copy(SavePreviewData source, SavePreviewData target)
        {
            if (!Handles() || source == null || target == null || target.slotId == source.slotId) return;
            try
            {
                var old = Read(source.slotId);
                if (old.Head == null || !old.Head.Matches(source)) return;
                var copy = new Run { Complete = old.Complete };
                foreach (var row in old.Rows) copy.Rows.Add(row.CopyTo(target.slotId));
                Persist(target.slotId, copy);
            }
            catch (Exception e) { Warn(e); }
        }

        internal static void Remove(int slot)
        {
            if (!Handles() || slot < 0) return;
            runs.Remove(slot);
            try { ModHelper.DeleteModDataFile(Id, Path(slot)); }
            catch (Exception e) { Warn(e); }
        }

        internal static void NewRun(int slot)
        {
            if (!Handles()) return;
            notifiedSlots.Remove(slot);
            try
            {
                var p = SaveUIManager.GetPreview(slot);
                if (p != null) Persist(slot, new Run { Complete = true, Rows = { Row.Latest(p) } });
            }
            catch (Exception e) { Warn(e); }
        }

        internal static void Observe(int slot, List<SaveHistoryEntry> history)
        {
            if (slot < 0 || !Handles()) return;
            try
            {
                var p = SaveUIManager.GetPreview(slot);
                if (p == null) return;
                var old = Read(slot);
                var run = new Run { Complete = true, Rows = { Row.Latest(p) } };
                if (history != null)
                    foreach (var entry in history)
                    {
                        if (entry == null) return;
                        var row = new Row { Ticks = entry.saveDateTime.Ticks, Day = entry.dayCount,
                            Credit = entry.credit, Auto = entry.isAutosave, File = entry.file, Quick = QuickMark.Has(entry.saveDateTime) };
                        if (row.File != row.HistoryName(slot)) { old.Complete = false; return; }
                        run.Rows.Add(row);
                    }
                var previous = new Dictionary<long, Row>();
                foreach (var row in old.Rows) previous[row.Ticks] = row;
                foreach (var row in run.Rows)
                    if (previous.TryGetValue(row.Ticks, out var known) && row.Day == known.Day && row.Credit == known.Credit)
                    {
                        row.Details = known.Details;
                        row.Quick |= known.Quick;
                    }
                Persist(slot, run);
            }
            catch (Exception e) { Warn(e); }
        }

        internal static Row Loaded(int slot)
        {
            var file = NewGameData.Instance?.saveFile;
            var run = Current(slot);
            return string.IsNullOrEmpty(file) ? run.Head : run.Rows.Find(r => r.File == file);
        }

        internal static void RepairLoaded(PlayerStore store, int day)
        {
            try
            {
                int slot = store.saveSlotId;
                var row = Loaded(slot);
                if (row != null && row.Day == day && row.Details == null &&
                    LegacyEvidence.TryRead(store, day, new DateTime(row.Ticks), out var details))
                {
                    row.Quick = true;
                    row.Details = details;
                    Persist(slot, Read(slot));
                }
            }
            catch (Exception e) { Warn(e); }
        }

        internal static bool FindLastQuick(int slotId, out string file)
        {
            var found = Current(slotId).Rows.Find(row => row.Quick);
            file = found?.File;
            return found != null;
        }

        internal static int Keep(int limit, int count, bool complete)
        {
            return !complete || limit <= 0 ? int.MaxValue : Math.Max(limit, count - 1);
        }
    }

    [HarmonyPatch(typeof(SavePreviewData), nameof(SavePreviewData.CloneForSlot))]
    internal static class CopyRunDetails
    {
        private static void Prefix() { }
        private static void Postfix(SavePreviewData __instance, SavePreviewData __result, bool __runOriginal)
        {
            if (__runOriginal) QuickHistory.Copy(__instance, __result);
        }
    }

    [HarmonyPatch(typeof(SaveUIManager), nameof(SaveUIManager.RemoveCacheEntry))]
    internal static class RemoveRunDetails
    {
        private static void Prefix() { }
        private static void Postfix(int __0, bool __runOriginal)
        {
            if (__runOriginal) QuickHistory.Remove(__0);
        }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.SaveGame))]
    internal static class Retention
    {
        [ThreadStatic] internal static Write Current;

        internal sealed class Write
        {
            internal Write Parent;
            internal int Slot, Total = int.MaxValue;
            internal bool Earlier, Replace, Auto, IndexInvalidated;
            internal bool Cleaning = true;
            internal QuickHistory.Run Run;
        }

        private static void Prefix(PlayerStore __instance, ref bool ___loadedEarlierDay, bool __runOriginal, out Write __state)
        {
            __state = null;
            if (!__runOriginal || !QuickHistory.Handles()) return;
            LegacyMigration.Shutdown();
            var write = new Write { Parent = Current, Slot = __instance.saveSlotId, Earlier = ___loadedEarlierDay, Auto = __instance.IsAutosaving };
            Current = __state = write;
            // On success the game clears this flag. On failure restore the entry state below.
            if (ReferenceEquals(__instance, QuickSave.Writing)) ___loadedEarlierDay = true;
            try
            {
                write.Run = QuickHistory.Current(write.Slot);
                if (write.IndexInvalidated) write.Run.Complete = false;
                write.Replace = !___loadedEarlierDay && write.Run.Head?.Auto == true;
                write.Total = QuickHistory.Keep(SaveSettings.CurrentLimit(), write.Run.Rows.Count, write.Run.Complete);
            }
            catch (Exception e) { QuickHistory.Warn(e); }
        }

        private static void Finalizer(PlayerStore __instance, ref bool ___loadedEarlierDay, Write __state, bool __runOriginal, Exception __exception)
        {
            if (__state == null) return;
            Current = __state.Parent;
            if (!__runOriginal || __exception != null || !__instance.LastSaveWritten)
            {
                ___loadedEarlierDay = __state.Earlier;
                if (__state.Run != null) __state.Run.Complete = false;
                return;
            }
            if (ReferenceEquals(__instance, QuickSave.Writing)) QuickSave.Committed = true;
            try
            {
                int slot = __state.Slot;
                if (__state.Run == null || slot != __instance.saveSlotId) return;
                var p = SaveUIManager.GetPreview(slot);
                if (p == null) { __state.Run.Complete = false; return; }
                var row = QuickHistory.Row.Latest(p);
                if (row.Quick) row.Details = QuickSave.Details;
                __state.Run.Advance(slot, row, __state.Replace, __state.Total);
                QuickHistory.Persist(slot, __state.Run);
            }
            catch (Exception e) { QuickHistory.Warn(e); }
        }
    }

    [HarmonyPatch(typeof(ModHook), "FireOnGameSaving")]
    internal static class SavingCallbacks
    {
        // Other mods querying the game option from OnGameSaving must see its normal value.
        private static void Prefix()
        {
            if (Retention.Current != null) Retention.Current.Cleaning = false;
        }

        private static void Postfix()
        {
            if (Retention.Current != null) Retention.Current.Cleaning = true;
        }
    }

    // An index read or write can trigger a rebuild inside SaveGame itself. The game
    // invalidates the preview cache before scanning all slots. Drop the pending limit
    // so that the current slot's allowance cannot be applied to those other slots.
    [HarmonyPatch(typeof(SaveUIManager), nameof(SaveUIManager.InvalidateCache))]
    internal static class InvalidateSaveCount
    {
        private static void Prefix()
        {
            var write = Retention.Current;
            if (write == null) return;
            write.IndexInvalidated = true;
            // Index repair can also start during the preview write, after GenerateData.
            write.Cleaning = true;
            write.Total = int.MaxValue;
            if (write.Run != null) write.Run.Complete = false;
        }
    }

    [HarmonyPatch(typeof(EmporiumOption), nameof(EmporiumOption.SaveHistoryDays), MethodType.Getter)]
    internal static class SaveHistoryLimit
    {
        private static void Prefix() { }
        private static void Postfix(ref int __result, bool __runOriginal)
        {
            var write = Retention.Current;
            if (!__runOriginal || !QuickHistory.Handles()) return;
            // Leave the actual option visible to OnGameSaving subscribers.
            if (write != null && !write.Cleaning) return;
            // No counted save is active during discovery or index recovery.
            if (write == null || write.Total == int.MaxValue) __result = int.MaxValue;
            // A manual save reserves one place for the new main file itself. A timed
            // save takes the returned number as the history count without subtracting one.
            else __result = write.Total - (write.Auto ? 1 : 0);
        }
    }
}
