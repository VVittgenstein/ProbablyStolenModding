using System;
using HarmonyLib;

namespace F5SnapshotSave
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
                // Read the running game's constant, not the value inlined by the C# compiler.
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
            return LegacyIndex.Registered(getter, typeof(LegacyStationGetterPatch)) &&
                LegacyIndex.RegisteredPostfix(getter, typeof(LegacyStationGetterPatch));
        }

        internal static ProbeStatus Read(IndexedSave item, out SaveDetails.Record record)
        {
            record = null;
            if (item != null) item.VerifiedNonQuick = false;
            if (current != null)
            {
                current.Unsafe = true;
                return ProbeStatus.Unsafe;
            }
            if (LegacyIndex.Current != null || !GuardsReady()) return ProbeStatus.Unsafe;
            if (item == null || item.Slot < 0 || item.Time.Year <= 1 || item.DayCount <= 0 ||
                (!item.IsPreview && !LegacyIndex.ValidHistoryName(item.Slot, item.File, item.DayCount, item.Time)))
                return ProbeStatus.Skipped;

            var frame = new ProbeFrame();
            try
            {
                var d = NewGameData.Instance;
                if (d == null) return ProbeStatus.Unsafe;
                string leaf = item.IsPreview ? SaveFiles.Slot(item.Slot) : item.File;
                if (!SaveFiles.IsSaveFileIntact(SaveFiles.AbsolutePath(leaf), out _)) return ProbeStatus.Failed;
                object running = ModReflect.GetStatic(typeof(PlayerStore), "instance");
                object station = ModReflect.GetStatic(typeof(StoreStation), "instance");
                int oldSlot = d.saveSlot;
                string oldFile = d.saveFile;
                bool oldMenu = d.isInMainMenu, oldOrigin = d.isLoadFromMainMenu;
                string target = item.IsPreview ? null : item.File;
                PlayerStore store = null;
                bool targetOk = false;
                try
                {
                    d.saveSlot = item.Slot;
                    d.saveFile = target;
                    current = frame;
                    try
                    {
                        frame.ExpectingRoot = true;
                        try { store = PlayerStore.PreLoadStore(); }
                        finally { frame.ExpectingRoot = false; }
                        // ResolveLoadFile clears saveFile on fallback to the latest save.
                        targetOk = ReferenceEquals(NewGameData.Instance, d) && d.saveSlot == item.Slot &&
                            string.Equals(d.saveFile, target, StringComparison.Ordinal);
                        if (targetOk && store != null && ReferenceEquals(store, frame.Root) && !frame.Unsafe)
                        {
                            // Use the same station reader as LoadGame with a private destination.
                            frame.Station = new StoreStation { dayCounter = -1 };
                            var closure = ModReflect.New("PlayerStore+<>c__DisplayClass271_0");
                            ModReflect.Set(closure, "loadFile", leaf);
                            ModReflect.Call(closure, "<LoadGame>b__1");
                            targetOk = d.saveSlot == item.Slot && d.saveFile == target;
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

                if (frame.Unsafe || d == null || !ReferenceEquals(NewGameData.Instance, d) ||
                    !ReferenceEquals(running, ModReflect.GetStatic(typeof(PlayerStore), "instance")) ||
                    !ReferenceEquals(station, ModReflect.GetStatic(typeof(StoreStation), "instance")) ||
                    (frame.Root != null && (ReferenceEquals(frame.Root, running) || frame.Root.GetStoreInventory() != null)) ||
                    (store != null && !ReferenceEquals(store, frame.Root)))
                    return ProbeStatus.Unsafe;
                if (!targetOk || store == null || frame.Station == null) return ProbeStatus.Failed;
                if (!item.MatchesStore(store, frame.Station.dayCounter)) return ProbeStatus.Skipped;
                if (LegacyEvidence.TryRead(store, item.DayCount, item.Time, out record)) return ProbeStatus.Matched;
                item.VerifiedNonQuick = LegacyEvidence.ConfirmedNonQuick(store, item.DayCount);
                return ProbeStatus.Skipped;
            }
            catch (Exception) { return ProbeStatus.Unsafe; }
            finally { frame.Root = null; frame.Station = null; }
        }
    }

    [HarmonyPatch(typeof(StoreStation), nameof(StoreStation.Instance), MethodType.Getter)]
    internal static class LegacyStationGetterPatch
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(bool __runOriginal, ref StoreStation __result)
        {
            var frame = LegacyProbe.Current;
            if (frame?.Station == null) return __runOriginal;
            if (!__runOriginal) { frame.Unsafe = true; return false; }
            __result = frame.Station;
            return false;
        }

        // A different prefix can skip the getter before our prefix runs.
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(StoreStation __result)
        {
            var frame = LegacyProbe.Current;
            if (frame?.Station == null || ReferenceEquals(__result, frame.Station)) return;
            frame.Unsafe = true;
            throw new InvalidOperationException("unexpected station destination during preload");
        }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.Instance), MethodType.Getter)]
    internal static class LegacyPlayerGetterPatch
    {
        // A callback before the first deserialized object must never publish it as the singleton.
        private static void Prefix(bool __runOriginal)
        {
            var frame = LegacyProbe.Current;
            if (frame == null || !__runOriginal || PlayerStore.HasInstance) return;
            frame.Unsafe = true;
            throw new InvalidOperationException("unexpected PlayerStore singleton creation during preload");
        }
    }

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
            // ES3 will populate the persisted fields. Avoid constructing a live inventory in the scene.
            frame.Root = __instance;
            frame.ExpectingRoot = false;
            __instance.storeState = (PlayerStore.StoreState)(-1);
            __instance.lastAfterhourOutingDay = -1;
            __instance.saveSlotId = -1;
            __instance.modData = null;
            return false;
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
