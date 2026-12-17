using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static GunsmithExpansion.G009UISystems;
using Host = GunsmithExpansion.G009Data.HostDef;
using Part = GunsmithExpansion.G009Data.AccessoryDef;
using Slot = GunsmithExpansion.G009Data.SlotNodeDef;
using Tray = GunsmithExpansion.G009Data.TrayDef;
using Obj = UnityEngine.Object;

namespace GunsmithExpansion
{
    // Clicks are dispatched by the native handler on release, including remapped mouse buttons.
    internal static class ModificationMenu
    {
        private static ItemContextHandler owner;
        private static GridPixelElement grid;
        private static RichTextElement modify;
        private static GameItem selected;
        private static GameInventory location;
        private static bool highlight;

        internal static void Reset()
        {
            selected = null;
            location = null;
            highlight = false;
            if (modify != null && modify.handler != null) modify.handler.gameObject.SetActive(false);
        }

        private static void Attach(ItemContextHandler handler, PixelWindow window, ref GridPixelElement buttons)
        {
            if (!Active || window == null || buttons == null || buttons == grid || buttons.gridWidth != 1 ||
                buttons.gridHeight != 8 || window.childElement != buttons) return;
            var rows = new PixelElement[8];
            for (int i = 0; i < rows.Length; ++i)
            {
                rows[i] = buttons.GetElement(0, i);
                if (!(rows[i] is RichTextElement)) return;
            }
            var replacement = new GridPixelElement(1, 9, false);
            var extra = new RichTextElement(false, -1, -1, true);
            extra.handler.gameObject.name = "nodeButtonModify";
            extra.SetText(G009Texts.UI("modding", "改装", "Modify"));
            extra.handler.gameObject.SetActive(false);
            var original = buttons;
            try
            {
                if (!window.Detach(original)) throw new InvalidOperationException("Menu detach failed");
                for (int i = 0; i < rows.Length; ++i)
                {
                    if (!original.Detach(rows[i]) || !replacement.Attach(rows[i]) ||
                        (i == 0 && !replacement.Attach(extra)))
                        throw new InvalidOperationException("Menu row attachment failed");
                }
                if (!window.Attach(replacement)) throw new InvalidOperationException("Menu attachment failed");
                foreach (var t in replacement.handler.GetComponentsInChildren<Transform>(true))
                    t.gameObject.tag = "ContextMenuNode";
                replacement.Validate();
                window.Validate();
                owner = handler;
                buttons = grid = replacement;
                modify = extra;
                Reset();
                Obj.Destroy(original.handler.gameObject);
            }
            catch (Exception ex)
            {
                if (window.childElement == replacement) window.Detach(replacement);
                for (int i = 0; i < rows.Length; ++i)
                {
                    if (original.GetElement(0, i) == rows[i]) continue;
                    replacement.Detach(rows[i]);
                    original.AttachPos(rows[i], 0, i);
                }
                if (window.childElement != original) window.Attach(original);
                Obj.Destroy(replacement.handler.gameObject);
                GunsmithMod.Warn("Context menu: " + ex.Message);
            }
        }

        [HarmonyPatch(typeof(ItemContextHandler), "OnEventInit")]
        private static class InitPatch
        {
            private static void Postfix(ItemContextHandler __instance, PixelWindow ___contextWindow,
                ref GridPixelElement ___contextButtons, bool __result)
            {
                if (__result && Active) Attach(__instance, ___contextWindow, ref ___contextButtons);
            }
        }

        [HarmonyPatch(typeof(ItemContextHandler), "UpdateConditions")]
        private static class ConditionsPatch
        {
            private static void Postfix(ItemContextHandler __instance, PixelWindow ___contextWindow,
                ref GridPixelElement ___contextButtons, GameItem ___currentItem, GameGridInventory ___currentInventory,
                ref bool ___canOpen, ref bool ___canUnload)
            {
                if (!Active) return;
                Attach(__instance, ___contextWindow, ref ___contextButtons);
                if (owner != __instance || grid != ___contextButtons || modify == null) return;
                Reset();
                if (___currentInventory != null || !WeaponModdingUI.CanOpen(___currentItem)) return;
                // The native open and unload actions both operate on the old flat inventory.
                ___canOpen = false;
                ___canUnload = false;
                selected = ___currentItem;
                location = selected.parentInventory;
                modify.handler.gameObject.SetActive(true);
                modify.SetFixedSize(-1, -1);
                modify.SetText(G009Texts.UI("modding"));
            }
        }

        [HarmonyPatch(typeof(ItemContextHandler), "ResetButtonColor")]
        private static class ResetPatch
        {
            private static void Postfix(ItemContextHandler __instance)
            {
                if (Active && owner == __instance) Reset();
            }
        }

        [HarmonyPatch(typeof(ItemContextHandler), "UpdateSelectButtonColor")]
        private static class HoverPatch
        {
            private static void Postfix(ItemContextHandler __instance, RichTextElement selectedButton,
                RenderHandler.ColorPalette ___textColor, RenderHandler.ColorPalette ___textSelectColor)
            {
                if (!Active || owner != __instance || selected == null || highlight == (selectedButton == modify)) return;
                highlight = selectedButton == modify;
                modify.SetText(G009Texts.UI("modding"), 10000, highlight ? ___textSelectColor : ___textColor);
            }
        }

        [HarmonyPatch(typeof(ItemContextHandler), "EqualizeButtonWidths")]
        private static class WidthPatch
        {
            private static void Postfix(ItemContextHandler __instance, RichTextElement ___buttonOpen)
            {
                if (!Active || owner != __instance || selected == null) return;
                int width = Math.Max(___buttonOpen.widthPixels, modify.widthPixels);
                for (int row = 0; row < grid.gridHeight; row++)
                {
                    var line = grid.GetElement(0, row) as RichTextElement;
                    if (line != null && line.handler.gameObject.activeSelf) line.SetFixedSize(width, -1);
                }
            }
        }

        [HarmonyPatch(typeof(ItemContextHandler), "TriggerButton")]
        private static class TriggerPatch
        {
            private static bool Prefix(ItemContextHandler __instance, RichTextElement button,
                GameItem ___currentItem, GameGridInventory ___currentInventory)
            {
                if (!Active || owner != __instance || modify == null || button != modify) return true;
                GameItem item = selected;
                bool valid = ___currentInventory == null && item != null && item == ___currentItem &&
                    item.parentInventory == location && WeaponModdingUI.CanOpen(item);
                __instance.Stop(false);
                if (valid) WeaponModdingUI.Open(item);
                return false;
            }
        }

        [HarmonyPatch(typeof(ItemMouseDoubleClickHandler), nameof(ItemMouseDoubleClickHandler.OpenContentAction))]
        private static class DoubleClickPatch
        {
            private static bool Prefix(GameItem newItem)
            {
                return !Active || !WeaponModdingUI.IsModdable(newItem);
            }
        }
    }

    // A single scaled reference canvas. The work area and slot coordinates do not depend on the INFO drawer.
    internal sealed class WeaponModdingUI : MonoBehaviour
    {
        private const int BoxW = 96, BoxH = 102, StepX = 104, StepY = 110;
        private static readonly Color Navy = Hex(0x1e2330), Liner = Hex(0x131722), Rust = Hex(0xa14939);
        private static readonly Color Gold = Hex(0xfff09b), Amber = Hex(0xdba873), Green = Hex(0x84ba51);
        private static readonly Color Blue = Hex(0x429cbd), Red = Hex(0xd95c54), Paper = Hex(0xebe4c8);
        private static readonly Color Line = Hex(0x485b70), Muted = Hex(0xb7b8ae);
        private static readonly Vector2 TopLeft = new Vector2(0, 1);
        private static readonly string[] StatTags = {
            "GUN_FIREPOWER_TAG", "GUN_STYLE_TAG", "GUN_RELIABILITY_TAG",
            "GUN_RECOIL_TAG", "GUN_ERGONOMICS_TAG", "GUN_ACCURACY_TAG"
        };
        private static readonly string[] FlatTags = {
            "MOD_BASE_FIREPOWER_TAG", "MOD_BASE_STYLE_TAG", "MOD_BASE_RELIABILITY_TAG",
            "MOD_BASE_RECOIL_TAG", "MOD_BASE_ERGONOMICS_TAG", "MOD_BASE_ACCURACY_TAG"
        };
        private static WeaponModdingUI live;
        private static int escapeFrame = -1;

        private GameItem gun;
        private Host host;
        private bool independent, infoOpen = true, onlyAvailable = true, editing;
        private readonly HashSet<string> dimmed = new HashSet<string>(StringComparer.Ordinal);
        private OverlayHandler blocker;
        private RectTransform screen, stage, wires, markers, info, popup, trayArea, filters;
        private TextMeshProUGUI notice;
        private TMP_FontAsset font, displayFont;
        private string openSlot, hoverSlot;
        private int scale;
        private Vector2 bodyOrigin;
        private RectTransform layerRoot;
        private Sprite gridTile;
        private readonly InventorySprites sprites = new InventorySprites();
        private readonly Dictionary<string, int> cellPositions = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<Node> nodes = new List<Node>();
        private readonly List<Piece> loadout = new List<Piece>();
        private readonly List<GameSlotInventory> physicalSlots = new List<GameSlotInventory>();
        private readonly List<GameItem> available = new List<GameItem>();
        private int[] baseStats, currentStats;
        private string lockMessage;
        private bool invalidLayout;
        private float clearNoticeAt, nextStateCheck;

        private sealed class Piece
        {
            internal string Uid;
            internal Part Def;
            internal GameItem Item;
        }

        private sealed class Node
        {
            internal Slot Slot;
            internal Tray Tray;
            internal Piece Installed;
            internal int Order, Depth, X, Y, TrayHeight;
            internal Vector2 Pin;
            internal string Group;
            internal Image Border;
        }

