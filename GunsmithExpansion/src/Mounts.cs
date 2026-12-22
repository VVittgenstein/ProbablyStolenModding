using System;
using System.Collections.Generic;
using UnityEngine;
using Host = GunsmithExpansion.G009Data.HostDef;
using Overlay = GunsmithExpansion.G009Data.OverlayDef;

namespace GunsmithExpansion
{
    internal static partial class Mounting
    {
        private const int Cell = 16;
        internal static bool ReserveReturns(List<Move> moves, IList<GameGridInventory> destinations)
            => PlanReturns(moves, null, destinations);
        private static readonly int[] NeighborDx = { 1, -1, 0, 0 };
        private static readonly int[] NeighborDy = { 0, 0, 1, -1 };

        // Resolved coordinates include the art line, left edge, scene edge, parent
        // origin and review offsets. Apply only differences from a later calibration.
        internal static bool TryOverlay(Host host, IDictionary<string, string> load, string uid, string code, out Overlay row)
        {
            var rules = G009Data.CompositionRules;
            if (host.Code == rules.WidthProfileRoot && load != null &&
                load.TryGetValue(rules.WidthProfileUid, out string handguard) && handguard == rules.WidthProfileCode)
            {
                foreach (var special in rules.WidthProfileRows)
                    if (uid == special.SlotUid && code == special.PartCode)
                    {
                        row = special;
                        CommunityCalibration.AdjustOverlay(ref row);
                        return true;
                    }
            }
            if (!G009Data.TryGetOverlay(host.Code, uid, code, out row))
                return CommunityCalibration.TryGetSynthesizedOverlay(host, uid, code, out row);
            CommunityCalibration.AdjustOverlay(ref row);
            return true;
        }

        internal static void Placement(Overlay row, IDictionary<string, string> load, out int x, out int y, out int layer)
        {
            x = row.ResolvedX;
            y = row.ResolvedY;
            layer = row.ResolvedLayer;
            if (!CommunityCalibration.HasOverride(row.Key) && G009Data.TryGetCalibration(row.Key, out var adjustment))
            {
                x += adjustment.Dx - row.Dx;
                y += adjustment.Dy - row.Dy;
                layer += adjustment.Layer - row.LayerAdjustment;
            }
            if (load == null) return;
            if (row.JointLayer.HasValue || row.Review?.Stacked != null)
            {
                foreach (string key in load.Keys)
                    if (key != row.SlotUid && Fittings.Below(key, row.SlotUid))
                    {
                        layer = (row.Review?.Stacked ?? row.JointLayer.Value) + row.LayerAdjustment;
                        break;
                    }
            }
            if (row.Review.HasValue)
            {
                var review = row.Review.Value;
                if (layer > 0 && !string.IsNullOrEmpty(review.BelowUid) &&
                    load.TryGetValue(review.BelowUid, out string above) && Array.IndexOf(review.BelowCodes, above) >= 0)
                    layer = 1 + row.LayerAdjustment;
            }
        }

        internal static bool Box(Overlay row, out RectInt rect)
        {
            rect = default;
            if (!string.IsNullOrEmpty(row.Hidden) || !G009Data.TryGetViewSprite(row.ResolvedSpriteKey, out var view))
                return false;
            Placement(row, null, out int x, out int y, out _);
            rect = new RectInt(x + view.BBoxLeft, y + view.BBoxTop,
                view.BBoxRight - view.BBoxLeft, view.BBoxBottom - view.BBoxTop);
            return rect.width > 0 && rect.height > 0;
        }

        private static void RefreshBody(GameItem gun)
        {
            if (gun == null || !G009Data.TryGetHost(gun.identifier, out var host) ||
                !G009Data.TryGetComposition(host.Code, out var spec) || string.IsNullOrEmpty(spec.ConditionSlotUid)) return;
            var load = Codes(Resolve(gun, false, false, out _));
            string sprite = load.TryGetValue(spec.ConditionSlotUid, out string code) && code == spec.ConditionPartCode
                ? spec.ConditionSpriteKey : spec.BareSpriteKey;
            if (sprite != gun.spritePath && ItemShapes.TryGetModSprite(GunsmithMod.ModId, sprite, out _))
            {
                gun.SetSprite(GunsmithMod.ModId, sprite);
                gun.useSpriteFromMod = true;
            }
        }

        private static bool Lookup(GameItem gun, GameItem part, string code, out Host host,
            out Dictionary<string, string> load, out Overlay row)
        {
            row = default;
            load = null;
            if (!G009Data.TryGetHost(gun?.identifier, out host) || !host.Moddable ||
                (GunsmithMod.VanillaReplaceOnlyMode && !host.IsVanillaHost)) return false;
            var mounted = Resolve(gun, false, false, out _);
            load = Codes(mounted);
            string uid = GetSlotUid(part);
            if (uid == null)
                foreach (var pair in mounted)
                    if (pair.Value == part) { uid = pair.Key; break; }
            if (uid != null && TryOverlay(host, load, uid, code, out row)) return true;
            // Native auto-placement can request a footprint before insertion.
            foreach (var slot in GetActiveSlotNodes(host, load))
                if (Array.IndexOf(slot.AllowedCodes, code) >= 0 && TryOverlay(host, load, slot.SlotUid, code, out row))
                    return true;
            return false;
        }

        private static bool NativeView(GameItem gun, string code, out G009Data.VanillaPlacementDef row)
        {
            row = default;
            if (!GunsmithMod.VanillaReplaceOnlyMode || !GameGunLevels.Visual(gun?.identifier, out var h, out bool frame)
                || frame || !h.Moddable || !code.StartsWith("VAN_", StringComparison.Ordinal)) return false;
            string id = code.Substring(4);
            foreach (var p in G009Data.VanillaGunModPlacements)
                if (p.Gun == h.ItemId && p.Mod == id && !p.Blocked)
                {
                    row = p;
                    return true;
                }
            return false;
        }

        private static Sprite Picture(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (ItemShapes.TryGetModSprite(GunsmithMod.ModId, key, out var sprite)) return sprite;
            if (G009Data.TryGetViewSprite(key, out var view) && !string.IsNullOrEmpty(view.VanillaAtlas))
                return RenderHandler.TryLoadFromAtlas(view.VanillaAtlas, key);
            return null;
        }

        // Preserve the engine's callbacks on all independent hosts. An internal
        // or deliberately hidden mount can still expose visible child sockets.
        internal static void Bind(GameItem mod, string code)
        {
            CommunityCalibration.TrackAccessory(mod, code);
            var originalSprites = mod.parentItemSpriteModifierForItemFunc;
            var originalShape = mod.parentItemShapeModifierForItemFunc;
            mod.parentItemSpriteModifierForItemFunc = (part, inv, marker, shape, tags, gun) =>
            {
                if (!Lookup(gun, part, code, out var host, out var load, out var row))
                {
                    if (NativeView(gun, code, out var native) && !string.IsNullOrEmpty(native.Sprite))
                    {
                        Sprite sprite = RenderHandler.TryLoadFromAtlas(native.Atlas ?? "Items/items_mod", native.Sprite);
                        if (sprite != null)
                            return new List<ItemSpriteModifier> { new ItemSpriteModifier(sprite, new Vector2(native.X, native.Y),
                                0, false, native.Layer).WithLayer(native.Layer) };
                    }
                    return originalSprites?.Invoke(part, inv, marker, shape, tags, gun) ?? new List<ItemSpriteModifier>();
                }
                var result = new List<ItemSpriteModifier>();
                if (row.IsInternal || !string.IsNullOrEmpty(row.Hidden)) return result;
                Sprite picture = Picture(row.ResolvedSpriteKey);
                if (picture == null) return result;
                Placement(row, load, out int x, out int y, out int level);
                foreach (var piece in Sections(picture, host, load, row, x, y, level, false))
                {
                    var image = piece.Value;
                    if (piece.Key < 0)
                    {
                        if (Repeated(load, code)) image = RearSprite(image, piece.Key);
                        behind.GetOrCreateValue(gun)[image] = piece.Key;
                    }
                    var overlay = new ItemSpriteModifier(image, new Vector2(x, -y), 0, false, piece.Key);
                    result.Add(piece.Key < 0 ? overlay.WithLayer(-1) : overlay.WithLayer(piece.Key));
                }
                return result;
            };
            mod.parentItemShapeModifierForItemFunc = (part, inv, marker, shape, tags, gun) =>
            {
                if (!Lookup(gun, part, code, out _, out _, out var row))
                {
                    if (NativeView(gun, code, out var native) && native.CellsW > 0 && native.CellsH > 0)
                    {
                        byte[] cells = new byte[native.CellsW * native.CellsH];
                        for (int i = 0; i < cells.Length; ++i) cells[i] = 1;
                        return new GridShapeBuilder().SetData(cells, native.CellsW)
                            .SetTransform(native.CellsX, native.CellsY, false, 0);
                    }
                    return originalShape?.Invoke(part, inv, marker, shape, tags, gun);
                }
                return Footprint(row, gun.shape, ItemShapes.GridPixelOffset(gun), ItemShapes.GetTrimTop(gun));
            };
        }

        private static bool Repeated(IDictionary<string, string> load, string code)
        {
            int count = 0;
            foreach (var part in load.Values) if (part == code && ++count > 1) return true;
            return false;
        }

