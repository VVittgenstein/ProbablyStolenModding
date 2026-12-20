using HarmonyLib;

namespace F5SnapshotSave
{
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.SaveGame))]
    internal static class LegacySaveActivityPatch
    {
        private static void Prefix(bool __runOriginal, out int __state)
        {
            __state = 0;
            if (!__runOriginal) return;
            __state = ++LegacyMigration.SaveDepth;
            LegacyMigration.InvalidateRun();
        }

        private static void Finalizer(int __state)
        {
            if (__state > 0 && __state == LegacyMigration.SaveDepth) LegacyMigration.SaveDepth--;
        }
    }

    [HarmonyPatch(typeof(MainMenuUIController), nameof(MainMenuUIController.StartNewGameClick))]
    internal static class LegacyMenuTransitionPatch
    {
        private static void Prefix(bool __runOriginal)
        {
            if (__runOriginal) LegacyMigration.MenuTransition();
        }
    }
}