        internal static bool IsModdable(GameItem item)
        {
            if (item == null || item is GameItemElement element && element.IsDestroyed() ||
                !item.IsGameItemType("FIREARM") || item.IsTag("GUN_FRAME_TAG") ||
                string.IsNullOrEmpty(item.identifier) || item.identifier.EndsWith("_frame", StringComparison.Ordinal) ||
                item.identifier.StartsWith("gse_frame_", StringComparison.Ordinal)) return false;
            Host h;
            if (!G009Data.TryGetAnyHost(item.identifier, out h) || !h.Moddable || !h.IsFirearm ||
                h.IsElectricTool || h.Antique || h.RootSlots == null || h.RootSlots.Length == 0) return false;
            return string.IsNullOrEmpty(h.MinimalSpriteKey) || h.MinimalSpriteKey == h.BareSpriteKey ||
                item.spritePath != h.MinimalSpriteKey;
        }

        private static bool ServiceTarget(GameItem item)
        {
            var customer = PlayerStore.Instance?.currentClientInstance?.GetClientBlueprint();
            var order = customer?.gunOrderData;
            return order != null && order.isServiceOrder && order.GetPlacedServiceGun() == item;
        }

        internal static bool CanOpen(GameItem item)
        {
            return Active && PlayerStore.HasInstance && IsModdable(item) && !GeneralHelper.IsDisplayOnly(item) &&
                (GeneralHelper.IsItemEffectivelyOwned(item) || ServiceTarget(item) || item.IsTag(LincolnItems.QuestLoanTag));
        }

        internal static void Open(GameItem item)
        {
            if (!CanOpen(item) || CustomUIManager.Instance == null || OverlayHandler.current == null) return;
            Close();
            var layer = CustomUIManager.Instance.GetLayerRoot(CustomUIManager.LAYER_OVERLAY);
            if (layer == null) return;
            var root = Rect(layer, "WeaponModdingUI", 0, 0, 0, 0);
            Stretch(root);
            try
            {
                live = root.gameObject.AddComponent<WeaponModdingUI>();
                live.Begin(item, root);
            }
            catch (Exception error)
            {
                GunsmithMod.Warn("Weapon window: " + error);
                Close();
                if (root != null) Destroy(root.gameObject);
            }
        }

        private void Begin(GameItem item, RectTransform root)
        {
            gun = item;
            if (!G009Data.TryGetAnyHost(item.identifier, out host)) throw new InvalidOperationException("Missing host");
            independent = G009Data.Vanilla1015IndependentHostsByItemId.ContainsKey(item.identifier);
            G009Data.CompositionDef composition;
            int w = host.CanvasWidth, h = host.CanvasHeight;
            if (G009Data.TryGetComposition(host.Code, out composition))
            {
                w = composition.CanvasWidth;
                h = composition.CanvasHeight;
            }
            scale = w <= 128 ? 4 : 3;
            bodyOrigin = new Vector2(Mathf.Round(960 - w * scale * .5f), Mathf.Round(498 - h * scale * .5f));
            PrepareFonts();
            OverlayHandler.current.HideTooltip();
            OverlayHandler.current.BlockMouse();
            blocker = OverlayHandler.current;
            var shade = root.gameObject.AddComponent<Image>();
            shade.color = new Color(.035f, .045f, .074f, .84f);
            screen = Rect(root, "Workmat", 0, 0, 1920, 1080);
            screen.anchorMin = screen.anchorMax = screen.pivot = new Vector2(.5f, .5f);
            layerRoot = root;
            FitCanvas();
            gridTile = RenderHandler.TryLoadFromAtlas("Window/background", "grid_tan");
            for (int x = 0; x <= 1920; x += 32)
                Paint(screen, "Grid", x, 0, 1, 1080, new Color(.42f, .48f, .56f, .13f));
            for (int y = 0; y <= 1080; y += 32)
                Paint(screen, "Grid", 0, y, 1920, 1, new Color(.42f, .48f, .56f, .13f));
            filters = Rect(screen, "Header", 0, 0, 1920, 132);
            wires = Rect(screen, "Leaders", 0, 0, 1920, 1080);
            stage = Rect(screen, "Composition", 0, 0, 1920, 1080);
            markers = Rect(screen, "Sockets", 0, 0, 1920, 1080);
            trayArea = Rect(screen, "Trays", 0, 0, 1920, 1080);
            info = Rect(screen, "Info", 18, 306, 316, 390);
            notice = Caption(screen, "", 350, 962, 1190, 57, 21, Gold);
            Rebuild();
        }

        private void FitCanvas()
        {
            if (screen == null || layerRoot == null) return;
            var size = layerRoot.rect.size;
            if (size.x > 0 && size.y > 0) screen.localScale = Vector3.one * Mathf.Min(size.x / 1920f, size.y / 1080f);
        }

        private void OnRectTransformDimensionsChange() { FitCanvas(); }

        private void Update()
        {
            if (live != this) return;
            if (!CanOpen(gun)) { Close(); return; }
            if (KeyBindHelper.GetBackDown()) Back();
            if (live != this) return;
            if (Time.unscaledTime >= nextStateCheck && !editing)
            {
                nextStateCheck = Time.unscaledTime + .25f;
                if (LockReason() != lockMessage) Rebuild();
            }
            if (clearNoticeAt > 0 && Time.unscaledTime >= clearNoticeAt)
            {
                clearNoticeAt = 0;
                if (notice != null) notice.text = string.Empty;
            }
        }

        private void Back()
        {
            if (escapeFrame == Time.frameCount) return;
            escapeFrame = Time.frameCount;
            if (popup != null) ClosePopup();
            else Close();
        }

        [HarmonyPatch(typeof(StoreUIManager), nameof(StoreUIManager.ResolveEscape))]
        private static class StoreEscapePatch
        {
            private static bool Prefix(ref bool __result)
            {
                if (!Active || (live == null && escapeFrame != Time.frameCount)) return true;
                if (live != null) live.Back();
                __result = true;
                return false;
            }
        }

        [HarmonyPatch(typeof(CustomUIManager), "HandleEscape")]
        private static class WindowEscapePatch
        {
            private static bool Prefix()
            {
                return !Active || (live == null && escapeFrame != Time.frameCount);
            }
        }

        internal static void ResetMenu() { ModificationMenu.Reset(); }

        private void PrepareFonts()
        {
            var loader = FontLoader.Instance;
            if (loader == null) return;
            var locale = ModHelper.GetCurrentLocale();
            font = loader.GetFontByRole(FontLoader.FontRole.Noto_Sans, locale);
            displayFont = loader.GetFontByRole(FontLoader.FontRole.Lubrifont, locale);
            if (displayFont == null) displayFont = font;
        }

        internal static void RefreshLanguage()
        {
            ModificationMenu.Reset();
            if (live == null || !Active) return;
            live.PrepareFonts();
            live.Rebuild();
        }

        internal static void Close()
        {
            var view = live;
            live = null;
            if (view == null) return;
            view.Release();
            view.gameObject.SetActive(false);
            Destroy(view.gameObject);
        }

        private void Release()
        {
            if (live == this) live = null;
            var previous = blocker;
            blocker = null;
            if (previous != null) previous.UnblockMouse();
            sprites.Clear();
            if (composite != null) Destroy(composite);
            composite = null;

        }

        private void OnDisable()
        {
            if (live == this) Destroy(gameObject);
            Release();
        }
        private void OnDestroy() { Release(); }

        private static Color Hex(int rgb)
        {
            return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        }

        private static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.gameObject.layer = parent.gameObject.layer;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = TopLeft;
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(w, h);
            return rect;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static void Clear(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; --i)
            {
                GameObject go = parent.GetChild(i).gameObject;
                go.SetActive(false);
                Destroy(go);
            }
        }