        // Native rear ordering identifies a rendered layer by Sprite. Two copies of the same part
        // at different depths need distinct Sprite identities, while sharing their texture.
        private static readonly Dictionary<(Sprite, int), Sprite> rearSprites = new Dictionary<(Sprite, int), Sprite>();
        private static Sprite RearSprite(Sprite source, int layer)
        {
            var key = (source, layer);
            if (!rearSprites.TryGetValue(key, out var sprite) || sprite == null)
                rearSprites[key] = sprite = UnityEngine.Object.Instantiate(source);
            return sprite;
        }

        // Native priority is local to one slot. Order the negative layers across
        // slots on both renderers while keeping all of them below the body.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameItem, Dictionary<Sprite, int>> behind =
            new System.Runtime.CompilerServices.ConditionalWeakTable<GameItem, Dictionary<Sprite, int>>();

        internal static void OrderRearLayers(GameItem gun, List<TreeNodeRender> images, List<TreeNodeRender> ghosts)
        {
            if (!behind.TryGetValue(gun, out var levels)) return;
            if (levels.Count < 2) { levels.Clear(); return; }
            var rear = new List<(int layer, int index)>();
            for (int i = 0; i < images.Count; ++i)
            {
                var image = images[i];
                if (image == null || !image.gameObject.activeSelf || image.image.sprite == null) continue;
                if (levels.TryGetValue(image.image.sprite, out int layer)) rear.Add((layer, i));
            }
            rear.Sort();
            for (int i = 0; i < rear.Count; ++i)
            {
                int index = rear[i].index;
                images[index].rectTransform.SetSiblingIndex(i);
                if (index < ghosts.Count) ghosts[index].rectTransform.SetSiblingIndex(i);
            }
            levels.Clear();
        }

        private static readonly Dictionary<string, Dictionary<int, Sprite>> sectionCache =
            new Dictionary<string, Dictionary<int, Sprite>>(StringComparer.Ordinal);

        private static bool In(int[] rect, int x, int y)
            => rect != null && rect.Length == 4 && x >= rect[0] && y >= rect[1] && x < rect[2] && y < rect[3];

        private static bool In(int[][] rects, int x, int y)
        {
            if (rects != null)
                foreach (var rect in rects)
                    if (In(rect, x, y)) return true;
            return false;
        }

        // Each level has its own dependency graph. Sequence also breaks cycles.
        internal static void OrderLayers<T>(IList<T> layers, Func<T, int> getLevel, Func<T, int> getSequence,
            Func<T, string> getUid, Func<T, string> getCode, Func<T, Overlay> getRow)
        {
            var groups = new SortedDictionary<int, List<T>>();
            foreach (var item in layers)
            {
                int level = getLevel(item);
                if (!groups.TryGetValue(level, out var group)) groups.Add(level, group = new List<T>());
                group.Add(item);
            }
            int output = 0;
            foreach (var group in groups.Values)
            {
                int n = group.Count;
                if (n == 1) { layers[output++] = group[0]; continue; }
                var degree = new int[n];
                var edges = new List<int>[n];
                for (int i = 0; i < n; ++i)
                {
                    var review = getRow(group[i]).Review;
                    if (review?.BelowUid == null || review.Value.BelowCodes == null) continue;
                    for (int j = 0; j < n; ++j)
                    {
                        if (i == j || getUid(group[j]) != review.Value.BelowUid ||
                            Array.IndexOf(review.Value.BelowCodes, getCode(group[j])) < 0) continue;
                        if (edges[i] == null) edges[i] = new List<int>();
                        edges[i].Add(j);
                        degree[j]++;
                    }
                }
                for (int k = 0; k < n; ++k)
                {
                    int ready = -1, first = -1;
                    for (int i = 0; i < n; ++i)
                    {
                        if (degree[i] < 0) continue;
                        if (first < 0 || getSequence(group[i]) < getSequence(group[first])) first = i;
                        if (degree[i] == 0 && (ready < 0 || getSequence(group[i]) < getSequence(group[ready]))) ready = i;
                    }
                    int chosen = ready < 0 ? first : ready;
                    layers[output++] = group[chosen];
                    degree[chosen] = -1;
                    if (edges[chosen] != null)
                        foreach (int j in edges[chosen]) if (degree[j] > 0) degree[j]--;
                }
            }
        }

        internal static bool Cover(Host host, IDictionary<string, string> load, string parent, int x, int y,
            bool q06, out int[] cut)
        {
            cut = null;
            var rules = G009Data.CompositionRules;
            var layers = new List<(Overlay row, int level, int sequence)> { (default, 0, 0) };
            foreach (var node in Fittings.GetActiveSlotNodes(host, load))
            {
                if (!load.TryGetValue(node.SlotUid, out string code) ||
                    !TryOverlay(host, load, node.SlotUid, code, out var row) || row.IsInternal ||
                    !string.IsNullOrEmpty(row.Hidden) || string.IsNullOrEmpty(row.ResolvedSpriteKey)) continue;
                Placement(row, load, out _, out _, out int level);
                layers.Add((row, level, layers.Count));
            }
            OrderLayers(layers, p => p.level, p => p.sequence, p => p.row.SlotUid, p => p.row.PartCode, p => p.row);
            int pIndex = layers.FindIndex(p => p.row.SlotUid == parent);
            if (pIndex < 0) return false;
            for (int j = pIndex + 1; j < layers.Count; ++j)
            {
                var child = layers[j].row;
                if (child.SlotUid == null || child.ResolvedView == null) continue;
                int split = child.SlotUid.LastIndexOf('>');
                if ((split < 0 ? null : child.SlotUid.Substring(0, split)) != parent) continue;
                int[] window;
                if (!(q06 && rules.Q06CoverWindows.TryGetValue(child.ResolvedView, out window)) &&
                    !rules.CoverWindows.TryGetValue(child.ResolvedView, out window)) continue;
                Placement(child, load, out int cx, out int cy, out _);
                cut = new[] { window[0] + cx - x, window[1] + cy - y, window[2] + cx - x, window[3] + cy - y };
                return true;
            }
            return false;
        }

        // Split the few reviewed views that cross the body plane. The source
        // texture remains unchanged. Cropping uses top-left PNG coordinates.
        private static Dictionary<int, Sprite> Sections(Sprite source, Host host, IDictionary<string, string> load,
            Overlay row, int x, int y, int level, bool body)
        {
            var original = new Dictionary<int, Sprite> { { level, source } };
            if (!G009Data.TryGetComposition(host.Code, out var spec)) return original;
            var rules = G009Data.CompositionRules;
            int[][] lip = null;
            if (body) rules.BakedRows.TryGetValue(host.Code, out lip);
            else if (!string.IsNullOrEmpty(row.ResolvedView) &&
                !(spec.UseQ06Rules && rules.Q06LipRows.TryGetValue(row.ResolvedView, out lip)))
                rules.LipRows.TryGetValue(row.ResolvedView, out lip);
            int[] window = null;
            if (lip != null) Cover(host, load, row.SlotUid, x, y, spec.UseQ06Rules, out window);
            int clipStart = 0, clipEnd = (int)source.rect.height;
            if (!body && row.PartCode == "M16" && spec.ArtLine.HasValue && Box(row, out var rear))
            {
                foreach (var pair in load)
                {
                    if (pair.Value != "M17" || !Fittings.Below(pair.Key, row.SlotUid) ||
                        !TryOverlay(host, load, pair.Key, pair.Value, out var child) || !Box(child, out var front)) continue;
                    if (front.xMin == rear.xMin && front.yMin > rear.yMin &&
                        front.yMin + front.yMax == rear.yMin + rear.yMax)
                    {
                        clipStart = front.yMin - y;
                        clipEnd = front.yMax - y;
                    }
                    break;
                }
            }
            var steps = row.ResolvedRowSteps;
            var regions = row.Review?.Regions;
            var against = row.Review?.Against;
            if (row.LayerAdjustment != 0 || (against != null && against.Length == 2 &&
                (!load.TryGetValue(against[0], out string peer) || peer != against[1]))) regions = null;
            var contacts = row.Review?.Contacts;
            var masks = new List<(int[][] rects, int level)>();
            if (row.LayerAdjustment == 0 && contacts != null)
                foreach (var contact in contacts)
                {
                    if (contact.Layer != level) continue;
                    if (contact.Body == host.Code && level >= 0)
                    {
                        foreach (var point in contact.Points)
                        {
                            int px = point[0] - x, py = point[1] - y;
                            if (py >= 0 && py < contact.Alpha.Length && px >= 0 && px < contact.Alpha[py].Length &&
                                contact.Alpha[py][px] == '1')
                                masks.Add((new[] { new[] { px, py, px + 1, py + 1 } }, -1));
                        }
                    }
                    else if (contact.Peer != null)
                        foreach (var pair in load)
                        {
                            if (pair.Key + "|" + pair.Value != contact.Peer ||
                                !TryOverlay(host, load, pair.Key, pair.Value, out var other) || other.ResolvedView != contact.View) continue;
                            Placement(other, load, out int ox, out int oy, out int ol);
                            if (contact.Level == ol && contact.XY.Length == 2 && x - ox == contact.XY[0] && y - oy == contact.XY[1])
                                masks.Add((contact.Rects, ol + 1));
                        }
                }
            if (window == null && clipStart == 0 && (steps == null || steps.Length == 0) && (regions == null || regions.Length == 0)
                && masks.Count == 0) return original;
            if (!source.texture.isReadable) return original;
            string key = source.GetInstanceID() + "/" + row.Key + "/" + level + "/" + (regions?.Length ?? 0)
                + "/" + (window == null ? "" : string.Join(",", window));
            key += "/" + clipStart + "/" + clipEnd;
            foreach (var mask in masks)
            {
                key += "/" + mask.level;
                foreach (var area in mask.rects) key += ":" + string.Join(",", area);
            }
            if (sectionCache.TryGetValue(key, out var cached)) return cached;
            Rect r = source.rect;
            int width = (int)r.width, height = (int)r.height;
            var pixels = source.texture.GetPixels((int)r.x, (int)r.y, width, height);
            var buffers = new Dictionary<int, Color[]>();
            for (int top = clipStart; top < clipEnd; ++top)
            {
                int shift = 0;
                if (steps != null) foreach (int step in steps) if (top >= step) ++shift;
                for (int left = 0; left + shift < width; ++left)
                {
                    int pixel = (height - 1 - top) * width + left;
                    if (pixels[pixel].a <= 0 || (In(window, left, top) && In(lip, left, top))) continue;
                    int z = level;
                    if (regions != null && regions.Length != 0)
                    {
                        bool include = false;
                        foreach (var region in regions)
                            if (In(region.Rects, left, top)) { include = true; z = region.Level ?? level; }
                        if (!include) continue;
                    }
                    foreach (var mask in masks) if (In(mask.rects, left, top)) z = mask.level;
                    if (!buffers.TryGetValue(z, out var buffer)) buffers[z] = buffer = new Color[width * height];
                    buffer[pixel + shift] = pixels[pixel];
                }
            }
            var result = new Dictionary<int, Sprite>();
            foreach (var layer in buffers)
            {
                var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                texture.SetPixels(layer.Value);
                texture.Apply();
                result[layer.Key] = Sprite.Create(texture, new Rect(0, 0, width, height), Vector2.zero,
                    source.pixelsPerUnit, 0, SpriteMeshType.FullRect);
            }
            sectionCache[key] = result;
            return result;
        }

