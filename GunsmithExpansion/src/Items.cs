using System;
using System.Collections.Generic;
using HarmonyLib;

namespace GunsmithExpansion
{
    // Registers the catalog's guns and gun mods. ModItemDirectory raises OnModItemDirectoryInit once per launch, when
    // the store's item directories start; items saved in a slot are rebuilt from their identifier through the
    // directories, so everything has to be registered by then. Pictures are Textures\Items\<identifier>.png, which the
    // game's ModLoader loads into this mod's sprites; SetSpriteAndShapeFromMod builds the grid shape from their alpha.
    internal static class Items
    {
        internal static void OnItemDirectoryInit(ModItemDirectory directory)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode || directory == null)
                return;
            int guns = 0, mods = 0;
            AddOn2077.Load();
            var allGuns = new List<GunDef>(Catalog.Guns);
            allGuns.AddRange(AddOn2077.Guns);
            foreach (GunDef def in allGuns)
            {
                GunDef d = def;
                try
                {
                    directory.Add(d.Id, () => CreateGun(directory, d));
                    guns++;
                }
                catch (Exception e)
                {
                    GunsmithMod.Warn("registering " + d.Id + " failed: " + e.Message);
                }
            }
            foreach (ModDef def in Catalog.Mods)
            {
                ModDef d = def;
                try
                {
                    directory.Add(d.Id, () => CreateMod(directory, d));
                    mods++;
                }
                catch (Exception e)
                {
                    GunsmithMod.Warn("registering " + d.Id + " failed: " + e.Message);
                }
            }
            GunsmithMod.Log("registered " + guns + " guns and " + mods + " gun mods");
            Production.Register(directory);
            ReedSuppressor.Register(directory);
            Ammo.Register(directory);
            Reloader.Register(directory);
            Certificates.Register(directory);
            GunsmithSign.Register(directory);
            Cabinets.Register(directory);
            DeliveryBoxes.Register(directory);
            ChipBox.Register(directory);
            LincolnItems.Register(directory);
            CorpLink.Apply();
            Manual.Register(directory);
        }

        private static GameItem CreateGun(ModItemDirectory directory, GunDef d)
        {
            bool modded = d.Slots != Slots.None;
            // Decode the original inventory graph even if a legacy model lost all slots.
            PixelWindow window = modded || (SaveManager.IsDecoding && !d.AddOn)
                ? GunModHelper.CreateGunModWindow(true, true, 5).Item1 : null;
            GameItem item = directory.Empty().SetSpriteAndShapeFromMod(d.AddOn ? AddOn2077.ModId : GunsmithMod.ModId, d.Id);
            if (window != null)
                item = item.SetContentWindow(window);
            item.name = Text.GunName(d);
            if (!string.IsNullOrEmpty(d.Maker))
                item.EnableManufacturer(d.Maker);
            item.shortDescription = Text.GunDescription(d);
            item.unitValue = d.Value;
            ContrabandHelper.InitContrabandItem(item, d.Contraband);
            if (d.Heavy)
                AudioHelper.InitHeavyGun(item);
            else
                AudioHelper.InitGun(item);
            item.SetGameItemType("WEAPON");
            item.SetGameItemType("FIREARM");
            item.SetGameItemType(d.Line);
            if (d.Antique)
                item.EnableTag(GunsItemDirectory.ANTIQUE_FIREARM_TAG, false);
            int[] s = d.Stats;
            GunHelper.InitGun(item, s[0], s[1], s[2], s[3], s[4], s[5], d.Caliber, d.Repairability, modded);
            if (window != null && G009Data.TryGetHost(d.Id, out var host))
                Mounting.SetUpSlots(item, host);
            GunHelper.SetEquipmentCondition(item, (ItemFeatureList.EquipmentCondition)2);
            if (d.Suppressed) item.ModifyTag("GUN_SUPPRESSED_TAG", t => t.Enable().SetInt(2), false);
            return item;
        }

        // Decode restores historical item values and tag sets over the new factory.
        // Keep existing condition, purchase receipts and individual print quality.
        internal static void RefreshSavedDefinition(GameItem item)
        {
            string id = item.identifier;
            if (string.IsNullOrEmpty(id)) return;
            if (G009Data.AccessoriesByItemId.TryGetValue(id, out var part))
            {
                VanillaMods.ApplyStats(item, part);
                return;
            }
            if (G009Data.HostsByItemId.TryGetValue(id, out var h))
            {
                item.unitValue = h.Value;
                if (!h.IsFirearm) return;
                if (!Workshop.IsSelfMade(item))
                {
                    for (int i = 0; i < h.BareStats.Length; ++i)
                    {
                        int value = h.BareStats[i];
                        item.ModifyTag(ModOrders.Stats[i].Replace("_CURRENT_", "_"), tag => tag.Enable().SetInt(value), true);
                    }
                }
                item.ModifyTag("GUN_CALIBER_TAG", tag => tag.Enable().SetInt(h.Caliber), true);
                item.ModifyTag("GUN_REPAIRBILITY_TAG", tag => tag.Enable().SetInt(h.Repairability), true);
                item.SyncModifiedState();
                return;
            }
            if (id.StartsWith("gse_ammo_", StringComparison.Ordinal))
            {
                var ammo = Array.Find(Ammo.Families, f => f.Id == id);
                if (ammo != null) item.unitValue = ammo.Value;
                return;
            }
            if (G009Data.PrintRecipesByChipItemId.TryGetValue(id, out var recipe) && id.StartsWith("gse_", StringComparison.Ordinal))
            {
                Production.SetRecipe(item, G009Data.HostsByCode[recipe.GunCode], recipe);
                return;
            }
            if (item.IsTag("GUN_FRAME_TAG") &&
                G009Data.TryGetHost(item.GetTagReadonly("GUN_FRAME_GUN_ID_STRING").GetString(), out var frame) &&
                id == frame.FrameItemId)
            {
                item.unitValue = frame.FrameValue;
                item.SetSprite(GunsmithMod.ModId, Production.FrameSprite(frame));
                item.useSpriteFromMod = true;
            }
        }

        private static GameItem CreateMod(ModItemDirectory directory, ModDef d)
        {
            GameItem item = directory.Empty().SetSpriteAndShapeFromMod(GunsmithMod.ModId, d.Id);
            item.name = Text.ModName(d);
            item.shortDescription = Text.ModDescription(d);
            item.unitValue = d.Value;
            switch (d.Slot)
            {
                case "rail":
                    GunModHelper.InitGunModRail(item);
                    break;
                case "barrel":
                    GunModHelper.InitGunModBarrel(item, false);
                    break;
                case "barrel_suppressor":
                    GunModHelper.InitGunModBarrel(item, true);
                    break;
                case "under":
                    GunModHelper.InitGunModUnderRail(item);
                    break;
                case "stock":
                    GunModHelper.InitGunModStock(item);
                    break;
                case "magazine":
                    GunModHelper.InitGunModMagazine(item);
                    break;
                default:
                    GunModHelper.InitGunModSpecial(item);
                    break;
            }
            if (d.Contraband > 0)
                ContrabandHelper.InitContrabandItem(item, d.Contraband);
            VanillaMods.ApplyStats(item, G009Data.AccessoriesByItemId[d.Id]);
            GunModHelper.AllowOnlyWeapon(Fittings.Guns[d.Id], item);
            Mounting.Bind(item, d.Code);
            return item;
        }

        internal static int Base(int bonus)
        {
            return (int)Math.Round(bonus * 0.3, MidpointRounding.AwayFromZero);
        }
    }

    [HarmonyPatch(typeof(GunHelper), nameof(GunHelper.UpdateCurrentGunStats))]
    internal static class IntegralSuppressionPatch
    {
        private static void Postfix(GameItem item)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (G009Data.TryGetHost(item?.identifier, out var h) && h.IntegralSuppressed)
                item.ModifyTag("GUN_SUPPRESSED_TAG", tag => tag.Enable().SetInt(2), false);
        }
    }
}
