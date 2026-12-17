using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace GunsmithExpansion
{
    // Fixes vanilla GameItemElement.ValidateSelectLocked omitting the minus sign on modifiedYOrigin when setting
    // background and fakeBackground anchoredPosition (Y is down in cell coordinates and up in Unity UI coordinates).
    // Vanilla placed background at (+modifiedXOrigin * gridSize, +modifiedYOrigin * gridSize) instead of
    // (+modifiedXOrigin * gridSize, -modifiedYOrigin * gridSize), shifting guns with top-mounted attachments (cy < 0,
    // modifiedYOrigin > 0) upward by 2 * modifiedYOrigin * gridSize in local space across all 8 (orientation, flipped)
    // states and during drag preview. A removed top grid row also places the native sprite one row above the base shape.
    //
    // Because UpdateModSprite and UpdateInnateModSprite position active spriteMods, fakeSpriteMods, innateSpriteMods
    // and innateFakeSpriteMods relative to background.rectTransform.anchoredPosition during ValidateSelectLocked, this
    // Apply the absolute local target to the base and preview. All active picture
    // layers receive exactly the same displacement, including grid centering.
    [HarmonyPatch(typeof(GameItemElement), "ValidateSelectLocked", new[] { typeof(bool) })]
    internal static class MountedRenderFix
    {
        private static void Postfix(
            GameItemElement __instance,
            List<TreeNodeRender> ___spriteMods,
            List<TreeNodeRender> ___fakeSpriteMods,
            List<TreeNodeRender> ___innateSpriteMods,
            List<TreeNodeRender> ___innateFakeSpriteMods)
        {
            try
            {
                if (__instance == null || UISettings.current == null)
                    return;
                Mounting.RenderBody(__instance, __instance.background, __instance.fakeBackground);
                Mounting.OrderRearLayers(__instance, ___spriteMods, ___fakeSpriteMods);
                bool fitted = Mounting.CompositeOffset(__instance, out Vector2Int offset);
                int trimTop = fitted ? 0 : ItemShapes.GetTrimTop(__instance);
                if (!fitted) offset = ItemShapes.GridPixelOffset(__instance);
                if (__instance.modifiedYOrigin == 0 && trimTop == 0 && offset.x == 0 && offset.y == 0)
                    return;

                TreeNodeRender bg = __instance.background;
                if (bg == null || bg.rectTransform == null)
                    return;

                int gridSize = UISettings.current.gridSize;
                if (gridSize <= 0)
                    return;

                Vector2 bgPos = bg.rectTransform.anchoredPosition;
                float scale = gridSize / 16f;
                float expectedX = offset.x == 0 ? bgPos.x : __instance.modifiedXOrigin * gridSize + offset.x * scale;
                float expectedY = (-__instance.modifiedYOrigin + trimTop) * gridSize - offset.y * scale;
                float deltaX = expectedX - bgPos.x;
                float deltaY = expectedY - bgPos.y;
                if (Mathf.Approximately(deltaX, 0f) && Mathf.Approximately(deltaY, 0f))
                    return;

                bg.rectTransform.anchoredPosition = new Vector2(expectedX, expectedY);

                TreeNodeRender fakeBg = __instance.fakeBackground;
                if (fakeBg != null && fakeBg.rectTransform != null)
                {
                    Vector2 fakePos = fakeBg.rectTransform.anchoredPosition;
                    fakeBg.rectTransform.anchoredPosition = new Vector2(offset.x == 0 ? fakePos.x : expectedX, expectedY);
                }

                ShiftActiveNodes(___spriteMods, deltaX, deltaY);
                ShiftActiveNodes(___fakeSpriteMods, deltaX, deltaY);
                ShiftActiveNodes(___innateSpriteMods, deltaX, deltaY);
                ShiftActiveNodes(___innateFakeSpriteMods, deltaX, deltaY);
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("MountedRenderFix: " + e.Message);
            }
        }

        private static void ShiftActiveNodes(List<TreeNodeRender> nodes, float deltaX, float deltaY)
        {
            if (nodes == null)
                return;
            for (int i = 0; i < nodes.Count; i++)
            {
                TreeNodeRender node = nodes[i];
                if (node == null || node.gameObject == null || !node.gameObject.activeSelf || node.rectTransform == null)
                    continue;
                Vector2 pos = node.rectTransform.anchoredPosition;
                node.rectTransform.anchoredPosition = new Vector2(pos.x + deltaX, pos.y + deltaY);
            }
        }
    }
}