        internal static void RenderBody(GameItemElement item, TreeNodeRender bg, TreeNodeRender fake)
        {
            if (bg == null || !item.useSpriteFromMod || !G009Data.TryGetHost(item.identifier, out var h)
                || !G009Data.CompositionRules.BakedRows.ContainsKey(h.Code) ||
                !ItemShapes.TryGetModSprite(GunsmithMod.ModId, item.spritePath, out var original)) return;
            var views = Sections(original, h, Codes(Resolve(item, false, false, out _)), default, 0, 0, 0, true);
            if (!views.TryGetValue(0, out var sprite)) return;
            bg.image.sprite = sprite;
            if (fake != null) fake.image.sprite = sprite;
        }

        private sealed class FitCache
        {
            internal string Key;
            internal CompositeGrid Fit;
            internal int BodyX, BodyY;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameItem, FitCache> fitted =
            new System.Runtime.CompilerServices.ConditionalWeakTable<GameItem, FitCache>();
        private static readonly Dictionary<Sprite, byte[]> silhouettes = new Dictionary<Sprite, byte[]>();

        private static byte[] Silhouette(Sprite sprite)
        {
            if (silhouettes.TryGetValue(sprite, out var cached)) return cached;
            Rect rect = sprite.rect;
            int w = (int)rect.width, h = (int)rect.height;
            var pixels = sprite.texture.GetPixels((int)rect.x, (int)rect.y, w, h);
            var bits = new byte[w * h];
            for (int y = 0; y < h; ++y)
                for (int x = 0; x < w; ++x)
                    if (pixels[(h - 1 - y) * w + x].a > 1f / 255f) bits[y * w + x] = 1;
            silhouettes.Add(sprite, bits);
            return bits;
        }

        // Use the same top-left pixel planes for collision and display. The input
        // is independent of screen scale, previous rotation and inventory position.
        internal static CompositeGrid Compose(List<(byte[] bits, int width, int height, int x, int y)> layers,
            out int bodyX, out int bodyY)
        {
            int left = 0, top = 0, right = 0, bottom = 0;
            foreach (var p in layers)
            {
                left = Math.Min(left, p.x);
                top = Math.Min(top, p.y);
                right = Math.Max(right, p.x + p.width);
                bottom = Math.Max(bottom, p.y + p.height);
            }
            int w = right - left, h = bottom - top;
            var alpha = new byte[w * h];
            foreach (var p in layers)
                for (int y = 0; y < p.height; ++y)
                    for (int x = 0; x < p.width; ++x)
                        if (p.bits[y * p.width + x] != 0) alpha[(p.y - top + y) * w + p.x - left + x] = 1;
            var result = CompositeGrid.Fit(alpha, w, h);
            bodyX = (result?.DrawX ?? 0) - left;
            bodyY = (result?.DrawY ?? 0) - top;
            return result;
        }

        private static FitCache Assemble(Host h, Dictionary<string, string> load, string key)
        {
            if (!G009Data.TryGetComposition(h.Code, out var spec)) return null;
            string name = !string.IsNullOrEmpty(spec.ConditionSlotUid) &&
                load.TryGetValue(spec.ConditionSlotUid, out string installed) && installed == spec.ConditionPartCode
                ? spec.ConditionSpriteKey : spec.BareSpriteKey;
            Sprite body = Picture(name);
            if (body == null || !body.texture.isReadable) return null;
            var layers = new List<(byte[], int, int, int, int)>();
            foreach (var piece in Sections(body, h, load, default, 0, 0, 0, true))
                layers.Add((Silhouette(piece.Value), (int)piece.Value.rect.width, (int)piece.Value.rect.height, 0, 0));
            foreach (var pair in load)
            {
                if (!TryOverlay(h, load, pair.Key, pair.Value, out var row) || row.IsInternal || !string.IsNullOrEmpty(row.Hidden))
                    continue;
                Sprite picture = Picture(row.ResolvedSpriteKey);
                if (picture == null || !picture.texture.isReadable) return null;
                Placement(row, load, out int x, out int y, out int level);
                foreach (var piece in Sections(picture, h, load, row, x, y, level, false))
                    layers.Add((Silhouette(piece.Value), (int)piece.Value.rect.width, (int)piece.Value.rect.height, x, y));
            }
            if (layers.Count <= 1) return null;
            var cache = new FitCache { Key = key };
            cache.Fit = Compose(layers, out cache.BodyX, out cache.BodyY);
            return cache.Fit == null ? null : cache;
        }

        internal static void ApplyComposite(GameItem gun, Host host, ref (GridShape, int, int, TagSystem) state)
        {
            var load = Codes(Resolve(gun, false, false, out var rejected));
            if (load.Count == 0 || rejected.Count > 0)
            {
                fitted.Remove(gun);
                return;
            }
            var parts = new List<string>();
            foreach (var pair in load) parts.Add(pair.Key + "|" + pair.Value);
            parts.Sort(StringComparer.Ordinal);
            string key = string.Join(";", parts.ToArray()) + "#" + CommunityCalibration.Revision;
            if (!fitted.TryGetValue(gun, out var cache) || cache.Key != key)
            {
                fitted.Remove(gun);
                cache = Assemble(host, load, key);
                if (cache == null) return;
                fitted.Add(gun, cache);
            }
            var fit = cache.Fit;
            var old = gun.modifiedShape;
            state.Item1 = new GridShapeBuilder().SetData(fit.Mask, fit.Width)
                .SetTransform(old.minX, old.minY, old.flipped, old.orientation).Build();
            state.Item2 = Math.Max(0, Math.Min(fit.Width - gun.shape.width, Floor(cache.BodyX + 8)));
            state.Item3 = Math.Max(0, Math.Min(fit.Height - gun.shape.height, Floor(cache.BodyY + 8)));
        }

        internal static bool CompositeOffset(GameItem gun, out Vector2Int offset)
        {
            offset = default;
            if (!fitted.TryGetValue(gun, out var cache) || gun.modifiedShape == null ||
                gun.modifiedShape.width != cache.Fit.Width || gun.modifiedShape.height != cache.Fit.Height) return false;
            offset = new Vector2Int(cache.BodyX - Cell * gun.modifiedXOrigin, cache.BodyY - Cell * gun.modifiedYOrigin);
            return true;
        }

        internal static void ClearSprites()
        {
            silhouettes.Clear();
            foreach (var sprite in rearSprites.Values)
                if (sprite != null) UnityEngine.Object.Destroy(sprite);
            rearSprites.Clear();
            foreach (var layers in sectionCache.Values)
                foreach (var sprite in layers.Values)
                    if (sprite != null)
                    {
                        UnityEngine.Object.Destroy(sprite.texture);
                        UnityEngine.Object.Destroy(sprite);
                    }
            sectionCache.Clear();
        }

