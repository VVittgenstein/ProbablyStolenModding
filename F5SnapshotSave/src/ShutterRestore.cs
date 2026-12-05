using HarmonyLib;
using UnityEngine;

namespace F5SnapshotSave
{
    internal static class ShutterRestore
    {
        private static StoreShutterButton moving;
        private static bool closing;
        internal static bool InEntry;
        internal static bool SkipMorningReport;

        internal static void Reset()
        {
            moving = null;
            InEntry = false;
            SkipMorningReport = false;
        }

        internal static PlayerStore.StoreState? Certified(PlayerStore.StoreState live, int day, int markerDay, int markerState)
        {
            if (day < 0 || day != markerDay || markerState != (int)live) return null;
            if (live == PlayerStore.StoreState.OPEN || live == PlayerStore.StoreState.CLOSED) return live;
            return null;
        }

        internal static PlayerStore.StoreState? ReadState(PlayerStore.StoreState live, int day)
        {
            const string owner = "F5ForceSave";
            int markerDay = ModHelper.GetModDataInt(owner, "save.day", -1);
            int markerState = ModHelper.GetModDataInt(owner, "save.state", -1);
            bool haveDay = ModHelper.HasModData(owner, "save.day");
            bool haveState = ModHelper.HasModData(owner, "save.state");
            if (!haveDay || !haveState)
            {
                int snapDay = ModHelper.GetModDataInt(Snapshot.ModId, "snap.day", -1);
                int snapState = ModHelper.GetModDataInt(Snapshot.ModId, "snap.state", -1);
                if ((!haveDay || markerDay == snapDay) && (!haveState || markerState == snapState))
                    return Certified(live, day, snapDay, snapState);
                return null;
            }
            return Certified(live, day, markerDay, markerState);
        }

        internal static void Observe(StoreShutterButton door, bool isClosed)
        {
            moving = door;
            closing = isClosed;
        }

        internal static bool Busy()
        {
            var door = moving;
            if (door == null || !ReferenceEquals(door, StoreShutterButton.Instance)) return false;
            if (door.shutterGameObject == null || door.blockerGameObject == null) return true;
            if (door.shutterGameObject.transform.position != (closing ? door.startPosition : door.endPosition) ||
                door.blockerGameObject.transform.localPosition != (closing ? door.blockerStartPosition : door.blockerEndPosition))
                return true;
            moving = null;
            return false;
        }

        internal static void OpenView(StoreShutterButton door, ref bool isClosed)
        {
            if (!PlayerStore.HasInstance || PlayerStore.Instance.storeState != PlayerStore.StoreState.OPEN ||
                door.shutterGameObject == null || door.blockerGameObject == null || door.blockerMaskObject == null) return;
            door.shutterGameObject.transform.position = door.endPosition;
            door.blockerGameObject.transform.localPosition = door.blockerEndPosition;
            door.blockerMaskObject.gameObject.SetActive(false);
            isClosed = false;
        }
    }

    [HarmonyPatch(typeof(StoreShutterButton), nameof(StoreShutterButton.ToggleShutterDoor))]
    internal static class ObserveDoorToggle
    {
        private static void Prefix() { }
        private static void Postfix(StoreShutterButton __instance, bool ___isClosed, bool __runOriginal)
        {
            if (__runOriginal && ReferenceEquals(__instance, StoreShutterButton.Instance) && __instance.shutterGameObject != null && QuickHistory.Handles())
                ShutterRestore.Observe(__instance, ___isClosed);
        }
    }

    [HarmonyPatch(typeof(StoreShutterButton), nameof(StoreShutterButton.ForceImmediateClose))]
    internal static class EndDoorMovement
    {
        private static void Prefix() { }
        private static void Postfix(StoreShutterButton __instance, bool __runOriginal)
        {
            if (__runOriginal && ReferenceEquals(__instance, StoreShutterButton.Instance) && QuickHistory.Handles()) ShutterRestore.Observe(null, true);
        }
    }
}
