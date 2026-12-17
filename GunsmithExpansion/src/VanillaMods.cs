using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GunsmithExpansion
{
    internal static class VanillaMods
    {
        internal const string MakeshiftSuppressor = "silencer_makeshift";

        internal static void ApplyStats(GameItem item, G009Data.AccessoryDef a)
        {
            int[] p = a.PctStats, f = a.FlatStats;
            item.unitValue = a.Value;
            GunModHelper.InitGunMod(item, p[0], p[1], p[2], p[3], p[4], p[5]);
            GunModHelper.InitGunModBaseStats(item, f[0], f[1], f[2], f[3], f[4], f[5]);
            if (a.SuppressorLevel > 0) item.EnableTag("MOD_SUPPRESSOR_TAG", false);
            if (a.SuppressorLevel == 1) item.SetGameItemType("MAKESHIFT");
        }
    }

    [HarmonyPatch]
    internal static class VanillaModStatsPatch
    {
        private static readonly Dictionary<MethodBase, string> Ids = new Dictionary<MethodBase, string>();

        private static IEnumerable<MethodBase> TargetMethods()
        {
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateRDS")] = "rds";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateRDSMakeshift")] = "rds_makeshift";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateSilencer")] = "silencer";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateSilencerAdv")] = "silencer2";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateSilencerMakeshift")] = "silencer_makeshift";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateCompensator")] = "compensator";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "Create10MMMag")] = "mag_10mm";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "Create10MMMagHigh")] = "mag_10mm_high";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "Create10MMMagExt")] = "mag_10mm_ext";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "Create22Mag")] = "mag_22";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "Create22MagHigh")] = "mag_22_high";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "Create22MagExt")] = "mag_22_ext";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "Create10MMMagSMG")] = "mag_10mm_smg";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "Create10MMMagSMGHigh")] = "mag_10mm_smg_high";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "Create10MMMagSMGBox")] = "mag_10mm_smg_box";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateLaser")] = "laser";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateLaser2")] = "laser2";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateLaserToy")] = "laser_toy";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateBipod")] = "bipod";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateGL")] = "gl";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateGrip")] = "grip";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateStock")] = "stock";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateShortStock")] = "short_stock";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateInternalSprings")] = "internal_springs";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateInternalSpringsImproved")] = "internal_springs_improved";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateTriggerGroup")] = "trigger_group";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateMatchBarrel")] = "match_barrel";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreatePistolSwitch")] = "pistol_switch";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateAmmoDisplay")] = "ammo_display";
            Ids[AccessTools.DeclaredMethod(typeof(GunModDirectory), "CreateGripGel")] = "grip_gel";
            return Ids.Keys;
        }

        private static void Postfix(MethodBase __originalMethod, GameItem __result)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode || __result == null) return;
            VanillaMods.ApplyStats(__result, G009Data.AccessoriesByItemId[Ids[__originalMethod]]);
        }
    }

    // All 37 native factories finish with Bind, which replaces sprite, shape and fit delegates.
    // Wrap the final delegates so that independent and third-party hosts retain native behavior.
    [HarmonyPatch(typeof(GunModDirectory), "InitDirectory")]
    internal static class VanillaModBindingPatch
    {
        private static void Postfix(GunModDirectory __instance)
        {
            var factories = __instance.factoryDictionary;
            foreach (string id in new List<string>(factories.Keys))
            {
                var create = factories[id];
                factories[id] = () =>
                {
                    GameItem item = create();
                    Bind(item, id);
                    return item;
                };
            }
        }

        private static void Bind(GameItem __result, string modId)
        {
            if (__result == null || string.IsNullOrEmpty(modId)) return;
            bool retained = G009Data.AccessoriesByItemId.TryGetValue(modId, out var part) && part.IsVanillaMod;
            if (!retained && modId != "barrel" && !G009Data.Vanilla1015IndependentModsByItemId.ContainsKey(modId))
                return;
            if (!GunsmithMod.VanillaReplaceOnlyMode)
            {
                var native = __result.mayInventoryAddItemFunc;
                __result.mayInventoryAddItemFunc = (item, inv) =>
                {
                    var parent = inv is GameSlotInventory ? inv.GetParentItem() : null;
                    if (parent != null && G009Data.TryGetHost(parent.identifier, out var h))
                        return retained && h.Moddable && Mounting.CanEnterSlot(parent, item, inv);
                    return native == null || native(item, inv);
                };
            }
            Mounting.Bind(__result, retained ? part.Code : "VAN_" + modId);
        }
    }
}
