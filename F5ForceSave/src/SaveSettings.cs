using System;
using System.Collections.Generic;

namespace F5ForceSave
{
    internal static partial class SaveSettings
    {
        internal const string Section = "存档 / Saves / Сохранения";
        internal const string CountKey = "recent_save_limit";
        internal const string SnapshotKey = "customer_snapshot";
        internal const string SleepKey = "save_before_sleep";
        internal const string ExitKey = "save_on_exit";
        internal const string MigrationActionId = "migrate_legacy_saves";
        private const string Service = "EnableCustomerSnapshot.v1";
        private const string SaveKeyMigrated = "additional_save_key_migrated_v2";
        private static ConfigEntry<int> count;
        private static ConfigEntry<bool> sleep, exit, snapshot;
        internal static bool SaveBeforeSleep { get { return sleep?.Value ?? false; } }
        internal static bool SaveOnExit { get { return exit?.Value ?? false; } }
        internal static bool Snapshots { get { return snapshot?.Value ?? false; } }
        internal static int CurrentLimit() { return count?.Value ?? 0; }

        // SaveHistoryDays is the cleanup allowance while this mod runs. Convert both
        // legacy profiles using the underlying option, including before the options scene.
        private static int GameLimit()
        {
            var options = EmporiumOption.Instance;
            int days = options != null ? options.saveHistoryDays :
                ES3.Load<int>("saveHistoryDays", EmporiumOption.SAVE_HISTORY_DAYS_DEFAULT);
            return Math.Max(1, Math.Min(EmporiumOption.SAVE_HISTORY_DAYS_MAX, days));
        }

        internal static int ConvertLimit(Dictionary<string, string> values, int game, int fallback)
        {
            if (values == null) return fallback;
            bool limited = true, match = true;
            int manual = game;
            bool hasLimit = values.TryGetValue("limit_manual_saves", out var l);
            bool hasMatch = values.TryGetValue("manual_limit_match_game", out var m);
            bool hasCount = values.TryGetValue("manual_save_limit", out var n);
            if (!hasLimit && !hasMatch && !hasCount) return fallback;
            if (hasLimit && (!bool.TryParse(l, out limited) || !limited)) return 0;
            if (hasMatch && !bool.TryParse(m, out match)) return 0;
            if (!match && hasCount && (!int.TryParse(n, out manual) || manual < 1 || manual > 100)) return 0;
            int sum = game + (match ? game : manual);
            return sum > 100 ? 0 : sum;
        }

        internal static void Load()
        {
            var config = ModHelper.GetConfig(F5ForceSaveMod.ModId);
            // Look only at this mod's loaded settings. Defining the old keys would create obsolete UI rows.
            var raw = ModReflect.Get<Dictionary<string, string>>(config, "rawValues");
            count = config.Define(CountKey, 10, Section, Text.CountSettingLabel, 0, 100, Text.CountSettingTooltip);
            snapshot = config.Define(SnapshotKey, false, Section, Text.SnapshotLabel, Text.SnapshotTooltip);
            sleep = config.Define(SleepKey, false, Section, Text.SleepSettingLabel, Text.SleepSettingTooltip);
            exit = config.Define(ExitKey, false, Section, Text.ExitSettingLabel, Text.ExitSettingTooltip);
            DefinePerformance(config);
            if (raw != null && !raw.ContainsKey(CountKey))
            {
                // The loader may initialize before the options scene. Read the game's own
                // setting only for a legacy profile, never its save index or history.
                if (raw.ContainsKey("limit_manual_saves") || raw.ContainsKey("manual_limit_match_game") || raw.ContainsKey("manual_save_limit"))
                {
                    try
                    {
                        count.Set(ConvertLimit(raw, GameLimit(), 10));
                    }
                    catch (Exception e)
                    {
                        count.Set(0);
                        UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "old limit unavailable, keeping all saves: " + e.Message);
                    }
                }
            }
            // ModConfig preserves unregistered keys on save. Keep this marker out of
            // the settings UI and never normalize a player's later changes on startup.
            if (raw != null && !raw.ContainsKey(SaveKeyMigrated))
            {
                SaveKey.ClearLegacyDuplicate();
                raw[SaveKeyMigrated] = "true";
            }
            config.Save();
        }

        internal static void Expose()
        {
            try { ModHelper.Expose(F5ForceSaveMod.ModId, Service, new Func<Dictionary<string, string>, bool>(Enable)); }
            catch (Exception e) { UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "snapshot service: " + e.Message); }
        }

        internal static void Withdraw()
        {
            try { ModHelper.Expose(F5ForceSaveMod.ModId, Service, null); }
            catch (Exception e) { UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "removing snapshot service: " + e.Message); }
        }

        private static bool Enable(Dictionary<string, string> old)
        {
            if (!QuickHistory.Handles() || snapshot == null || !SnapshotSupport.Available()) return false;
            try
            {
                var config = snapshot.Config;
                if (old != null)
                {
                    bool importedSaveKey = false;
                    foreach (var entry in config.Entries)
                    {
                        if (!old.TryGetValue(entry.Key, out string value) || entry == snapshot) continue;
                        if (entry is ConfigEntry<bool> flag && bool.TryParse(value, out bool enabled)) flag.Set(enabled);
                        if (entry is ConfigEntry<string> key && entry.Choices != null && Array.IndexOf(entry.Choices, value) >= 0)
                        {
                            key.Set(value);
                            if (entry.Key == SaveKey.ConfigKey) importedSaveKey = true;
                        }
                    }
                    // The Plus import is explicit. Check the imported pair only after both entries have been applied.
                    if (importedSaveKey) SaveKey.ClearLegacyDuplicate();
                    count.Set(ConvertLimit(old, GameLimit(), count.Value));
                }
                snapshot.Set(true);
                config.Save();
                return snapshot.Value;
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "importing settings: " + e.Message);
                return false;
            }
        }
    }
}
