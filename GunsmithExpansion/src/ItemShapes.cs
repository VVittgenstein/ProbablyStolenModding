using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace GunsmithExpansion
{
    // Explicit grid-shape definition generated at build time (ItemShapes.Generated.cs) so the mod never relies on
    // GameItem.SetSpriteAndShapeFromMod's single-pixel (col*16+8, row*16+7) alpha probe and performs zero runtime file I/O
    // (manifest.xml <Capabilities/> remains empty).
    internal sealed class ShapeDef
    {
        internal readonly int CanvasCols;
        internal readonly int Cols;
        internal readonly int Rows;
        internal readonly int TrimTop;
        internal readonly int TrimBottom;
        internal readonly string Mask;
        internal readonly byte[] Data;

        internal ShapeDef(int cols, int rows, string mask, int trimTop = 0, int trimBottom = 0)
        {
            // Some D canvases include transparent padding on the right. Retain
            // the source width for atlas validation and only charge occupied columns.
            CanvasCols = cols;
            if (cols > 1 && rows > 0 && mask != null && mask.Length == cols * rows)
            {
                int used = 0;
                for (int i = 0; i < mask.Length; ++i)
                    if (mask[i] == '1') used = Math.Max(used, i % cols + 1);
                if (used > 0 && used < cols)
                {
                    var cropped = new System.Text.StringBuilder(used * rows);
                    for (int row = 0; row < rows; ++row) cropped.Append(mask, row * cols, used);
                    mask = cropped.ToString();
                    cols = used;
                }
            }
            Cols = cols;
            Rows = rows;
            TrimTop = trimTop;
            TrimBottom = trimBottom;
            Mask = mask ?? "";
            Data = new byte[Math.Max(0, cols * rows)];
            int len = Math.Min(Mask.Length, Data.Length);
            for (int i = 0; i < len; i++)
                Data[i] = Mask[i] == '1' ? (byte)1 : (byte)0;
        }
    }

    // Explicit GridShape application, orientation/flip preservation during sprite switches, and safe old-save shape
    // alignment on ModHook.OnGameLoadedLate.
    //
    // Why a Harmony Prefix on GameItem.SetSpriteAndShapeFromMod (filtered to GunsmithExpansion and GunsmithExpansion2077):
    //   1. Covers every item factory and sprite-toggle site in this mod (guns incl. 2077 Add-On, gun frames, gun mods,
    //      blank chips, ammo, delivery cases, gun cabinets, ammo box closed/open, certificates,
    //      chip box, delivery boxes, gunsmith sign, business card, manuals/catalogs, X-ray scanner, PaperBookRegistry,
    //      and LincolnGoods.Probe) without duplicating calls across 14 source files.
    //   2. Avoids running vanilla's (8, 7) Texture2D.GetPixel loop and avoids vanilla ComputeModifiedShapeState's anchor
    //      drift when a rotated (orientation != 0) or flipped item changes width/height.
    //   3. Fast-paths same-shape sprite toggles (Cabinets.UpdatePicture, LincolnItems ammo box open/close)
    //      by updating only sprite metadata + Validate(), leaving modifiedShape's (minX, minY, flipped, orientation) intact.
    internal static partial class ItemShapes
    {
        private static readonly HashSet<string> warnedSizeMismatch = new HashSet<string>(StringComparer.Ordinal);

        internal static bool IsManagedMod(string modId)
        {
            return modId == GunsmithMod.ModId || modId == AddOn2077.ModId;
        }

        // Resolves either a concrete sprite key (e.g. "gse_w009", "gse_cabinet_small_3_2", "ammo_556")
        // or a registered item ID (e.g. "gse_frame_w009", "gse_ammo_box", "gse_case_delivery", "gse_cabinet_small",
        // "gse_cabinet_large", "gse_ammo_556", "gse_blank_chip", "xray_scanner") to its Table sprite key.
        internal static string ResolveSpriteKey(string idOrSprite)
        {
            if (string.IsNullOrEmpty(idOrSprite))
                return null;
            if (idOrSprite == LincolnItems.DeliveryCaseId && Table.ContainsKey(LincolnItems.DeliveryCaseSprite))
                return LincolnItems.DeliveryCaseSprite;
            if (idOrSprite == "gse_s06_a017" || idOrSprite == "gse_s07_a017")
                return idOrSprite.Substring(0, 7);
            if (Table.ContainsKey(idOrSprite))
                return idOrSprite;
            if (idOrSprite.StartsWith("gse_frame_", StringComparison.Ordinal))
            {
                string gunKey = idOrSprite.StartsWith("gse_frame_v_", StringComparison.Ordinal)
                    ? idOrSprite.Substring("gse_frame_v_".Length)
                    : "gse_" + idOrSprite.Substring("gse_frame_".Length);
                if (G009Data.TryGetHost(gunKey, out var host) && !string.IsNullOrEmpty(host.FrameSpriteKey)
                    && Table.ContainsKey(Production.FrameSprite(host)))
                    return Production.FrameSprite(host);
                if (Table.ContainsKey(gunKey))
                    return gunKey;
            }
            if (idOrSprite == "gse_ammo_box")
                return Table.ContainsKey("gse_ammo_box_closed") ? "gse_ammo_box_closed" : null;
            if (idOrSprite.StartsWith("gse_ammo_", StringComparison.Ordinal))
            {
                string ammoKey = "ammo_" + idOrSprite.Substring("gse_ammo_".Length);
                if (Table.ContainsKey(ammoKey))
                    return ammoKey;
            }
            if (idOrSprite == "gse_cabinet_small")
                return Table.ContainsKey("gse_cabinet_small_2_0") ? "gse_cabinet_small_2_0" : null;
            if (idOrSprite == "gse_cabinet_large")
                return Table.ContainsKey("gse_cabinet_large_2_0") ? "gse_cabinet_large_2_0" : null;
            if (idOrSprite == "gse_blank_chip")
                return Table.ContainsKey("gse_blank_chip_1") ? "gse_blank_chip_1" : null;
            if (idOrSprite == "xray_scanner")
                return Table.ContainsKey("gse_xray") ? "gse_xray" : null;
            return null;
        }

        internal static bool TryGet(string idOrSprite, out ShapeDef def)
        {
            def = null;
            string key = ResolveSpriteKey(idOrSprite);
            return key != null
                && Table.TryGetValue(key, out def)
                && def != null
                && def.Cols > 0
                && def.Rows > 0;
        }

        internal static int GetTrimTop(GameItem item)
        {
            if (item == null || !item.useSpriteFromMod || !IsManagedMod(item.spriteAtlasPath))
                return 0;
            string key = !string.IsNullOrEmpty(item.spritePath) ? item.spritePath : item.identifier;
            return TryGet(key, out ShapeDef def) ? def.TrimTop : 0;
        }

        // Whole-pixel translation of the inventory picture (x right, y down).
        // Keep the former origin if a saved layout had to roll back.
        internal static Vector2Int GridPixelOffset(GameItem item)
        {
            if (item == null || !item.useSpriteFromMod || !IsManagedMod(item.spriteAtlasPath))
                return default(Vector2Int);
            string key = ResolveSpriteKey(string.IsNullOrEmpty(item.spritePath) ? item.identifier : item.spritePath);
            if (key == null || !PixelOffsets.TryGetValue(key, out var delta))
                return default(Vector2Int);
            if (item.shape != null && !MatchesShape(item.shape, Table[key]))
                return default(Vector2Int);
            return delta;
        }

        // Zero-instantiation cell bounding-box lookup for item IDs and sprite keys (e.g. LincolnGoods shelf layout).
        internal static bool TryGetSize(string idOrSprite, out int cols, out int rows)
        {
            ShapeDef def;
            if (TryGet(idOrSprite, out def))
            {
                cols = def.Cols;
                rows = def.Rows;
                return true;
            }
            cols = 0;
            rows = 0;
            return false;
        }

        internal static GridShape BuildBaseShape(ShapeDef def)
        {
            return new GridShapeBuilder().SetData(def.Data, def.Cols).Build();
        }

        internal static bool MatchesShape(GridShape shape, ShapeDef def)
        {
            if (shape == null || def == null || shape.width != def.Cols || shape.height != def.Rows)
                return false;
            byte[] data = def.Data;
            int cols = def.Cols;
            int rows = def.Rows;
            for (int y = 0; y < rows; y++)
            {
                int rowOff = y * cols;
                for (int x = 0; x < cols; x++)
                {
                    if (shape.GetLocal(x, y) != data[rowOff + x])
                        return false;
                }
            }
            return true;
        }

        // Public helper to apply an explicit shape by sprite key or item ID directly (preserving position, orientation, and flip).
        internal static bool Apply(GameItem item, string idOrSprite)
        {
            if (item == null || string.IsNullOrEmpty(idOrSprite))
                return false;
            string modId = IsManagedMod(item.spriteAtlasPath) ? item.spriteAtlasPath : GunsmithMod.ModId;
            return Apply(item, modId, idOrSprite);
        }

        internal static bool Apply(GameItem item, string modId, string idOrSprite)
        {
            if (item == null || !IsManagedMod(modId))
                return false;
            string spriteKey = ResolveSpriteKey(idOrSprite);
            ShapeDef def;
            if (spriteKey == null || !Table.TryGetValue(spriteKey, out def) || def == null || def.Cols <= 0 || def.Rows <= 0)
                return false;
            Sprite sprite;
            if (!TryGetModSprite(modId, spriteKey, out sprite))
                return false;
            if (!SpriteMatchesDefSize(sprite, def))
            {
                WarnSizeMismatchOnce(modId, spriteKey, sprite, def);
                return false;
            }
            bool allowRelocate = !SaveManager.IsDecoding && IsRootedInLiveStore(item);
            ApplyShapeCore(item, def, allowRelocate, out _);
            return true;
        }

        private static bool TryGetExact(string spriteKey, out ShapeDef def)
        {
            def = null;
            return !string.IsNullOrEmpty(spriteKey)
                && Table.TryGetValue(spriteKey, out def)
                && def != null
                && def.Cols > 0
                && def.Rows > 0;
        }

        // Intercepts GameItem.SetSpriteAndShapeFromMod for GunsmithExpansion and GunsmithExpansion2077.
        // Returns true when handled (caller skips original), false to fall back to vanilla behavior.
        internal static bool TryHandleSetSpriteAndShapeFromMod(GameItem item, string modId, string spriteKey)
        {
            if (item == null || !IsManagedMod(modId))
                return false;
            ShapeDef def;
            if (!TryGetExact(spriteKey, out def))
                return false;
            Sprite sprite;
            if (!TryGetModSprite(modId, spriteKey, out sprite))
                return false;
            if (!SpriteMatchesDefSize(sprite, def))
            {
                WarnSizeMismatchOnce(modId, spriteKey, sprite, def);
                return false;
            }

            // SetSprite sets spriteAtlasPath, spritePath, and protected spriteChanged = true without reflection.
            item.SetSprite(modId, spriteKey);
            item.useSpriteFromMod = true;

            // Fast path: when base shape already matches the explicit mask (e.g. gun cabinet state updates,
            // ammo box open/close), never mutate shape/modifiedShape so rotated/flipped
            // items keep their exact transform without re-validating container placement.
            if (MatchesShape(item.shape, def) && item.modifiedShape != null)
            {
                item.Validate();
                return true;
            }

            bool allowRelocate = !SaveManager.IsDecoding && IsRootedInLiveStore(item);
            ApplyShapeCore(item, def, allowRelocate, out _);
            return true;
        }

        private enum AlignOutcome
        {
            Unchanged,
            UpdatedInPlace,
            RepositionedSameContainer,
            RelocatedFallback,
            RolledBack
        }

        // Match the identifier, atlas and sprite name from GunsItemDirectory. A saved
        // skin can reuse the stock name on another atlas or another name on this atlas.
        internal static bool IsOldVanillaSprite(string id, string atlas, string key)
        {
            if (atlas == "Items/items_weapons_ranged_antique")
                return (id == "smg" && key == "heavy_smg") || (id == "shotgun" && key == "shotgun");
            if (atlas != "Items/items_weapons_ranged_energy" || key != id)
                return false;
            return id == "printed_gun" || id == "handmade_pistol" || id == "heavy_handmade_pistol"
                || id == "glock_receiver" || id == "revolver" || id == "stun_gun"
                || id == "handmade_pistol_frame" || id == "heavy_handmade_pistol_frame";
        }

        private static bool HasPlaceholder(TreeNodeRender node)
        {
            return node != null && node.image != null && node.image.sprite == RenderHandler.unknownSprite;
        }

        private static bool TryGetLoadSprite(GameItem item, out string atlas, out string key, out bool refresh)
        {
            atlas = item.spriteAtlasPath;
            key = item.spritePath;
            refresh = false;
            if (!GameGunLevels.Visual(item.identifier, out var host, out bool frame)
                || (!frame && item.identifier != host.ItemId))
                return !GunsmithMod.VanillaReplaceOnlyMode && item.useSpriteFromMod && IsManagedMod(atlas);

            string replacement = frame ? host.FrameSpriteKey : host.BareSpriteKey;
            if (IsOldVanillaSprite(item.identifier, atlas, key))
            {
                atlas = GunsmithMod.ModId;
                key = replacement;
                refresh = true;
                return true;
            }
            if (atlas != GunsmithMod.ModId || key != replacement)
                return false; // Preserve a saved replacement and its shape.

            refresh = !item.useSpriteFromMod || (item is GameItemElement view
                && (HasPlaceholder(view.background) || HasPlaceholder(view.fakeBackground)));
            return true;
        }

        // Subscribed to ModHook.OnGameLoadedLate (after SaveRecord, Cabinets, and Lincoln).
        // SaveManager.DecodeNodesInternal restores the GridShape serialized in old saves (e.g. 0.8.0's (8,7) sampled holes
        // or older 13x3 gun canvases). This pass aligns every managed item's shape safely, preserving orientation/flip and
        // never allowing grid overlap or item loss.
        internal static void OnGameLoaded()
        {
            try
            {
                EmporiumEntry entry = EmporiumEntry.Instance;
                if (entry == null)
                    return;

                List<GameItem> items = CollectAllStoreItems(entry);
                if (items.Count == 0)
                    return;

                // Process deepest nested items first (e.g. gun mods inside slots, guns inside cabinets/boxes)
                // before outer grid-placed items so parent guns already see final child states.
                items.Sort((a, b) => NestingDepth(b).CompareTo(NestingDepth(a)));

                int inPlace = 0;
                int repositioned = 0;
                int relocated = 0;
                int rolledBack = 0;

                for (int i = 0; i < items.Count; i++)
                {
                    GameItem item = items[i];
                    if (item == null || IsDestroyed(item))
                        continue;
                    if (!TryGetLoadSprite(item, out string atlas, out string key, out bool refreshSprite))
                        continue;

                    ShapeDef def;
                    if (!TryGet(key, out def))
                        continue;

                    Sprite sprite;
                    if (!TryGetModSprite(atlas, key, out sprite))
                        continue;
                    if (!SpriteMatchesDefSize(sprite, def))
                    {
                        WarnSizeMismatchOnce(atlas, key, sprite, def);
                        continue;
                    }

                    if (refreshSprite)
                    {
                        item.SetSprite(atlas, key);
                        item.useSpriteFromMod = true;
                    }
                    bool shapeMismatch = !MatchesShape(item.shape, def);
                    bool modShapeChanged = !shapeMismatch && NeedsModifiedShapeRefresh(item);
                    bool placementInvalid = !IsPlacementValidInCurrentGrid(item);
                    if (!shapeMismatch && !modShapeChanged && !placementInvalid)
                    {
                        // Validate consumes spriteChanged for both the item and drag image.
                        // ApplyShapeCore already validates when the layout changes.
                        if (refreshSprite) item.Validate();
                        continue;
                    }

                    AlignOutcome outcome;
                    ApplyShapeCore(item, def, allowRelocate: true, out outcome);
                    switch (outcome)
                    {
                        case AlignOutcome.UpdatedInPlace:
                            inPlace++;
                            break;
                        case AlignOutcome.RepositionedSameContainer:
                            repositioned++;
                            break;
                        case AlignOutcome.RelocatedFallback:
                            relocated++;
                            break;
                        case AlignOutcome.RolledBack:
                            rolledBack++;
                            break;
                    }
                }

                int total = inPlace + repositioned + relocated + rolledBack;
                if (total > 0)
                {
                    GunsmithMod.Log("ItemShapes: aligned " + total + " saved item(s) ("
                        + inPlace + " in place, "
                        + repositioned + " repositioned, "
                        + relocated + " relocated, "
                        + rolledBack + " kept)");
                }
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("ItemShapes.OnGameLoaded: " + e);
            }
        }

        private static void ApplyShapeCore(GameItem item, ShapeDef def, bool allowRelocate, out AlignOutcome outcome)
        {
            outcome = AlignOutcome.Unchanged;
            GameInventory origInv = item.parentInventory;
            GridShape oldShape = item.shape;
            GridShape oldModShape = item.modifiedShape;
            int oldXOrigin = item.modifiedXOrigin;
            int oldYOrigin = item.modifiedYOrigin;

            int origMinX = oldModShape != null ? oldModShape.minX : 0;
            int origMinY = oldModShape != null ? oldModShape.minY : 0;
            bool origFlipped = oldModShape != null && oldModShape.flipped;
            int origOrientation = oldModShape != null ? oldModShape.orientation : 0;

            GridShape newBase = BuildBaseShape(def);

            // Seed item.shape and item.modifiedShape with identical (Cols, Rows) before calling ComputeModifiedShapeState.
            // This avoids vanilla ComputeModifiedShapeState's anchor drift when oldWidth/oldHeight != newWidth/newHeight
            // while orientation != 0 or flipped == true, and still merges any attached gun-mod shapes cleanly.
            item.shape = newBase;
            item.modifiedShape = new GridShapeBuilder(newBase)
                .SetTransform(origMinX, origMinY, origFlipped, origOrientation)
                .Build();
            item.modifiedXOrigin = 0;
            item.modifiedYOrigin = 0;

            var computed = item.ComputeModifiedShapeState(null, null, null, null, null);
            GridShape computedShape = computed.Item1;
            int newXOrigin = computed.Item2;
            int newYOrigin = computed.Item3;

            // Anchor the overall modified bounding box at the item's saved (origMinX, origMinY, origFlipped, origOrientation).
            // For GameSlotInventory items, enforce the slot's canonical (0, 0, false, defaultOrientation) transform.
            var slotInv = origInv as GameSlotInventory;
            GridShape preferred;
            if (slotInv != null)
            {
                preferred = new GridShapeBuilder(computedShape)
                    .SetTransform(0, 0, false, slotInv.defaultOrientation)
                    .Build();
            }
            else
            {
                preferred = new GridShapeBuilder(computedShape)
                    .SetTransform(origMinX, origMinY, origFlipped, origOrientation)
                    .Build();
            }

            item.modifiedShape = preferred;
            item.modifiedXOrigin = newXOrigin;
            item.modifiedYOrigin = newYOrigin;

            // Detached items or single-slot inventories (gun cabinet slots, gun mod slots, machine slots) do not perform
            // 2D grid collision, so updating in place never causes overlaps and avoids firing slot remove/add callbacks.
            if (origInv == null || !IsGridInventory(origInv))
            {
                item.ValidateShapeState();
                outcome = AlignOutcome.UpdatedInPlace;
                return;
            }

            // Tier 1: Same container, exact original (minX, minY, flipped, orientation), zero Expel/Accept callbacks.
            if (CanPlaceInSameGrid(origInv, item, preferred))
            {
                item.modifiedShape = preferred;
                item.ValidateShapeState();
                outcome = AlignOutcome.UpdatedInPlace;
                return;
            }

            // Tier 2: Same container, nearest free (x, y) preserving original (flipped, orientation).
            GridShape sameOrient = FindPlacementInSameGrid(origInv, item, preferred, origMinX, origMinY, origFlipped, origOrientation, true);
            if (sameOrient != null)
            {
                item.modifiedShape = sameOrient;
                item.ValidateShapeState();
                GunsmithMod.Log("ItemShapes: repositioned " + DescribeItem(item)
                    + " in same container from (" + origMinX + "," + origMinY + ") to ("
                    + sameOrient.minX + "," + sameOrient.minY + ") keeping orientation="
                    + origOrientation + " flipped=" + origFlipped);
                outcome = AlignOutcome.RepositionedSameContainer;
                return;
            }

            // Tier 3: Same container, nearest free (x, y) allowing orientation/flip adjustment.
            GridShape anyOrient = FindPlacementInSameGrid(origInv, item, preferred, origMinX, origMinY, origFlipped, origOrientation, false);
            if (anyOrient != null)
            {
                item.modifiedShape = anyOrient;
                item.ValidateShapeState();
                GunsmithMod.Log("ItemShapes: repositioned " + DescribeItem(item)
                    + " in same container to (" + anyOrient.minX + "," + anyOrient.minY
                    + ") orientation=" + anyOrient.orientation + " flipped=" + anyOrient.flipped);
                outcome = AlignOutcome.RepositionedSameContainer;
                return;
            }

            // Tier 4: Original container cannot fit the updated shape; safely relocate to a fallback store inventory.
            if (allowRelocate)
            {
                try
                {
                    if (TryRelocateToFallbackStore(item, origInv, preferred, origFlipped, origOrientation,
                        oldShape, oldModShape, oldXOrigin, oldYOrigin))
                    {
                        outcome = AlignOutcome.RelocatedFallback;
                        return;
                    }
                }
                catch (Exception e) when (AttachedOnce(origInv, item))
                {
                    // A placement probe can also fail before Expel. Roll back the temporary mask below.
                    GunsmithMod.Warn("ItemShapes: relocation aborted for " + DescribeItem(item) + ": " + e.Message);
                }
            }

            // Tier 5: Zero-loss rollback (never destroy or orphan an item if every store inventory is completely full).
            item.shape = oldShape;
            item.modifiedShape = oldModShape;
            item.modifiedXOrigin = oldXOrigin;
            item.modifiedYOrigin = oldYOrigin;
            item.Validate();
            GunsmithMod.Warn("ItemShapes: could not fit updated shape for " + DescribeItem(item)
                + " in original or fallback store inventories; kept previous shape to avoid overlap or item loss");
            outcome = AlignOutcome.RolledBack;
        }

        private static bool NeedsModifiedShapeRefresh(GameItem item)
        {
            if (item == null || item.modifiedShape == null)
                return true;
            // Only items with child inventories (e.g. guns with mounted attachments) can have a modifiedShape distinct from shape.
            List<GameInventory> childInvs = GraphUtils.FindChildrenType<GameInventory>(item, null, null);
            bool hasModifier = false;
            if (childInvs != null)
            {
                for (int i = 0; i < childInvs.Count && !hasModifier; i++)
                {
                    List<GameItem> children = childInvs[i] != null ? childInvs[i].childItems : null;
                    if (children == null)
                        continue;
                    for (int j = 0; j < children.Count; j++)
                    {
                        if (children[j] != null && children[j].MayParentShapeModifier())
                        {
                            hasModifier = true;
                            break;
                        }
                    }
                }
            }
            if (!hasModifier)
                return !ShapesLocalEqual(item.shape, item.modifiedShape) || item.modifiedXOrigin != 0 || item.modifiedYOrigin != 0;

            GridShape curMod = item.modifiedShape;
            var computed = item.ComputeModifiedShapeState(null, null, null, null, null);
            return !ShapesLocalEqual(curMod, computed.Item1)
                || item.modifiedXOrigin != computed.Item2
                || item.modifiedYOrigin != computed.Item3;
        }

        private static bool ShapesLocalEqual(GridShape a, GridShape b)
        {
            if (ReferenceEquals(a, b))
                return true;
            if (a == null || b == null || a.width != b.width || a.height != b.height)
                return false;
            for (int y = 0; y < a.height; y++)
            {
                for (int x = 0; x < a.width; x++)
                {
                    if (a.GetLocal(x, y) != b.GetLocal(x, y))
                        return false;
                }
            }
            return true;
        }

        private static bool IsPlacementValidInCurrentGrid(GameItem item)
        {
            if (item == null || item.parentInventory == null || !IsGridInventory(item.parentInventory))
                return true;
            if (item.modifiedShape == null)
                return false;
            return CanPlaceInSameGrid(item.parentInventory, item, item.modifiedShape);
        }

        private static bool IsGridInventory(GameInventory inv)
        {
            return inv is GameGridInventory || inv is GameGridScrollableInventory;
        }

        private static bool CanPlaceInSameGrid(GameInventory inv, GameItem item, GridShape candidate)
        {
            if (inv == null || item == null || candidate == null)
                return false;
            if (!inv.CheckShapePlacement(item, candidate, new List<GameItem>(0)))
                return false;
            if (item.MayParentShapeModifier())
            {
                var marker = new SlotMarker
                {
                    item = item,
                    inventory = inv,
                    itemGridShape = candidate,
                    numTransfer = item.unitCount
                };
                if (!inv.CheckChangeParentShapeStateModifier(item, marker, candidate, item.modifiedState))
                    return false;
            }
            return true;
        }

        private static bool GetGridDimensions(GameInventory inv, out int width, out int height)
        {
            var grid = inv as GameGridInventory;
            if (grid != null && grid.inventoryShape != null)
            {
                width = grid.inventoryShape.width;
                height = grid.inventoryShape.height;
                return width > 0 && height > 0;
            }
            var scroll = inv as GameGridScrollableInventory;
            if (scroll != null)
            {
                width = scroll.width;
                height = scroll.height;
                return width > 0 && height > 0;
            }
            width = 0;
            height = 0;
            return false;
        }

        private static GridShape FindPlacementInSameGrid(
            GameInventory inv,
            GameItem item,
            GridShape template,
            int anchorX,
            int anchorY,
            bool origFlipped,
            int origOrientation,
            bool sameOrientationOnly)
        {
            int invW, invH;
            if (!GetGridDimensions(inv, out invW, out invH))
                return null;

            int[] orientations = sameOrientationOnly
                ? new[] { NormalizeOrientation(origOrientation) }
                : BuildOrientationOrder(origOrientation);
            bool[] flips = sameOrientationOnly
                ? new[] { origFlipped }
                : new[] { origFlipped, !origFlipped };

            // First require the entire sprite bounding box inside [0..invW, 0..invH]; if none fits (e.g. item with
            // trailing empty cells in shape_rows), allow cell-mask-only bounds checked by CheckShapePlacement.
            for (int boundsPass = 0; boundsPass < 2; boundsPass++)
            {
                bool strictRect = boundsPass == 0;
                for (int fi = 0; fi < flips.Length; fi++)
                {
                    bool flip = flips[fi];
                    for (int oi = 0; oi < orientations.Length; oi++)
                    {
                        int orient = orientations[oi];
                        if (!sameOrientationOnly && flip == origFlipped && orient == NormalizeOrientation(origOrientation))
                            continue;

                        GridShape found = SearchClosestValidInGrid(inv, item, template, invW, invH, anchorX, anchorY, flip, orient, strictRect, isFallbackTarget: false);
                        if (found != null)
                            return found;
                    }
                }
            }
            return null;
        }

        private static GridShape SearchClosestValidInGrid(
            GameInventory inv,
            GameItem item,
            GridShape template,
            int invW,
            int invH,
            int anchorX,
            int anchorY,
            bool flip,
            int orient,
            bool strictRect,
            bool isFallbackTarget)
        {
            int gw = (orient % 2 != 0) ? template.height : template.width;
            int gh = (orient % 2 != 0) ? template.width : template.height;
            int maxX = strictRect ? invW - gw : invW - 1;
            int maxY = strictRect ? invH - gh : invH - 1;
            if (maxX < 0 || maxY < 0)
                return null;

            // Bound initial Y scan on very tall scrollable inventories (default height 400) before scanning the tail.
            int cappedMaxY = maxY;
            if (inv is GameGridScrollableInventory && maxY > 64)
            {
                int occupiedMaxY = Math.Max(0, anchorY);
                List<GameItem> existing = inv.childItems;
                if (existing != null)
                {
                    for (int i = 0; i < existing.Count; i++)
                    {
                        GameItem other = existing[i];
                        if (other != null && other.modifiedShape != null && other.modifiedShape.maxY > occupiedMaxY)
                            occupiedMaxY = other.modifiedShape.maxY;
                    }
                }
                cappedMaxY = Math.Min(maxY, occupiedMaxY + gh + 8);
            }

            GridShapeBuilder probe = new GridShapeBuilder(template);
            int bestX = -1;
            int bestY = -1;
            int bestDist = int.MaxValue;

            for (int band = 0; band < 2; band++)
            {
                int yStart = band == 0 ? 0 : cappedMaxY + 1;
                int yEnd = band == 0 ? cappedMaxY : maxY;
                if (yStart > yEnd)
                    continue;

                for (int y = yStart; y <= yEnd; y++)
                {
                    for (int x = 0; x <= maxX; x++)
                    {
                        int dist = Math.Abs(x - anchorX) + Math.Abs(y - anchorY);
                        if (dist >= bestDist)
                            continue;

                        probe.SetTransform(x, y, flip, orient);
                        bool ok;
                        if (isFallbackTarget)
                        {
                            SlotMarker marker = inv.TryInventorySlot(item, item.unitCount, probe, null);
                            ok = marker != null && marker.numTransfer >= item.unitCount && marker.targetItem == null;
                        }
                        else
                        {
                            ok = CanPlaceInSameGrid(inv, item, probe);
                        }

                        if (ok)
                        {
                            bestDist = dist;
                            bestX = x;
                            bestY = y;
                            if (bestDist == 0)
                                return new GridShapeBuilder(template).SetTransform(bestX, bestY, flip, orient).Build();
                        }
                    }
                }

                if (bestX >= 0)
                    return new GridShapeBuilder(template).SetTransform(bestX, bestY, flip, orient).Build();
            }

            return null;
        }

        private static bool AttachedOnce(GameInventory inventory, GameItem item)
        {
            if (inventory == null || !ReferenceEquals(item.parentInventory, inventory) || IsDestroyed(item)) return false;
            int count = 0;
            foreach (var child in inventory.childItems)
                if (ReferenceEquals(child, item)) ++count;
            return count == 1;
        }

        // In both grid types the inventory's pre-add callback runs before the list
        // and parent link are written. During rollback only, let the native attach
        // finish if this notification throws. Restore the delegate before invoking
        // it so nested operations and changes to subscriptions keep their semantics.
        private static void AcceptForAlignment(GameInventory destination, GameItem item, bool restoring)
        {
            var notify = destination.onSlotAddItemFunc;
            if (notify == null)
            {
                destination.UncheckedAccept(item);
                return;
            }
            Action<GameItem, GameInventory, SlotMarker> guard = (incoming, grid, marker) =>
            {
                if (!ReferenceEquals(incoming, item) || !ReferenceEquals(grid, destination))
                {
                    notify(incoming, grid, marker);
                    return;
                }
                destination.onSlotAddItemFunc = notify;
                try { notify(incoming, grid, marker); }
                catch (Exception e) when (restoring)
                {
                    GunsmithMod.Warn("ItemShapes: pre-add failed while restoring " + DescribeItem(item) + ": " + e.Message);
                }
                // A reentrant callback may already have placed the same instance.
                // UncheckedAccept does not repeat its membership checks after it.
                if (item.parentInventory != null || IsDestroyed(item) || grid.childItems.Contains(item))
                    throw new InvalidOperationException("Item changed during insertion of " + DescribeItem(item));
            };
            destination.onSlotAddItemFunc = guard;
            try { destination.UncheckedAccept(item); }
            finally
            {
                if (ReferenceEquals(destination.onSlotAddItemFunc, guard)) destination.onSlotAddItemFunc = notify;
            }
        }

        private static bool TryRelocateToFallbackStore(
            GameItem item,
            GameInventory origInv,
            GridShape template,
            bool origFlipped,
            int origOrientation,
            GridShape oldShape,
            GridShape oldModShape,
            int oldXOrigin,
            int oldYOrigin)
        {
            EmporiumEntry entry = EmporiumEntry.Instance;
            if (entry == null)
                return false;

            // Never pull a customer's item or the contents of the remote stash
            // into the shop merely to make a new grid mask fit.
            if (!ReferenceEquals(item.parentInventory, origInv) || !SaveRecord.PlayerItem(item) ||
                HiddenStashHelper.IsInStash(item) || item.FindAllChildItems().Exists(child => !SaveRecord.PlayerItem(child)))
                return false;

            // This kind of scrollable grid can consume the original object in
            // FastStackUnchecked before any add callback. Keep its saved placement.
            if (origInv is GameGridScrollableInventory scroll && scroll.alwaysStack &&
                origInv.childItems.Exists(other => other != item && item.MayStack(other))) return false;

            // The front counter is cleared on departure and before the nightly save.
            // Leave its existing contents and F5 restoration to their normal handlers.
            var candidates = new List<GameInventory>();
            if (MapUIManager.Instance != null && MapUIManager.Instance.isOutside)
                AddFallback(candidates, entry.afterhourInventory, origInv);
            AddFallback(candidates, entry.invElement, origInv);
            AddFallback(candidates, entry.backInvinvElement, origInv);
            if (!IsRiskyForShowcase(item))
                AddFallback(candidates, entry.showcaseElement, origInv);

            int[] orientations = BuildOrientationOrder(origOrientation);
            bool[] flips = { origFlipped, !origFlipped };

            for (int c = 0; c < candidates.Count; c++)
            {
                GameInventory targetInv = candidates[c];
                if (!targetInv.MayHaveValidInventorySlot(item))
                    continue;
                int invW, invH;
                if (!GetGridDimensions(targetInv, out invW, out invH))
                    continue;

                GridShape targetShape = null;
                for (int boundsPass = 0; boundsPass < 2 && targetShape == null; boundsPass++)
                {
                    bool strictRect = boundsPass == 0;
                    for (int fi = 0; fi < flips.Length && targetShape == null; fi++)
                    {
                        for (int oi = 0; oi < orientations.Length && targetShape == null; oi++)
                        {
                            targetShape = SearchClosestValidInGrid(
                                targetInv, item, template, invW, invH, 0, 0,
                                flips[fi], orientations[oi], strictRect, isFallbackTarget: true);
                        }
                    }
                }

                if (targetShape == null)
                    continue;

                if (!AttachedOnce(origInv, item) || !SaveRecord.PlayerItem(item))
                    throw new InvalidOperationException("Source changed while locating " + DescribeItem(item));

                // Either inventory can throw in a callback after changing the
                // parent link. Inspect the resulting membership before retrying.
                try
                {
                    if (origInv.Expel(item) && item.parentInventory == null)
                    {
                        item.modifiedShape = targetShape;
                        AcceptForAlignment(targetInv, item, restoring: false);
                    }
                }
                catch (Exception e)
                {
                    GunsmithMod.Warn("ItemShapes: moving " + DescribeItem(item) + ": " + e.Message);
                }

                GameInventory actual = item.parentInventory;
                if (actual != null && candidates.Contains(actual) && AttachedOnce(actual, item) &&
                    !origInv.childItems.Contains(item) && SaveRecord.PlayerItem(item))
                {
                    origInv.Validate();
                    GunsmithMod.Log("ItemShapes: relocated " + DescribeItem(item)
                        + " from " + DescribeInventory(origInv)
                        + " to " + DescribeInventory(actual));
                    return true;
                }

                // A callback may have redirected this particular move to the
                // transient counter. Never touch a pre-existing counter item.
                if (actual != null && actual != origInv && actual == entry.frontInvinvElement &&
                    actual.childItems.Contains(item) && SaveRecord.PlayerItem(item))
                {
                    try { actual.Expel(item); }
                    catch (Exception e) { GunsmithMod.Warn("ItemShapes: returning redirected item: " + e.Message); }
                    actual = item.parentInventory;
                }
                if (actual != null && actual != origInv)
                    throw new InvalidOperationException("Unexpected inventory for " + DescribeItem(item));
                if (actual == null && !IsDestroyed(item) && !origInv.childItems.Contains(item) &&
                    !targetInv.childItems.Contains(item))
                {
                    item.shape = oldShape;
                    item.modifiedShape = oldModShape;
                    item.modifiedXOrigin = oldXOrigin;
                    item.modifiedYOrigin = oldYOrigin;
                    try { AcceptForAlignment(origInv, item, restoring: true); }
                    catch (Exception e)
                    {
                        GunsmithMod.Warn("ItemShapes: restoring " + DescribeItem(item) + ": " + e.Message);
                    }
                }
                if (!AttachedOnce(origInv, item) || targetInv.childItems.Contains(item))
                    throw new InvalidOperationException("Could not restore " + DescribeItem(item) + " to " + DescribeInventory(origInv));
                // ApplyShapeCore restores the saved transform again after the inventory's validation.
                return false;
            }

            return false;
        }

        private static void AddFallback(List<GameInventory> list, GameInventory inv, GameInventory exclude)
        {
            if (inv == null || ReferenceEquals(inv, exclude) || !IsGridInventory(inv))
                return;
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], inv))
                    return;
            }
            list.Add(inv);
        }

        private static bool IsRiskyForShowcase(GameItem item)
        {
            if (item == null)
                return false;
            if (item.IsTag("CONTRABAND_ITEM_TAG") || item.IsTag("STOLEN_TAG"))
                return true;
            if (Cabinets.IsCabinet(item))
            {
                List<GameItem> children = GraphUtils.FindAllChildrenType<GameItem>(item, null, null);
                if (children != null)
                {
                    for (int i = 0; i < children.Count; i++)
                    {
                        GameItem child = children[i];
                        if (child != null && (child.IsTag("CONTRABAND_ITEM_TAG") || child.IsTag("STOLEN_TAG")))
                            return true;
                    }
                }
            }
            return false;
        }

        internal static List<GameItem> CollectAllStoreItems(EmporiumEntry entry)
        {
            var seen = new HashSet<GameItem>();
            var list = new List<GameItem>();

            AddItems(seen, list, entry.GetAllOwnedItems(false, true));
            AddItems(seen, list, entry.GetAllItems());
            AddInventoryTree(seen, list, entry.invElement);
            AddInventoryTree(seen, list, entry.backInvinvElement);
            AddInventoryTree(seen, list, entry.frontInvinvElement);
            AddInventoryTree(seen, list, entry.showcaseElement);
            AddInventoryTree(seen, list, entry.hiddenElement);
            AddItems(seen, list, HiddenStashHelper.GetParkedItems());
            AddInventoryTree(seen, list, entry.afterhourInventory);
            AddInventoryTree(seen, list, entry.backInvinvElementCounter);
            AddInventoryTree(seen, list, entry.hirelingInv);
            AddInventoryTree(seen, list, entry.soldElement);
            AddInventoryTree(seen, list, entry.cassettePlayerElement);
            AddInventoryTree(seen, list, entry.trashcan);
            AddInventoryTree(seen, list, entry.dossier);
            return list;
        }

        private static void AddItems(HashSet<GameItem> seen, List<GameItem> list, List<GameItem> source)
        {
            if (source == null)
                return;
            for (int i = 0; i < source.Count; i++)
            {
                GameItem item = source[i];
                if (item != null && seen.Add(item))
                    list.Add(item);
            }
        }

        private static void AddInventoryTree(HashSet<GameItem> seen, List<GameItem> list, GraphNodeStorage root)
        {
            if (root == null)
                return;
            AddItems(seen, list, GraphUtils.FindAllChildrenType<GameItem>(root, null, null));
        }

        internal static int NestingDepth(GameItem item)
        {
            int depth = 0;
            GameItem cur = item;
            while (cur != null && cur.parentInventory != null && depth < 16)
            {
                cur = cur.parentInventory.GetParentItem();
                if (cur != null)
                    depth++;
            }
            return depth;
        }

        private static bool IsRootedInLiveStore(GameItem item)
        {
            EmporiumEntry entry = EmporiumEntry.Instance;
            if (entry == null || item == null || item.parentInventory == null)
                return false;
            GraphNodeStorage root = GameItem.GetRootNode(item);
            if (root == null)
                return false;
            return ReferenceEquals(root, entry.invElement)
                || ReferenceEquals(root, entry.backInvinvElement)
                || ReferenceEquals(root, entry.backInvinvElementCounter)
                || ReferenceEquals(root, entry.frontInvinvElement)
                || ReferenceEquals(root, entry.showcaseElement)
                || ReferenceEquals(root, entry.hiddenElement)
                || ReferenceEquals(root, entry.afterhourInventory)
                || ReferenceEquals(root, entry.afterhourWindow)
                || ReferenceEquals(root, entry.hirelingInv)
                || ReferenceEquals(root, entry.soldElement)
                || ReferenceEquals(root, entry.docInvElement)
                || ReferenceEquals(root, entry.trashInvElement)
                || ReferenceEquals(root, entry.vendingMachineElement)
                || ReferenceEquals(root, entry.vendingFountainElement)
                || ReferenceEquals(root, entry.cassettePlayerElement)
                || ReferenceEquals(root, entry.invWindow)
                || ReferenceEquals(root, entry.backInvWindow)
                || ReferenceEquals(root, entry.frontInvWindow)
                || ReferenceEquals(root, entry.showcaseWindow)
                || ReferenceEquals(root, entry.hiddenWindow)
                || ReferenceEquals(root, entry.hirelingWindow)
                || ReferenceEquals(root, entry.docInvWindow)
                || ReferenceEquals(root, entry.trashInvWindow)
                || ReferenceEquals(root, entry.vendingMachineWindow)
                || ReferenceEquals(root, entry.vendingFountainWindow)
                || ReferenceEquals(root, entry.cassettePlayerWindow)
                || ReferenceEquals(root, entry.trashcan)
                || ReferenceEquals(root, entry.dossier);
        }

        internal static bool TryGetModSprite(string modId, string spriteKey, out Sprite sprite)
        {
            sprite = null;
            if (string.IsNullOrEmpty(modId) || string.IsNullOrEmpty(spriteKey))
                return false;
            List<LoadedMod> mods = ModLoader.Mods;
            if (mods == null)
                return false;
            for (int i = 0; i < mods.Count; i++)
            {
                LoadedMod m = mods[i];
                if (m != null && m.Manifest != null && m.Manifest.ID == modId && m.Sprites != null)
                    return m.Sprites.TryGetValue(spriteKey, out sprite) && sprite != null;
            }
            return false;
        }

        private static int GridSize()
        {
            return UISettings.current != null && UISettings.current.gridSize > 0 ? UISettings.current.gridSize : 16;
        }

        private static bool SpriteMatchesDefSize(Sprite sprite, ShapeDef def)
        {
            if (sprite == null || def == null)
                return false;
            int gs = GridSize();
            Rect r = sprite.rect;
            int cols = (int)r.width / gs;
            int rows = (int)r.height / gs;
            return cols == def.CanvasCols && rows == def.Rows + def.TrimTop + def.TrimBottom;
        }

        private static void WarnSizeMismatchOnce(string modId, string spriteKey, Sprite sprite, ShapeDef def)
        {
            string token = modId + ":" + spriteKey;
            if (!warnedSizeMismatch.Add(token))
                return;
            int gs = GridSize();
            Rect r = sprite.rect;
            GunsmithMod.Warn("ItemShapes: sprite '" + token + "' is "
                + ((int)r.width / gs) + "x" + ((int)r.height / gs)
                + " cells, expected sprite size " + def.CanvasCols + "x" + (def.Rows + def.TrimTop + def.TrimBottom)
                + "; falling back to sprite sampling");
        }

        private static int NormalizeOrientation(int orientation)
        {
            int o = orientation % 4;
            return o < 0 ? o + 4 : o;
        }

        private static int[] BuildOrientationOrder(int origOrientation)
        {
            int o = NormalizeOrientation(origOrientation);
            return new[] { o, (o + 1) % 4, (o + 2) % 4, (o + 3) % 4 };
        }

        private static bool IsDestroyed(GameItem item)
        {
            var elem = item as GameItemElement;
            return elem != null && elem.IsDestroyed();
        }

        private static string DescribeItem(GameItem item)
        {
            if (item == null)
                return "<null>";
            return (item.identifier ?? "?") + " (sprite=" + (item.spritePath ?? "?") + ", uid=" + item.uniqueId + ")";
        }

        private static string DescribeInventory(GameInventory inv)
        {
            if (inv == null)
                return "<null>";
            EmporiumEntry entry = EmporiumEntry.Instance;
            if (entry != null)
            {
                if (ReferenceEquals(inv, entry.invElement)) return "storage(invElement)";
                if (ReferenceEquals(inv, entry.backInvinvElement)) return "backCounter(backInvinvElement)";
                if (ReferenceEquals(inv, entry.backInvinvElementCounter)) return "backCounterSecondary";
                if (ReferenceEquals(inv, entry.frontInvinvElement)) return "frontCounter(frontInvinvElement)";
                if (ReferenceEquals(inv, entry.showcaseElement)) return "showcase(showcaseElement)";
                if (ReferenceEquals(inv, entry.hiddenElement)) return "hidden(hiddenElement)";
                if (ReferenceEquals(inv, entry.afterhourInventory)) return "afterhourInventory";
                if (ReferenceEquals(inv, entry.hirelingInv)) return "hirelingInv";
                if (ReferenceEquals(inv, entry.soldElement)) return "soldElement";
            }
            GameItem owner = inv.GetParentItem();
            if (owner != null)
                return "container(" + (owner.identifier ?? "?") + ")";
            return !string.IsNullOrEmpty(inv.identifier) ? inv.identifier : inv.GetType().Name;
        }
    }

    // The native decoder validates each slot while the other slots are still
    // being linked. Its per-part union can grow the gun and shift a mirrored
    // or rotated anchor. Wait for the whole graph, then restore compatible
    // footprints together before the carrier is emptied or migrations run.
    internal static partial class ItemShapes
    {
        private sealed class DecodedFit
        {
            internal GameItem Gun;
            internal GridShape Saved, Previous;
            internal int X, Y, PreviousX, PreviousY;
        }

        private static bool SameMask(GridShape a, GridShape b)
        {
            return a != null && b != null && a.GetOutsideBounds() == b.GetOutsideBounds() && ShapesLocalEqual(a, b);
        }

        private static bool SameSavedItem(SaveItemNode node, GameItem item)
        {
            return item != null && !IsDestroyed(item) && node.uniqueId > 0 && item.uniqueId == node.uniqueId &&
                node.identifier == item.identifier && node.unitCount == 1 && item.unitCount == 1 &&
                item.spriteAtlasPath == node.spriteAtlasPath && item.spritePath == node.spritePath &&
                node.itemShape != null && SameMask(item.shape, node.itemShape.Build());
        }

        private static DecodedFit ExactFit(SaveItemNode node, Dictionary<long, SaveItemNode> nodes)
        {
            GameItem gun = node.tempLink;
            if (node.itemModifiedShape == null || gun.modifiedShape == null || !SameSavedItem(node, gun) ||
                !gun.useSpriteFromMod || gun.spriteAtlasPath != GunsmithMod.ModId || !SaveRecord.PlayerItem(gun) ||
                !G009Data.HostsByItemId.TryGetValue(node.identifier, out var host) ||
                !host.IsFirearm || !host.Moddable || host.IsAddOn2077 || gun.IsTag("GUN_FRAME_TAG") ||
                !G009Data.TryGetComposition(host.Code, out var spec) ||
                !TryGet(gun.spritePath, out var def) || !MatchesShape(gun.shape, def) ||
                !TryGetModSprite(GunsmithMod.ModId, gun.spritePath, out var sprite) || !SpriteMatchesDefSize(sprite, def))
                return null;

            var parts = Mounting.Resolve(gun, true, false, out var rejected);
            if (rejected.Count != 0 || parts.Count != node.childItems.Count ||
                gun.FindAllChildItems().Count != parts.Count) return null;
            string body = spec.BareSpriteKey;
            var seen = new HashSet<GameItem>();
            foreach (long id in node.childItems)
            {
                if (!nodes.TryGetValue(id, out var child)) return null;
                var part = child.tempLink;
                if (!SameSavedItem(child, part) || !seen.Add(part) || !SaveRecord.PlayerItem(part) ||
                    part.parentInventory?.GetParentItem() != gun || string.IsNullOrEmpty(part.identifier) ||
                    !G009Data.AccessoriesByItemId.TryGetValue(part.identifier, out var accessory)) return null;
                string uid = Mounting.GetSlotUid(part);
                if (uid == null || !parts.TryGetValue(uid, out var actual) || actual != part ||
                    child.itemState == null || !child.itemState.IsTag(Mounting.SlotUidTag) ||
                    child.itemState.GetTag(Mounting.SlotUidTag).GetString() != uid) return null;
                if (accessory.IsVanillaMod)
                {
                    if (part.useSpriteFromMod || part.spriteAtlasPath != accessory.VanillaSpriteAtlas ||
                        part.spritePath != accessory.VanillaSpriteName) return null;
                }
                else if (!part.useSpriteFromMod || part.spriteAtlasPath != GunsmithMod.ModId ||
                    part.spritePath != accessory.SpriteKey || !TryGet(part.spritePath, out var shape) ||
                    !MatchesShape(part.shape, shape)) return null;
                if (uid == spec.ConditionSlotUid && accessory.Code == spec.ConditionPartCode)
                    body = spec.ConditionSpriteKey;
            }
            if (body != gun.spritePath) return null;

            // A missing composition must never fall through as a matching raw
            // union. Also require the live shape calculation to agree with GSE.
            var saved = node.itemModifiedShape.Build();
            var fit = (default(GridShape), 0, 0, gun.modifiedState);
            Mounting.ApplyComposite(gun, host, ref fit);
            if (!SameMask(fit.Item1, saved)) return null;
            var live = gun.ComputeModifiedShapeState(null, null, null, null, null);
            if (!SameMask(live.Item1, saved) || live.Item2 != fit.Item2 || live.Item3 != fit.Item3) return null;
            return new DecodedFit { Gun = gun, Saved = saved, X = fit.Item2, Y = fit.Item3,
                Previous = gun.modifiedShape, PreviousX = gun.modifiedXOrigin, PreviousY = gun.modifiedYOrigin };
        }

        private static void RestoreDecodedGrid(GameInventory grid, List<DecodedFit> group,
            Dictionary<GameItem, SaveItemNode> savedItems)
        {
            var members = grid.childItems;
            if (!GetGridDimensions(grid, out int width, out int height)) return;
            foreach (var plan in group)
            {
                var at = plan.Saved;
                if (!AttachedOnce(grid, plan.Gun) || at.minX < 0 || at.minY < 0 ||
                    at.minX > width - at.globalWidth || at.minY > height - at.globalHeight) return;
                // Reject an already overlapping save even if a neighbour has
                // moved in the meantime. Current obstacles are checked below.
                foreach (var other in members)
                {
                    if (other == plan.Gun) continue;
                    if (!savedItems.TryGetValue(other, out var peer) || peer.itemModifiedShape == null ||
                        at.Intersects(peer.itemModifiedShape.Build(), null)) return;
                }
            }

            bool committed = false;
            try
            {
                foreach (var plan in group)
                {
                    plan.Gun.modifiedShape = plan.Saved;
                    plan.Gun.modifiedXOrigin = plan.X;
                    plan.Gun.modifiedYOrigin = plan.Y;
                }
                // No ignored neighbours. Let the real inventory test every final
                // mask with the complete set of proposed positions visible.
                foreach (var plan in group)
                    if (!CanPlaceInSameGrid(grid, plan.Gun, plan.Saved)) return;
                committed = true;
            }
            finally
            {
                if (!committed)
                    foreach (var plan in group)
                    {
                        plan.Gun.modifiedShape = plan.Previous;
                        plan.Gun.modifiedXOrigin = plan.PreviousX;
                        plan.Gun.modifiedYOrigin = plan.PreviousY;
                    }
            }
            foreach (var plan in group) plan.Gun.Validate();
        }

        [HarmonyPatch(typeof(SaveManager), nameof(SaveManager.DecodeNodes))]
        private static class DecodedGridPatch
        {
            private static void Postfix(List<SaveItemNode> __0)
            {
                if (SaveManager.IsDecoding || GunsmithMod.VanillaReplaceOnlyMode || __0 == null) return;
                try
                {
                    if (!__0.Exists(n => n?.tempLink?.spriteAtlasPath == GunsmithMod.ModId &&
                        n.childItems != null && n.childItems.Count != 0 && IsGridInventory(n.tempLink.parentInventory) &&
                        !string.IsNullOrEmpty(n.identifier) && G009Data.HostsByItemId.ContainsKey(n.identifier))) return;
                    var nodes = new Dictionary<long, SaveItemNode>();
                    var saved = new Dictionary<GameItem, SaveItemNode>();
                    var groups = new Dictionary<GameInventory, List<DecodedFit>>();
                    foreach (var node in __0)
                    {
                        if (node == null || node.tempLink == null || nodes.ContainsKey(node.uuid) || saved.ContainsKey(node.tempLink)) return;
                        nodes.Add(node.uuid, node);
                        saved.Add(node.tempLink, node);
                    }
                    foreach (var node in __0)
                    {
                        var grid = node.tempLink.parentInventory;
                        if (!IsGridInventory(grid) || node.childItems == null || node.childItems.Count == 0 ||
                            string.IsNullOrEmpty(node.identifier) || !G009Data.HostsByItemId.ContainsKey(node.identifier)) continue;
                        var plan = ExactFit(node, nodes);
                        if (plan == null) continue;
                        if (!groups.TryGetValue(grid, out var group)) groups.Add(grid, group = new List<DecodedFit>());
                        group.Add(plan);
                    }
                    foreach (var group in groups) RestoreDecodedGrid(group.Key, group.Value, saved);
                }
                catch (Exception e)
                {
                    // A compatibility check must never abort PlayerStore.DecodeSaveItem.
                    GunsmithMod.Warn("ItemShapes: decoded grid check: " + e.Message);
                }
            }
        }
    }

    // DecodeNodesInternal normally restores the saved atlas/key without changing useSpriteFromMod.
    // Keep the factory's whole selection before a cabinet slot first validates the item.
    [HarmonyPatch(typeof(SaveManager), "IsRetiredItemSprite", new[] { typeof(SaveItemNode) })]
    internal static class VanillaGunSavedSpritePatch
    {
        private static void Postfix(SaveItemNode __0, ref bool __result)
        {
            if (!__result && SaveManager.IsDecoding && __0 != null
                && ItemShapes.IsOldVanillaSprite(__0.identifier, __0.spriteAtlasPath, __0.spritePath))
                __result = true;
        }
    }

    // Intercepts GameItem.SetSpriteAndShapeFromMod for GunsmithExpansion and GunsmithExpansion2077 so every
    // created or sprite-toggled item receives its compile-time explicit GridShape with full orientation/flip safety.
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.SetSpriteAndShapeFromMod), new[] { typeof(string), typeof(string) })]
    internal static class ItemShapesSetSpritePatch
    {
        private static bool Prefix(GameItem __instance, string modId, string spriteKey, ref GameItem __result)
        {
            if (!ItemShapes.IsManagedMod(modId))
                return true;
            try
            {
                if (ItemShapes.TryHandleSetSpriteAndShapeFromMod(__instance, modId, spriteKey))
                {
                    __result = __instance;
                    return false;
                }
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("ItemShapes patch on " + (spriteKey ?? "?") + ": " + e.Message);
            }
            return true;
        }
    }

    // Inventory grid D. Search the 16x16 pixel phases on the composite, then
    // break ties by the usable inventory space left around the silhouette.
    // The independent per-slot masks remain available for native drop previews.
    internal sealed class CompositeGrid
    {
        internal int Width, Height, DrawX, DrawY;
        internal byte[] Mask;

        private readonly int[,] sums;
        private readonly int[] top, end;
        private readonly int left, right, first, dw, dh;
        private readonly int widthPx, heightPx;
        private const int Cell = 16;

        private sealed class Choice
        {
            internal int[] Rows, Ink, Cost;
            internal int W, X, Y, Ex, Ey, Trim;
        }

        private CompositeGrid(byte[] alpha, int width, int height)
        {
            widthPx = width;
            heightPx = height;
            sums = new int[height + 1, width + 1];
            top = new int[width];
            end = new int[width];
            left = width;
            for (int y = 0; y < height; ++y)
            {
                int count = 0;
                for (int x = 0; x < width; ++x)
                {
                    if (alpha[y * width + x] != 0)
                    {
                        if (end[x] == 0) top[x] = y;
                        end[x] = y + 1;
                        left = Math.Min(left, x);
                        right = Math.Max(right, x + 1);
                        ++count;
                    }
                    sums[y + 1, x + 1] = sums[y, x + 1] + count;
                }
            }
            for (int x = right - 2; x >= 0; --x)
            {
                top[x] = end[x] == 0 ? top[x + 1] : Math.Min(top[x], top[x + 1]);
                end[x] = Math.Max(end[x], end[x + 1]);
            }
            if (left >= right) return;
            first = top[left];
            dw = right - left;
            dh = end[left] - first;
        }

        private CompositeGrid(Choice selected)
        {
            Width = selected.W;
            Height = selected.Rows.Length;
            DrawX = selected.X;
            DrawY = selected.Y - Cell * selected.Trim;
            Mask = new byte[Width * Height];
            for (int y = 0; y < Height; ++y)
                for (int x = 0; x < Width; ++x)
                    Mask[y * Width + x] = (byte)((selected.Rows[y] >> x) & 1);
        }

        internal static CompositeGrid Fit(byte[] alpha, int width, int height)
        {
            if (width <= 0 || height <= 0 || width > 464 || height > 256) return null;
            var solver = new CompositeGrid(alpha, width, height);
            if (solver.dw == 0) return null;
            var selected = solver.Select();
            return selected == null ? null : new CompositeGrid(selected);
        }

        private int Count(int x, int y, int r, int b)
        {
            x = Math.Max(0, x); y = Math.Max(0, y);
            r = Math.Min(widthPx, r); b = Math.Min(heightPx, b);
            if (x >= r || y >= b) return 0;
            return sums[b, r] - sums[b, x] - sums[y, r] + sums[y, x];
        }

        private static int Bits(int value)
        {
            int count = 0;
            while (value != 0) { value &= value - 1; count++; }
            return count;
        }

        private struct Metrics
        {
            internal int Cells, Breaks, Perimeter, Tips, Corners, Solid;
        }

        private static bool Measure(int[] rows, int w, out Metrics m)
        {
            m = default;
            int shared = 0, columns = 0, used = 0;
            int[] seen = new int[rows.Length];
            for (int i = 0; i < rows.Length; ++i)
                if (rows[i] != 0) { seen[i] = rows[i] & -rows[i]; break; }
            bool changed;
            do
            {
                changed = false;
                for (int i = 0; i < rows.Length; ++i)
                {
                    int reach = seen[i] | (seen[i] << 1) | (seen[i] >> 1);
                    if (i > 0) reach |= seen[i - 1];
                    if (i + 1 < rows.Length) reach |= seen[i + 1];
                    reach &= rows[i];
                    if (reach != seen[i]) { changed = true; seen[i] = reach; }
                }
            } while (changed);
            for (int i = 0; i < rows.Length; ++i)
            {
                int row = rows[i];
                if (seen[i] != row) return false;
                if (row == 0) continue;
                ++used;
                columns |= row;
                int up = i > 0 ? rows[i - 1] : 0;
                int down = i + 1 < rows.Length ? rows[i + 1] : 0;
                m.Cells += Bits(row);
                shared += Bits((row >> 1) & row) + Bits(row & up);
                int l = row << 1, r = row >> 1;
                int many = (l & r) | ((l | r) & (up | down)) | (up & down);
                m.Tips += Bits(row & (l | r | up | down) & ~many);
                m.Corners += Bits(row & up & l & ~(up << 1)) + Bits(row & up & r & ~(up >> 1))
                    + Bits(row & down & l & ~(down << 1)) + Bits(row & down & r & ~(down >> 1));
                for (int j = i, common = row; j < rows.Length && (common &= rows[j]) != 0; ++j)
                {
                    int length = 0;
                    for (int run = common; run != 0; run &= run << 1) ++length;
                    m.Solid = Math.Max(m.Solid, (j - i + 1) * length);
                }
            }
            m.Breaks = 2 * m.Cells - shared - used - Bits(columns);
            m.Perimeter = 4 * m.Cells - 2 * shared;
            return m.Cells != 0;
        }

        private static int Compare(int[] a, int[] b)
        {
            for (int i = 0; i < a.Length; ++i)
                if (a[i] != b[i]) return a[i].CompareTo(b[i]);
            return 0;
        }

        private int Tip(int x, int dy, out int gap)
        {
            int a = top[x] + dy, b = end[x] + dy - 1;
            int n = (b >> 4) - (a >> 4) + 1;
            gap = n == 1 ? Math.Abs((a & 15) + (b & 15) - 15) : 16;
            return n;
        }

        private List<Choice> Phases(bool minimal)
        {
            var pool = new List<Choice>();
            for (int sy = 0; sy < Cell; ++sy)
                for (int sx = 0; sx < Cell; ++sx)
                {
                    int w = (sx + dw + 15) / Cell, h = (sy + dh + 15) / Cell;
                    if (minimal != (w == (dw + 15) / Cell && h == (dh + 15) / Cell)) continue;
                    int dx = sx - left, dy = sy - first;
                    int rx = w * Cell - sx - dw, by = h * Cell - sy - dh;
                    int ex = Math.Abs(sx - rx), ey = Math.Abs(sy - by);
                    int[] rows = new int[h], ink = new int[w * h];
                    for (int j = 0; j < h; ++j)
                        for (int i = 0; i < w; ++i)
                        {
                            int x = i * Cell - dx, y = j * Cell - dy;
                            int n = Count(x, y, x + Cell, y + Cell);
                            ink[j * w + i] = n;
                            if (n != 0) rows[j] |= 1 << i;
                        }
                    if (!Measure(rows, w, out var m)) continue;
                    int vr = Tip(Math.Max(0, (w - 1) * Cell - dx), dy, out int va);
                    int tr = Tip(Math.Max(0, right - 8), dy, out int ta);
                    pool.Add(new Choice { W = w, X = dx, Y = dy, Rows = rows, Ink = ink, Ex = ex, Ey = ey,
                        Cost = new[] { w * h, m.Cells, m.Breaks, m.Perimeter, vr, tr, sy == 0 || by == 0 ? 1 : 0,
                            ta + va + ey, va, ex, sx == 0 || rx == 0 ? 1 : 0, Math.Abs(dx) + Math.Abs(dy), sx, sy } });
                }
            return pool;
        }

        private void Trim(Choice c)
        {
            int[] rows = c.Rows;
            if (rows.Length < 2) return;
            int[] original = (int[])rows.Clone();
            for (int j = 0; j < rows.Length; j += rows.Length - 1)
            {
                int y = j * Cell - c.Y;
                int neighbor = j == 0 ? 1 : j - 1;
                for (int i = 0; i < c.W;)
                {
                    if ((original[j] & (1 << i)) == 0) { ++i; continue; }
                    int start = i;
                    while (i < c.W && (original[j] & (1 << i)) != 0) i++;
                    if (i - start > 2) continue;
                    bool removable = true;
                    for (int k = start; k < i; ++k)
                    {
                        int n = c.Ink[j * c.W + k], x = k * Cell - c.X, edge = n <= 12 ? 4 : 3;
                        if (n > 22 || (original[neighbor] & (1 << k)) == 0 ||
                            Count(x, y + (j == 0 ? 0 : edge), x + Cell, y + Cell - (j == 0 ? edge : 0)) != 0)
                        { removable = false; break; }
                    }
                    if (!removable) continue;
                    Measure(rows, c.W, out var before);
                    int saved = rows[j];
                    rows[j] &= ~(((1 << (i - start)) - 1) << start);
                    if (!Measure(rows, c.W, out var after) || after.Breaks > before.Breaks) rows[j] = saved;
                }
            }
            c.Trim = rows[0] == 0 ? 1 : 0;
            int count = rows.Length - c.Trim - (rows[rows.Length - 1] == 0 ? 1 : 0);
            if (count == rows.Length) return;
            c.Rows = new int[count];
            Array.Copy(rows, c.Trim, c.Rows, 0, count);
        }

        private Choice Select()
        {
            var pool = Phases(true);
            bool minimal = pool.Count != 0;
            if (!minimal) pool = Phases(false);
            if (pool.Count == 0) return null;
            Choice baseline = pool[0], centered = null;
            int bestInk = 0;
            foreach (var c in pool)
            {
                if (Compare(c.Cost, baseline.Cost) < 0) baseline = c;
                if (c.Ex > 1 || c.Ey > 1) continue;
                int smallest = int.MaxValue;
                foreach (int v in c.Ink) smallest = Math.Min(smallest, v);
                if (smallest == 0) continue;
                if (smallest > bestInk || (smallest == bestInk && (c.X < centered.X || c.X == centered.X && c.Y < centered.Y)))
                { bestInk = smallest; centered = c; }
            }
            int strict = baseline.Rows.Length;
            Trim(baseline);
            if (!minimal) return baseline;
            if (strict == baseline.Rows.Length && centered != null)
            {
                if (baseline.Ex <= 1 && baseline.Ey <= 1 && Array.TrueForAll(baseline.Rows, r => r == (1 << baseline.W) - 1))
                    return baseline;
                return centered;
            }
            Measure(baseline.Rows, baseline.W, out var reference);
            var choices = new Dictionary<string, Choice>();
            foreach (var c in pool)
            {
                int shift = Math.Max(c.Ex, c.Ey);
                if (shift / 2 > 4) continue;
                if (c != baseline) Trim(c);
                if (c.Rows.Length != baseline.Rows.Length || !Measure(c.Rows, c.W, out var m) ||
                    m.Breaks > reference.Breaks || m.Solid < reference.Solid || m.Tips > reference.Tips) continue;
                int slivers = 0, used = 0, min = int.MaxValue;
                for (int j = 0; j < c.Rows.Length; ++j)
                    for (int i = 0; i < c.W; ++i)
                        if ((c.Rows[j] & (1 << i)) != 0)
                        {
                            int n = c.Ink[(j + c.Trim) * c.W + i];
                            if (n <= 2) slivers++;
                            used += n;
                            min = Math.Min(min, n);
                        }
                c.Cost = new[] { m.Breaks, -m.Solid, slivers, m.Tips, m.Corners, shift,
                    c.Ex + c.Ey, m.Cells, sums[heightPx, widthPx] - used, -min, c.X, c.Y };
                string key = string.Join(",", c.Rows);
                if (!choices.TryGetValue(key, out var old) || Compare(c.Cost, old.Cost) < 0) choices[key] = c;
            }
            if (choices.Count == 0) return baseline;
            var ordered = new List<Choice>(choices.Values);
            ordered.Sort((a, b) => Compare(a.Cost, b.Cost));
            var winner = ordered[0];
            int[] cost = winner.Cost, origin = null, rank = null;
            for (int i = 1; i < ordered.Count; ++i)
            {
                var other = ordered[i];
                int[] c = other.Cost;
                if (c[0] > cost[0] || c[1] > cost[1] || c[2] > cost[2] || c[3] > cost[3]) continue;
                if (origin == null)
                {
                    origin = Space.Evaluate(winner);
                    rank = Rank(cost, origin);
                }
                int[] v = Space.Evaluate(other);
                if (v[1] < origin[1] || v[2] < origin[2] || (v[0] == origin[0] && v[1] == origin[1])) continue;
                int[] score = Rank(c, v);
                if (Compare(score, rank) < 0) { rank = score; winner = other; }
            }
            return winner;
        }

        private static int[] Rank(int[] c, int[] v)
            => new[] { -v[0], -v[1], c[1], -v[3], -v[5], v[4], c[3], c[0], c[2], c[5] / 2, c[7] };

        private sealed class Space
        {
            // T-073 inventory-footprints.json. Rotate only distinct placements.
            private static readonly string[] footprints =
            {
                "1/1",
                "111",
                "111/100",
                "1111",
                "11/11",
                "111/110",
                "1111/1100",
                "1111/0011",
                "1111/0110",
                "111/111",
                "11111/01100",
                "11111/11100",
                "11111/01110",
                "1111/1111",
                "11111/11100/10000",
                "1111/1111/1000",
                "11111/01100/01100",
                "1111/1110/1100",
                "1111111/1100000/1000000",
                "011111/011100/110000",
                "11111/11100/11000",
                "01111/11110/11000",
                "1111111/0111000",
                "111111/111100",
                "11111/11111",
                "11111/11111/10000",
                "111111/111000/110000",
                "1111/1111/1110",
                "111111111/001110000",
                "11111/11111/11000",
                "111111/111111",
                "000000001/111111111/001110000",
                "1111111111/1110000000",
                "111111/111111/100000",
                "1111111111/1001100000",
                "11111/11110/11110",
                "111111/111111/110000",
                "111111111/111110000",
                "1111111/0011100/0001100/0001100",
                "1111111/1111111",
                "00011111111/11111100000/10000000000",
                "0111111111/1111000000/1100000000",
                "111111111/111100000/110000000",
                "0000001/1111111/1111111",
                "00011100/11111111/11110000",
                "11111/11111/11111",
                "11111111111/11111000000",
                "000001000/111111111/111111000",
                "1111111/1111110/1110000",
                "1111111111/1111110000",
                "1111110/1111111/0111000",
                "01100/11110/11111/11111",
                "11111111/11111111",
                "111111111111/111100000000/100000000000",
                "11111111111/11110000000/11000000000",
                "111111111111/111110000000",
                "1111111111/1111000000/1011000000",
                "11111111111/11111100000",
                "1111111/0111100/0111100/0001100",
                "1111111/1111110/1101000/0001000",
                "11111111/11111110/00011000",
                "111110/111111/001110/001110",
                "1111111111111/1111000000000/1000000000000",
                "00011111111/11111111000/11000000000",
                "1111111111111/1111100000000",
                "00011100000/11111111111/11110000000",
                "111111111111/111111000000",
                "111111111/111111000/110010000",
                "1111111/1111110/1111000/0001000",
                "111111111/111111111",
                "111111/111111/111111",
                "0111111111111/1111110000000/1000000000000",
                "111111111111/111110000000/110000000000",
                "011111111111/111111000000/110000000000",
                "111111111111/111111000000/001000000000",
                "001111111111/111111000000/111000000000",
                "11111111111111/11111000000000",
                "1111111111111/1111110000000",
                "0000001000/1111111111/1111110000/0011000000",
                "111111111/111111111/000100000",
                "111111111/111111110/001100000",
                "11111110/11111111/11110000",
                "1111111111/1111111110",
                "11111111111111/11111000000000/10000000000000",
                "11111111111/11111111000/00010000000",
                "000011111111/111111100000/111110000000",
                "1111111111/0111111110/0011000000",
                "1111111111111/1111111000000",
                "111111111/111111110/001110000",
                "111111111/111111111/000011000",
                "1111111111/1111111111",
                "11111111111111/11111100000000/10000000000000",
                "0001111111111/1111111110000/1100000000000",
                "00111111111111/11111100000000/11100000000000",
                "0000111111111/1111111110000/1110000000000",
                "001111111111/111111100000/111100000000",
                "11111111111/11111111100/00010000000",
                "0011111100/1111111111/1111100000",
                "1111111/1111111/1111000/1101000",
                "111111111/100111110/100011010/000011000",
                "111111111/111111110/000101100/000000100",
                "01111111111111/11111100000000/11100000000000",
                "1111111111/1111111111/0011000000",
                "1111111111/1111111111/0001100000",
                "000111111111/111111110000/111100010000",
                "11111111111/11111111111",
                "111111111111/111111111100/000100000000",
                "011111111111/111111110000/110011000000",
                "000111111111/111111111100/110011000000",
                "11111111/11111111/10011110/00000110",
                "0000111111111/1111111111100/1111000000000",
                "111111111111/111111111100/000110000000",
                "01111111111/01111111111/11110000000",
                "000111111111/111111111100/111101000000",
                "000111111100/111111111111/110111000000",
                "000001110/111111111/111111110/000111100",
                "1111111110/1111111111/1011001100",
                "1111111111111/1111110000110/0001000000110",
                "00011111111/11111111111/10011100000/00010100000",
                "1111111111111111/1101111110000000/0100000010000000",
                "1111111111/1111111111/0001110000/0001110000",
                "0001111100001/1111111111111/1111100000100/0000000000100",
                "00001111111111/11111111111110/11110000000000",
                "011111111111/111111111111/110110000000",
                "0001111110/1111111111/1111111111/0000010000",
                "00000011000/11111111111/11111111111/11011000000",
                "1111111111/1111111111/1111111100",
                "1111111111/1111111110/1111110110/0011000000",
                "1111111111111/1111111111111/1001110000000",
                "1111111111111111/1111111111000000/0111011000000000",
                "001111111110/111111111111/110111111111",
                "11111111111111111/11111111111111111",
                "11111111111111111/11111111111100000/01011000000100000/00000000001100000",
                "11111111111111111/11111111011000000/10010110011000000/10000000011000000",
                "11111111100010/11111111111111/11111111111111/00011000000000",
            };

            private struct Tile
            {
                internal ulong Mask;
                internal int Size;
            }

            private readonly List<Tile> tiles = new List<Tile>();
            private readonly Dictionary<ulong, (int, int)> memo = new Dictionary<ulong, (int, int)>();
            private int kinds;

            private static string[] Rotate(string[] shape)
            {
                var next = new string[shape[0].Length];
                for (int i = 0; i < next.Length; ++i)
                    for (int y = shape.Length - 1; y >= 0; --y) next[i] += shape[y][i];
                return next;
            }

            private static readonly List<List<string[]>> rotations = Rotations();

            private static List<List<string[]>> Rotations()
            {
                var sets = new List<List<string[]>>();
                foreach (string source in footprints)
                {
                    var variants = new List<string[]>();
                    string[] shape = source.Split('/');
                    do
                    {
                        variants.Add(shape);
                        shape = Rotate(shape);
                    } while (variants.Count < 4 && string.Join("/", shape) != source);
                    sets.Add(variants);
                }
                return sets;
            }

            private void AddShapes(int[,] holes, int w, int h)
            {
                foreach (var variants in rotations)
                {
                    int start = tiles.Count;
                    foreach (string[] shape in variants)
                    {
                        int sw = shape[0].Length, sh = shape.Length;
                        for (int y = 0; y + sh <= h; ++y)
                            for (int x = 0; x + sw <= w; ++x)
                            {
                                ulong bits = 0;
                                int size = 0;
                                bool fit = true;
                                for (int j = 0; fit && j < sh; ++j)
                                    for (int i = 0; i < sw; ++i)
                                        if (shape[j][i] == '1')
                                        {
                                            int index = holes[y + j, x + i];
                                            if (index < 0) { fit = false; break; }
                                            bits |= 1UL << index;
                                            ++size;
                                        }
                                if (fit) tiles.Add(new Tile { Mask = bits, Size = size });
                            }
                    }
                    if (start != tiles.Count) ++kinds;
                }
            }

            private (int, int) Pack(ulong board)
            {
                if (board == 0) return (0, 0);
                if (memo.TryGetValue(board, out var saved)) return saved;
                ulong rest = board & (board - 1);
                var best = Pack(rest);
                foreach (var tile in tiles)
                {
                    if ((tile.Mask & (board ^ rest)) == 0 || (tile.Mask & board) != tile.Mask) continue;
                    var v = Pack(board ^ tile.Mask);
                    int filled = tile.Size + v.Item1, pieces = 1 + v.Item2;
                    if (filled > best.Item1 || filled == best.Item1 && pieces < best.Item2) best = (filled, pieces);
                }
                memo[board] = best;
                return best;
            }

            internal static int[] Evaluate(Choice c)
            {
                int h = c.Rows.Length, count = 0;
                var holes = new int[h, c.W];
                for (int x = 0; x < c.W; ++x)
                    for (int y = 0; y < h; ++y)
                        holes[y, x] = (c.Rows[y] & (1 << x)) == 0 ? count++ : -1;
                if (count <= 1 || count > 63) return new int[6];
                var s = new Space();
                s.AddShapes(holes, c.W, h);
                int largest = 0, filled = 0, pieces = 0, two = 0;
                ulong board = (1UL << count) - 1;
                foreach (var tile in s.tiles) largest = Math.Max(largest, tile.Size);
                foreach (var tile in s.tiles)
                {
                    if (tile.Size != largest) continue;
                    var v = s.Pack(board ^ tile.Mask);
                    if (largest + v.Item1 > filled || (largest + v.Item1 == filled && 1 + v.Item2 < pieces))
                    { filled = largest + v.Item1; pieces = 1 + v.Item2; }
                    two = Math.Max(two, largest);
                    foreach (var other in s.tiles)
                        if ((tile.Mask & other.Mask) == 0) two = Math.Max(two, largest + other.Size);
                }
                return new[] { largest, filled, s.Pack(board).Item1, two, pieces, s.kinds };
            }
        }
    }
}
