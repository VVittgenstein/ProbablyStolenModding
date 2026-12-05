using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace F5ForceSave
{
    // Faucet Filter keeps a controller across scene loads. Treat each selected save as a fresh cache
    // boundary. At the game save boundary, allow its encoder to write material changes from an empty faucet.
    [HarmonyPatch]
    internal static class FaucetFilterCompat
    {
        private const string FilterId = "faucet_filter";
        private const string Fingerprint = "_lastSavedFingerprint";
        private const string StateUnknown = "_faucetStateUnknown";
        private static bool reported;

        [HarmonyPrefix]
        [HarmonyPatch(typeof(ModHook), "FireOnGameLoadedLate")]
        private static void BeforeLoad() { }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(ModHook), "FireOnGameLoadedLate")]
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterLoad(MethodBase __originalMethod, bool __runOriginal)
        {
            if (!__runOriginal) return;
            try
            {
                if (!ModHelper.IsModRunning(FilterId))
                    return;
                if (SnapshotOwnsHook(Harmony.GetPatchInfo(__originalMethod)?.Postfixes, nameof(AfterLoad)))
                    return;
                Type entry = EntryType();
                object controller = ModReflect.GetStatic(entry, "Controller");
                if (controller == null)
                    return;

                InvalidateFingerprint(controller);
                if (string.IsNullOrEmpty(ModHelper.GetModData(FilterId, "state")))
                {
                    ModReflect.Set(controller, "_lastSavedJson", null);
                    ModReflect.Set(controller, StateUnknown, true);
                }

                Type controllerType = controller.GetType();
                if (ModReflect.GetStatic(controllerType, "_memStore") != null)
                    ModReflect.SetStatic(controllerType, "_memStore", null);
            }
            catch (Exception error)
            {
                Report(error);
            }
        }

        [HarmonyPrefix]
        [HarmonyPriority(Priority.High)]
        [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.SaveGame))]
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeSave(PlayerStore __instance, MethodBase __originalMethod, bool __runOriginal)
        {
            if (!__runOriginal) return;
            try
            {
                if (!ModHelper.IsModRunning(FilterId) || !PlayerStore.HasInstance ||
                    !ReferenceEquals(__instance, PlayerStore.Instance) || EmporiumEntry.Instance == null)
                    return;
                var patches = Harmony.GetPatchInfo(__originalMethod)?.Prefixes;
                if (SnapshotOwnsHook(patches, nameof(BeforeSave)))
                    return;
                Type entry = EntryType();
                object controller = ModReflect.GetStatic(entry, "Controller");
                if (controller == null || !ModReflect.Get<bool>(controller, "_built") ||
                    !ReferenceEquals(ModReflect.Get(controller, "_entry"), EmporiumEntry.Instance))
                    return;

                if (ModReflect.Get<bool>(controller, StateUnknown) && HasPersistentState(controller))
                {
                    InvalidateFingerprint(controller);
                    ModReflect.Set(controller, StateUnknown, false);
                }

                // A partial installation can already have the save prefix even while its batch is incomplete.
                object instance = ModReflect.GetStatic(entry, "Instance");
                if (instance != null && !ModReflect.Get<bool>(instance, "_waterPatched") && !HasFaucetSavePrefix(patches))
                {
                    ModReflect.Call(controller, "Save", Type.EmptyTypes);
                    ModReflect.Call(controller, "OnGameSaved", Type.EmptyTypes);
                }
            }
            catch (Exception error)
            {
                Report(error);
            }
        }

        private static Type EntryType()
        {
            return ModReflect.FindType("FaucetFilter.ModEntry") ??
                throw new MissingMemberException("FaucetFilter.ModEntry");
        }

        private static void InvalidateFingerprint(object controller)
        {
            if (ModReflect.Get<string>(controller, Fingerprint) != null)
                ModReflect.Set(controller, Fingerprint, null);
        }

        private static bool HasPersistentState(object controller)
        {
            return ModReflect.Get<int>(controller, "_upgradeLevel") > 1 ||
                ModReflect.Get<int>(controller, "_extraPurifiers") > 0 ||
                HasEntries(ModReflect.Get(controller, "_matProgress")) ||
                HasEntries(ModReflect.Get(controller, "_recovered")) ||
                ModReflect.Get<int>(controller, "_chlorineUl") > 0 ||
                ModReflect.Get<int>(controller, "_scannerUid") != 0;
        }

        private static bool HasEntries(object value)
        {
            return value is IDictionary entries && entries.Count > 0;
        }

        private static bool HasFaucetSavePrefix(IEnumerable<Patch> patches)
        {
            if (patches == null)
                return false;
            foreach (var patch in patches)
            {
                if (patch.owner == "faucet.filter" && patch.PatchMethod.Name == "SaveGame_Prefix" &&
                    patch.PatchMethod.DeclaringType?.FullName == "FaucetFilter.Patches")
                    return true;
            }
            return false;
        }

        private static void Report(Exception error)
        {
            if (reported)
                return;
            reported = true;
            Debug.LogWarning(F5ForceSaveMod.LogPrefix + "Faucet Filter compatibility could not complete a save or load step: " + error.Message);
        }

        private static bool SnapshotOwnsHook(IEnumerable<Patch> patches, string method)
        {
            if (patches == null || !ModHelper.IsModRunning("F5SnapshotSave") ||
                GameObject.Find("F5SnapshotSave") == null)
                return false;
            foreach (var patch in patches)
            {
                if (patch.owner == "mod.F5SnapshotSave" && patch.PatchMethod.Name == method &&
                    patch.PatchMethod.DeclaringType?.FullName == "F5SnapshotSave.FaucetFilterCompat")
                    return true;
            }
            return false;
        }
    }
}
