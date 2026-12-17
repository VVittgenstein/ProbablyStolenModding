using System;
using System.Collections.Generic;
using UnityEngine;
using Obj = UnityEngine.Object;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;

namespace GunsmithExpansion
{
    // The mod entry point owns OnGameLoadedLate. Each view owns its transient Unity objects.
    internal static class G009UISystems
    {
        private static bool enabled;
        internal static readonly string[] CurrentTags = {
            "GUN_CURRENT_FIREPOWER_TAG", "GUN_CURRENT_STYLE_TAG", "GUN_CURRENT_RELIABILITY_TAG",
            "GUN_CURRENT_RECOIL_TAG", "GUN_CURRENT_ERGONOMICS_TAG", "GUN_CURRENT_ACCURACY_TAG"
        };

        internal static bool IsVanillaReplaceOnly()
        {
            return GunsmithMod.VanillaReplaceOnlyMode;
        }

        internal static bool Active { get { return enabled && !IsVanillaReplaceOnly(); } }

        // The Lincoln module binds these on enable. No static references to customers or items.
        internal static Func<string, bool> QuestVisit { get; set; }
        internal static Func<string, bool> PendingVisit { get; set; }
        internal static Func<string, string> VisitName { get; set; }
        internal static Func<GameItem, bool> ItemLocked { get; set; }
        internal static Func<string, bool> QuestCompleted { get; set; }
        internal static Action<PlayerStore> RestoreLincoln { get; set; }
        internal static Action RefreshLincoln { get; set; }
        internal static Action CloseLincoln { get; set; }

        internal static bool IsQuestVisit(string clientId)
        {
            return Active && clientId != null && QuestVisit?.Invoke(clientId) == true;
        }

        internal static bool HasPendingQuestVisit(string clientId)
        {
            return Active && clientId != null && PendingVisit?.Invoke(clientId) == true;
        }

        internal static string QuestVisitName(string clientId)
        {
            return IsQuestVisit(clientId) ? VisitName?.Invoke(clientId) ?? Lincoln.OnDutyName() : null;
        }

        internal static bool IsQuestItemLocked(GameItem item)
        {
            return Active && item != null &&
                (item.IsTag(LincolnItems.QuestLoanTag) || ItemLocked?.Invoke(item) == true);
        }

        // Loading a save can leave the cached grid attached to a temporary decode container.
        // Resolve the store fixture's child on each lookup, as the game's trash action does.
        internal static GameInventory TrashInventory(EmporiumEntry entry = null)
        {
            if (entry == null) entry = EmporiumEntry.Instance;
            if (entry == null) return null;

            var container = entry.trashcan;
            if (container != null && !(container is GameItemElement element && element.IsDestroyed()))
            {
                var window = container.contentWindow;
                if (window != null)
                {
                    var live = window.child as GameInventory;
                    if (live != null) return live;
                }
            }
            var cached = entry.trashcanInvElement;
            return cached != null && cached.handler != null ? cached : null;
        }

        internal static void OnEnable()
        {
            if (IsVanillaReplaceOnly())
            {
                if (enabled) OnDisable();
                return;
            }
            if (enabled) return;
            enabled = true;
            QuestCompleted = LincolnQuests.IsCompleted;
            QuestVisit = LincolnQuests.IsVisit;
            PendingVisit = LincolnQuests.HasPendingVisit;
            VisitName = id => Lincoln.OnDutyName();
            ItemLocked = LincolnQuests.IsLocked;
            RestoreLincoln = LincolnQuests.Restore;
            RefreshLincoln = LincolnWildUI.RefreshLanguage;
            CloseLincoln = LincolnWildUI.Close;
            LincolnQuests.Enable();
            ModHook.OnGoingSleepLate += LincolnPhone.OnNight;
            ModHook.OnWakingUpEarly += LincolnPhone.OnMorning;
            LocalizationSettings.SelectedLocaleChanged += OnLocaleChanged;
        }

        internal static void OnDisable()
        {
            if (enabled)
            {
                LocalizationSettings.SelectedLocaleChanged -= OnLocaleChanged;
                ModHook.OnGoingSleepLate -= LincolnPhone.OnNight;
                ModHook.OnWakingUpEarly -= LincolnPhone.OnMorning;
                LincolnQuests.Disable();
                LincolnPhone.ResetCall();
            }
            enabled = false;
            CloseAllWindows();
            WeaponModdingUI.ResetMenu();
            ReputationScrollUI.Detach();
            QuestVisit = PendingVisit = QuestCompleted = null;
            ItemLocked = null;
            VisitName = null;
            RestoreLincoln = null;
            RefreshLincoln = CloseLincoln = null;
        }

        internal static void OnGameLoaded()
        {
            if (IsVanillaReplaceOnly())
            {
                if (enabled) OnDisable();
                return;
            }
            OnEnable();
            OnAfterRestore(PlayerStore.Instance);
        }

        internal static void OnAfterRestore(PlayerStore store)
        {
            if (!Active || store == null) return;
            CloseAllWindows();
            WeaponModdingUI.ResetMenu();
            LincolnGoods.Forget();
            LincolnPhone.ResetCall();
            RestoreLincoln?.Invoke(store);
            LincolnPhone.Restore(store);
        }

        private static void OnLocaleChanged(Locale locale) { RefreshLanguage(); }

        internal static void RefreshLanguage()
        {
            if (!Active) return;
            WeaponModdingUI.RefreshLanguage();
            ReputationScrollUI.RefreshLanguage();
            RefreshLincoln?.Invoke();
            LincolnShop.RefreshLanguage();
        }

        internal static void CloseAllWindows()
        {
            WeaponModdingUI.Close();
            ReputationScrollUI.Close();
            CloseLincoln?.Invoke();
        }

