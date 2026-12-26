using HarmonyLib;
using UnityEngine;

namespace F5ForceSave
{
    internal static class ShutterRestore
    {
        private static StoreShutterButton moving;
        private static bool closing;
        internal static void Reset() { moving = null; }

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