        internal static GridShapeBuilder Footprint(Overlay row, GridShape parent, Vector2Int shift, int trimTop)
        {
            if (row.IsInternal || !Box(row, out var bounds) || parent == null) return null;
            var view = G009Data.ViewSpritesByKey[row.ResolvedSpriteKey];
            Placement(row, null, out int x, out int y, out _);
            int left = Floor(bounds.xMin + shift.x), right = Floor(bounds.xMax - 1 + shift.x);
            int top = Floor(bounds.yMin + shift.y) - trimTop, bottom = Floor(bounds.yMax - 1 + shift.y) - trimTop;
            int w = right - left + 1, h = bottom - top + 1;
            var mask = new byte[w * h];
            if (Mounts.Views.TryGetValue(row.ResolvedSpriteKey, out var span) && span.Spans != null
                && span.X0 == view.BBoxLeft && span.Y0 == view.BBoxTop && span.X1 == view.BBoxRight && span.Y1 == view.BBoxBottom)
            {
                byte[] runs = span.Spans;
                for (int i = 0; i < runs.Length; i += 4)
                {
                    int start = Floor(y + shift.y + runs[i]) - trimTop;
                    int end = Floor(y + shift.y + runs[i + 1]) - trimTop;
                    int a = Floor(x + shift.x + runs[i + 2]), b = Floor(x + shift.x + runs[i + 3]);
                    for (int cy = start; cy <= end; cy++)
                        for (int cx = a; cx <= b; cx++)
                            if (cx >= left && cx <= right && cy >= top && cy <= bottom) mask[(cy - top) * w + cx - left] = 1;
                }
            }
            else
                for (int i = 0; i < mask.Length; ++i) mask[i] = 1;
            EnsureFourConnected(ref mask, ref left, ref top, ref w, ref h, parent);
            return new GridShapeBuilder().SetData(mask, w).SetTransform(left, top, false, 0);
        }
        // Guarantees every occupied cell in the mod mask is 4-connected to parentShape.
        // Fast-paths without reallocating when all mod cells are already reachable via 4-neighbors from parentShape.
        private static void EnsureFourConnected(ref byte[] mask, ref int minCx, ref int minCy, ref int w, ref int h,
            GridShape parentShape)
        {
            int pw = parentShape.width;
            int ph = parentShape.height;
            if (pw <= 0 || ph <= 0)
                return;

            var parentCells = new HashSet<long>();
            var reached = new HashSet<long>();
            var queue = new Queue<long>();
            for (int py = 0; py < ph; py++)
            {
                for (int px = 0; px < pw; px++)
                {
                    if (parentShape.GetLocal(px, py) != 0)
                    {
                        long k = PackCell(px, py);
                        parentCells.Add(k);
                        reached.Add(k);
                        queue.Enqueue(k);
                    }
                }
            }
            if (parentCells.Count == 0)
                return;

            var modCells = new HashSet<long>();
            for (int dy = 0; dy < h; dy++)
            {
                int row = dy * w;
                for (int dx = 0; dx < w; dx++)
                {
                    if (mask[row + dx] != 0)
                        modCells.Add(PackCell(minCx + dx, minCy + dy));
                }
            }
            if (modCells.Count == 0)
                return;

            FloodIntoMod(queue, reached, modCells);

            var unreached = new List<long>();
            foreach (long k in modCells)
            {
                if (!reached.Contains(k))
                    unreached.Add(k);
            }
            if (unreached.Count == 0)
                return;

            int maxCx = minCx + w - 1;
            int maxCy = minCy + h - 1;
            while (unreached.Count > 0)
            {
                int bestDist = int.MaxValue;
                int bestAx = 0, bestAy = 0, bestBx = 0, bestBy = 0;
                foreach (long rk in reached)
                {
                    int ax, ay;
                    UnpackCell(rk, out ax, out ay);
                    for (int i = 0; i < unreached.Count; i++)
                    {
                        int bx, by;
                        UnpackCell(unreached[i], out bx, out by);
                        int dist = Math.Abs(ax - bx) + Math.Abs(ay - by);
                        if (dist < bestDist)
                        {
                            bestDist = dist;
                            bestAx = ax;
                            bestAy = ay;
                            bestBx = bx;
                            bestBy = by;
                            if (bestDist <= 2)
                                break;
                        }
                    }
                    if (bestDist <= 2)
                        break;
                }

                // Prefer stepping along the axis that keeps intermediate bridge cells inside the existing mod bounds.
                bool stepXFirst = bestBx >= minCx && bestBx <= maxCx && bestAy >= minCy && bestAy <= maxCy;
                int cx = bestAx;
                int cy = bestAy;
                if (stepXFirst)
                {
                    while (cx != bestBx)
                    {
                        cx += cx < bestBx ? 1 : -1;
                        AddBridgeCell(cx, cy, modCells, reached, queue, ref minCx, ref maxCx, ref minCy, ref maxCy);
                    }
                    while (cy != bestBy)
                    {
                        cy += cy < bestBy ? 1 : -1;
                        AddBridgeCell(cx, cy, modCells, reached, queue, ref minCx, ref maxCx, ref minCy, ref maxCy);
                    }
                }
                else
                {
                    while (cy != bestBy)
                    {
                        cy += cy < bestBy ? 1 : -1;
                        AddBridgeCell(cx, cy, modCells, reached, queue, ref minCx, ref maxCx, ref minCy, ref maxCy);
                    }
                    while (cx != bestBx)
                    {
                        cx += cx < bestBx ? 1 : -1;
                        AddBridgeCell(cx, cy, modCells, reached, queue, ref minCx, ref maxCx, ref minCy, ref maxCy);
                    }
                }

                FloodIntoMod(queue, reached, modCells);
                unreached.RemoveAll(k => reached.Contains(k));
            }

            w = maxCx - minCx + 1;
            h = maxCy - minCy + 1;
            mask = new byte[w * h];
            foreach (long k in modCells)
            {
                int cx, cy;
                UnpackCell(k, out cx, out cy);
                mask[(cy - minCy) * w + (cx - minCx)] = 1;
            }
        }

        private static void FloodIntoMod(Queue<long> queue, HashSet<long> reached, HashSet<long> modCells)
        {
            while (queue.Count > 0)
            {
                int x, y;
                UnpackCell(queue.Dequeue(), out x, out y);
                for (int d = 0; d < 4; d++)
                {
                    long nk = PackCell(x + NeighborDx[d], y + NeighborDy[d]);
                    if (modCells.Contains(nk) && reached.Add(nk))
                        queue.Enqueue(nk);
                }
            }
        }

        private static void AddBridgeCell(int cx, int cy, HashSet<long> modCells, HashSet<long> reached, Queue<long> queue,
            ref int minCx, ref int maxCx, ref int minCy, ref int maxCy)
        {
            long k = PackCell(cx, cy);
            modCells.Add(k);
            if (cx < minCx) minCx = cx;
            if (cx > maxCx) maxCx = cx;
            if (cy < minCy) minCy = cy;
            if (cy > maxCy) maxCy = cy;
            if (reached.Add(k))
                queue.Enqueue(k);
        }

        private static long PackCell(int x, int y)
        {
            return ((long)x << 32) | (uint)y;
        }

        private static void UnpackCell(long packed, out int x, out int y)
        {
            x = (int)(packed >> 32);
            y = (int)(packed & 0xFFFFFFFFL);
        }

        private static int Floor(int pixels)
        {
            return (int)Math.Floor(pixels / (double)Cell);
        }

    }

    internal struct ViewBox
    {
        internal readonly int X0;
        internal readonly int Y0;
        internal readonly int X1;
        internal readonly int Y1;
        internal readonly int BoreRow;
        internal readonly int FeetX0;
        internal readonly int FeetX1;
        internal readonly int MuzzleX;
        // The row on the gun's top (a sight) or underside (an under-rail part) where the picture has parts beside the
        // gun, as the game's makeshift red dot sight and toy laser pointer do (data/view-attach.tsv); -1: its bottom or
        // top row.
        internal readonly int AttachRow;
        internal readonly byte[] Spans;

        internal ViewBox(int x0, int y0, int x1, int y1, int boreRow = -1, int feetX0 = -1, int feetX1 = -1,
            int muzzleX = -1, int attachRow = -1, byte[] spans = null)
        {
            AttachRow = attachRow;
            X0 = x0;
            Y0 = y0;
            X1 = x1;
            Y1 = y1;
            BoreRow = boreRow >= 0 ? boreRow : (y0 + y1 - 1) / 2;
            FeetX0 = feetX0;
            FeetX1 = feetX1;
            MuzzleX = muzzleX >= 0 ? muzzleX : x0;
            Spans = spans;
        }
    }

