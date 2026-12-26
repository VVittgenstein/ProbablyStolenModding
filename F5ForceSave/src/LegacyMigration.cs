using System;
using System.Collections.Generic;
using UnityEngine;

namespace F5ForceSave
{
    internal sealed class MigrationSession
    {
        internal CustomUIWindow Parent, Window;
        internal GameObject Blocker, Selection;
        internal string Layer;
        internal int Done, Updated, Failed;
        internal bool Started;
        internal bool Finished { get { return Started && Done >= Items.Count; } }
        internal readonly List<KeyValuePair<int, QuickHistory.Row>> Items = new List<KeyValuePair<int, QuickHistory.Row>>();
    }

    internal static class LegacyMigration
    {
        private static MigrationSession current;
        internal static bool Active { get { return current != null; } }

        internal static void Open(CustomUIWindow parent)
        {
            if (Active || QuickLoad.Pending || QuickSave.InProgress || ExitSave.Leaving) return;
            var s = current = new MigrationSession { Parent = parent, Layer = parent.layerId };
            try
            {
                s.Window = LegacyMigrationUi.Show(s);
                LegacyMigrationUi.Render(s);
            }
            catch (Exception e) { QuickHistory.Warn(e); Shutdown(); }
        }

        internal static void Start(MigrationSession s)
        {
            if (current != s || s.Started) return;
            try
            {
                foreach (int slot in SaveUIManager.GetOrderedSlotIds())
                    foreach (var row in QuickHistory.Current(slot).Rows)
                        if (!row.Auto && row.Details == null) s.Items.Add(new KeyValuePair<int, QuickHistory.Row>(slot, row));
                s.Started = true;
                LegacyMigrationUi.Render(s);
            }
            catch (Exception e) { QuickHistory.Warn(e); Shutdown(); }
        }

        internal static bool Tick()
        {
            var s = current;
            if (s == null) return false;
            if (!s.Parent.IsVisible || !s.Window.IsAlive || NewGameData.Instance == null)
            {
                Shutdown();
                return true;
            }
            if (!s.Started || s.Finished) return true;
            var pair = s.Items[s.Done++];
            try
            {
                var row = pair.Value;
                var details = LegacyProbe.Read(pair.Key, row);
                if (details != null && s == current)
                {
                    var run = QuickHistory.Current(pair.Key);
                    if (run.Rows.Contains(row))
                    {
                        bool marked = row.Quick;
                        row.Quick = true;
                        row.Details = details;
                        if (QuickHistory.Persist(pair.Key, run)) s.Updated++;
                        else
                        {
                            row.Quick = marked;
                            row.Details = null;
                            s.Failed++;
                        }
                    }
                }
            }
            catch (Exception e) { s.Failed++; QuickHistory.Warn(e); }
            if (s == current) LegacyMigrationUi.Render(s);
            return true;
        }

        internal static void Cancel(MigrationSession s) { if (s == current) Shutdown(); }

        internal static void Closed(MigrationSession s)
        {
            if (s != current) return;
            current = null;
            LegacyMigrationUi.Release(s);
        }

        internal static void Shutdown()
        {
            var s = current;
            if (s == null) return;
            Closed(s);
            if (s.Window != null && s.Window.IsAlive && CustomUIManager.Instance != null)
                CustomUIManager.Instance.CloseWindow(s.Window.id);
        }
    }
}