        // Reserve a free rectangle without merging stacks or moving any live items.
        private static bool Occupied(byte a, byte b) { return a != 0 && b != 0; }

        private static bool Fits(GameInventory inventory, GameItem item, GridShape shape,
            List<GameItem> ignored, List<GridShape> reserved)
        {
            if (reserved != null)
                foreach (var other in reserved)
                    if (shape.IntersectsBounds(other) && shape.Intersects(other, Occupied)) return false;
            if (!inventory.CheckShapePlacement(item, shape, ignored)) return false;
            if (!item.MayParentShapeModifier()) return true;
            var marker = new SlotMarker { item = item, inventory = inventory, itemGridShape = shape, numTransfer = item.unitCount };
            return inventory.CheckChangeParentShapeStateModifier(item, marker, shape, item.modifiedState);
        }

        internal static GridShape Locate(GameInventory inventory, GameItem item, GridShape shape,
            GridShape anchor, List<GameItem> ignored, List<GridShape> reserved)
        {
            var grid = inventory as GameGridInventory;
            var scroll = inventory as GameGridScrollableInventory;
            if (grid == null && scroll == null) return null;
            int width = grid != null ? grid.inventoryShape.width : scroll.width;
            int height = grid != null ? grid.inventoryShape.height : scroll.height;
            int start = anchor == null ? 0 : anchor.orientation;
            bool flip = anchor != null && anchor.flipped;
            int x0 = anchor == null ? 0 : anchor.minX, y0 = anchor == null ? 0 : anchor.minY;
            for (int turn = 0; turn < 4; ++turn)
            {
                var b = new GridShapeBuilder(shape).SetTransform(x0, y0, flip, (start + turn) % 4);
                int maxX = width - b.globalWidth, maxY = height - b.globalHeight;
                int distance = int.MaxValue;
                GridShape best = null;
                for (int y = 0; y <= maxY; y++)
                    for (int x = 0; x <= maxX; x++)
                    {
                        int d = Math.Abs(x - x0) + Math.Abs(y - y0);
                        if (d >= distance) continue;
                        GridShape test = b.SetPosition(x, y).Build();
                        if (!Fits(inventory, item, test, ignored, reserved)) continue;
                        if (d == 0 || anchor == null) return test;
                        distance = d;
                        best = test.Clone();
                    }
                if (best != null) return best;
            }
            return null;
        }

        // Supplemental screen labels have all six variants even before the next generated text pack.
        internal static string Label(string en, string ru, string fr, string es, string ja, string zh)
        {
            if (Text.Russian()) return ru;
            if (Text.Japanese()) return ja;
            if (Text.French()) return fr;
            if (Text.Spanish()) return es;
            return Text.Pick(zh, en);
        }
    }

    internal sealed class InventorySprites
    {
        private readonly Dictionary<Sprite, Sprite> trimmed = new Dictionary<Sprite, Sprite>();
        private readonly List<Obj> ownedGraphics = new List<Obj>();
        // Materialize only the selected sprite rectangle. Never change the shared atlas sampler.
        private readonly Dictionary<Sprite, Sprite> fullSprites = new Dictionary<Sprite, Sprite>();

        internal Sprite PixelSprite(Sprite src, bool crop)
        {
            if (src == null) return null;
            var cache = crop ? trimmed : fullSprites;
            Sprite found;
            if (cache.TryGetValue(src, out found)) return found;
            var tex = src.texture;
            if (!crop && tex.isReadable && tex.filterMode == FilterMode.Point && tex.width == src.rect.width && tex.height == src.rect.height) return src;
            int w = Mathf.RoundToInt(src.rect.width), h = Mathf.RoundToInt(src.rect.height);
            if (w < 1 || h < 1) return null;
            var uv = UnityEngine.Sprites.DataUtility.GetOuterUV(src);
            var copy = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            ownedGraphics.Add(copy);
            if (tex.isReadable && tex.width == w && tex.height == h)
                copy.SetPixels32(tex.GetPixels32());
            else
            {
                RenderTexture saved = RenderTexture.active;
                var target = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
                try
                {
                    Graphics.Blit(tex, target, new Vector2(uv.z - uv.x, uv.w - uv.y), new Vector2(uv.x, uv.y));
                    RenderTexture.active = target;
                    copy.ReadPixels(new UnityEngine.Rect(0, 0, w, h), 0, 0, false);
                }
                finally
                {
                    RenderTexture.active = saved;
                    RenderTexture.ReleaseTemporary(target);
                }
            }
            int left = 0, bottom = 0, right = w, top = h;
            if (crop)
            {
                Color32[] data = copy.GetPixels32();
                left = w; bottom = h; right = top = 0;
                for (int i = 0; i < data.Length; ++i)
                {
                    if (data[i].a <= 1) continue;
                    int x = i % w, y = i / w;
                    left = Math.Min(left, x); bottom = Math.Min(bottom, y);
                    right = Math.Max(right, x + 1); top = Math.Max(top, y + 1);
                }
                if (right <= left || top <= bottom) { cache[src] = null; return null; }
            }
            copy.Apply(false, crop);
            var result = Sprite.Create(copy, new UnityEngine.Rect(left, bottom, right - left, top - bottom),
                Vector2.one * .5f, 100f, 0, SpriteMeshType.FullRect);
            ownedGraphics.Add(result);
            cache[src] = result;
            return result;
        }

        internal void Clear()
        {
            foreach (var asset in ownedGraphics)
                if (asset != null) Obj.Destroy(asset);
            ownedGraphics.Clear();
            fullSprites.Clear();
            trimmed.Clear();
        }
    }
}