    internal static class Mounts
    {
        // mounted picture: its drawn part; a muzzle device's bore row; a sight's feet or a magazine's top
        // (first and last column); and lossless 16 px occupancy bands (y0, y1, rx0, rx1)
        internal static readonly Dictionary<string, ViewBox> Views = new Dictionary<string, ViewBox>
        {
            { "gse_a005_view_long_k2", new ViewBox(1, 1, 9, 6, -1, 1, 8, spans: new byte[] { 1, 1, 2, 7, 2, 5, 1, 8 }) },
            { "gse_a005_view_long_k3", new ViewBox(1, 1, 11, 7, -1, 1, 9, spans: new byte[] { 1, 1, 2, 9, 2, 5, 1, 10, 6, 6, 1, 9 }) },
            { "gse_a005_view_long_k4", new ViewBox(1, 1, 13, 9, -1, 1, 11, spans: new byte[] { 1, 1, 3, 11, 2, 7, 1, 12, 8, 8, 1, 11 }) },
            { "gse_a005_view_pistol_k4", new ViewBox(1, 1, 13, 9, -1, 1, 11, spans: new byte[] { 1, 1, 3, 11, 2, 7, 1, 12, 8, 8, 1, 11 }) },
            { "gse_a005_view_pistol_k5", new ViewBox(1, 1, 15, 10, -1, 1, 13, spans: new byte[] { 1, 1, 3, 13, 2, 8, 1, 14, 9, 9, 1, 13 }) },
            { "gse_a006_view_long_k2", new ViewBox(1, 1, 24, 15, -1, 5, 17, spans: new byte[] { 1, 1, 2, 20, 2, 3, 1, 21, 4, 4, 1, 23, 5, 8, 2, 23, 9, 9, 3, 22, 10, 14, 5, 17 }) },
            { "gse_a006_view_long_k3", new ViewBox(1, 1, 29, 18, -1, 6, 21, spans: new byte[] { 1, 1, 2, 24, 2, 2, 1, 25, 3, 4, 1, 26, 5, 5, 1, 28, 6, 10, 2, 28, 11, 11, 3, 27, 12, 17, 6, 21 }) },
            { "gse_a006_view_long_k4", new ViewBox(1, 1, 35, 21, -1, 7, 25, spans: new byte[] { 1, 1, 2, 30, 2, 4, 1, 31, 5, 6, 1, 34, 7, 12, 2, 34, 13, 13, 3, 33, 14, 20, 7, 25 }) },
            { "gse_a008_view_long_k2", new ViewBox(1, 1, 16, 6, 3, -1, -1, 2, spans: new byte[] { 1, 1, 2, 14, 2, 4, 1, 15, 5, 5, 2, 14 }) },
            { "gse_a008_view_long_k2_t1", new ViewBox(1, 1, 16, 7, 3, -1, -1, 2, spans: new byte[] { 1, 1, 2, 14, 2, 5, 1, 15, 6, 6, 2, 14 }) },
            { "gse_a008_view_long_k2_t11", new ViewBox(1, 1, 16, 7, 3, -1, -1, 1, spans: new byte[] { 1, 1, 2, 14, 2, 5, 1, 15, 6, 6, 2, 14 }) },
            { "gse_a008_view_long_k2_t31", new ViewBox(1, 1, 16, 7, 3, -1, -1, 3, spans: new byte[] { 1, 1, 2, 14, 2, 5, 1, 15, 6, 6, 2, 14 }) },
            { "gse_a008_view_long_k3", new ViewBox(1, 1, 19, 7, 3, -1, -1, 2, spans: new byte[] { 1, 1, 2, 17, 2, 5, 1, 18, 6, 6, 2, 17 }) },
            { "gse_a008_view_long_k3_t1", new ViewBox(1, 1, 19, 8, 4, -1, -1, 2, spans: new byte[] { 1, 1, 2, 17, 2, 6, 1, 18, 7, 7, 2, 17 }) },
            { "gse_a009_view_long_k2", new ViewBox(1, 1, 14, 7, 3, -1, -1, 2, spans: new byte[] { 1, 1, 2, 4, 2, 2, 1, 12, 3, 4, 1, 13, 5, 5, 1, 12, 6, 6, 2, 4 }) },
            { "gse_a009_view_long_k2_t1", new ViewBox(1, 1, 14, 8, 4, -1, -1, 2, spans: new byte[] { 1, 1, 2, 4, 2, 2, 1, 12, 3, 5, 1, 13, 6, 6, 1, 12, 7, 7, 2, 4 }) },
            { "gse_a009_view_long_k2_t2", new ViewBox(1, 1, 14, 9, 4, -1, -1, 2, spans: new byte[] { 1, 1, 2, 4, 2, 2, 1, 12, 3, 6, 1, 13, 7, 7, 1, 12, 8, 8, 2, 4 }) },
            { "gse_a009_view_long_k3", new ViewBox(1, 1, 17, 8, 4, -1, -1, 2, spans: new byte[] { 1, 1, 2, 4, 2, 2, 1, 15, 3, 5, 1, 16, 6, 6, 1, 15, 7, 7, 2, 4 }) },
            { "gse_a009_view_long_k3_t1", new ViewBox(1, 1, 17, 9, 4, -1, -1, 2, spans: new byte[] { 1, 1, 2, 4, 2, 2, 1, 15, 3, 6, 1, 16, 7, 7, 1, 15, 8, 8, 2, 4 }) },
            { "gse_a010_view_long_k3", new ViewBox(1, 1, 8, 5, spans: new byte[] { 1, 1, 1, 7, 2, 2, 2, 6, 3, 4, 4, 5 }) },
            { "gse_a010_view_long_k4", new ViewBox(1, 1, 9, 6, spans: new byte[] { 1, 1, 1, 8, 2, 2, 3, 7, 3, 5, 4, 6 }) },
            { "gse_a012_view_long_k2", new ViewBox(1, 1, 33, 9, 4, spans: new byte[] { 1, 1, 2, 30, 2, 2, 1, 31, 3, 6, 1, 32, 7, 7, 1, 31, 8, 8, 2, 30 }) },
            { "gse_a012_view_long_k2_t1", new ViewBox(1, 1, 33, 10, 5, spans: new byte[] { 1, 1, 2, 30, 2, 2, 1, 31, 3, 7, 1, 32, 8, 8, 1, 31, 9, 9, 2, 30 }) },
            { "gse_a012_view_long_k3", new ViewBox(1, 1, 39, 10, 5, spans: new byte[] { 1, 1, 3, 35, 2, 2, 2, 37, 3, 7, 1, 38, 8, 8, 2, 37, 9, 9, 3, 35 }) },
            { "gse_a012_view_long_k3_t1", new ViewBox(1, 1, 39, 11, 5, spans: new byte[] { 1, 1, 3, 35, 2, 2, 2, 37, 3, 8, 1, 38, 9, 9, 2, 37, 10, 10, 3, 35 }) },
            { "gse_a013_view_long_k2", new ViewBox(1, 1, 44, 12, 6, spans: new byte[] { 1, 1, 7, 42, 2, 2, 2, 43, 3, 9, 1, 43, 10, 10, 2, 43, 11, 11, 7, 42 }) },
            { "gse_a013_view_long_k2_t1", new ViewBox(1, 1, 44, 13, 6, spans: new byte[] { 1, 1, 7, 42, 2, 2, 2, 43, 3, 10, 1, 43, 11, 11, 2, 43, 12, 12, 7, 42 }) },
            { "gse_a013_view_long_k3", new ViewBox(1, 1, 53, 14, 7, spans: new byte[] { 1, 1, 8, 51, 2, 2, 2, 52, 3, 11, 1, 52, 12, 12, 2, 52, 13, 13, 8, 51 }) },
            { "gse_a013_view_long_k3_t1", new ViewBox(1, 1, 53, 15, 7, spans: new byte[] { 1, 1, 8, 51, 2, 2, 2, 52, 3, 12, 1, 52, 13, 13, 2, 52, 14, 14, 8, 51 }) },
            { "gse_a019_view_long_k3", new ViewBox(1, 1, 12, 15, spans: new byte[] { 1, 1, 2, 11, 2, 4, 3, 10, 5, 7, 2, 10, 8, 9, 2, 9, 10, 13, 1, 9, 14, 14, 4, 8 }) },
            { "gse_a023_view_pistol_k5", new ViewBox(1, 1, 12, 4, -1, 1, 11, spans: new byte[] { 1, 1, 2, 7, 2, 2, 1, 11, 3, 3, 5, 11 }) },
            { "gse_a028_view_long_k2", new ViewBox(1, 1, 31, 8, 4, -1, -1, 2, spans: new byte[] { 1, 1, 2, 29, 2, 6, 1, 30, 7, 7, 2, 29 }) },
            { "gse_a028_view_long_k2_t1", new ViewBox(1, 1, 31, 9, 4, -1, -1, 2, spans: new byte[] { 1, 1, 2, 29, 2, 7, 1, 30, 8, 8, 2, 29 }) },
            { "gse_a028_view_long_k2_t11", new ViewBox(1, 1, 31, 9, 4, -1, -1, 1, spans: new byte[] { 1, 1, 2, 29, 2, 7, 1, 30, 8, 8, 2, 29 }) },
            { "gse_a028_view_long_k3", new ViewBox(1, 1, 37, 9, 4, -1, -1, 2, spans: new byte[] { 1, 1, 2, 35, 2, 2, 2, 36, 3, 6, 1, 36, 7, 7, 2, 36, 8, 8, 2, 35 }) },
            { "gse_a028_view_long_k3_t1", new ViewBox(1, 1, 37, 10, 5, -1, -1, 2, spans: new byte[] { 1, 1, 2, 35, 2, 2, 2, 36, 3, 7, 1, 36, 8, 8, 2, 36, 9, 9, 2, 35 }) },
            { "gse_a028_view_long_k3_t10", new ViewBox(1, 1, 37, 9, 4, -1, -1, 1, spans: new byte[] { 1, 1, 2, 35, 2, 2, 2, 36, 3, 6, 1, 36, 7, 7, 2, 36, 8, 8, 2, 35 }) },
            { "gse_a030_view_long_k3", new ViewBox(1, 1, 11, 12, spans: new byte[] { 1, 2, 1, 10, 3, 3, 2, 8, 4, 5, 2, 7, 6, 6, 3, 7, 7, 7, 3, 8, 8, 8, 4, 8, 9, 9, 4, 9, 10, 10, 5, 9, 11, 11, 7, 8 }) },
            { "gse_a030_view_long_k4", new ViewBox(1, 1, 13, 14, spans: new byte[] { 1, 2, 1, 12, 3, 3, 2, 11, 4, 4, 2, 10, 5, 7, 3, 9, 8, 8, 4, 9, 9, 9, 4, 10, 10, 10, 5, 10, 11, 11, 5, 11, 12, 12, 6, 11, 13, 13, 8, 10 }) },
            { "gse_a035_view_long_k2", new ViewBox(1, 1, 12, 28, spans: new byte[] { 1, 1, 3, 9, 2, 2, 2, 10, 3, 4, 1, 11, 5, 7, 2, 10, 8, 10, 3, 9, 11, 14, 4, 9, 15, 21, 3, 9, 22, 26, 4, 9, 27, 27, 6, 8 }) },
            { "gse_a035_view_long_k3", new ViewBox(1, 1, 14, 33, spans: new byte[] { 1, 1, 3, 11, 2, 2, 2, 12, 3, 4, 1, 13, 5, 7, 2, 12, 8, 10, 3, 11, 11, 12, 4, 11, 13, 17, 5, 11, 18, 25, 4, 11, 26, 31, 5, 11, 32, 32, 7, 10 }) },
            { "gse_a040_view_long_k3", new ViewBox(1, 1, 40, 25, spans: new byte[] { 1, 2, 3, 39, 3, 3, 2, 39, 4, 7, 1, 39, 8, 8, 1, 38, 9, 10, 1, 27, 11, 11, 1, 28, 12, 12, 2, 28, 13, 14, 3, 29, 15, 15, 4, 28, 16, 16, 5, 27, 17, 17, 6, 26, 18, 18, 7, 25, 19, 19, 7, 24, 20, 20, 8, 23, 21, 21, 9, 22, 22, 22, 10, 20, 23, 23, 11, 19, 24, 24, 12, 17 }) },
            { "gse_a044_view_long_k2", new ViewBox(1, 1, 31, 9, 4, -1, -1, 2, spans: new byte[] { 1, 1, 4, 27, 2, 2, 1, 28, 3, 3, 1, 29, 4, 5, 1, 30, 6, 6, 1, 29, 7, 7, 1, 28, 8, 8, 4, 27 }) },
            { "gse_a045_view_long_k2", new ViewBox(1, 1, 24, 7, spans: new byte[] { 1, 1, 5, 13, 2, 2, 1, 22, 3, 3, 1, 23, 4, 4, 3, 23, 5, 5, 6, 23, 6, 6, 15, 22 }) },
            { "gse_a045_view_long_k3", new ViewBox(1, 1, 29, 8, spans: new byte[] { 1, 1, 6, 16, 2, 2, 1, 27, 3, 3, 1, 28, 4, 4, 3, 28, 5, 5, 5, 28, 6, 6, 7, 28, 7, 7, 18, 27 }) },
            { "gse_a045_view_long_k4", new ViewBox(1, 1, 35, 9, spans: new byte[] { 1, 1, 7, 20, 2, 2, 1, 33, 3, 3, 1, 34, 4, 4, 3, 34, 5, 5, 5, 34, 6, 6, 7, 34, 7, 7, 9, 34, 8, 8, 22, 33 }) },
            { "gse_a050_view_long_k2", new ViewBox(1, 1, 9, 7, -1, 1, 8, spans: new byte[] { 1, 1, 6, 7, 2, 2, 6, 8, 3, 3, 5, 8, 4, 6, 1, 8 }) },
            { "gse_a050_view_long_k3", new ViewBox(1, 1, 11, 8, -1, 1, 10, spans: new byte[] { 1, 1, 8, 9, 2, 2, 8, 10, 3, 4, 7, 10, 5, 7, 1, 10 }) },
            { "gse_a050_view_long_k4", new ViewBox(1, 1, 12, 9, -1, 1, 11, spans: new byte[] { 1, 2, 8, 10, 3, 3, 8, 11, 4, 5, 7, 11, 6, 8, 1, 11 }) },
            { "gse_a050_view_pistol_k4", new ViewBox(1, 1, 12, 9, -1, 1, 11, spans: new byte[] { 1, 2, 8, 10, 3, 3, 8, 11, 4, 5, 7, 11, 6, 8, 1, 11 }) },
            { "gse_a050_view_pistol_k5", new ViewBox(1, 1, 15, 11, -1, 1, 14, spans: new byte[] { 1, 2, 11, 13, 3, 4, 10, 13, 5, 6, 9, 14, 7, 10, 1, 14 }) },
            { "gse_a055_view_long_k2", new ViewBox(1, 1, 35, 11, -1, 3, 13, spans: new byte[] { 1, 2, 3, 13, 3, 3, 4, 11, 4, 4, 3, 33, 5, 5, 2, 33, 6, 6, 1, 34, 7, 7, 2, 34, 8, 8, 3, 33, 9, 9, 4, 10, 10, 10, 5, 9 }) },
            { "gse_a055_view_long_k3", new ViewBox(1, 1, 41, 13, -1, 3, 15, spans: new byte[] { 1, 2, 3, 15, 3, 3, 5, 13, 4, 4, 3, 38, 5, 5, 2, 39, 6, 7, 1, 40, 8, 8, 2, 40, 9, 9, 3, 39, 10, 11, 5, 12, 12, 12, 6, 11 }) },
            { "gse_a063_view_long_k2", new ViewBox(1, 1, 14, 14, -1, 1, 13, spans: new byte[] { 1, 1, 8, 13, 2, 12, 1, 13, 13, 13, 1, 7 }) },
            { "gse_a064_view_long_k2", new ViewBox(1, 1, 42, 26, spans: new byte[] { 1, 1, 17, 36, 2, 2, 16, 37, 3, 3, 2, 37, 4, 4, 1, 36, 5, 10, 1, 41, 11, 11, 1, 32, 12, 12, 2, 26, 13, 13, 2, 18, 14, 14, 2, 19, 15, 19, 2, 20, 20, 20, 2, 21, 21, 22, 1, 22, 23, 23, 2, 22, 24, 24, 5, 19, 25, 25, 5, 13 }) },
            { "gse_a064_view_long_k3", new ViewBox(1, 1, 51, 31, spans: new byte[] { 1, 1, 21, 44, 2, 2, 20, 45, 3, 3, 2, 45, 4, 5, 1, 44, 6, 12, 1, 50, 13, 13, 1, 39, 14, 14, 2, 32, 15, 15, 2, 21, 16, 16, 2, 22, 17, 17, 2, 23, 18, 23, 2, 24, 24, 24, 2, 26, 25, 26, 1, 27, 27, 27, 2, 26, 28, 28, 6, 26, 29, 29, 6, 22, 30, 30, 7, 15 }) },
            { "gse_a067_view_long_k2", new ViewBox(1, 1, 21, 13, -1, 4, 19, spans: new byte[] { 1, 1, 16, 20, 2, 2, 13, 20, 3, 3, 12, 20, 4, 4, 11, 20, 5, 5, 10, 20, 6, 10, 1, 20, 11, 11, 2, 20, 12, 12, 4, 19 }) },
            { "gse_a067_view_long_k3", new ViewBox(1, 1, 25, 15, -1, 4, 23, spans: new byte[] { 1, 1, 19, 24, 2, 2, 15, 24, 3, 3, 14, 24, 4, 5, 13, 24, 6, 6, 12, 24, 7, 11, 1, 24, 12, 12, 2, 24, 13, 13, 3, 23, 14, 14, 4, 23 }) },
            { "gse_a067_view_long_k4", new ViewBox(1, 1, 29, 18, -1, 5, 26, spans: new byte[] { 1, 1, 22, 28, 2, 2, 21, 28, 3, 3, 17, 28, 4, 5, 16, 28, 6, 6, 15, 28, 7, 7, 14, 28, 8, 14, 1, 28, 15, 15, 3, 27, 16, 16, 4, 26, 17, 17, 5, 26 }) },
            { "gse_a074_view_long_k2", new ViewBox(1, 1, 12, 6, 3, spans: new byte[] { 1, 1, 1, 10, 2, 2, 1, 11, 3, 3, 1, 10, 4, 4, 1, 11, 5, 5, 1, 10 }) },
            { "gse_a075_view_long_k2", new ViewBox(1, 1, 14, 13, -1, 6, 13, spans: new byte[] { 1, 1, 4, 10, 2, 2, 2, 11, 3, 7, 1, 11, 8, 8, 4, 11, 9, 9, 5, 11, 10, 10, 5, 12, 11, 11, 5, 13, 12, 12, 6, 13 }) },
            { "gse_a075_view_long_k3", new ViewBox(1, 1, 17, 15, -1, 7, 16, spans: new byte[] { 1, 1, 5, 13, 2, 2, 3, 14, 3, 8, 1, 14, 9, 9, 4, 14, 10, 11, 6, 14, 12, 12, 6, 15, 13, 13, 6, 16, 14, 14, 7, 16 }) },
            { "gse_a075_view_long_k4", new ViewBox(1, 1, 20, 18, -1, 9, 19, spans: new byte[] { 1, 1, 5, 16, 2, 2, 4, 17, 3, 3, 2, 17, 4, 9, 1, 17, 10, 10, 3, 17, 11, 11, 5, 17, 12, 13, 7, 17, 14, 14, 7, 18, 15, 15, 7, 19, 16, 16, 8, 19, 17, 17, 9, 19 }) },
            { "gse_a086_view_long_k2", new ViewBox(1, 1, 9, 6, -1, 1, 8, spans: new byte[] { 1, 1, 2, 6, 2, 2, 1, 7, 3, 5, 1, 8 }) },
            { "gse_a086_view_long_k3", new ViewBox(1, 1, 11, 7, -1, 1, 10, spans: new byte[] { 1, 1, 3, 8, 2, 2, 2, 9, 3, 6, 1, 10 }) },
            { "gse_a086_view_long_k4", new ViewBox(1, 1, 13, 9, -1, 1, 12, spans: new byte[] { 1, 1, 3, 10, 2, 2, 2, 11, 3, 3, 1, 11, 4, 8, 1, 12 }) },
            { "gse_a086_view_pistol_k4", new ViewBox(1, 1, 13, 9, -1, 1, 12, spans: new byte[] { 1, 1, 3, 10, 2, 2, 2, 11, 3, 3, 1, 11, 4, 8, 1, 12 }) },
            { "gse_a086_view_pistol_k5", new ViewBox(1, 1, 15, 10, -1, 1, 14, spans: new byte[] { 1, 1, 3, 11, 2, 2, 2, 12, 3, 3, 1, 13, 4, 9, 1, 14 }) },
            { "gse_a088_view_long_k2", new ViewBox(1, 1, 12, 7, spans: new byte[] { 1, 1, 6, 9, 2, 2, 4, 11, 3, 3, 3, 11, 4, 5, 1, 11, 6, 6, 3, 9 }) },
            { "gse_a088_view_long_k3", new ViewBox(1, 1, 15, 8, spans: new byte[] { 1, 1, 7, 11, 2, 2, 5, 14, 3, 3, 4, 14, 4, 4, 2, 14, 5, 6, 1, 14, 7, 7, 3, 12 }) },
            { "gse_a088_view_long_k4", new ViewBox(1, 1, 17, 9, spans: new byte[] { 1, 1, 8, 12, 2, 2, 5, 16, 3, 3, 4, 16, 4, 4, 3, 16, 5, 7, 1, 16, 8, 8, 4, 14 }) },
            { "gse_a088_view_pistol_k5", new ViewBox(1, 1, 21, 11, spans: new byte[] { 1, 1, 10, 15, 2, 2, 9, 17, 3, 3, 6, 20, 4, 4, 4, 20, 5, 5, 3, 20, 6, 6, 2, 20, 7, 9, 1, 20, 10, 10, 4, 17 }) },
            { "gse_a089_view_long_k2", new ViewBox(1, 1, 14, 8, 4, spans: new byte[] { 1, 1, 2, 12, 2, 6, 1, 13, 7, 7, 2, 12 }) },
            { "gse_a089_view_long_k3", new ViewBox(1, 1, 16, 9, 4, spans: new byte[] { 1, 1, 2, 14, 2, 7, 1, 15, 8, 8, 2, 14 }) },
            { "gse_a089_view_long_k3_t1", new ViewBox(1, 1, 16, 10, 5, spans: new byte[] { 1, 1, 2, 14, 2, 8, 1, 15, 9, 9, 2, 14 }) },
            { "gse_a090_view_long_k4", new ViewBox(1, 1, 31, 12, attachRow: 2, spans: new byte[] { 1, 2, 10, 13, 3, 3, 8, 15, 4, 4, 8, 29, 5, 5, 2, 30, 6, 9, 1, 30, 10, 10, 2, 30, 11, 11, 20, 29 }) },
            { "gse_a092_view_long_k2", new ViewBox(1, 1, 13, 5, 2, -1, -1, 4, spans: new byte[] { 1, 1, 2, 12, 2, 3, 1, 11, 4, 4, 2, 12 }) },
            { "gse_a092_view_long_k3", new ViewBox(1, 1, 15, 6, 3, -1, -1, 4, spans: new byte[] { 1, 1, 2, 14, 2, 2, 1, 13, 3, 3, 1, 14, 4, 4, 1, 13, 5, 5, 1, 14 }) },
            { "gse_a093_view_long_k4", new ViewBox(1, 1, 25, 9, spans: new byte[] { 1, 1, 7, 16, 2, 2, 5, 23, 3, 3, 3, 24, 4, 4, 2, 24, 5, 6, 1, 24, 7, 7, 2, 24, 8, 8, 4, 23 }) },
            { "gse_a097_view_long_k2", new ViewBox(1, 1, 11, 7, -1, 1, 8, spans: new byte[] { 1, 1, 7, 9, 2, 2, 6, 9, 3, 3, 5, 10, 4, 4, 2, 10, 5, 5, 1, 10, 6, 6, 1, 8 }) },
            { "gse_a097_view_long_k3", new ViewBox(1, 1, 13, 8, -1, 1, 10, spans: new byte[] { 1, 1, 9, 11, 2, 2, 8, 11, 3, 3, 8, 12, 4, 4, 6, 12, 5, 5, 1, 12, 6, 7, 1, 10 }) },
            { "gse_a097_view_long_k4", new ViewBox(1, 1, 15, 10, -1, 1, 11, spans: new byte[] { 1, 1, 10, 13, 2, 3, 9, 13, 4, 4, 9, 14, 5, 5, 8, 14, 6, 6, 6, 14, 7, 7, 1, 14, 8, 9, 1, 11 }) },
            { "gse_a097_view_pistol_k4", new ViewBox(1, 1, 15, 10, -1, 1, 11, spans: new byte[] { 1, 1, 10, 13, 2, 3, 9, 13, 4, 4, 9, 14, 5, 5, 8, 14, 6, 6, 6, 14, 7, 7, 1, 14, 8, 9, 1, 11 }) },
            { "gse_a097_view_pistol_k5", new ViewBox(1, 1, 18, 12, -1, 1, 14, spans: new byte[] { 1, 1, 12, 15, 2, 3, 11, 16, 4, 4, 10, 16, 5, 5, 10, 17, 6, 7, 9, 17, 8, 8, 7, 17, 9, 9, 1, 17, 10, 11, 1, 14 }) },
            { "gse_a100_view_long_k2", new ViewBox(1, 1, 14, 5, 2, -1, -1, 2, spans: new byte[] { 1, 1, 2, 12, 2, 3, 1, 13, 4, 4, 2, 12 }) },
            { "gse_a100_view_long_k2_t1", new ViewBox(1, 1, 14, 6, 3, -1, -1, 2, spans: new byte[] { 1, 1, 2, 12, 2, 4, 1, 13, 5, 5, 2, 12 }) },
            { "gse_a100_view_long_k3", new ViewBox(1, 1, 17, 6, 3, -1, -1, 2, spans: new byte[] { 1, 1, 3, 15, 2, 4, 1, 16, 5, 5, 3, 15 }) },
            { "gse_a100_view_long_k3_t1", new ViewBox(1, 1, 17, 7, 3, -1, -1, 2, spans: new byte[] { 1, 1, 3, 15, 2, 5, 1, 16, 6, 6, 3, 15 }) },
            { "gse_a100_view_long_k3_t11", new ViewBox(1, 1, 17, 7, 3, -1, -1, 1, spans: new byte[] { 1, 1, 3, 15, 2, 5, 1, 16, 6, 6, 3, 15 }) },
            { "gse_a103_view_long_k2", new ViewBox(1, 1, 13, 5, spans: new byte[] { 1, 1, 3, 11, 2, 2, 2, 12, 3, 3, 1, 12, 4, 4, 2, 11 }) },
            { "gse_a103_view_long_k3", new ViewBox(1, 1, 15, 6, spans: new byte[] { 1, 1, 3, 12, 2, 2, 2, 13, 3, 4, 1, 14, 5, 5, 3, 13 }) },
            { "gse_a103_view_long_k4", new ViewBox(1, 1, 18, 7, spans: new byte[] { 1, 1, 3, 15, 2, 2, 2, 16, 3, 4, 1, 17, 5, 5, 2, 17, 6, 6, 3, 16 }) },
            { "gse_a103_view_pistol_k5", new ViewBox(1, 1, 22, 8, spans: new byte[] { 1, 1, 5, 18, 2, 2, 3, 20, 3, 3, 2, 21, 4, 5, 1, 21, 6, 6, 2, 21, 7, 7, 3, 20 }) },
            { "gse_a107_view_long_k4", new ViewBox(1, 1, 23, 8, spans: new byte[] { 1, 1, 11, 18, 2, 2, 4, 19, 3, 3, 2, 20, 4, 4, 1, 21, 5, 5, 1, 22, 6, 6, 2, 22, 7, 7, 2, 21 }) },
            { "laser2_view_long_k2", new ViewBox(1, 1, 19, 7, -1, 1, 6, attachRow: 1, spans: new byte[] { 1, 2, 1, 6, 3, 5, 1, 18, 6, 6, 1, 3 }) },
            { "laser2_view_long_k3", new ViewBox(1, 1, 23, 8, -1, 1, 7, attachRow: 1, spans: new byte[] { 1, 3, 1, 7, 4, 6, 1, 22, 7, 7, 1, 4 }) },
            { "laser2_view_long_k4", new ViewBox(1, 1, 27, 10, -1, 1, 9, attachRow: 1, spans: new byte[] { 1, 4, 1, 9, 5, 8, 1, 26, 9, 9, 1, 5 }) },
            { "laser2_view_pistol_k5", new ViewBox(1, 1, 27, 10, -1, 0, 0, attachRow: 1, spans: new byte[] { 1, 4, 1, 9, 5, 8, 1, 26, 9, 9, 1, 5 }) },
            { "laser_toy_view_long_k2", new ViewBox(1, 1, 29, 8, -1, 5, 14, attachRow: 1, spans: new byte[] { 1, 1, 5, 14, 2, 2, 6, 13, 3, 3, 2, 17, 4, 5, 1, 28, 6, 6, 1, 27, 7, 7, 2, 17 }) },
            { "laser_toy_view_long_k3", new ViewBox(1, 1, 34, 10, -1, 6, 17, attachRow: 1, spans: new byte[] { 1, 2, 6, 17, 3, 3, 7, 16, 4, 4, 3, 21, 5, 5, 2, 33, 6, 6, 1, 33, 7, 7, 1, 32, 8, 8, 2, 31, 9, 9, 3, 21 }) },
            { "laser_toy_view_long_k4", new ViewBox(1, 1, 41, 11, -1, 7, 20, attachRow: 1, spans: new byte[] { 1, 2, 7, 20, 3, 3, 8, 19, 4, 4, 3, 25, 5, 5, 2, 40, 6, 6, 1, 40, 7, 7, 1, 39, 8, 8, 1, 38, 9, 9, 2, 37, 10, 10, 3, 25 }) },
            { "laser_toy_view_pistol_k5", new ViewBox(1, 1, 34, 10, -1, 2, 2, attachRow: 1, spans: new byte[] { 1, 2, 6, 17, 3, 3, 7, 16, 4, 4, 3, 21, 5, 5, 2, 33, 6, 6, 1, 33, 7, 7, 1, 32, 8, 8, 2, 31, 9, 9, 3, 21 }) },
            { "laser_view_long_k2", new ViewBox(1, 1, 19, 7, -1, 1, 6, attachRow: 1, spans: new byte[] { 1, 2, 1, 6, 3, 5, 1, 18, 6, 6, 1, 3 }) },
            { "laser_view_long_k3", new ViewBox(1, 1, 23, 8, -1, 1, 7, attachRow: 1, spans: new byte[] { 1, 3, 1, 7, 4, 6, 1, 22, 7, 7, 1, 4 }) },
            { "laser_view_long_k4", new ViewBox(1, 1, 27, 10, -1, 1, 9, attachRow: 1, spans: new byte[] { 1, 4, 1, 9, 5, 8, 1, 26, 9, 9, 1, 5 }) },
            { "laser_view_pistol_k5", new ViewBox(1, 1, 27, 10, -1, 0, 0, attachRow: 1, spans: new byte[] { 1, 4, 1, 9, 5, 8, 1, 26, 9, 9, 1, 5 }) },
            { "rds_makeshift_view_long_k2", new ViewBox(1, 1, 7, 7, -1, 1, 6, spans: new byte[] { 1, 3, 3, 5, 4, 4, 2, 6, 5, 6, 1, 6 }) },
            { "rds_makeshift_view_long_k3", new ViewBox(1, 1, 9, 9, -1, 1, 8, spans: new byte[] { 1, 5, 4, 7, 6, 6, 2, 8, 7, 8, 1, 8 }) },
            { "rds_makeshift_view_long_k4", new ViewBox(1, 1, 10, 10, -1, 1, 9, spans: new byte[] { 1, 6, 5, 8, 7, 7, 2, 9, 8, 9, 1, 9 }) },
            { "rds_makeshift_view_pistol_k4", new ViewBox(1, 1, 9, 9, -1, 1, 8, spans: new byte[] { 1, 5, 4, 7, 6, 6, 2, 8, 7, 8, 1, 8 }) },
            { "rds_makeshift_view_pistol_k5", new ViewBox(1, 1, 10, 10, -1, 1, 9, spans: new byte[] { 1, 6, 5, 8, 7, 7, 2, 9, 8, 9, 1, 9 }) },
            { "silencer_makeshift_view_long_k2", new ViewBox(1, 1, 32, 11, 5, -1, -1, 2, spans: new byte[] { 1, 1, 9, 29, 2, 2, 7, 30, 3, 3, 4, 30, 4, 4, 2, 31, 5, 6, 1, 31, 7, 7, 2, 31, 8, 8, 4, 30, 9, 9, 7, 30, 10, 10, 9, 29 }) },
            { "silencer_makeshift_view_long_k2_t1", new ViewBox(1, 1, 32, 12, 6, -1, -1, 2, spans: new byte[] { 1, 1, 9, 29, 2, 2, 7, 30, 3, 3, 4, 30, 4, 4, 2, 31, 5, 7, 1, 31, 8, 8, 2, 31, 9, 9, 4, 30, 10, 10, 7, 30, 11, 11, 9, 29 }) },
            { "silencer_makeshift_view_long_k3", new ViewBox(1, 1, 38, 13, 6, -1, -1, 2, spans: new byte[] { 1, 1, 11, 35, 2, 2, 9, 36, 3, 3, 7, 36, 4, 4, 4, 37, 5, 5, 2, 37, 6, 7, 1, 37, 8, 8, 2, 37, 9, 9, 4, 37, 10, 10, 7, 36, 11, 11, 9, 36, 12, 12, 11, 35 }) },
            { "silencer_makeshift_view_long_k3_t1", new ViewBox(1, 1, 38, 14, 7, -1, -1, 2, spans: new byte[] { 1, 1, 11, 35, 2, 2, 9, 36, 3, 3, 7, 36, 4, 4, 4, 37, 5, 5, 2, 37, 6, 8, 1, 37, 9, 9, 2, 37, 10, 10, 4, 37, 11, 11, 7, 36, 12, 12, 9, 36, 13, 13, 11, 35 }) },
            { "silencer_makeshift_view_long_k4", new ViewBox(1, 1, 46, 15, 7, -1, -1, 2, spans: new byte[] { 1, 1, 13, 41, 2, 2, 11, 43, 3, 3, 9, 44, 4, 4, 5, 44, 5, 5, 2, 45, 6, 9, 1, 45, 10, 10, 2, 45, 11, 11, 5, 44, 12, 12, 9, 44, 13, 13, 11, 43, 14, 14, 13, 41 }) },
            { "silencer_makeshift_view_long_k4_t1", new ViewBox(1, 1, 46, 16, 8, -1, -1, 2, spans: new byte[] { 1, 1, 13, 41, 2, 2, 11, 43, 3, 3, 9, 44, 4, 4, 5, 44, 5, 5, 2, 45, 6, 10, 1, 45, 11, 11, 2, 45, 12, 12, 5, 44, 13, 13, 9, 44, 14, 14, 11, 43, 15, 15, 13, 41 }) },
            { "silencer_makeshift_view_pistol_k5", new ViewBox(1, 1, 46, 15, 7, -1, -1, 2, spans: new byte[] { 1, 1, 13, 41, 2, 2, 11, 43, 3, 3, 9, 44, 4, 4, 5, 44, 5, 5, 2, 45, 6, 9, 1, 45, 10, 10, 2, 45, 11, 11, 5, 44, 12, 12, 9, 44, 13, 13, 11, 43, 14, 14, 13, 41 }) },
            { "silencer_makeshift_view_pistol_k5_t1", new ViewBox(1, 1, 46, 16, 8, -1, -1, 2, spans: new byte[] { 1, 1, 13, 41, 2, 2, 11, 43, 3, 3, 9, 44, 4, 4, 5, 44, 5, 5, 2, 45, 6, 10, 1, 45, 11, 11, 2, 45, 12, 12, 5, 44, 13, 13, 9, 44, 14, 14, 11, 43, 15, 15, 13, 41 }) },
            { "silencer_makeshift_view_pistol_k5_t10", new ViewBox(1, 1, 46, 15, 7, -1, -1, 1, spans: new byte[] { 1, 1, 13, 41, 2, 2, 11, 43, 3, 3, 9, 44, 4, 4, 5, 44, 5, 5, 2, 45, 6, 9, 1, 45, 10, 10, 2, 45, 11, 11, 5, 44, 12, 12, 9, 44, 13, 13, 11, 43, 14, 14, 13, 41 }) },
            { "silencer_makeshift_view_pistol_k5_t11", new ViewBox(1, 1, 46, 16, 8, -1, -1, 1, spans: new byte[] { 1, 1, 13, 41, 2, 2, 11, 43, 3, 3, 9, 44, 4, 4, 5, 44, 5, 5, 2, 45, 6, 10, 1, 45, 11, 11, 2, 45, 12, 12, 5, 44, 13, 13, 9, 44, 14, 14, 11, 43, 15, 15, 13, 41 }) },
            { "silencer_view_long_k2", new ViewBox(1, 1, 20, 7, 3, spans: new byte[] { 1, 1, 1, 18, 2, 5, 1, 19, 6, 6, 1, 18 }) },
            { "silencer_view_long_k2_t1", new ViewBox(1, 1, 20, 8, 4, spans: new byte[] { 1, 1, 1, 18, 2, 6, 1, 19, 7, 7, 1, 18 }) },
            { "silencer_view_long_k3", new ViewBox(1, 1, 24, 8, 4, spans: new byte[] { 1, 1, 1, 22, 2, 6, 1, 23, 7, 7, 1, 22 }) },
            { "silencer_view_long_k3_t1", new ViewBox(1, 1, 24, 9, 4, spans: new byte[] { 1, 1, 1, 22, 2, 7, 1, 23, 8, 8, 1, 22 }) },
            { "silencer_view_long_k4", new ViewBox(1, 1, 29, 10, 5, spans: new byte[] { 1, 1, 1, 27, 2, 8, 1, 28, 9, 9, 1, 27 }) },
            { "silencer_view_long_k4_t1", new ViewBox(1, 1, 29, 11, 5, spans: new byte[] { 1, 1, 1, 27, 2, 9, 1, 28, 10, 10, 1, 27 }) },
            { "silencer_view_pistol_k5", new ViewBox(1, 1, 29, 10, 5, spans: new byte[] { 1, 1, 1, 27, 2, 8, 1, 28, 9, 9, 1, 27 }) },
            { "silencer_view_pistol_k5_t1", new ViewBox(1, 1, 29, 11, 5, spans: new byte[] { 1, 1, 1, 27, 2, 9, 1, 28, 10, 10, 1, 27 }) },
        };
    }
}
