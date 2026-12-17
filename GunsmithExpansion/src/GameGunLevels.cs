using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace GunsmithExpansion
{
    internal static class GameGunLevels
    {
        internal sealed class GameGun
        {
            internal string Id;
            internal string ClassName;
            internal int GameLevel;
            internal int Level;
            internal int Caliber;
            internal int[] Stats;
        }

        internal static readonly GameGun[] Guns = Build();

        private static GameGun[] Build()
        {
            var list = new List<GameGun>();
            foreach (var h in G009Data.Hosts)
            {
                if (!h.IsVanillaHost || !h.IsFirearm) continue;
                int original = h.ItemId == "printed_gun" || h.ItemId == "handmade_pistol" ? 1
                    : h.ItemId == "smg" || h.ItemId == "shotgun" ? 3 : 2;
                list.Add(new GameGun { Id = h.ItemId, GameLevel = original, Level = h.ContrabandTier,
                    ClassName = h.WeaponClass, Caliber = h.Caliber, Stats = (int[])h.BareStats.Clone() });
            }
            return list.ToArray();
        }

        internal static GameGun Find(string id) => Array.Find(Guns, g => g.Id == id);

        internal static int LevelOf(GameItem gun)
        {
            int level = ContrabandHelper.GetRestrictedLevel(gun);
            return level != 0 ? level : ContrabandHelper.GetContrabandLevel(gun);
        }

        internal static bool Visual(string id, out G009Data.HostDef host, out bool frame)
        {
            frame = id == "handmade_pistol_frame" || id == "heavy_handmade_pistol_frame";
            return G009Data.TryGetHost(frame ? id.Substring(0, id.Length - 6) : id, out host)
                && host.IsVanillaHost && id != "tazer";
        }

        internal static void OnCreated(GameItem item, string id)
        {
            if (item == null) return;
            if (!Visual(id, out var h, out bool frame))
            {
                if (!GunsmithMod.VanillaReplaceOnlyMode && id == "tazer")
                    item.unitValue = G009Data.HostsByItemId[id].Value;
                return;
            }
            item.SetSpriteAndShapeFromMod(GunsmithMod.ModId, frame ? h.FrameSpriteKey : h.BareSpriteKey);
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            item.unitValue = frame ? h.FrameValue : h.Value;
            if (h.ContrabandTier > 0)
                ContrabandHelper.InitContrabandItem(item, h.ContrabandTier);
            if (frame || !h.IsFirearm) return;
            int[] s = h.BareStats;
            GunHelper.InitGun(item, s[0], s[1], s[2], s[3], s[4], s[5], h.Caliber, h.Repairability, h.Moddable);
            if (h.Moddable) Mounting.SetUpSlots(item, h);
        }

        internal static void OnGameLoaded()
        {
            if (GunsmithMod.VanillaReplaceOnlyMode || EmporiumEntry.Instance == null) return;
            foreach (var item in EmporiumEntry.Instance.GetAllOwnedItems(false, true))
            {
                var g = Find(item?.identifier);
                if (g == null || g.GameLevel == g.Level || LevelOf(item) != g.GameLevel) continue;
                PermitHelper.RemoveRestrictedClass(item);
                ContrabandHelper.InitContrabandItem(item, g.Level);
                PermitHelper.OnNewItemCreated(item);
            }
        }
    }

    // The directory assigns the identifier after calling each factory.
    [HarmonyPatch]
    internal static class VanillaGunFactoryPatch
    {
        private static readonly Dictionary<MethodBase, string> Ids = new Dictionary<MethodBase, string>();

        private static IEnumerable<MethodBase> TargetMethods()
        {
            Ids[AccessTools.DeclaredMethod(typeof(GunsItemDirectory), "PrintedGun")] = "printed_gun";
            Ids[AccessTools.DeclaredMethod(typeof(GunsItemDirectory), "CreateHandmadePistol")] = "handmade_pistol";
            Ids[AccessTools.DeclaredMethod(typeof(GunsItemDirectory), "CreateHeavyHandmadePistol")] = "heavy_handmade_pistol";
            Ids[AccessTools.DeclaredMethod(typeof(GunsItemDirectory), "CreateGlockReceiver")] = "glock_receiver";
            Ids[AccessTools.DeclaredMethod(typeof(GunsItemDirectory), "CreateSMG")] = "smg";
            Ids[AccessTools.DeclaredMethod(typeof(GunsItemDirectory), "CreateShotgun")] = "shotgun";
            Ids[AccessTools.DeclaredMethod(typeof(GunsItemDirectory), "CreateRevolver")] = "revolver";
            Ids[AccessTools.DeclaredMethod(typeof(GunsItemDirectory), "CreateStunGun")] = "stun_gun";
            Ids[AccessTools.DeclaredMethod(typeof(GunsItemDirectory), "Tazer")] = "tazer";
            Ids[AccessTools.DeclaredMethod(typeof(GunsItemDirectory), "CreateHandmadePistolFrame")] = "handmade_pistol_frame";
            Ids[AccessTools.DeclaredMethod(typeof(GunsItemDirectory), "CreateHeavyHandmadePistolFrame")] = "heavy_handmade_pistol_frame";
            return Ids.Keys;
        }

        private static void Postfix(MethodBase __originalMethod, GameItem __result)
        {
            string id = Ids[__originalMethod];
            if (GunsmithMod.VanillaReplaceOnlyMode && id == "tazer") return;
            GameGunLevels.OnCreated(__result, id);
        }
    }
}
