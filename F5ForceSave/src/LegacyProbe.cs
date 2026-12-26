using System;
using HarmonyLib;

namespace F5ForceSave
{
    internal static class LegacyProbe
    {
        internal sealed class ProbeFrame
        {
            internal PlayerStore Root;
            internal bool Unsafe, ExpectingRoot;
        }

        [ThreadStatic] private static ProbeFrame current;
        internal static ProbeFrame Current { get { return current; } }

        internal static SaveDetails.Record Read(int slot, QuickHistory.Row item)
        {
            var data = NewGameData.Instance;
            if (data == null || current != null || item.Auto) return null;
            int oldSlot = data.saveSlot;
            string oldFile = data.saveFile;
            bool menu = data.isInMainMenu, origin = data.isLoadFromMainMenu;
            try
            {
                data.saveSlot = slot;
                data.saveFile = item.File;
                current = new ProbeFrame { ExpectingRoot = true };
                var store = PlayerStore.PreLoadStore();
                if (store == null || current.Unsafe || !ReferenceEquals(store, current.Root) ||
                    data.saveSlot != slot || data.saveFile != item.File || store.playerCash != item.Credit ||
                    store.savedByAutosave) return null;
                return LegacyEvidence.TryRead(store, item.Day, new DateTime(item.Ticks), out var details) ? details : null;
            }
            finally
            {
                current = null;
                data.saveSlot = oldSlot;
                data.saveFile = oldFile;
                data.isInMainMenu = menu;
                data.isLoadFromMainMenu = origin;
            }
        }
    }

    // ES3 fills the fields after construction. The normal constructor changes the menu flag and
    // creates a live grid. These prefixes affect just the synchronous read above, never a game load.
    [HarmonyPatch(typeof(PlayerStore), MethodType.Constructor, new Type[] {})]
    internal static class LegacyStoreCtorPatch
    {
        private static bool Prefix(PlayerStore __instance, bool __runOriginal)
        {
            var frame = LegacyProbe.Current;
            if (frame == null) return __runOriginal;
            if (!__runOriginal || !frame.ExpectingRoot || frame.Root != null || __instance == null)
            {
                frame.Unsafe = true;
                throw new InvalidOperationException("unexpected PlayerStore constructor during preload");
            }
            frame.ExpectingRoot = false;
            frame.Root = __instance;
            __instance.storeState = (PlayerStore.StoreState)(-1);
            __instance.lastAfterhourOutingDay = -1;
            __instance.saveSlotId = -1;
            __instance.modData = null;
            return false;
        }
    }

    // The singleton getter can construct and publish a store before ES3 requests the root.
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.Instance), MethodType.Getter)]
    internal static class LegacyPlayerGetterPatch
    {
        private static bool Prefix(bool __runOriginal)
        {
            var frame = LegacyProbe.Current;
            if (!__runOriginal || frame == null || PlayerStore.HasInstance) return __runOriginal;
            frame.Unsafe = true;
            throw new InvalidOperationException("unexpected PlayerStore initialization during preload");
        }
    }

    [HarmonyPatch(typeof(CommissaryData), "RestockTypes")]
    internal static class LegacyRestockPatch
    {
        private static bool Prefix(bool __runOriginal)
        {
            return __runOriginal && LegacyProbe.Current?.Root == null;
        }
    }
}
