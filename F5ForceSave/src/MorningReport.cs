using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace F5ForceSave
{
    // The game restores its own report. Supply lines only for pre-1.0.2 saves.
    internal static class MorningReport
    {
        private const string DataOwner = "F5ForceSave";
        private const string DataKey = "report.lastMorning";
        private sealed class SavedReport
        {
            public int Day { get; set; }
            public List<string> Lines { get; set; }
        }

        internal static void ReadLegacy(PlayerStore store, int day)
        {
            if (store.morningReportShown || store.shownNightLogs?.Count > 0) return;
            string json = ModHelper.GetModData(DataOwner, DataKey, "");
            if (string.IsNullOrEmpty(json)) return;
            try
            {
                SavedReport saved = JsonConvert.DeserializeObject<SavedReport>(json, new JsonSerializerSettings {
                    TypeNameHandling = TypeNameHandling.None, MetadataPropertyHandling = MetadataPropertyHandling.Ignore
                });
                if (saved == null || saved.Day != day || saved.Lines == null || saved.Lines.Count == 0) return;
                store.shownNightLogs = saved.Lines;
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "restoring morning report text failed: " + e);
            }
        }
    }

}
