using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Host = GunsmithExpansion.G009Data.HostDef;
using Window = GunsmithExpansion.WeaponModdingUI;

namespace GunsmithExpansion
{
    // Only the company-gun view supplied by the optional VGE adapter.
    internal static class VanillaGunPreviewCompat
    {
        private const string ModId = "vanilla_gun_expansion";
        private const int Reliability = 2, Accuracy = 5;

        private static bool Company(Host host, GameItem gun)
        {
            if (host.SourceGroup != ModId || !G009UISystems.Active || gun == null || host.ItemId != gun.identifier ||
                !gun.IsTag("MOD_ID_TAG") || gun.modifiedState.dict["MOD_ID_TAG"].GetString() != ModId) return false;
            var mod = ModLoader.Mods.Find(m => m.Manifest?.ID == ModId);
            return mod?.Instance != null && mod.IsEnabled &&
                mod.Manifest.ModVersion != null && mod.Manifest.ModVersion.StartsWith("0.7.", StringComparison.Ordinal);
        }

        // Preview retains the original Piece references outside the changed slot.
        // Work on a private list, including nested items as GunHelper does.
        private static List<GameItem> Trial(List<GameItem> fitted, IList loadout, IList pieces)
        {
            if (pieces == null) return new List<GameItem>(); // bare comparison
            var trial = new List<GameItem>(fitted);
            foreach (var old in loadout)
            {
                if (pieces.Contains(old)) continue;
                var item = ModReflect.Get<GameItem>(old, "Item");
                if (item == null || !trial.Remove(item)) return null;
                foreach (var child in GraphUtils.FindAllChildrenType<GameItem>(item, null, null))
                    trial.Remove(child);
            }
            foreach (var next in pieces)
            {
                if (loadout.Contains(next)) continue;
                var item = ModReflect.Get<GameItem>(next, "Item");
                if (item == null || fitted.Contains(item)) return null;
                trial.Add(item);
                trial.AddRange(GraphUtils.FindAllChildrenType<GameItem>(item, null, null));
            }
            return trial;
        }

        // TagSystem.GetTag can initialize missing entries, even via GetTagReadonly.
        private static int Value(GameItem item, string tag)
        {
            return item.modifiedState.dict.TryGetValue(tag, out var state) ? state.GetInt() : 0;
        }

        private static int Raw(GameItem gun, List<GameItem> parts, int condition, string percentTag, string flatTag)
        {
            int percent = 100 + condition, flat = 0;
            foreach (var part in parts)
            {
                if (!part.IsTag("WEAPON_MOD_TAG")) continue;
                percent += Value(part, percentTag);
                flat += Value(part, flatTag);
            }
            return Value(gun, percentTag) * percent / 100 + flat;
        }

        // VGE 0.7.3 groups live defects by affected stat before rounding.
        // Unreadable saves can be protected privately by VGE. Require a valid
        // feature set and verify each prediction against the live gun below.
        private static bool Damage(GameItem gun, out int reliability, out int accuracy)
        {
            reliability = accuracy = 0;
            if (!gun.IsTag("ADV_GUN_TAG")) return true;
            var seen = new HashSet<int>();
            foreach (var feature in gun.itemFeatures)
            {
                if (feature.category != "VGE_HIDDEN_DAMAGE") continue;
                int code = feature.customIntValue1;
                if (!feature.useCondition || feature.fakeCondition == null || feature.realCondition == null ||
                    code < 1 || code > 6 || !seen.Add(code) || seen.Count > 3) return false;
                if (feature.isDisabled) continue;
                if (code == 1 || code == 4 || code == 5) ++reliability;
                else ++accuracy;
            }
            return true;
        }

        private static bool DamageEnabled()
        {
            var config = ModConfig.Find(ModId);
            return config?.Get("deep_content") is ConfigEntry<bool> deep && deep.Value &&
                config.Get("hidden_damage") is ConfigEntry<bool> damage && damage.Value;
        }

        private static int Adjust(int value, int count)
        {
            return count == 0 ? value : value * (100 - Math.Sign(value) * 10 * count) / 100;
        }

