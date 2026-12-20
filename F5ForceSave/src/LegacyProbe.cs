using System;
using HarmonyLib;

namespace F5ForceSave
{
    internal enum ProbeStatus { Matched, Skipped, Failed, Unsafe }

    internal static class LegacyProbe
    {
        internal sealed class ProbeFrame
        {
            internal PlayerStore Root;
            internal StoreStation Station;
            internal bool Unsafe, ExpectingRoot;
        }

        [ThreadStatic] private static ProbeFrame current;
        internal static ProbeFrame Current { get { return current; } }

        internal static bool GuardsReady()
        {
            try
            {
                // Check the runtime constant. A direct reference would inline the compile-time version.
                return ModReflect.GetStatic<string>(typeof(PlayerStore), "GAME_VERSION") == "1.0.1.5" &&
                    LegacyIndex.Registered(typeof(PlayerStore).GetConstructor(Type.EmptyTypes), typeof(LegacyStoreCtorPatch)) &&
                    LegacyIndex.Registered(AccessTools.PropertyGetter(typeof(PlayerStore), "Instance"), typeof(LegacyPlayerGetterPatch)) &&
                    StationReady() &&
                    LegacyIndex.Registered(AccessTools.DeclaredMethod(typeof(CommissaryData), "RestockTypes"), typeof(LegacyRestockPatch));
            }
            catch (Exception) { return false; }
        }

        private static bool StationReady()
        {
            var getter = AccessTools.PropertyGetter(typeof(StoreStation), "Instance");
            if (!LegacyIndex.Registered(getter, typeof(LegacyStationGetterPatch))) return false;
            int verified = 0;
            foreach (var entry in Harmony.GetPatchInfo(getter).Postfixes)
                if (entry.PatchMethod.DeclaringType == typeof(LegacyStationGetterPatch) &&
                    entry.PatchMethod.Name == "Postfix") verified++;
            return verified == 1;
        }

        internal static ProbeStatus Read(IndexedSave item, out SaveDetails.Record record)
        {
            record = null;
            if (item != null) item.VerifiedNonF5 = false;
            if (current != null) { current.Unsafe = true; return ProbeStatus.Unsafe; }
            if (item == null || item.Slot < 0 || item.DayCount <= 0 || item.Time.Year <= 1 ||
                (item.IsPreview ? item.File != null : !LegacyIndex.ValidHistoryName(item.Slot, item.File, item.DayCount, item.Time)))
                return ProbeStatus.Skipped;
            if (!GuardsReady() || LegacyIndex.Current != null) return ProbeStatus.Unsafe;
            var frame = new ProbeFrame();
            try
            {
                string leaf = item.IsPreview ? SaveFiles.Slot(item.Slot) : item.File;
                if (!SaveFiles.IsSaveFileIntact(SaveFiles.AbsolutePath(leaf), out _)) return ProbeStatus.Failed;
                var d = NewGameData.Instance;
                if (d == null) return ProbeStatus.Unsafe;
                var player = ModReflect.GetStatic(typeof(PlayerStore), "instance");
                var station = ModReflect.GetStatic(typeof(StoreStation), "instance");
                int oldSlot = d.saveSlot;
                string oldFile = d.saveFile;
                bool oldMenu = d.isInMainMenu, oldOrigin = d.isLoadFromMainMenu;
                PlayerStore store = null;
                bool targetOk = false;
                try
                {
                    d.saveSlot = item.Slot;
                    d.saveFile = item.IsPreview ? null : item.File;
                    current = frame;
                    try
                    {
                        frame.ExpectingRoot = true;
                        try { store = PlayerStore.PreLoadStore(); }
                        finally { frame.ExpectingRoot = false; }
                        // A missing history file causes the game to clear saveFile and load the slot instead.
                        targetOk = ReferenceEquals(d, NewGameData.Instance) && d.saveSlot == item.Slot &&
                            (item.IsPreview ? d.saveFile == null : string.Equals(d.saveFile, item.File, StringComparison.Ordinal));
                        if (targetOk && store != null && ReferenceEquals(store, frame.Root) && !frame.Unsafe)
                        {
                            // Use the game's second load action with a private destination for this read.
                            frame.Station = new StoreStation { dayCounter = -1 };
                            var closure = ModReflect.New("PlayerStore+<>c__DisplayClass271_0");
                            ModReflect.Set(closure, "loadFile", leaf);
                            ModReflect.Call(closure, "<LoadGame>b__1");
                            targetOk = d.saveSlot == item.Slot && d.saveFile == item.File;
                        }
                    }
                    catch (Exception) { targetOk = false; }
                    finally { current = null; }
                }
                finally
                {
                    if (d != null)
                    {
                        d.saveSlot = oldSlot;
                        d.saveFile = oldFile;
                        d.isInMainMenu = oldMenu;
                        d.isLoadFromMainMenu = oldOrigin;
                    }
                }

                if (frame.Unsafe || d == null || !ReferenceEquals(d, NewGameData.Instance) ||
                    !ReferenceEquals(player, ModReflect.GetStatic(typeof(PlayerStore), "instance")) ||
                    !ReferenceEquals(station, ModReflect.GetStatic(typeof(StoreStation), "instance")) ||
                    (frame.Root != null && (ReferenceEquals(frame.Root, player) || frame.Root.GetStoreInventory() != null)) ||
                    (store != null && !ReferenceEquals(store, frame.Root))) return ProbeStatus.Unsafe;
                if (!targetOk || store == null || frame.Station == null) return ProbeStatus.Failed;
                if (!item.Matches(store, frame.Station.dayCounter)) return ProbeStatus.Skipped;
                if (LegacyEvidence.TryRead(store, item.DayCount, item.Time, out record)) return ProbeStatus.Matched;
                item.VerifiedNonF5 = LegacyEvidence.ConfirmedNonQuick(store, item.DayCount);
                return ProbeStatus.Skipped;
            }
            catch (Exception) { return ProbeStatus.Unsafe; }
            finally { frame.Root = null; frame.Station = null; }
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

    [HarmonyPatch(typeof(StoreStation), nameof(StoreStation.Instance), MethodType.Getter)]
    internal static class LegacyStationGetterPatch
    {
        private static bool Prefix(bool __runOriginal, ref StoreStation __result)
        {
            var frame = LegacyProbe.Current;
            if (frame?.Station == null) return __runOriginal;
            if (!__runOriginal) frame.Unsafe = true;
            else __result = frame.Station;
            return false;
        }

        // A prior veto can skip the prefix. Verify the actual destination before the load action receives it.
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(StoreStation __result)
        {
            var frame = LegacyProbe.Current;
            if (frame?.Station == null || ReferenceEquals(__result, frame.Station)) return;
            frame.Unsafe = true;
            throw new InvalidOperationException("unexpected StoreStation destination during preload");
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