        private static Image Paint(Transform parent, string name, float x, float y, float w, float h,
            Color color, Sprite sprite = null, bool sliced = false)
        {
            Image img = Rect(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
            img.raycastTarget = false;
            img.color = color;
            img.sprite = sprite;
            if (sliced && sprite != null)
            {
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = .5f;
            }
            return img;
        }

        private static RectTransform Panel(Transform parent, string name, int x, int y, int w, int h, Color edge)
        {
            var root = Paint(parent, name, x, y, w, h, edge);
            root.raycastTarget = true;
            Paint(root.transform, "Liner", 2, 2, w - 4, h - 4, Liner);
            Paint(root.transform, "Fill", 4, 4, w - 8, h - 8, Navy);
            return root.rectTransform;
        }

        private TextMeshProUGUI Caption(Transform parent, string value, int x, int y, int w, int h,
            int size, Color color, TextAlignmentOptions align = TextAlignmentOptions.Center, bool wrap = false)
        {
            var tmp = Rect(parent, "Label", x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) tmp.font = font;
            tmp.raycastTarget = false;
            tmp.text = value ?? string.Empty;
            tmp.color = color;
            tmp.alignment = align;
            tmp.enableWordWrapping = wrap;
            tmp.fontSize = size;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = Mathf.Min(10, size);
            tmp.fontSizeMax = size;
            tmp.overflowMode = TextOverflowModes.Ellipsis;
            return tmp;
        }

        private static Button Click(Graphic target, Action action)
        {
            target.raycastTarget = true;
            var button = target.gameObject.AddComponent<Button>();
            button.targetGraphic = target;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            var colors = button.colors;
            colors.highlightedColor = new Color(1.18f, 1.18f, 1.18f);
            colors.pressedColor = new Color(.78f, .76f, .72f);
            colors.fadeDuration = 0;
            button.colors = colors;
            button.onClick.AddListener(() => action());
            return button;
        }

        private static Sprite Native(string key)
        {
            var ui = CustomUIManager.Instance;
            if (ui.metaTogglePrefab != null && (key == "checkbox" || key == "checkbox_mark"))
            {
                var part = ui.metaTogglePrefab.transform.Find(key == "checkbox" ? "Background" : "Background/Checkmark");
                var image = part != null ? part.GetComponent<Image>() : null;
                if (image != null && image.sprite != null) return image.sprite;
            }
            var sprite = ui.GetSprite(key, true);
            if (sprite == null) ui.MetaSprites.TryGetValue(key, out sprite);
            return sprite;
        }

        private static Sprite ModSprite(string key, string modId = GunsmithMod.ModId)
        {
            return string.IsNullOrEmpty(key) ? null : CustomUIManager.Instance.GetModSprite(modId, key, true);
        }

        internal static Sprite InventorySprite(Part part)
        {
            if (!string.IsNullOrEmpty(part.VanillaSpriteAtlas) && !string.IsNullOrEmpty(part.VanillaSpriteName))
            {
                var sprite = RenderHandler.TryLoadFromAtlas(part.VanillaSpriteAtlas, part.VanillaSpriteName);
                if (sprite != null) return sprite;
            }
            return ModSprite(part.SpriteKey) ?? ModSprite(part.ItemId);
        }

        internal static Sprite ItemSprite(GameItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.spritePath)) return null;
            return item.useSpriteFromMod ? ModSprite(item.spritePath, item.spriteAtlasPath) :
                RenderHandler.TryLoadFromAtlas(item.spriteAtlasPath, item.spritePath);
        }



        private void Icon(Transform parent, Part part, int x, int y, int w, int h, bool gray)
        {
            Sprite pic = sprites.PixelSprite(InventorySprite(part), true);
            if (pic == null) return;
            float fit = Mathf.Min(2f, Mathf.Min(w / pic.rect.width, h / pic.rect.height));
            int width = Mathf.RoundToInt(pic.rect.width * fit), height = Mathf.RoundToInt(pic.rect.height * fit);
            Paint(parent, "Icon", x + (w - width) / 2, y + (h - height) / 2, width, height,
                gray ? new Color(.65f, .65f, .65f, .72f) : Color.white, pic);
        }

        private void Tile(Transform parent, int x, int y, int w, int h)
        {
            var tile = Paint(parent, "Cells", x, y, w, h, gridTile == null ? Liner : Color.white, gridTile);
            if (gridTile == null) return;
            tile.type = Image.Type.Tiled;
            tile.pixelsPerUnitMultiplier = .5f;
        }

        private void Notify(string message)
        {
            notice.text = message;
            clearNoticeAt = Time.unscaledTime + 4f;
        }

        internal static string FilterGroup(string uid, string label, bool isInternal)
        {
            string u = uid.ToLowerInvariant();
            string name = label ?? "";
            if (isInternal) return "functional";
            if (u.Contains("pistol_grip") || u.Contains("pistolgrip") || u.Contains("stock") ||
                u.Contains("handguard") || u.Contains("reciever") || u.Contains("receiver") ||
                u.Contains("barrel") || u.Contains("gas")) return "vital";
            if ((name.Contains("握把") || name.Contains("枪托") || name.Contains("护木") ||
                name.Contains("机匣") || name.Contains("枪管")) && !name.Contains("前握把")) return "vital";
            if (u.Contains("magazine") || u.Contains("scope") || u.Contains("optic") ||
                u.Contains("mount") || u.Contains("rail") || name.Contains("弹匣") || name.Contains("弹鼓") ||
                name.Contains("瞄具") || name.Contains("导轨")) return "gear";
            return "functional";
        }

        internal static string TrayGroup(string uid, string label, bool isInternal, string orientation)
        {
            string u = uid.ToLowerInvariant();
            string name = label ?? "";
            if (isInternal || u.StartsWith("internal:", StringComparison.Ordinal) || u == "game:special")
                return "internal_mods";
            string root = u.Split('>')[0];
            if (root.Contains("stock") || root.Contains("pistol_grip") || root.Contains("pistolgrip") ||
                name.Contains("枪托") || name.Contains("手枪握把")) return "rear_stock_grip";
            if (root.Contains("magazine") || name.Contains("弹匣") || name.Contains("弹鼓")) return "mag_feed";
            if (root.Contains("muzzle") || name.Contains("枪口") || name.Contains("消音") ||
                (u.Contains("tactical") && !root.Contains("handguard") && root.Contains("mount_00")))
                return "front_muzzle_tac";
            if (root.Contains("reciever") || root.Contains("receiver") || u.Contains("scope") ||
                root.Contains("rail") || name.Contains("瞄具") || name.Contains("机匣") ||
                (orientation == "top12" && !root.Contains("handguard"))) return "upper_optics";
            if (u.Contains("tactical") && !name.Contains("枪口")) return "front_muzzle_tac";
            return "lower_forend";
        }

        private static string TrayTitle(string id)
        {
            switch (id)
            {
                case "rear_stock_grip": return Label("Stock and grip", "Приклад и рукоять", "Crosse et poignée", "Culata y empuñadura", "ストックとグリップ", "枪托与后握把");
                case "upper_optics": return Label("Upper receiver and optics", "Коробка и оптика", "Boîtier et optiques", "Cajón y ópticas", "上部と照準器", "上机匣与瞄具");
                case "front_muzzle_tac": return Label("Muzzle and tactical devices", "Дульные и тактические устройства", "Bouche et accessoires tactiques", "Boca y equipo táctico", "銃口と戦術装備", "枪口与战术设备");
                case "internal_mods": return Label("Internal mods", "Внутренние модули", "Modules internes", "Mejoras internas", "内部改造", "内部改装");
                case "mag_feed": return Label("Feeding", "Питание", "Alimentation", "Alimentación", "給弾装置", "供弹具");
                default: return Label("Handguard and underbarrel", "Цевьё и подвес", "Garde-main et dessous", "Guardamanos y parte inferior", "ハンドガードと下部", "护木与下挂");
            }
        }

        private static string SlotTitle(Slot slot)
        {
            string name = slot.SlotLabelZh ?? "";
            if (slot.IsInternal)
            {
                string n = slot.SlotUid.StartsWith("internal:", StringComparison.Ordinal) ?
                    " " + slot.SlotUid.Substring(slot.SlotUid.Length - 1) : "";
                return Label("Internal", "Внутр.", "Interne", "Interno", "内部", "内部改装") + n;
            }
            switch (name)
            {
                case "瞄具": return Label("Optic", "Прицел", "Optique", "Mira", "照準器", "瞄具");
                case "顶部导轨": return Label("Top rail", "Планка", "Rail sup.", "Raíl sup.", "上部レール", "顶部导轨");
                case "战术设备": return Label("Tactical", "Тактика", "Tactique", "Táctico", "戦術装備", "战术设备");
                case "导轨座": return Label("Mount", "Крепление", "Monture", "Montura", "マウント", "导轨座");
                case "前握把": return Label("Foregrip", "Рукоять", "Poignée", "Agarre", "前グリップ", "前握把");
                case "手枪握把": return Label("Grip", "Рукоять", "Poignée", "Empuñadura", "グリップ", "手枪握把");
                case "护木": return Label("Handguard", "Цевьё", "Garde-main", "Guardamanos", "前部", "护木");
                case "机匣盖": return Label("Cover", "Крышка", "Capot", "Cubierta", "カバー", "机匣盖");
                case "枪管": return Label("Barrel", "Ствол", "Canon", "Cañón", "銃身", "枪管");
                case "枪口": return Label("Muzzle", "Дуло", "Bouche", "Boca", "銃口", "枪口");
                case "枪托": return Label("Stock", "Приклад", "Crosse", "Culata", "銃床", "枪托");
                case "弹匣": return Label("Magazine", "Магазин", "Chargeur", "Cargador", "弾倉", "弹匣");
                default: return Label("Underbarrel", "Подствол.", "Dessous", "Inferior", "下部", "下挂");
            }
        }

        private static string PartName(Part part, GameItem item)
        {
            if (item != null && item.identifier == ReedSuppressor.Id) return item.GetDisplayName(true);
            string value;
            if (G009Texts.TryGetAccessoryName(part.ItemId, out value)) return value;
            if (!part.IsVanillaMod)
            {
                var definition = Array.Find(Catalog.Mods, entry => entry.Id == part.ItemId);
                if (definition != null) return Text.ModName(definition);
            }
            return LincolnGoods.DisplayName(part.ItemId);
        }

        private static Color GroupColor(string group)
        {
            return group == "vital" ? Blue : group == "gear" ? Amber : Green;
        }

        private static bool TryPart(string key, out Part def)
        {
            if (G009Data.TryGetAnyAccessory(key, out def)) return true;
            return key != null && key.StartsWith("VAN_", StringComparison.Ordinal) &&
                G009Data.TryGetAnyAccessory(key.Substring(4), out def);
        }

        private static bool Below(string candidate, string uid)
        {
            return Fittings.Below(candidate, uid);
        }

        private static Piece Find(List<Piece> pieces, string uid)
        {
            for (int i = 0; i < pieces.Count; ++i)
                if (pieces[i].Uid == uid) return pieces[i];
            return null;
        }

        private static bool Allowed(Slot s, Part p)
        {
            return Array.IndexOf(s.AllowedCodes, p.Code) >= 0 || Array.IndexOf(s.AllowedCodes, p.ItemId) >= 0;
        }

        private void ReadSlots()
        {
            physicalSlots.Clear();
            loadout.Clear();
            nodes.Clear();
            invalidLayout = false;
            var pending = new List<Piece>();
            if (independent)
            {
                foreach (var slot in Mounting.Backing(gun))
                {
                    if (slot.GetParentItem() != gun) continue;
                    physicalSlots.Add(slot);
                    GameItem item = slot.childItem;
                    if (item == null) continue;
                    Part part;
                    if (!TryPart(item.identifier, out part)) { invalidLayout = true; continue; }
                    pending.Add(new Piece { Item = item, Def = part, Uid = Mounting.GetSlotUid(item) });
                }
            }
            else
            {
                // Read without stamping tags: opening a preview must leave the saved build untouched.
                var mounted = Mounting.Resolve(gun, false, false, out var rejected);
                invalidLayout = rejected.Count != 0;
                foreach (var pair in mounted)
                {
                    if (!Mounting.TryGetPartCode(pair.Value, out string code) || !TryPart(code, out var part))
                    {
                        invalidLayout = true;
                        continue;
                    }
                    pending.Add(new Piece { Item = pair.Value, Def = part, Uid = pair.Key });
                }
            }
            for (int i = 0; i < host.RootSlots.Length; i++)
                ReadBranch(host.RootSlots[i], i, 1, pending);
            invalidLayout |= pending.Count != 0;
            nodes.Sort((a, b) =>
            {
                int n = a.Order.CompareTo(b.Order);
                if (n == 0) n = a.Depth.CompareTo(b.Depth);
                return n != 0 ? n : string.CompareOrdinal(a.Slot.SlotUid, b.Slot.SlotUid);
            });
        }

        private void ReadBranch(Slot slot, int order, int depth, List<Piece> pending)
        {
            if (slot.AllowedCodes == null || slot.AllowedCodes.Length == 0) return;
            string uid = slot.SlotUid;
            string group = string.IsNullOrEmpty(slot.TrayGroupId)
                ? TrayGroup(uid, slot.SlotLabelZh, slot.IsInternal, slot.Orientation) : slot.TrayGroupId;
            Tray tray = Array.Find(G009Data.ModdingUiFixedTrays, t => t.Id == group);
            if (tray.MaxCols < 1) { invalidLayout = true; return; }
            var node = new Node { Slot = slot, Order = order, Depth = depth, Tray = tray,
                Group = string.IsNullOrEmpty(slot.FilterGroup) ? FilterGroup(uid, slot.SlotLabelZh, slot.IsInternal) : slot.FilterGroup };
            nodes.Add(node);
            Piece piece = pending.Find(m => m.Uid == uid);
            if (piece == null) piece = pending.Find(m => string.IsNullOrEmpty(m.Uid) && Allowed(slot, m.Def));
            if (piece == null) return;
            if (!Allowed(slot, piece.Def)) invalidLayout = true;
            pending.Remove(piece);
            piece.Uid = uid;
            loadout.Add(piece);
            node.Installed = piece;
            Slot[] children;
            if (host.ChildSlotsByMount.TryGetValue(uid + "|" + piece.Def.Code, out children))
                foreach (var child in children) ReadBranch(child, order, depth + 1, pending);
        }

        private static bool Accessible(GameInventory inv)
        {
            return inv != null && !inv.IsRemoveLocked() && !inv.IsInsertLocked();
        }

        private static bool Free(GameItem item)
        {
            return item != null && !GeneralHelper.IsDisplayOnly(item) && !GeneralHelper.IsItemLocked(item) &&
                !ItemPinHelper.IsPinned(item) && GeneralHelper.IsItemEffectivelyOwned(item) &&
                !IsQuestItemLocked(item) && item.MayRemove() && !item.IsInsideContainerPlacedForSelling();
        }

        private void Collect(GameInventory inv, HashSet<GameInventory> seen, GameItem excludedContainer)
        {
            if (inv == null || !seen.Add(inv) || !Accessible(inv))
                return;
            foreach (GameItem item in inv.childItems)
            {
                if (item == gun || item == excludedContainer || !Free(item) ||
                    item.IsGameItemType("FIREARM") || item.IsTag("GUN_FRAME_TAG")) continue;
                Part def;
                if (TryPart(item.identifier, out def) || (!independent && item.identifier == ReedSuppressor.Id))
                {
                    available.Add(item);
                    continue;
                }
                if (item.contentWindow == null || item.contentWindow.isLocked) continue;
                if (LincolnItems.IsDeliveryCase(item)) Collect(LincolnItems.GetCaseInventory(item), seen, excludedContainer);
                else if (item.IsTag("CONTAINER_TAG") || item.IsGameItemType("STORAGE") || Cabinets.IsCabinet(item))
                    foreach (var child in GraphUtils.FindChildrenType<GameInventory>(item)) Collect(child, seen, excludedContainer);
            }
        }

        private void Inventory()
        {
            available.Clear();
            var e = EmporiumEntry.Instance;
            if (e == null) return;
            var seen = new HashSet<GameInventory>();
            var bin = TrashInventory(e);
            if (bin != null) seen.Add(bin);
            var excludedContainer = bin != null ? bin.GetParentItem() : null;
            Collect(e.invElement, seen, excludedContainer);
            Collect(e.showcaseElement, seen, excludedContainer);
            Collect(e.frontInvinvElement, seen, excludedContainer);
            Collect(e.backInvinvElement, seen, excludedContainer);
        }

        private bool Unlocked(Part part)
        {
            if (independent) return part.IsVanillaMod;
            G009Data.ShelfDef row;
            if (!G009Data.TryGetShelf(part.ItemId, out row)) return false;
            return row.MinLoyaltyLevel <= Lincoln.Level() && row.PermitRequired <= GunSupply.PermitTop() &&
                (string.IsNullOrEmpty(row.QuestUnlockId) || QuestCompleted?.Invoke(row.QuestUnlockId) == true);
        }

        private string LockReason()
        {
            string fault = null;
            foreach (var state in Faults.Get(gun).Values)
                if (state != FaultState.Fixed) { fault = G009Texts.UI("modding_fault_locked_banner"); break; }
            if (gun.IsTag(LincolnItems.QuestLoanTag))
                return (fault == null ? "" : fault + "\n") +
                    Label("Loan samples are for inspection and repair only.", "Образец можно только осмотреть и починить.",
                    "Seuls le diagnostic et la réparation sont autorisés sur ce prêt.", "Solo se permite inspeccionar y reparar la muestra prestada.",
                    "貸出品は点検と修理のみ可能です。", "委托待修样枪仅限查伤与故障修复");
            if (fault != null) return fault;
            if (invalidLayout || IsQuestItemLocked(gun) || (ServiceTarget(gun) && RepairOrders.IsRepairOnly(gun)) ||
                gun.parentInventory == null || EmporiumEntry.Instance == null ||
                GraphUtils.FindParentEquals(gun, TrashInventory()) ||
                gun.IsInsideContainerPlacedForSelling() ||
                GeneralHelper.IsItemLocked(gun) && !ServiceTarget(gun))
                return Label("Inspection only", "Только осмотр", "Consultation uniquement", "Solo consulta", "閲覧のみ", "仅限查看");
            return null;
        }

        private static string Conflict()
        {
            return Label("Incompatible with the current build", "Несовместимо с текущей сборкой", "Incompatible avec la configuration actuelle",
                "Incompatible con la configuración actual", "現在の構成とは併用できません", "与当前配置互斥");
        }

        private static Dictionary<string, string> Codes(List<Piece> pieces)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Piece p in pieces) result.Add(p.Uid, p.Def.Code);
            return result;
        }

        private bool Compatible(Node node, Part part)
        {
            if (!Allowed(node.Slot, part)) return false;
            if (!independent)
                return Fittings.CanInstallCode(host, Codes(loadout), node.Slot.SlotUid, part.Code, out _);

            // Independent game items keep their native compatibility and exclusive groups.
            if (!part.IsVanillaMod || GunModPlacements.GetFit(host.ItemId, part.ItemId) == GunModFit.No)
                return false;
            foreach (var existing in loadout)
            {
                if (Below(existing.Uid, node.Slot.SlotUid)) continue;
                var other = existing.Def;
                if (other.Code == part.Code) return false;
                if (Array.IndexOf(G009Data.VanillaExclusiveGroup, other.ItemId) >= 0 &&
                    Array.IndexOf(G009Data.VanillaExclusiveGroup, part.ItemId) >= 0) return false;
                if (Array.IndexOf(other.ConflictingCodes, part.Code) >= 0 ||
                    Array.IndexOf(part.ConflictingCodes, other.Code) >= 0) return false;
            }
            return true;
        }

        private List<Piece> Preview(Node slot, Piece candidate)
        {
            var list = new List<Piece>();
            foreach (var old in loadout)
                if (!Below(old.Uid, slot.Slot.SlotUid)) list.Add(old);
            if (candidate != null) list.Add(candidate);
            return list;
        }

        private int ConditionBonus()
        {
            var condition = gun.FindItemFeatureByCategory("CATEGORY_EQUIPMENT_CONDITION")?.realCondition;
            switch (condition?.identifier)
            {
                case "equipment_condition_new": return 30;
                case "equipment_condition_excellent": return 15;
                case "equipment_condition_fair": return -15;
                case "equipment_condition_poor": return -30;
                default: return 0;
            }
        }

        private string ConditionText()
        {
            switch (ConditionBonus())
            {
                case 30: return Label("New", "Новое", "Neuf", "Nuevo", "新品", "全新");
                case 15: return Label("Excellent", "Отличное", "Excellent", "Excelente", "極上", "极佳");
                case -15: return Label("Fair", "Среднее", "Moyen", "Regular", "普通", "一般");
                case -30: return Label("Poor", "Плохое", "Mauvais", "Malo", "不良", "较差");
                default: return Label("Good", "Хорошее", "Bon", "Bueno", "良好", "良好");
            }
        }

        // Match GunHelper's integer division after summing all percentage modifiers.
        private int[] Scores(List<Piece> pieces)
        {
            var stats = new int[6];
            int condition = ConditionBonus();
            for (int i = 0; i < 6; ++i)
            {
                int percent = 100 + condition, flat = 0;
                if (pieces != null)
                    foreach (var part in pieces)
                    {
                        // A physical item can have different modifiers from its catalog alias.
                        var item = part.Item;
                        percent += item != null && item.IsTag(StatTags[i])
                            ? item.GetTagReadonly(StatTags[i]).GetInt() : part.Def.PctStats[i];
                        flat += item != null && item.IsTag(FlatTags[i])
                            ? item.GetTagReadonly(FlatTags[i]).GetInt() : part.Def.FlatStats[i];
                    }
                int value = gun.IsTag(StatTags[i]) ? gun.GetTagReadonly(StatTags[i]).GetInt() : host.BareStats[i];
                stats[i] = value * percent / 100 + flat;
            }
            return stats;
        }

        private static int Sum(int[] values)
        {
            int result = 0;
            foreach (int value in values) result += value;
            return result;
        }

        private static string Signed(int n) { return n > 0 ? "+" + n : n.ToString(); }

        private string Summary(int[] preview)
        {
            var parts = new List<string>();
            for (int i = 0; i < 6; ++i)
            {
                int d = preview[i] - currentStats[i];
                if (d != 0) parts.Add(Text.StatName(CurrentTags[i]) + " " + Signed(d));
            }
            return parts.Count == 0 ? Label("No change", "Без изменений", "Aucun changement", "Sin cambios", "変化なし", "属性无变化")
                : string.Join(" · ", parts.ToArray());
        }

        private void DrawInfo(int[] trial)
        {
            Clear(info);
            int x = infoOpen ? 246 : 0;
            var toggle = Panel(info, "InfoTab", x, 144, 68, 44, Rust);
            Caption(toggle, infoOpen ? "INFO <" : "INFO >", 4, 4, 60, 36, 16, Gold).richText = false;
            Click(toggle.GetComponent<Image>(), () => { infoOpen = !infoOpen; DrawInfo(null); });
            if (!infoOpen) return;
            var frame = Panel(info, "Stats", 0, 0, 248, 371, Rust);
            int[] values = trial ?? currentStats;
            int[] baseline = trial == null ? baseStats : currentStats;
            for (int i = 0; i <= 6; ++i)
            {
                bool total = i == 6;
                int y = 10 + 48 * i + (total ? 9 : 0);
                int v = total ? Sum(values) : values[i];
                int delta = v - (total ? Sum(baseline) : baseline[i]);
                Color color = total ? Gold : Paper;
                if (total) Paint(frame, "Divider", 10, y - 8, 228, 2, Rust);
                Caption(frame, total ? G009Texts.UI("modding_total_6d_label") : Text.StatName(CurrentTags[i]),
                    12, y, 126, 24, 18, color, TextAlignmentOptions.Left);
                Caption(frame, v.ToString(), 138, y, 46, 24, 19, color, TextAlignmentOptions.Right);
                if (delta != 0) Caption(frame, Signed(delta), 186, y, 50, 24, 17, delta > 0 ? Green : Red, TextAlignmentOptions.Right);
                Paint(frame, "Track", 12, y + 28, 224, 10, Liner);
                Paint(frame, "Value", 12, y + 28, Mathf.Round(224f * Mathf.Clamp01(v / (total ? 600f : 100f))),
                    10, total ? Amber : Blue);
            }
        }

        private void Header()
        {
            Clear(filters);
            var heading = Caption(filters, Label("Weapon Build", "Сборка оружия", "Configuration de l’arme", "Configuración de arma", "武器構築", "武器构建"),
                360, 4, 1200, 39, 33, Gold);
            if (displayFont != null) heading.font = displayFont;
            string title = LincolnGoods.DisplayName(host.ItemId);

            Caption(filters, title + " · " + GunHelper.GetCaliberName(host.Caliber) + " · " + LincolnGoods.Restriction(host.ContrabandTier) + " · " + ConditionText(),
                208, 44, 1504, 32, 23, Paper);
            var checks = Panel(filters, "Filters", 340, 80, 1240, 48, Rust);
            Check(checks, 10, 250, "vital", Label("Basic parts", "Основные детали", "Pièces de base", "Piezas básicas", "基本部品", "基础部件"));
            Check(checks, 268, 260, "functional", Label("Functional modules", "Функциональные модули", "Modules fonctionnels", "Módulos funcionales", "機能モジュール", "功能模块"));
            Check(checks, 536, 252, "gear", Label("Tactical gear", "Тактические модули", "Équipement tactique", "Equipo táctico", "戦術装備", "战术配件"));
            Check(checks, 796, 432, null, G009Texts.UI("modding_only_available"));
            if (lockMessage != null)
            {
                var banner = Panel(filters, "Locked", 496, 299, 928, 44, Red);
                Caption(banner, lockMessage, 10, 4, 908, 36, 19, Paper);
            }
            var face = Paint(filters, "Action", 1716, 1000, 160, 48, Color.white,
                Native("gen_button_2x_n") ?? MachineryStyle.ButtonNormal, true);
            face.pixelsPerUnitMultiplier = 1f;
            var back = Caption(face.transform, G009Texts.UI("modding_back"), 10, 8, 140, 32, 21, Paper);
            Stretch(back.rectTransform);
            LincolnVisitUI.StyleReturnButton(Click(face, Back), back);
        }

        private void Check(RectTransform parent, int x, int width, string group, string label)
        {
            bool on = group == null ? onlyAvailable : !dimmed.Contains(group);
            var line = Paint(parent, "Filter", x, 6, width, 36, Navy);
            var frame = Native("checkbox");
            var mark = Native("checkbox_mark");
            Paint(line.transform, "Box", 1, 2, 32, 32, Color.white, frame ?? MachineryStyle.RadioOff);
            if (on) Paint(line.transform, "Check", 1, 2, 32, 32, Color.white, mark ?? MachineryStyle.RadioOn);
            if (group != null) Paint(line.transform, "Category", 41, 13, 10, 10, GroupColor(group));
            int left = group == null ? 42 : 58;
            Caption(line.transform, label, left, 2, width - left - 3, 32, 19, Paper, TextAlignmentOptions.Left);
            Click(line, () =>
            {
                if (group == null) onlyAvailable = !onlyAvailable;
                else if (!dimmed.Remove(group)) dimmed.Add(group);
                string previous = openSlot;
                Rebuild();
                Node selected = nodes.Find(a => a.Slot.SlotUid == previous);
                if (selected != null && !dimmed.Contains(selected.Group)) ShowCandidates(selected);
            });
        }

        // Resolved overlay positions already include the reviewed mount path and its calibration.
        private sealed class Layer
        {
            internal string Uid, Code, View;
            internal int X, Y, Level, Sequence;
            internal G009Data.OverlayDef Row;
            internal Sprite Picture;
            internal int Width { get { return Picture.texture.width; } }
            internal int Height { get { return Picture.texture.height; } }
        }

        private Texture2D composite;
        private readonly Dictionary<string, Vector2> pins = new Dictionary<string, Vector2>(StringComparer.Ordinal);

        private static bool IsSet(List<Piece> pieces, string uid, string code)
        {
            return !string.IsNullOrEmpty(uid) && Find(pieces, uid)?.Def.Code == code;
        }

        private Layer ResolveLayer(Piece part, IDictionary<string, string> codes, int sequence)
        {
            G009Data.OverlayDef row;
            bool defined = Mounting.TryOverlay(host, codes, part.Uid, part.Def.Code, out row);
            if (defined && row.Pin.Length >= 2)
                pins[part.Uid] = new Vector2((float)row.Pin[0], (float)row.Pin[1]);
            if (defined && (!string.IsNullOrEmpty(row.Hidden) || row.IsInternal)) return null;
            var p = new Layer { Uid = part.Uid, Code = part.Def.Code, Sequence = sequence, Row = row };
            if (independent)
            {
                var placement = GunModPlacements.Find(host.ItemId, part.Def.ItemId);
                if (placement != null)
                {
                    if (placement.blocked || !placement.HasSprite) return null;
                    p.Picture = sprites.PixelSprite(GunModPlacements.ResolveSprite(placement), false);
                    p.X = placement.x;
                    p.Y = -placement.y;
                    p.Level = placement.layer;
                    p.View = placement.sprite;
                    if (p.Picture != null) return p;
                }
            }
            if (!defined || string.IsNullOrEmpty(row.ResolvedSpriteKey)) return null;
            Mounting.Placement(row, codes, out p.X, out p.Y, out p.Level);
            p.View = row.ResolvedView;
            var key = row.ResolvedSpriteKey;
            var graphic = ModSprite(key);
            G009Data.ViewSpriteDef view;
            if (graphic == null && G009Data.TryGetViewSprite(key, out view) && !string.IsNullOrEmpty(view.VanillaAtlas))
                graphic = RenderHandler.TryLoadFromAtlas(view.VanillaAtlas, key);
            if (graphic == null) return null;
            p.Picture = sprites.PixelSprite(graphic, false);
            return p;
        }

        private static bool Contains(int[] rect, int x, int y)
        {
            return rect != null && rect.Length == 4 && x >= rect[0] && x < rect[2] && y >= rect[1] && y < rect[3];
        }

        private static bool InRegion(int[][] areas, int x, int y)
        {
            foreach (var rect in areas) if (Contains(rect, x, y)) return true;
            return false;
        }

        private static bool DirectChild(string child, string parent)
        {
            if (string.IsNullOrEmpty(child)) return false;
            int split = child.LastIndexOf('>');
            return split < 0 ? parent == null : child.Substring(0, split) == parent;
        }

        private static int SortLayer(Layer a, Layer b)
        {
            int order = a.Level.CompareTo(b.Level);
            if (order != 0) return order;
            if (a.Row.Review.HasValue && a.Row.Review.Value.BelowUid == b.Uid && b.Uid != null &&
                Array.IndexOf(a.Row.Review.Value.BelowCodes, b.Code) >= 0) return -1;
            if (b.Row.Review.HasValue && b.Row.Review.Value.BelowUid == a.Uid && a.Uid != null &&
                Array.IndexOf(b.Row.Review.Value.BelowCodes, a.Code) >= 0) return 1;
            return a.Sequence.CompareTo(b.Sequence);
        }

        // The overlap rules operate in original top-left pixel coordinates, before display scaling.
        private static int ContactOrder(G009Data.ContactDef[] contacts, List<Layer> layers, int index,
            int x, int y, int initial)
        {
            Layer p = layers[index];
            int rank = initial;
            foreach (var contact in contacts)
            {
                if (contact.Layer != p.Level) continue;
                for (int j = 0; j < layers.Count; ++j)
                {
                    var peer = layers[j];
                    if (contact.Body != null)
                    {
                        if (peer.Uid != null || peer.Code != contact.Body || j >= index ||
                            y >= contact.Alpha.Length || x >= contact.Alpha[y].Length || contact.Alpha[y][x] != '1') continue;
                        foreach (var point in contact.Points)
                            if (point[0] == x + p.X && point[1] == y + p.Y)
                                rank = Math.Min(rank, peer.Level * 4096 + j * 8 - 2);
                    }
                    else if (peer.Uid != null && contact.Peer == peer.Uid + "|" + peer.Code &&
                        contact.View == peer.View && contact.Level == peer.Level && contact.XY.Length == 2 &&
                        p.X - peer.X == contact.XY[0] && p.Y - peer.Y == contact.XY[1] &&
                        InRegion(contact.Rects, x, y))
                    {
                        int after = peer.Level * 4096 + j * 8 + 2;
                        rank = rank == initial ? after : Math.Max(rank, after);
                    }
                }
            }
            return rank;
        }

        private static void Raster(List<Layer> layers, List<Piece> pieces, int index, int minX, int minY,
            int width, int height, Color32[] pixels, int[] order, bool q06)
        {
            Layer p = layers[index];
            var rules = G009Data.CompositionRules;
            bool threshold = Array.IndexOf(G009Data.ThresholdAlphaSpriteKeys, p.View ?? p.Code) >= 0;
            int[][] lip = null;
            if (p.Uid == null) rules.BakedRows.TryGetValue(p.Code, out lip);
            else if (p.View != null && !(q06 && rules.Q06LipRows.TryGetValue(p.View, out lip)))
                rules.LipRows.TryGetValue(p.View, out lip);
            int[] window = null;
            int dx = 0, dy = 0;
            if (lip != null)
                for (int j = index + 1; j < layers.Count; ++j)
                {
                    Layer face = layers[j];
                    if (face.View == null || !DirectChild(face.Uid, p.Uid)) continue;
                    if ((q06 && rules.Q06CoverWindows.TryGetValue(face.View, out window)) ||
                        rules.CoverWindows.TryGetValue(face.View, out window))
                    {
                        dx = face.X - p.X; dy = face.Y - p.Y;
                        break;
                    }
                }
            var review = p.Row.Review;
            var regions = review?.Regions;
            var contacts = review?.Contacts;
            if (review.HasValue && review.Value.Against.Length == 2 &&
                !IsSet(pieces, review.Value.Against[0], review.Value.Against[1])) regions = null;
            var steps = p.Row.ResolvedRowSteps;
            Color32[] src = p.Picture.texture.GetPixels32();
            int sw = p.Width, sh = p.Height;
            for (int y = 0; y < sh; ++y)
            {
                int shift = 0;
                if (steps != null) foreach (int step in steps) if (y >= step) ++shift;
                int dstRow = (height - 1 - (p.Y + y - minY)) * width + p.X - minX;
                for (int x = 0; x + shift < sw; ++x)
                {
                    var color = src[(sh - 1 - y) * sw + x];
                    if (threshold)
                    {
                        if (color.a < 128) continue;
                        color.a = 255;
                    }
                    else if (color.a <= 1) continue;
                    if (window != null && Contains(window, x - dx, y - dy) && InRegion(lip, x, y)) continue;
                    int level = p.Level;
                    if (regions != null && regions.Length > 0 && p.Row.LayerAdjustment == 0)
                    {
                        bool include = false;
                        foreach (var region in regions)
                            if (InRegion(region.Rects, x, y)) { level = region.Level ?? level; include = true; }
                        if (!include) continue;
                    }
                    int z = level * 4096 + index * 8;
                    if (contacts != null && contacts.Length > 0 && p.Row.LayerAdjustment == 0)
                        z = ContactOrder(contacts, layers, index, x, y, z);
                    int dst = dstRow + x + shift;
                    if (z < order[dst]) continue;
                    pixels[dst] = color;
                    order[dst] = z;
                }
            }
        }

        private void DrawBody(List<Piece> pieces)
        {
            Clear(stage);
            pins.Clear();
            G009Data.CompositionDef comp;
            if (!G009Data.TryGetComposition(host.Code, out comp)) return;
            string key = IsSet(pieces, comp.ConditionSlotUid, comp.ConditionPartCode) ? comp.ConditionSpriteKey : comp.BareSpriteKey;
            var body = ModSprite(key) ?? ItemSprite(gun);
            if (body == null) return;
            var layers = new List<Layer> { new Layer { Picture = sprites.PixelSprite(body, false), Code = host.Code } };
            int minX = 0, minY = 0, maxX = layers[0].Width, maxY = layers[0].Height;
            var codes = Codes(pieces);
            foreach (var piece in pieces)
            {
                var layer = ResolveLayer(piece, codes, layers.Count);
                if (layer == null) continue;
                layers.Add(layer);
                minX = Math.Min(layer.X, minX); minY = Math.Min(layer.Y, minY);
                maxX = Math.Max(layer.X + layer.Width, maxX); maxY = Math.Max(layer.Y + layer.Height, maxY);
            }
            layers.Sort(SortLayer);
            int w = maxX - minX, h = maxY - minY;
            var colors = new Color32[w * h];
            var order = new int[colors.Length];
            for (int i = 0; i < order.Length; ++i) order[i] = int.MinValue;
            for (int i = 0; i < layers.Count; ++i)
                Raster(layers, pieces, i, minX, minY, w, h, colors, order, comp.UseQ06Rules);
            if (composite == null || composite.width != w || composite.height != h)
            {
                if (composite != null) Destroy(composite);
                composite = new Texture2D(w, h, TextureFormat.RGBA32, false)
                    { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            }
            composite.SetPixels32(colors);
            composite.Apply(false, false);
            var image = Rect(stage, "Body", bodyOrigin.x + minX * scale, bodyOrigin.y + minY * scale,
                w * scale, h * scale).gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            image.texture = composite;
            foreach (var n in nodes)
            {
                Vector2 pin;
                if (!pins.TryGetValue(n.Slot.SlotUid, out pin))
                {
                    var xy = n.Slot.SocketXY;
                    var uv = n.Slot.Uv;
                    var parent = layers.Find(t => t.Uid != null && t.Uid == n.Slot.ParentUid);
                    G009Data.ViewSpriteDef v;
                    var rel = n.Slot.ParentChildUv;
                    if (parent != null && rel.Length == 2 && G009Data.TryGetViewSprite(parent.View, out v))
                        pin = new Vector2(parent.X + Mathf.LerpUnclamped(v.BBoxLeft, v.BBoxRight, (float)rel[0]),
                            parent.Y + Mathf.LerpUnclamped(v.BBoxTop, v.BBoxBottom, (float)rel[1]));
                    else if (xy.Length >= 2) pin = new Vector2((float)xy[0], (float)xy[1]);
                    else if (uv.Length >= 2) pin = new Vector2((float)uv[0] * comp.CanvasWidth, (float)uv[1] * comp.CanvasHeight);
                    else pin = new Vector2(comp.CanvasWidth / 2f, comp.CanvasHeight / 2f);
                }
                n.Pin = new Vector2(Mathf.Round(bodyOrigin.x + scale * pin.x), Mathf.Round(bodyOrigin.y + scale * pin.y));
            }
        }

        private void Lead(Node n, bool active)
        {
            if (n.Tray.IsInternal) return;
            Color color = active ? Gold : Line;
            int x = n.X + BoxW / 2;
            int y = active ? n.Y + (n.Tray.Shelf == "top" ? BoxH : 0)
                : n.Tray.Top + (n.Tray.Shelf == "top" ? n.TrayHeight : 0);
            int px = (int)n.Pin.x, py = (int)n.Pin.y;
            int mid = (y + py) / 2;
            Paint(wires, "Start", x - 1, Math.Min(y, mid), 2, Math.Abs(y - mid) + 1, color);
            Paint(wires, "Run", Math.Min(x, px) - 1, mid - 1, Math.Abs(px - x) + 2, 2, color);
            Paint(wires, "End", px - 1, Math.Min(mid, py), 2, Math.Abs(mid - py) + 1, color);
        }

        private void Leaders()
        {
            Clear(wires);
            Clear(markers);
            var groups = new HashSet<string>();
            var done = new HashSet<Vector2>();
            var focus = nodes.Find(n => n.Slot.SlotUid == (hoverSlot ?? openSlot));
            foreach (var node in nodes)
            {
                if (node.Tray.IsInternal) continue;
                if (groups.Add(node.Tray.Id)) Lead(node, false);
                if (node == focus || !done.Add(node.Pin)) continue;
                Paint(markers, "Socket", node.Pin.x - 5, node.Pin.y - 5, 10, 10, GroupColor(node.Group));
            }
            if (focus != null && !focus.Tray.IsInternal)
            {
                Lead(focus, true);
                Paint(markers, "Focus", focus.Pin.x - 7, focus.Pin.y - 7, 14, 14, Gold);
            }
        }

        private void Trays()
        {
            Clear(trayArea);
            foreach (var tray in G009Data.ModdingUiFixedTrays)
            {
                var group = nodes.FindAll(n => n.Tray.Id == tray.Id);
                if (group.Count == 0) continue;
                // Sort on first display. Reserve existing cells before assigning newly exposed children.
                var occupied = new HashSet<int>();
                foreach (var n in group)
                    if (cellPositions.TryGetValue(n.Slot.SlotUid, out int position)) occupied.Add(position);
                int count = 0;
                foreach (var n in group)
                {
                    int index;
                    if (!cellPositions.TryGetValue(n.Slot.SlotUid, out index))
                    {
                        index = 0;
                        while (!occupied.Add(index)) ++index;
                        cellPositions.Add(n.Slot.SlotUid, index);
                    }
                    count = Math.Max(index + 1, count);
                    n.X = tray.Left + 12 + index % tray.MaxCols * StepX;
                    n.Y = tray.Top + 35 + index / tray.MaxCols * StepY;
                }
                int w = Math.Min(count, tray.MaxCols) * StepX + 16;
                int h = 39 + ((count + tray.MaxCols - 1) / tray.MaxCols) * StepY;
                var panel = Paint(trayArea, "Tray", tray.Left, tray.Top, w, h, Color.white, MachineryStyle.BevelFrame, true);
                Paint(panel.transform, "Fill", 4, 4, w - 8, h - 8, Navy);
                Caption(panel.transform, TrayTitle(tray.Id), 8, 5, w - 16, 25, 18, Paper);
                foreach (var n in group)
                {
                    n.TrayHeight = h;
                    DrawSlot(panel.transform, n);
                }
            }
            Leaders();
        }

        private void DrawSlot(Transform parent, Node node)
        {
            string uid = node.Slot.SlotUid;
            bool faint = dimmed.Contains(node.Group);
            var border = Panel(parent, "Slot", node.X - node.Tray.Left, node.Y - node.Tray.Top, BoxW, BoxH,
                uid == openSlot ? Gold : node.Installed == null ? Line : Rust);
            node.Border = border.GetComponent<Image>();
            if (faint) border.gameObject.AddComponent<CanvasGroup>().alpha = .32f;
            Caption(border, (node.Depth > 1 ? "> " : "") + SlotTitle(node.Slot), 5, 3, 72, 20, 15,
                Paper, TextAlignmentOptions.Left);
            Paint(border, "Category", 81, 8, 10, 10, GroupColor(node.Group));
            Tile(border, 4, 23, 88, 52);
            if (node.Installed != null)
            {
                Icon(border, node.Installed.Def, 5, 24, 86, 50, false);
                Caption(border, PartName(node.Installed.Def, node.Installed.Item), 4, 76, 88, 23, 14, Paper,
                    TextAlignmentOptions.Center, true);
            }
            else Caption(border, G009Texts.UI("modding_slot_empty"), 6, 23, 84, 52, 17, Muted);
            if (faint) return;
            Click(node.Border, () =>
            {
                if (uid == openSlot) ClosePopup();
                else ShowCandidates(node);
            });
            WeaponHover.Bind(border, () => { hoverSlot = uid; Leaders(); },
                () => { if (hoverSlot == uid) { hoverSlot = null; Leaders(); } });
        }

        private void RefreshSelection()
        {
            foreach (Node n in nodes)
                if (n.Border != null)
                    n.Border.color = n.Slot.SlotUid == openSlot ? Gold : n.Installed == null ? Line : Rust;
            Leaders();
        }

        private void ClosePopup()
        {
            if (popup != null)
            {
                popup.gameObject.SetActive(false);
                Destroy(popup.gameObject);
            }
            popup = null;
            hoverSlot = null;
            openSlot = null;
            if (screen != null && live == this)
            {
                DrawBody(loadout);
                DrawInfo(null);
                RefreshSelection();
            }
        }

        private void Rebuild()
        {
            if (popup != null)
            {
                popup.gameObject.SetActive(false);
                Destroy(popup.gameObject);
            }
            popup = null;
            hoverSlot = openSlot = null;
            ReadSlots();
            var unused = new List<string>();
            foreach (string uid in cellPositions.Keys)
                if (!nodes.Exists(n => n.Slot.SlotUid == uid)) unused.Add(uid);
            foreach (string key in unused) cellPositions.Remove(key);
            Inventory();
            lockMessage = LockReason();
            baseStats = Scores(null);
            currentStats = Scores(loadout);
            for (int i = 0; i < 6; ++i)
                if (gun.IsTag(CurrentTags[i])) currentStats[i] = gun.GetTagReadonly(CurrentTags[i]).GetInt();
            Header();
            DrawBody(loadout);
            Trays();
            DrawInfo(null);
        }

        private sealed class Choice
        {
            internal Piece Part;
            internal bool Missing, Installed, Conflict;
        }

        private List<Choice> Choices(Node node)
        {
            var choices = new List<Choice>();
            if (node.Installed != null) choices.Add(new Choice());
            foreach (string code in node.Slot.AllowedCodes)
            {
                Part def;
                if (!TryPart(code, out def)) continue;
                bool installed = node.Installed != null && node.Installed.Def.Code == def.Code;
                if (installed)
                {
                    choices.Add(new Choice { Part = node.Installed, Installed = true });
                    continue;
                }
                if (independent && (!def.IsVanillaMod || GunModPlacements.GetFit(host.ItemId, def.ItemId) == GunModFit.No))
                    continue;
                bool compatible = Compatible(node, def);
                int before = choices.Count;
                foreach (var item in available)
                    if (item.identifier == def.ItemId || (!independent && item.identifier == ReedSuppressor.Id &&
                        def.ItemId == VanillaMods.MakeshiftSuppressor))
                        choices.Add(new Choice { Part = new Piece { Uid = node.Slot.SlotUid, Def = def, Item = item },
                            Conflict = !compatible });
                if (before == choices.Count && !onlyAvailable && Unlocked(def))
                    choices.Add(new Choice { Part = new Piece { Uid = node.Slot.SlotUid, Def = def },
                        Missing = true, Conflict = !compatible });
            }
            return choices;
        }

        private void ShowCandidates(Node node)
        {
            if (popup != null) ClosePopup();
            Inventory();
            openSlot = node.Slot.SlotUid;
            hoverSlot = null;
            RefreshSelection();
            var choices = Choices(node);
            const int width = 464, step = 94;
            int height = Math.Min(538, 58 + Math.Max(1, choices.Count) * step);
            int x = node.X + BoxW + width + 20 < 1920 ? node.X + BoxW + 8 : node.X - width - 8;
            int y = Mathf.Clamp(node.Y, 136, 1056 - height);
            popup = Panel(screen, "Candidates", x, y, width, height, Rust);
            Caption(popup, SlotTitle(node.Slot) + "  (" + choices.Count + ")", 15, 7, width - 75, 34, 21, Gold,
                TextAlignmentOptions.Left);
            var close = Paint(popup, "Close", width - 43, 7, 34, 34, Rust);
            Caption(close.transform, "×", 0, 0, 34, 34, 25, Paper);
            Click(close, ClosePopup);
            var viewport = Rect(popup, "Viewport", 8, 46, width - 16, height - 54);
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = Rect(viewport, "Rows", 0, 0, width - 16, step * Math.Max(choices.Count, 1));
            var scroll = popup.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.inertia = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 58;
            if (choices.Count == 0)
                Caption(content, Label("No parts match this filter.", "Нет подходящих деталей.", "Aucune pièce ne correspond au filtre.",
                    "No hay piezas con este filtro.", "該当する部品がありません。", "当前筛选条件下无候选配件。"),
                    9, 8, width - 34, 70, 20, Muted, TextAlignmentOptions.Center, true);
            for (int i = 0; i < choices.Count; i++) CandidateRow(content, node, choices[i], i * step);
        }

        private void CandidateRow(RectTransform content, Node node, Choice choice, int top)
        {
            Piece p = choice.Part;
            bool blocked = lockMessage != null || choice.Missing || choice.Installed || choice.Conflict;
            var row = Paint(content, "Candidate", 0, top, 446, 90, choice.Installed ? Hex(0x304654) : Hex(0x28303e));
            row.raycastTarget = true;
            Tile(row.transform, 5, 5, 84, 80);
            if (p == null) Caption(row.transform, "×", 5, 5, 84, 80, 34, Red);
            else Icon(row.transform, p.Def, 7, 7, 80, 76, choice.Missing);
            string title = p == null ? G009Texts.UI("modding_remove_part") : PartName(p.Def, p.Item);
            var trial = choice.Installed ? loadout : Preview(node, p);
            var scores = choice.Installed ? currentStats : Scores(trial);
            string note = choice.Conflict ? Conflict() : choice.Installed ?
                Label("Installed", "Установлено", "Installé", "Instalado", "装着済み", "当前已安装") :
                choice.Missing ? G009Texts.UI("modding_unowned_badge") : Summary(scores);
            Caption(row.transform, title, 98, 4, 338, 34, 19, blocked ? Muted : Paper, TextAlignmentOptions.Left, true);
            Caption(row.transform, note, 98, 39, 338, 47, 15, choice.Conflict ? Red : choice.Missing ? Muted : Green,
                TextAlignmentOptions.Left, true);
            if (!blocked) Click(row, () => Change(node, p));
            var owner = popup;
            WeaponHover.Bind(row.rectTransform, () =>
            {
                if (owner != popup || live != this) return;
                row.color = Hex(0x3c4b5f);
                if (choice.Conflict) return;
                DrawInfo(scores);
                DrawBody(trial);
                Leaders();
            }, () =>
            {
                if (owner != popup || live != this) return;
                row.color = choice.Installed ? Hex(0x304654) : Hex(0x28303e);
                DrawInfo(null);
                DrawBody(loadout);
                Leaders();
            });
        }

        // The independent game hosts are outside Fittings' catalog. Keep their native slot roles.
        private GameSlotInventory TargetSlot(Node node, Piece part)
        {
            if (node.Installed != null) return node.Installed.Item.parentInventory as GameSlotInventory;
            var row = gun.contentWindow?.childElement as MachineryPanelRow;
            string role = node.Slot.SlotName;
            if (role == "under") role = "underbarrel";
            if (node.Slot.IsInternal) role = "special1";
            var element = row?.GetPanel("mech_gun_tag_" + role)?.content;
            var preferred = element as GameSlotInventory;
            if (preferred == null && element is GraphNodeStorage storage)
                preferred = GraphUtils.FindChildType<GameSlotInventory>(storage);
            if (preferred != null && preferred.childItem == null && !preferred.IsInsertLocked() &&
                preferred.MayHaveValidInventorySlot(part.Item)) return preferred;
            foreach (var slot in physicalSlots)
                if (slot.childItem == null && !slot.IsInsertLocked() && slot.MayHaveValidInventorySlot(part.Item)) return slot;
            return null;
        }

        private sealed class Move
        {
            internal readonly GameItem Item;
            internal readonly GameInventory From;
            internal readonly GridShape Before;
            internal readonly string OldUid;
            internal GridShape After;
            internal Move(GameItem item)
            {
                Item = item;
                From = item.parentInventory;
                Before = item.modifiedShape.Clone();
                OldUid = Mounting.GetSlotUid(item);
            }
        }

        private static bool ReserveReturns(GameGridInventory main, List<Move> returns, Move incoming)
        {
            if (returns.Count == 0) return true;
            if (main == null || main.IsInsertLocked()) return false;
            var ignored = new List<GameItem>();
            if (incoming != null && incoming.From == main) ignored.Add(incoming.Item);
            var placed = new List<GridShape>();
            var largest = new List<Move>(returns);
            largest.Sort((a, b) =>
            {
                int area = (b.Before.width * b.Before.height).CompareTo(a.Before.width * a.Before.height);
                return area != 0 ? area : string.CompareOrdinal(a.Item.identifier, b.Item.identifier);
            });
            foreach (var move in largest)
            {
                if (!main.MayHaveValidInventorySlot(move.Item)) return false;
                move.After = Locate(main, move.Item, move.Before, null, ignored, placed);
                if (move.After == null) return false;
                placed.Add(move.After);
            }
            return true;
        }

        private static bool DetachItem(GameItem item)
        {
            return item.parentInventory == null || item.parentInventory.Expel(item);
        }

        private static bool Put(GameItem item, GameInventory target, GridShape position)
        {
            item.modifiedShape = new GridShapeBuilder(item.modifiedShape).SetTransform(position).Build();
            return target.UncheckedAccept(item) && item.parentInventory == target;
        }

        private static bool PlaceHost(Move hostMove, GameGridInventory main)
        {
            GameItem item = hostMove.Item;
            var home = hostMove.From;
            if (home == null || item.parentInventory != home) return false;
            if (home is GameSlotInventory single)
            {
                item.modifiedShape = new GridShapeBuilder(item.modifiedShape)
                    .SetTransform(0, 0, false, single.defaultOrientation).Build();
                item.ValidateShapeState();
                return true;
            }
            var ignored = new List<GameItem> { item };
            GridShape at = Locate(home, item, item.modifiedShape, hostMove.Before, ignored, null);
            if (at != null)
            {
                item.modifiedShape = at;
                item.ValidateShapeState();
                return home.CheckShapePlacement(item, item.modifiedShape, ignored);
            }
            if (home == main || !GeneralHelper.IsItemEffectivelyOwned(item) || !item.MayRemove() ||
                main == null || !main.MayHaveValidInventorySlot(item)) return false;
            at = Locate(main, item, item.modifiedShape, null, ignored, null);
            return at != null && DetachItem(item) && Put(item, main, at);
        }

        private void RollBack(Move hostMove, Move incoming, List<Move> returns)
        {
            if (incoming != null && incoming.Item.parentInventory != incoming.From && !DetachItem(incoming.Item))
                throw new InvalidOperationException("Candidate detach");
            foreach (var move in returns)
                if (move.Item.parentInventory != move.From && !DetachItem(move.Item))
                    throw new InvalidOperationException("Return detach");
            if (gun.parentInventory != hostMove.From && !DetachItem(gun))
                throw new InvalidOperationException("Host detach");
            for (int i = returns.Count - 1; i >= 0; --i)
            {
                Move move = returns[i];
                Mounting.SetSlotUid(move.Item, move.OldUid);
                if (move.Item.parentInventory != move.From && !Put(move.Item, move.From, move.Before))
                    throw new InvalidOperationException("Slot restore");
            }
            if (incoming != null)
            {
                Mounting.SetSlotUid(incoming.Item, incoming.OldUid);
                if (incoming.Item.parentInventory != incoming.From && !Put(incoming.Item, incoming.From, incoming.Before))
                    throw new InvalidOperationException("Candidate restore");
            }
            GunHelper.UpdateCurrentGunStats(gun);
            gun.ValidateShapeState();
            gun.modifiedShape = hostMove.Before;
            if (gun.parentInventory == null && !Put(gun, hostMove.From, hostMove.Before))
                throw new InvalidOperationException("Host restore");
            gun.ValidateShapeState();
        }

        private static string NoSpace()
        {
            return Label("Make room in the main inventory before removing parts.",
                "Освободите место в основном инвентаре перед снятием деталей.",
                "Libérez de la place dans l’inventaire principal avant le retrait.",
                "Haz sitio en el inventario principal antes de retirar las piezas.",
                "部品を外す前にメインの所持品に空きを作ってください。",
                "主库存空间不足，请先腾出空位后再卸下部件");
        }

        private void Change(Node node, Piece next)
        {
            if (editing || live != this || !CanOpen(gun)) return;
            editing = true;
            try
            {
                string message = Commit(node, next);
                Rebuild();
                Notify(message ?? "");
            }
            catch (Exception ex)
            {
                GunsmithMod.Warn("Edit failed: " + ex);
                Notify(Conflict());
            }
            finally { editing = false; }
        }

        private string Commit(Node node, Piece next)
        {
            string uid = node?.Slot.SlotUid;
            var before = new List<Piece>(loadout);
            ReadSlots();
            if (before.Count != loadout.Count || before.Exists(x => Find(loadout, x.Uid)?.Item != x.Item)) return Conflict();
            string reason = LockReason();
            if (reason != null) return reason;
            if (uid != null)
            {
                node = nodes.Find(n => n.Slot.SlotUid == uid);
                if (node == null) return Conflict();
            }
            if (next != null)
            {
                Inventory();
                if (node == null || next.Item == null || next.Uid != uid || !available.Contains(next.Item) ||
                    next.Item.unitCount != 1 || !Compatible(node, next.Def)) return Conflict();
            }

            var main = EmporiumEntry.Instance.invElement;
            if (!independent)
            {
                var home = gun.parentInventory;
                bool ok = next != null
                    ? Mounting.TryInstall(gun, uid, next.Item, main, out _, out reason)
                    : Mounting.TryUninstall(gun, uid, main, out _, out reason);
                if (!ok)
                {
                    if (reason == Fittings.Conflict) return Conflict();
                    return next == null ? NoSpace() : NoRoomForBuild();
                }
                if (gun.parentInventory == home) return null;
                return gun.parentInventory == main ? MovedNotice() :
                    Label("Moved to the back counter.", "Перемещено на задний прилавок.",
                        "Déplacé sur le comptoir arrière.", "Se ha movido al mostrador trasero.",
                        "奥のカウンターに移動しました。", "已移入后柜台空位");
            }
            return ChangeIndependent(node, next, main);
        }

        private string ChangeIndependent(Node node, Piece next, GameGridInventory main)
        {
            string uid = node?.Slot.SlotUid;
            var returns = new List<Move>();
            foreach (var old in loadout)
            {
                if (uid != null && uid != old.Uid) continue;
                if (old.Item.parentInventory == null || old.Item.parentInventory.IsRemoveLocked() ||
                    !GeneralHelper.IsItemOwned(old.Item) || ItemPinHelper.IsPinned(old.Item) ||
                    IsQuestItemLocked(old.Item)) return Conflict();
                returns.Add(new Move(old.Item));
            }
            Move incoming = null;
            GameSlotInventory destination = null;
            if (next != null)
            {
                incoming = new Move(next.Item);
                destination = TargetSlot(node, next);
                if (destination == null || destination.IsInsertLocked() || destination.GetParentItem() != gun)
                    return Conflict();
            }
            if (incoming == null && returns.Count == 0) return null;
            if (!ReserveReturns(main, returns, incoming)) return NoSpace();
            var hostMove = new Move(gun);
            bool committed = false;
            try
            {
                if (incoming != null && !DetachItem(incoming.Item)) return Conflict();
                foreach (var move in returns)
                {
                    if (!DetachItem(move.Item)) return Conflict();
                    Mounting.SetSlotUid(move.Item, null);
                    if (!Put(move.Item, main, move.After)) return NoSpace();
                }
                if (incoming != null)
                {
                    Mounting.SetSlotUid(incoming.Item, uid);
                    GridShape position = new GridShapeBuilder(incoming.Before)
                        .SetTransform(0, 0, false, destination.defaultOrientation).Build();
                    if (!Put(incoming.Item, destination, position)) return Conflict();
                }
                GunHelper.UpdateCurrentGunStats(gun);
                gun.ValidateShapeState();
                if (!PlaceHost(hostMove, main)) return NoRoomForBuild();
                committed = true;
            }
            finally
            {
                if (!committed) RollBack(hostMove, incoming, returns);
                if (OverlayHandler.current != null) OverlayHandler.current.UpdateInventoryStateUI();
            }
            return gun.parentInventory != hostMove.From ? MovedNotice() : null;
        }

        private static string NoRoomForBuild()
        {
            return Label("No space for the enlarged item. Changes cancelled.",
                "Недостаточно места. Изменения отменены.", "Espace insuffisant. Modifications annulées.",
                "No hay espacio. Cambios cancelados.", "空きが足りないため変更を取り消しました。",
                "改装后空间不足，已取消本次操作");
        }

        private static string MovedNotice()
        {
            return Label("The larger item was moved to the main inventory.",
                    "Предмет увеличился и перемещён в основной инвентарь.", "L’objet agrandi a été déplacé dans l’inventaire principal.",
                    "El objeto ahora ocupa más espacio y se ha movido al inventario principal.",
                    "サイズが増えたためメインの所持品に移動しました。",
                    "改装后尺寸增大，已移入主库存空位");
        }
    }

    internal sealed class WeaponHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private Action enter, exit;
        internal static void Bind(RectTransform element, Action onEnter, Action onExit)
        {
            var listener = element.gameObject.AddComponent<WeaponHover>();
            listener.enter = onEnter;
            listener.exit = onExit;
        }

        public void OnPointerEnter(PointerEventData data) { if (isActiveAndEnabled) enter?.Invoke(); }
        public void OnPointerExit(PointerEventData data) { if (isActiveAndEnabled) exit?.Invoke(); }
    }
}