        private static void Project(GameItem gun, List<GameItem> fitted, List<GameItem> trial, int condition,
            string[] statTags, string[] flatTags, int[] current, int[] result, bool damageEnabled)
        {
            bool valid = Damage(gun, out int reliability, out int accuracy);
            for (int i = 0; i < result.Length; ++i)
            {
                string tag = G009UISystems.CurrentTags[i];
                int raw = Raw(gun, fitted, condition, statTags[i], flatTags[i]);
                bool known = gun.IsTag(tag);
                int actual = known ? Value(gun, tag) : raw;
                result[i] = current != null ? current[i] : actual;
                if (!known || trial == null || result[i] != actual ||
                    !valid && (i == Reliability || i == Accuracy)) continue;
                int count = i == Reliability ? reliability : i == Accuracy ? accuracy : 0;
                // A zero or small negative value can hide whether a defect was applied.
                if (count > 0 && (!damageEnabled || raw == actual)) continue;
                if (Adjust(raw, count) != actual) continue;
                result[i] = Adjust(Raw(gun, trial, condition, statTags[i], flatTags[i]), count);
            }
        }

        [HarmonyPatch(typeof(Window), "Scores")]
        private static class PreviewScores
        {
            private static void Postfix(Window __instance, object pieces, object ___loadout, GameItem ___gun,
                Host ___host, bool ___invalidLayout, string[] ___StatTags, string[] ___FlatTags,
                int[] ___currentStats, int[] __result)
            {
                // Rebuild already reads the actual tags for the installed configuration.
                if (ReferenceEquals(pieces, ___loadout) || !Company(___host, ___gun)) return;
                var fitted = GraphUtils.FindAllChildrenType<GameItem>(___gun, null, null);
                var trial = ___invalidLayout ? null : Trial(fitted, (IList)___loadout, (IList)pieces);
                Project(___gun, fitted, trial, (int)ModReflect.Call(__instance, "ConditionBonus"),
                    ___StatTags, ___FlatTags, pieces == null ? null : ___currentStats, __result, DamageEnabled());
            }
        }

        // PaintOverlayPatch supplies a finished sprite to GameItemElement.UpdateModSprite.
        // Reuse only a uniquely matched, already rendered static attachment. The
        // layer belongs to this preview, the image and texture remain game-owned.
        [HarmonyPatch(typeof(Window), "ResolveLayer")]
        private static class PaintedLayer
        {
            private static void Postfix(object part, GameItem ___gun, Host ___host, object __result)
            {
                if (__result == null || !Company(___host, ___gun) || !___gun.IsTag("VGE_PAINT_STRING") ||
                    !(___gun is GameItemElement gun) || gun.background?.rectTransform == null) return;
                var item = ModReflect.Get<GameItem>(part, "Item");
                if (!(item?.parentInventory is GameSlotInventory slot) || slot.childItem != item ||
                    slot.GetParentItem() != gun) return;
                var row = GunModPlacements.Find(gun, item);
                if (row?.source != ModId || !row.HasSprite || row.flip || row.orientation != 0) return;
                var picture = ModReflect.Get<Sprite>(__result, "Picture");
                var layers = ModReflect.Get<List<TreeNodeRender>>(gun, "spriteMods");
                if (picture == null || layers == null) return;
                var position = gun.background.rectTransform.anchoredPosition + new Vector2(row.x, row.y);
                Sprite match = null;
                foreach (var node in layers)
                {
                    if (node == null || !node.gameObject.activeSelf || node.image == null || !node.image.enabled ||
                        node.rectTransform == null || node.rectTransform.anchoredPosition != position ||
                        node.rectTransform.localScale != Vector3.one || node.rectTransform.localRotation != Quaternion.identity) continue;
                    var sprite = node.image.sprite;
                    if (sprite == null || sprite.name != row.sprite || sprite.rect.size != picture.rect.size) continue;
                    if (match != null) return;
                    match = sprite;
                }
                if (match != null && match != picture && match.texture != null && match.texture.isReadable &&
                    match.texture.width == match.rect.width && match.texture.height == match.rect.height)
                    ModReflect.Set(__result, "Picture", match);
            }
        }
    }
}
