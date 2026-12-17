using System.Collections.Generic;
using UnityEngine;

namespace GunsmithExpansion
{
    // T-085 components for the native press. All storage, cleaning and printing
    // behavior comes from the same initializers as ReloadDirectory.
    internal static class Reloader
    {
        internal static void Register(ModItemDirectory directory)
        {
            foreach (var spec in G009Data.BTierReloadSpecs)
            {
                directory.Add(spec.CasingBoxId, () => CasingBox(directory, spec));
                directory.Add(spec.ProjectileId, () => Projectile(directory, spec));
                directory.Add(spec.UsedCasingId, () => UsedCasing(directory, spec));
                RegisterChip(directory, spec.CasingChip);
                RegisterChip(directory, spec.ProjectileChip);
                AddOnce(RecyclerHelper.UsedCasingIds, spec.UsedCasingId);
            }
            // The recycler caches a snapshot of the directories on its first query.
            ModReflect.CallStatic(typeof(RecyclerHelper), "ResetPrintedRecipes");
        }

        internal static string UsedCasingId(int caliber)
        {
            foreach (var spec in G009Data.BTierReloadSpecs)
                if (spec.Caliber == caliber)
                    return spec.UsedCasingId;
            return null;
        }

        private static GameItem CasingBox(ModItemDirectory directory, G009Data.BTierReloadCaliberSpec spec)
        {
            var box = directory.Empty().SetSpriteAndShape(G009Data.ReloadAtlas, spec.CasingBaseSpriteKey);
            AmmoPressHelper.InitComponent(box, "casing", spec.CasingValue, spec.Caliber, spec.CasingCapacity);
            box.getItemSpriteModifierForItemFunc = item => Layers(item, spec);
            return Label(box, spec.CasingBoxId);
        }

        private static GameItem Projectile(ModItemDirectory directory, G009Data.BTierReloadCaliberSpec spec)
        {
            var item = Component(directory, spec.ProjectileSpriteKey, "projectile_n_10");
            AmmoPressHelper.InitProjectile(item, spec.ProjectileValue, spec.Caliber, spec.AmmoId, spec.PressWork, spec.PowderUses);
            return Label(item, spec.ProjectileId);
        }

        private static GameItem UsedCasing(ModItemDirectory directory, G009Data.BTierReloadCaliberSpec spec)
        {
            var item = Component(directory, spec.UsedCasingSpriteKey, "used_casing_10");
            AmmoPressHelper.InitUsedCasing(item, spec.UsedCasingValue, spec.Caliber, spec.CasingBoxId,
                spec.CleaningWorkPerUse, spec.RecoveredUses);
            return Label(item, spec.UsedCasingId);
        }

        private static void RegisterChip(ModItemDirectory directory, G009Data.ReloadChipDef recipe)
        {
            directory.Add(recipe.ItemId, () =>
            {
                GameItem chip = directory.Empty().SetSpriteAndShape(G009Data.ReloadChipAtlas, G009Data.ReloadChipSpriteKey);
                chip.unitValue = recipe.Value;
                recipe.Inputs.TryGetValue("printer_plastic", out int plastic);
                AmmoPressHelper.InitPrinterChip(chip, recipe.OutputId, recipe.Units, recipe.Work,
                    "scrap_metal", recipe.Inputs["scrap_metal"], recipe.Scales, recipe.RequiresMetalModule,
                    recipe.RequiresCncModule, plastic > 0 ? "printer_plastic" : null, plastic);
                AudioHelper.InitSmallModule(chip);
                return Label(chip, recipe.ItemId);
            });
            AddOnce(RecyclerHelper.ExtraPrinterChipIds, recipe.ItemId);
            AddOnce(RecyclerHelper.ExtraSupplyIds, recipe.OutputId);
            RecyclerHelper.Portions[recipe.OutputId] = AmmoPressHelper.GetUsesPortion;
        }

        private static void AddOnce(List<string> ids, string id)
        {
            if (!ids.Contains(id))
                ids.Add(id);
        }

        private static Sprite SpriteFor(string stem, string alternate)
        {
            Sprite sprite;
            if (ItemShapes.TryGetModSprite(GunsmithMod.ModId, stem, out sprite) ||
                ItemShapes.TryGetModSprite(GunsmithMod.ModId, "gse_" + stem, out sprite) ||
                ItemShapes.TryGetModSprite(GunsmithMod.ModId, alternate, out sprite))
                return sprite;
            string fallback = G009Data.ResolveReloadSprite(stem, out string atlas);
            // A present PNG may still be awaiting texture registration.
            if (atlas != G009Data.ReloadAtlas)
                G009Data.ReloadSpriteFallbacks.TryGetValue(stem, out fallback);
            return string.IsNullOrEmpty(fallback) ? null : RenderHandler.LoadFromAtlas(G009Data.ReloadAtlas, fallback);
        }

        private static GameItem Component(ModItemDirectory directory, string stem, string fallback)
        {
            GameItem item = directory.Empty();
            if (ItemShapes.TryGetModSprite(GunsmithMod.ModId, stem, out _))
                item.SetSpriteAndShapeFromMod(GunsmithMod.ModId, stem);
            else if (ItemShapes.TryGetModSprite(GunsmithMod.ModId, "gse_" + stem, out _))
                item.SetSpriteAndShapeFromMod(GunsmithMod.ModId, "gse_" + stem);
            else
                item.SetSpriteAndShape(G009Data.ReloadAtlas, fallback);
            return item;
        }

        private static List<ItemSpriteModifier> Layers(GameItem item, G009Data.BTierReloadCaliberSpec spec)
        {
            var layers = new List<ItemSpriteModifier>(2);
            float ratio = AmmoPressHelper.GetFillRatio(item);
            if (ratio > 0f)
            {
                int i = ratio > .75f ? 0 : ratio > .50f ? 1 : ratio > .25f ? 2 : ratio > .10f ? 3 : 4;
                Sprite fill = SpriteFor(spec.FillSpriteKeys[i], "casing_content_" + spec.Caliber + "_" + G009Data.CasingFillTiers[i]);
                if (fill != null)
                    layers.Add(new ItemSpriteModifier(fill, Vector2.zero, 0, false, 0, false, Color.white));
            }
            Sprite label = SpriteFor(spec.LabelSpriteKey, "casing_label_" + spec.Caliber);
            if (label != null)
                layers.Add(new ItemSpriteModifier(label, Vector2.zero, 0, false, 1, false, Color.white));
            return layers;
        }

        private static GameItem Label(GameItem item, string id)
        {
            item.name = G009Texts.ItemName(id);
            item.shortDescription = G009Texts.ItemDescription(id);
            return item;
        }
    }
}
