namespace F5ForceSave
{
    // Performance lifecycle and settings for the combined mod.
    internal static class Performance
    {
        internal static bool Starting { set { PerfCoordinator.Starting = value; } }
        internal static void Enable() { PerfCoordinator.Enable(); }
        internal static void Disable() { PerfCoordinator.Disable(); }
        internal static void Refresh() { PerfCoordinator.Refresh(); }
    }

    internal static partial class SaveSettings
    {
        internal const string PerfSection = "性能优化 / Performance / Производительность";
        internal const string SoldLoadKey = "opt_sold_load";
        internal const string SoldCompactKey = "opt_sold_compact";
        internal const string EntryOptionsKey = "opt_skip_unchanged_options";
        internal const string EncodeKey = "opt_inventory_encoding";
        internal const string CustomerFieldsKey = "opt_snapshot_fields";
        internal static bool PerformanceEnabled(string key)
        {
            return (ModConfig.Find(F5ForceSaveMod.ModId)?.Get(key) as ConfigEntry<bool>)?.Value ?? true;
        }

        private static readonly ConfigEntry<bool>[] performance = new ConfigEntry<bool>[5];
        private static void BindPerformance(int index, ConfigEntry<bool> entry)
        {
            var old = performance[index];
            if (ReferenceEquals(old, entry)) return;
            if (old != null) old.OnChanged -= PerformanceChanged;
            performance[index] = entry;
            entry.OnChanged += PerformanceChanged;
        }
        private static void PerformanceChanged(bool value) { PerfCoordinator.Refresh(); }

        private static void DefinePerformance(ModConfig config)
        {
            BindPerformance(0, config.Define(SoldLoadKey, true, PerfSection, Text.SoldLoadLabel, Text.SoldLoadTooltip));
            BindPerformance(1, config.Define(SoldCompactKey, true, PerfSection, Text.SoldCompactLabel, Text.SoldCompactTooltip));
            BindPerformance(2, config.Define(EntryOptionsKey, true, PerfSection, Text.EntryOptionsLabel, Text.EntryOptionsTooltip));
            BindPerformance(3, config.Define(EncodeKey, true, PerfSection, Text.EncodeLabel, Text.EncodeTooltip));
            BindPerformance(4, config.Define(CustomerFieldsKey, true, PerfSection, Text.CustomerFieldsLabel, Text.CustomerFieldsTooltip));
        }
    }
}
