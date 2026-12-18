using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace GunsmithExpansion
{
    // CorpPresence 1.4.5: Brand.Info passes a temporary directory item to
    // AtlasSprite. For a mod sprite its atlas path is a mod ID, not a Resources path.
    [HarmonyPatch(typeof(Items), nameof(Items.OnItemDirectoryInit))]
    internal static class CorpBrandSpriteCompat
    {
        private const string Company = "CorpPresence";
        private static readonly Guid Build = new Guid("ed892007-e722-4e9b-b6ed-33d0d111dca9");
        private static LoadedMod linked;

        private static LoadedMod Running(string id)
        {
            var mods = ModLoader.Mods;
            if (mods == null) return null;
            LoadedMod found = null;
            foreach (var mod in mods)
            {
                if (mod?.Manifest?.ID != id) continue;
                if (found != null || !mod.IsEnabled || mod.Instance == null ||
                    mod.Assembly == null || mod.Instance.GetType().Assembly != mod.Assembly) return null;
                found = mod;
            }
            return found;
        }

        private static LoadedMod CompanyMod()
        {
            var mod = Running(Company);
            if (mod == null || mod.Manifest.ModVersion != "1.4.5") return null;
            var entry = mod.Instance.GetType();
            return entry.FullName == "CorpPresence.Main" && entry.Module.ModuleVersionId == Build ? mod : null;
        }

        // PatchAll runs before the loader has registered the calling mod.
        // Resolve the declared prerequisite once both directories are available.
        private static void Postfix(ModItemDirectory directory)
        {
            if (linked != null || directory == null || GunsmithMod.VanillaReplaceOnlyMode) return;
            try
            {
                var mod = CompanyMod();
                if (mod == null || !(Running(GunsmithMod.ModId)?.Instance is GunsmithMod)) return;
                var type = ModReflect.FindType("CorpPresence.Brand");
                if (type == null || type.Assembly != mod.Assembly || type.Module.ModuleVersionId != Build) return;
                var target = ModReflect.Target(type, "AtlasSprite", new[] { typeof(GameItem) }) as MethodInfo;
                if (target == null || target.DeclaringType != type || !target.IsStatic || !target.IsPrivate ||
                    target.IsGenericMethod || target.ReturnType != typeof(Sprite)) return;
                var prefix = AccessTools.DeclaredMethod(typeof(CorpBrandSpriteCompat), nameof(UseRegisteredSprite));
                new Harmony("mod." + GunsmithMod.ModId).Patch(target, prefix: new HarmonyMethod(prefix));
                linked = mod;
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("CorpPresence brand icon link unavailable: " + e.Message);
            }
        }

        private static bool UseRegisteredSprite(GameItem __0, ref Sprite __result)
        {
            if (__0 == null || !__0.useSpriteFromMod || __0.spriteAtlasPath != GunsmithMod.ModId ||
                linked == null || GunsmithMod.VanillaReplaceOnlyMode || CompanyMod() != linked ||
                !(Running(GunsmithMod.ModId)?.Instance is GunsmithMod)) return true;

            var key = __0.spritePath;
            var id = __0.identifier;
            string expected;
            if (id == "handmade_pistol_frame" || id == "heavy_handmade_pistol_frame")
            {
                if (!GameGunLevels.Visual(id, out var host, out bool frame) || !frame || host.FrameItemId != id) return true;
                expected = host.FrameSpriteKey;
            }
            else expected = ItemShapes.ResolveSpriteKey(id);

            if (string.IsNullOrEmpty(key) || key != expected ||
                __0 is GameItemElement element && element.IsDestroyed() || __0.modifiedState == null ||
                __0.IsTag("MOD_ID_TAG") && __0.GetTagReadonly("MOD_ID_TAG").GetString() != GunsmithMod.ModId ||
                !ItemShapes.Table.TryGetValue(key, out var shape) || shape == null ||
                !ItemShapes.TryGetModSprite(GunsmithMod.ModId, key, out var sprite) ||
                sprite == RenderHandler.unknownSprite || sprite.texture == null) return true;

            // The loader registers the entire texture. Respect transparent canvas
            // margins in the shape table. Never retain a sprite across reloads.
            var rect = sprite.rect;
            int grid = UISettings.current != null && UISettings.current.gridSize > 0 ? UISettings.current.gridSize : 16;
            if (rect.width != sprite.texture.width || rect.height != sprite.texture.height ||
                rect.width != shape.CanvasCols * grid ||
                rect.height != (shape.Rows + shape.TrimTop + shape.TrimBottom) * grid) return true;
            __result = sprite;
            return false;
        }
    }
}
