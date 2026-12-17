using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static GunsmithExpansion.G009UISystems;
using Grade = ItemFeatureList.EquipmentCondition;
using Good = GunsmithExpansion.LincolnGoods.Good;
using ScoreBlocker = GunsmithExpansion.LincolnQuests.ScoreBlocker;
using State = GunsmithExpansion.LincolnQuests.State;

namespace GunsmithExpansion
{
    // Isolated instances of the game's network prefab. Each instance owns its listeners and texture cache.
    internal sealed class LincolnWildUI : MonoBehaviour
    {
        internal const string GoodsId = "WildNetworkFrame_LincolnGoods";
        internal const string TasksId = "WildNetworkFrame_LincolnQuests";
        private static LincolnWildUI current;
        private static int closedFrame = -1;
        private CustomUIWindow window;
        private WildNetworkFrame frame;
        private RectTransform detail, status;
        private TMP_FontAsset displayFont, bodyFont;
        private bool quests, ready, refreshing, orderFailed;
        private int tab, revision, detailRevision, group, cash, quota, stockBeforeOrder = -1;
        private int firstVisible = -1, lastVisible = -1;
        private string selection, message;
        private G009Data.BestInClassDef scoreGroup;
        private RectTransform candidateArt;
        private TextMeshProUGUI candidateName, currentScore, scoreResult;
        private LincolnQuests.CandidateScore lastScore;
        private float nextScoreCheck;
        private Grade grade = Grade.Good;
        private readonly List<TabView> tabs = new List<TabView>();
        private readonly List<CardRow> rows = new List<CardRow>();
        private readonly List<CommissionView> commissions = new List<CommissionView>();
        private readonly Dictionary<string, Sprite> pictures = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private readonly InventorySprites sprites = new InventorySprites();

        private const int CardWidth = 362, ColumnStep = 378, CardGap = 16, ViewHeight = 864;
        private static readonly Color Ink = Rgb(0x292234), Muted = Rgb(0x88948a), Gold = Rgb(0xfff09b);
        private static readonly Color TabText = Rgb(0xb0bdc5), TabActive = Rgb(0xe9f1f5), Heading = Rgb(0xd9d9d9);
        private static readonly Color DescriptionText = Rgb(0xa8aea5), ObjectiveText = Rgb(0xdce2d8);
        private static readonly Color Quote = Rgb(0x9eb0a8), Note = Rgb(0xb1efd0), Warning = Rgb(0xcc4849);
        private static readonly Color KeyText = Rgb(0xc4c4b0), ButtonText = Rgb(0xe6e4da), ButtonBorder = Rgb(0xafada4);
        private static readonly Color RowFill = new Color(.06f, .06f, .06f, .28f);
        private static readonly Color PreviewEdge = new Color(.54f, .75f, .73f, .24f);

        private static Color Rgb(int value, byte alpha = 255)
        {
            return new Color32((byte)(value >> 16), (byte)(value >> 8), (byte)value, alpha);
        }

        private sealed class TabView
        {
            internal Image Face;
            internal TextMeshProUGUI Text;
            internal bool Hovered;
        }

        private sealed class Cell
        {
            internal Good Product;
            internal State Task;
            internal Image Border;
            internal bool Hovered;
            internal string Key { get { return Task != null ? Task.id : Product.Key; } }
        }

        private sealed class Card
        {
            internal string Title;
            internal TextMeshProUGUI Header;
            internal readonly List<Cell> Cells = new List<Cell>(9);
            internal int Height { get { return 76 + ((Cells.Count + 2) / 3) * 116; } }
        }

        private sealed class CardRow
        {
            internal int Top, Height;
            internal RectTransform View;
            internal readonly List<Card> Cards = new List<Card>(3);
        }

        private sealed class CommissionView
        {
            internal string Key;
            internal TextMeshProUGUI Header;
            internal Image Border;
        }

        internal static bool IsOpen { get { return current != null && current.ready && current.window.IsVisible; } }
        internal static bool OpenShop() { return Active && LincolnPhone.Connected() && Open(false); }
        internal static bool OpenQuests()
        {
            return Active && Lincoln.Introduced() && (LincolnShop.Here() || LincolnPhone.Connected()) && Open(true);
        }

        private static bool Open(bool tasks)
        {
            var manager = CustomUIManager.Instance;
            if (manager == null || manager.networkUIPrefab == null || !PlayerStore.HasInstance) return false;
            if (IsOpen && current.quests == tasks)
            {
                current.window.BringToFront();
                current.Render(false);
                return true;
            }
            Close();
            string id = tasks ? TasksId : GoodsId;
            CustomUIWindow handle = null;
            try
            {
                LincolnGoods.EnsureCycle();
                handle = manager.CreateWindow(id, null, CustomUIManager.LAYER_REAR, manager.networkUIPrefab,
                    CustomUIManager.Style.Auto).SetCloseOnEscape(true).GetWindow();
                if (handle?.root == null) return false;
                var ui = handle.root.AddComponent<LincolnWildUI>();
                current = ui;
                ui.window = handle;
                ui.quests = tasks;
                handle.onClose += ui.Release;
                ui.frame = handle.root.GetComponent<WildNetworkFrame>();
                ui.Build();
                handle.Show();
                ui.ready = true;
                ui.Render(true);
                return true;
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("Lincoln window: " + e);
                if (handle != null && handle.IsAlive) handle.Close();
                return false;
            }
        }

        internal static void Close()
        {
            var ui = current;
            if (ui == null) return;
            if (ui.window != null && ui.window.IsAlive) ui.window.Close();
            else ui.Release();
        }

        private void Release()
        {
            if (current == this)
            {
                current = null;
                closedFrame = Time.frameCount;
            }
            ready = false;
            if (frame != null && frame.scroll != null) frame.scroll.onValueChanged.RemoveListener(Scrolled);
            if (gameObject.activeSelf) gameObject.SetActive(false);
            sprites.Clear();
            pictures.Clear();
        }

        private void OnDestroy()
        {
            if (current == this) current = null;
            sprites.Clear();
        }

        [HarmonyPatch(typeof(WildNetworkUI), nameof(WildNetworkUI.Close))]
        private static class NetworkClosePatch
        {
            private static void Postfix() { if (Active) Close(); }
        }

        [HarmonyPatch(typeof(StoreUIManager), nameof(StoreUIManager.ResolveEscape))]
        private static class EscapePatch
        {
            private static bool Prefix(ref bool __result)
            {
                if (!Active || (!IsOpen && closedFrame != Time.frameCount)) return true;
                if (IsOpen) Close();
                __result = true;
                return false;
            }
        }

        internal static void RefreshLanguage()
        {
            if (!IsOpen) return;
            current.message = null;
            current.PrepareFont();
            current.TabLabels();
            current.Render(false);
        }

        internal static void OrderResult(string text)
        {
            if (IsOpen && !current.quests)
            {
                var item = LincolnGoods.Find(current.selection);
                current.orderFailed = item != null && current.stockBeforeOrder >= 0 &&
                    LincolnGoods.Left(item) >= current.stockBeforeOrder;
                current.message = text;
                current.Render(false);
            }
        }

        private void PrepareFont()
        {
            var loader = FontLoader.Instance;
            var locale = ModHelper.GetCurrentLocale();
            bodyFont = loader != null ? loader.GetFontByRole(FontLoader.FontRole.Noto_Sans, locale) : null;
            if (bodyFont == null) bodyFont = frame.fontNotoMedium;
            displayFont = loader != null ? loader.GetFontByRole(FontLoader.FontRole.Lubrifont, locale) : null;
            if (displayFont == null) displayFont = frame.infoTitle.font;
            if (displayFont == null) displayFont = bodyFont;

            WildNetworkUI.SetRect(frame.infoTitle.rectTransform, 0, 156, 448, 44);
            WildNetworkUI.SetRect(frame.infoSubtitle.rectTransform, 0, 202, 448, 26);
            StyleText(frame.infoTitle, displayFont, 36, 18, Color.white, TextAlignmentOptions.Left, false);
            StyleText(frame.infoSubtitle, bodyFont, 19, 12, Muted, TextAlignmentOptions.Left, false);
        }

        private static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
        {
            var t = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            t.SetParent(parent, false);
            t.gameObject.layer = parent.gameObject.layer;
            WildNetworkUI.SetRect(t, x, y, w, h);
            return t;
        }

        private static void Empty(Transform root)
        {
            for (int i = root.childCount - 1; i >= 0; --i)
            {
                var child = root.GetChild(i).gameObject;
                child.SetActive(false);
                Destroy(child);
            }
        }

        private static Image Picture(Transform parent, string name, float x, float y, float w, float h, Sprite sprite, Color color)
        {
            var image = Rect(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
            if (sprite != null) WildNetworkUI.ApplySprite(image, sprite, color);
            else image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private Image Outline(Transform parent, int x, int y, int w, int h, Color color, bool thin = false)
        {
            var edge = Picture(parent, "Border", x, y, w, h, frame.frame2Square, color);
            edge.type = Image.Type.Sliced;
            edge.fillCenter = false;
            edge.pixelsPerUnitMultiplier = thin ? 2f : 1f;
            return edge;
        }

        private static void StyleText(TextMeshProUGUI label, TMP_FontAsset asset, float size, float minimum,
            Color color, TextAlignmentOptions alignment, bool wrap, FontStyles style = FontStyles.Normal)
        {
            label.raycastTarget = false;
            if (asset != null) label.font = asset;
            label.alignment = alignment;
            label.fontStyle = style;
            label.fontSize = size;
            label.fontSizeMin = minimum;
            label.fontSizeMax = size;
            label.enableAutoSizing = true;
            label.enableWordWrapping = wrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.color = color;
        }

        private TextMeshProUGUI Caption(Transform parent, string value, float x, float y, float w, float h,
            float size, Color color, TextAlignmentOptions alignment = TextAlignmentOptions.Left, bool wrap = false,
            bool display = false, FontStyles style = FontStyles.Normal)
        {
            var label = Rect(parent, "Label", x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
            StyleText(label, display ? displayFont : bodyFont, size, 11, color, alignment, wrap, style);
            label.text = value ?? "";
            return label;
        }

        private Button Clickable(Image face, Action action, bool enabled, bool inDetail, Button button = null)
        {
            face.raycastTarget = enabled;
            if (button == null) button = face.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = face;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.interactable = enabled;
            button.onClick = new Button.ButtonClickedEvent();
            if (!enabled) return button;
            int generation = revision, page = detailRevision;
            button.onClick.AddListener(() =>
            {
                if (!Active || current != this || !ready || refreshing || generation != revision ||
                    (inDetail && page != detailRevision) || face == null || !face.gameObject.activeInHierarchy) return;
                action();
            });
            return button;
        }

        // The primary action keeps the prefab's Button and both of its sliced frames.
        private void UseButton(Transform parent, int x, int y, int width, string text, Action action,
            bool enabled, bool primary = false)
        {
            Image face, outer, inner;
            TextMeshProUGUI label;
            if (primary)
            {
                face = frame.useButton.GetComponent<Image>();
                face.gameObject.SetActive(true);
                WildNetworkUI.SetRect(face.rectTransform, x, y, width, 44);
                outer = frame.useOuterBorder;
                inner = frame.useInnerBorder;
                label = frame.useLabel;
                WildNetworkUI.SetRect(outer.rectTransform, 0, 0, width, 44);
                WildNetworkUI.SetRect(inner.rectTransform, 2, 2, width - 4, 40);
                WildNetworkUI.SetRect(label.rectTransform, 6, 3, width - 12, 38);
                outer.raycastTarget = inner.raycastTarget = false;
            }
            else
            {
                face = Picture(parent, "Action", x, y, width, 44, null, Ink);
                outer = Outline(face.transform, 0, 0, width, 44, ButtonBorder);
                inner = Outline(face.transform, 2, 2, width - 4, 40, ButtonBorder);
                label = Rect(face.transform, "Label", 6, 3, width - 12, 38).gameObject.AddComponent<TextMeshProUGUI>();
            }
            face.color = Ink;
            var normal = enabled ? ButtonText : Warning;
            var edge = enabled ? ButtonBorder : Rgb(0xcc4849, 140);
            outer.color = edge;
            inner.color = enabled ? Rgb(0xafada4, 89) : Rgb(0xcc4849, 64);
            StyleText(label, displayFont, enabled ? 20 : 19, 11, normal, TextAlignmentOptions.Center, true);
            label.text = text;
            Clickable(face, action, enabled, parent == detail, primary ? frame.useButton : null);
            var hover = face.GetComponent<WildNetworkSlot>();
            if (hover == null) hover = face.gameObject.AddComponent<WildNetworkSlot>();
            hover.onHover = (_, over) =>
            {
                if (outer != null) outer.color = enabled && over ? Gold : edge;
                if (label != null) label.color = enabled && over ? Gold : normal;
            };
        }

        private void Pill(string text, int x, int y, int width, int height, bool selected, bool locked, Action action)
        {
            var face = Picture(detail, "Option", x, y, width, height, null, selected ? Rgb(0x332c40) : Rgb(0x231e2d));
            Outline(face.transform, 0, 0, width, height, selected ? Gold : Rgb(0x6b6b66), true);
            Caption(face.transform, text, 5, 2, width - 10, height - 4, 16, selected ? Gold : KeyText,
                TextAlignmentOptions.Center, true);
            Clickable(face, action, !selected && !locked, true);
        }

        private void Build()
        {
            PrepareFont();
            frame.infoDescription.transform.parent.gameObject.SetActive(false);
            frame.fundsLabel.transform.parent.gameObject.SetActive(false);
            frame.favorLabel.transform.parent.gameObject.SetActive(false);
            // The prefab tints its outer Image through Selectable. Clear that multiplier
            // before using the same direct border colors as the secondary actions.
            frame.useButton.transition = Selectable.Transition.None;
            frame.useOuterBorder.CrossFadeColor(Color.white, 0f, true, true);
            frame.usePrice.gameObject.SetActive(false);
            var divider = frame.useButton.transform.Find("Divider");
            if (divider != null) divider.gameObject.SetActive(false);

            var info = (RectTransform)frame.infoTitle.transform.parent;
            WildNetworkUI.SetRect(info, 24, 128, 448, ViewHeight);
            detail = Rect(info, "Detail", 0, 0, 448, ViewHeight);
            status = Rect(info, "Account", 0, 648, 448, 134);
            frame.useButton.transform.SetAsLastSibling();

            Empty(frame.tabBar);
            WildNetworkUI.SetRect(frame.tabBar, 536, 64, 1060, 42);
            int count = quests ? 5 : G009Data.LincolnCategoryTabs.Length;
            int gap = quests ? 10 : 8;
            int width = (1060 - (count - 1) * gap) / count;
            for (int i = 0; i < count; ++i)
            {
                int index = i;
                var face = Picture(frame.tabBar, "Tab", (width + gap) * i, 0, width, 42, frame.tabNormal, Color.white);
                var view = new TabView { Face = face, Text = Caption(face.transform, "", 5, 0,
                    width - 10, 42, 22, TabText, TextAlignmentOptions.Center, false, true) };
                tabs.Add(view);
                face.raycastTarget = true;
                var button = face.gameObject.AddComponent<Button>();
                button.targetGraphic = face;
                button.transition = Selectable.Transition.None;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                button.onClick.AddListener(() =>
                {
                    if (current != this || !Active || !ready || refreshing) return;
                    tab = index;
                    selection = message = null;
                    group = 0;
                    grade = Grade.Good;
                    Render(true);
                });
                face.gameObject.AddComponent<WildNetworkSlot>().onHover = (_, over) =>
                {
                    view.Hovered = over;
                    if (ready) PaintTab(index);
                };
            }
            TabLabels();
            frame.scroll.horizontal = false;
            frame.scroll.vertical = true;
            frame.scroll.scrollSensitivity = 40;
            frame.scroll.movementType = ScrollRect.MovementType.Clamped;
            frame.scroll.onValueChanged.AddListener(Scrolled);
        }

        private void PaintTab(int index)
        {
            var view = tabs[index];
            bool active = index == tab;
            view.Face.sprite = active ? frame.tabActive : view.Hovered ? frame.tabHover : frame.tabNormal;
            view.Text.color = active ? TabActive : view.Hovered ? Heading : TabText;
        }

        private void TabLabels()
        {
            window.SetTitle(quests ? G009Texts.UI("quests") : Lincoln.ShopName() + " · " + G009Texts.UI("browse"));
            string[] titles = {
                Label("Fixed Quests (18)", "Задания (18)", "Missions (18)", "Misiones (18)", "固定依頼 (18)", "固定任务 (18)"),
                Label("Early Stages", "Начало", "Premiers pas", "Primeros pasos", "入門段階", "入门进阶"),
                Label("Core Operations", "Основной этап", "Opérations clés", "Etapa central", "中核依頼", "熟客核心"),
                Label("Endgame", "Финал", "Épreuves finales", "Etapa final", "終局試練", "终局试炼"),
                G009Texts.UI("quest_tab_commissions")
            };
            for (int i = 0; i < tabs.Count; ++i)
            {
                tabs[i].Text.text = quests ? titles[i] : G009Texts.UI("category_" + i);
                if (displayFont != null) tabs[i].Text.font = displayFont;
            }
        }

        private void KeyValue(Transform parent, int y, string key, string value, bool compact = false)
        {
            int w = compact ? 318 : 448, h = compact ? 38 : 42, pad = compact ? 14 : 16;
            var row = Picture(parent, "Balance", compact ? 22 : 0, y, w, h, null, RowFill).transform;
            var left = Caption(row, key, pad, 0, w / 2, h, compact ? 17 : 19, KeyText);
            float keyWidth = Mathf.Clamp(Mathf.Ceil(left.preferredWidth) + 2, 52, w * .45f);
            left.rectTransform.sizeDelta = new Vector2(keyWidth, h);
            float start = pad + keyWidth + 8;
            Caption(row, value, start, 0, w - pad - start, h, compact ? 20 : 22, Color.white,
                TextAlignmentOptions.Right, false, false, FontStyles.Bold);
        }

        private void Account()
        {
            Empty(status);
            int level = Lincoln.Level();
            string loyalty = quests
                ? "Lv." + level + " (" + Lincoln.PointsText() + ") · " +
                    G009Texts.Extra("reputation_workshop_col") + " " + Workshop.Reputation
                : ReputationScrollUI.Tier(level) + " (-" + Lincoln.DiscountPercent() + "% / " +
                    LincolnGoods.DaysUntilRestock() + Label("d", " дн.", " j", " d", "日", "天") + ")";
            KeyValue(status, 0, Label("Credits", "Кредиты", "Crédits", "Créditos", "所持金", "可用信用点"), cash + " ₵");
            KeyValue(status, 46, G009Texts.UI("header_loyalty"), loyalty);
            KeyValue(status, 92, Label("Phone quota", "Телефонный лимит", "Quota tél.", "Cupo tel.", "電話枠", "配额"),
                quota + " / " + Lincoln.WeeklyPhoneItems());
        }

        private void Render(bool reset)
        {
            if (!ready || refreshing) return;
            refreshing = true;
            try
            {
                ++revision;
                LincolnGoods.EnsureCycle();
                cash = PlayerStore.Instance.GetCash();
                quota = LincolnPhone.LeftThisWeek();
                for (int i = 0; i < tabs.Count; ++i) PaintTab(i);
                float y = reset ? 0 : frame.gridContent.anchoredPosition.y;
                frame.scroll.StopMovement();
                Empty(frame.gridContent);
                rows.Clear();
                commissions.Clear();
                firstVisible = lastVisible = -1;
                if (quests) RenderQuests();
                else RenderGoods();
                int height = ViewHeight;
                if (rows.Count != 0)
                {
                    var bottom = rows[rows.Count - 1];
                    height = Math.Max(height, bottom.Top + bottom.Height);
                }
                frame.gridContent.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
                frame.gridContent.anchoredPosition = new Vector2(0, Mathf.Clamp(y, 0, height - ViewHeight));
                VisibleRows();
                Account();
                Details();
            }
            finally { refreshing = false; }
        }

        private Sprite Graphic(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (pictures.TryGetValue(id, out var cached)) return cached;
            Sprite image = null;
            if (G009Data.TryGetAnyAccessory(id, out var part)) image = WeaponModdingUI.InventorySprite(part);
            if (image == null && G009Data.TryGetAnyHost(id, out var h))
                ItemShapes.TryGetModSprite(h.IsAddOn2077 ? AddOn2077.ModId : GunsmithMod.ModId, h.BareSpriteKey, out image);
            if (image == null && id == LincolnItems.DeliveryCaseId)
                ItemShapes.TryGetModSprite(GunsmithMod.ModId, LincolnItems.DeliveryCaseSprite, out image);
            if (image == null && id == LincolnItems.AmmoBoxId)
                ItemShapes.TryGetModSprite(GunsmithMod.ModId, LincolnItems.AmmoBoxClosed, out image);
            if (image == null) ItemShapes.TryGetModSprite(GunsmithMod.ModId, id, out image);
            if (image == null && DirectoryMaster.Has<GameItem>(id))
            {
                var probe = DirectoryMaster.Item(id, false);
                try { image = WeaponModdingUI.ItemSprite(probe); }
                finally { probe?.Destroy(); }
            }
            image = sprites.PixelSprite(image, true);
            pictures[id] = image;
            return image;
        }

        private void Art(Transform parent, string id, int x, int y, int w, int h, bool icon = false, bool dim = false)
        {
            Sprite sprite = Graphic(id);
            float sw = sprite != null ? sprite.rect.width : 1, sh = sprite != null ? sprite.rect.height : 1;
            bool diagonal = icon && (sw > 84 || sw > 42 && sw / sh > 1.75f);
            var region = Rect(parent, "Artwork", x + (diagonal ? 2 : 0), y + (diagonal ? 2 : 0),
                diagonal ? 68 : w, diagonal ? 68 : h);
            if (sprite == null) return;
            float rw = diagonal ? sw * .829038f + sh * .559193f : sw;
            float rh = diagonal ? sw * .559193f + sh * .829038f : sh;
            float scale = Mathf.Min(2f, Mathf.Min(region.sizeDelta.x / rw, region.sizeDelta.y / rh));
            var image = Picture(region, "Preview", 0, 0, Mathf.Round(sw * scale), Mathf.Round(sh * scale), sprite,
                dim ? new Color(1, 1, 1, .5f) : Color.white);
            image.type = Image.Type.Simple;
            var rect = image.rectTransform;
            rect.pivot = rect.anchorMin = rect.anchorMax = Vector2.one * .5f;
            rect.anchoredPosition = Vector2.zero;
            if (diagonal) rect.localEulerAngles = new Vector3(0, 0, 34);
        }

        private Transform PreviewFrame(Transform parent, bool compact)
        {
            int w = compact ? 318 : 448, h = compact ? 154 : 144;
            var box = Picture(parent, "PreviewFrame", compact ? 22 : 0, compact ? 94 : 0, w, h, null,
                new Color(.06f, .06f, .06f, compact ? .36f : .34f)).transform;
            Outline(box, 0, 0, w, h, PreviewEdge);
            return Rect(box, "PreviewArea", compact ? 16 : 18, compact ? 14 : 10,
                compact ? 286 : 412, compact ? 126 : 124);
        }

        private void Preview(Transform parent, string id, bool compact = false, bool dim = false)
        {
            var area = PreviewFrame(parent, compact);
            int w = compact ? 286 : 412, h = compact ? 126 : 124;
            var pack = Phone.FindPack(id);
            if (pack == null) { Art(area, id, 0, 0, w, h, false, dim); return; }
            for (int i = 0; i < 4; ++i)
            {
                string key = pack.Items[i * pack.Items.Length / 4].Split('@')[0];
                Art(area, key, i % 2 * w / 2, i / 2 * h / 2, w / 2, h / 2, false, dim);
            }
        }

        private enum Section
        {
            Handguns, Compact, Shotguns, Rifles, Heavy,
            Optics, Muzzles, Stocks, Magazines, Forends,
            Ammo, Reloading, Modules, ReloadChips, ItemChips, Packs, Storage, Materials
        }

        // Apply the prototype's grouping to the canonical catalog, independent of the display locale.
        private static Section SubcardGroup(Good good)
        {
            string id = good.ItemId;
            var row = good.ShelfDef;
            switch (row.Tab)
            {
                case "firearms":
                    if (!G009Data.TryGetHost(id, out var host)) return Section.Heavy;
                    string name = G009Texts.ChineseWeaponName(id);
                    if (name.Length == 0 && host.WeaponClass != "手枪口径卡宾") name = host.WeaponClass ?? "";
                    if (name.Contains("左轮") || name.Contains("手枪") && !name.Contains("冲锋")) return Section.Handguns;
                    int cal = host.Caliber;
                    if (name.Contains("冲锋") || (cal == 22 || cal == 10 || cal == 45) &&
                        !name.Contains("步枪") && !name.Contains("霰弹")) return Section.Compact;
                    if (cal == 12 || name.Contains("霰弹")) return Section.Shotguns;
                    return cal == 556 ? Section.Rifles : Section.Heavy;
                case "accessories_and_magazines":
                    string kind = row.SubCategory ?? "";
                    string part = G009Texts.ChineseAccessoryName(id);
                    if (kind.Contains("optic") || kind.Contains("mount") || id == "laser" ||
                        part.Contains("瞄") || part.Contains("红点") || part.Contains("全息") || part.Contains("镜"))
                        return Section.Optics;
                    if (kind.Contains("muzzle") || kind.Contains("suppressor") || part.Contains("消音") ||
                        part.Contains("制退") || part.Contains("消焰") || part.Contains("枪口") || part.Contains("螺纹"))
                        return Section.Muzzles;
                    if (kind.Contains("stock") || kind.Contains("pistol_grip") || kind == "buffer_tube_adapter" ||
                        part.Contains("枪托") || part.Contains("缓冲管") || part.Contains("后握把") ||
                        part.Contains("手枪握把") || part.Contains("尾托")) return Section.Stocks;
                    if (kind.Contains("magazine") || part.Contains("弹匣") || part.Contains("弹鼓")) return Section.Magazines;
                    return Section.Forends;
                case "ammo_and_reloading":
                    return row.SubCategory == "finished_ammo" ? Section.Ammo : Section.Reloading;
                case "chips_and_modules":
                    if (id.Contains("module") || id.Contains("blank_chip")) return Section.Modules;
                    return id.Contains("casing") || id.Contains("projectile") || id.Contains("ammo")
                        ? Section.ReloadChips : Section.ItemChips;
                default:
                    if (good.QuotaExempt || good.Pack != null || id == LincolnItems.DeliveryCaseId) return Section.Packs;
                    return good.Kind == LincolnGoods.Kind.Material ? Section.Materials : Section.Storage;
            }
        }

        private static string SectionTitle(Section section)
        {
            switch (section)
            {
                case Section.Handguns: return Label("Pistols and Revolvers", "Пистолеты и револьверы",
                    "Pistolets et revolvers", "Pistolas y revólveres", "拳銃とリボルバー", "手枪与转轮");
                case Section.Compact: return Label("Submachine Guns", "Пистолеты-пулемёты",
                    "Pistolets-mitrailleurs", "Subfusiles", "短機関銃", "冲锋枪");
                case Section.Shotguns: return Label("Shotguns", "Дробовики", "Fusils à pompe",
                    "Escopetas", "散弾銃", "霰弹枪");
                case Section.Rifles: return Label("5.56mm Rifles", "Винтовки 5,56 мм", "Fusils de 5,56 mm",
                    "Fusiles de 5,56 mm", "5.56mmライフル", "5.56毫米步枪");
                case Section.Heavy: return Label("7.62mm and Heavy Weapons", "7,62 мм и тяжёлое оружие",
                    "7,62 mm et armes lourdes", "7,62 mm y armas pesadas", "7.62mmと重火器", "7.62毫米与重型武备");
                case Section.Optics: return Label("Sights and Mounts", "Прицелы и крепления",
                    "Viseurs et montures", "Miras y monturas", "照準器とマウント", "瞄具与镜座");
                case Section.Muzzles: return Label("Muzzles and Suppressors", "Дульные устройства и глушители",
                    "Embouts et silencieux", "Bocas y silenciadores", "銃口装置とサプレッサー", "枪口与消音器");
                case Section.Stocks: return Label("Stocks and Rear Grips", "Приклады и рукоятки",
                    "Crosses et poignées arrière", "Culatas y empuñaduras", "銃床とグリップ", "枪托与后握把");
                case Section.Magazines: return Label("Magazines and Feed Systems", "Магазины и системы подачи",
                    "Chargeurs et alimentation", "Cargadores y alimentación", "弾倉と給弾装置", "弹匣与供弹具");
                case Section.Forends: return Label("Handguards, Grips and Gear", "Цевья, рукоятки и обвес",
                    "Garde-mains, poignées et accessoires", "Guardamanos, agarres y accesorios",
                    "ハンドガード・前部グリップ・戦術装備", "护木、前握把与战术件");
                case Section.Ammo: return Label("Ready-made Ammo", "Готовые боеприпасы",
                    "Munitions prêtes à l’emploi", "Munición preparada", "完成弾薬", "成品弹药");
                case Section.Reloading: return Label("Reloading Tools and Supplies", "Снаряжение и расходники",
                    "Matériel de rechargement", "Equipo y materiales de recarga", "リロード機材と消耗品", "复装设备与耗材");
                case Section.Modules: return Label("Modules and Blank Chips", "Модули и чистые чипы",
                    "Modules et puces vierges", "Módulos y chips en blanco", "専用モジュールと空チップ", "专用模组与空白芯片");
                case Section.ReloadChips: return Label("Reloading Chips", "Чипы для снаряжения",
                    "Puces de rechargement", "Chips de recarga", "リロード用チップ", "弹药复装芯片");
                case Section.ItemChips: return Label("Weapon and Part Chips", "Чипы оружия и деталей",
                    "Puces d’armes et de pièces", "Chips de armas y piezas", "武器・部品用チップ", "武器与配件芯片");
                case Section.Packs: return Label("Quota-free Packs and Cases", "Наборы и кейсы без квоты",
                    "Lots et mallettes hors quota", "Lotes y maletines sin cupo", "枠外の資材セットと納品箱", "免配额材料包与交货箱");
                case Section.Storage: return Label("Cabinets, Cases and Manuals", "Шкафы, ящики и справочники",
                    "Armoires, boîtes et manuels", "Armarios, cajas y manuales", "保管庫・ケース・手引書", "枪柜、收纳盒与手册");
                default: return Label("Loose Repair Supplies", "Материалы для ремонта",
                    "Fournitures de réparation à l’unité", "Material de reparación suelto", "単品の修理資材", "散装维修耗材");
            }
        }

        private static string StageTitle(int level)
        {
            switch (level)
            {
                case 0: return Label("Initial Trial (Lv.0)", "Первая проверка (Lv.0)", "Premier essai (Lv.0)",
                    "Prueba inicial (Lv.0)", "初見の試練 (Lv.0)", "初识考察 (Lv.0)");
                case 1: return Label("Direct Line (Lv.1)", "Прямая линия (Lv.1)", "Ligne directe (Lv.1)",
                    "Línea directa (Lv.1)", "専用回線 (Lv.1)", "专线启用 (Lv.1)");
                case 2: return Label("Workshop Expansion (Lv.2)", "Расширение мастерской (Lv.2)", "Essor de l'atelier (Lv.2)",
                    "Expansión del taller (Lv.2)", "工房拡張 (Lv.2)", "工坊扩产 (Lv.2)");
                case 3: return Label("Custom Builds (Lv.3)", "Особые заказы (Lv.3)", "Commandes sur mesure (Lv.3)",
                    "Encargos a medida (Lv.3)", "高階カスタム (Lv.3)", "高阶定制 (Lv.3)");
                default: return Label("Endgame Trials (Lv.4)", "Финальные испытания (Lv.4)", "Épreuves finales (Lv.4)",
                    "Pruebas finales (Lv.4)", "終局の双璧 (Lv.4)", "终局双璧 (Lv.4)");
            }
        }

        private void RenderGoods()
        {
            var category = G009Data.LincolnCategoryTabs[tab];
            var order = new List<Section>();
            var sections = new Dictionary<Section, List<Good>>();
            foreach (var good in LincolnGoods.All())
            {
                var row = good.ShelfDef;
                if (!row.PhoneOrderable || row.NightDisplayOnly || !category.Aggregate && row.Tab != category.Id) continue;
                var section = SubcardGroup(good);
                if (!sections.TryGetValue(section, out var items))
                {
                    order.Add(section);
                    sections.Add(section, items = new List<Good>());
                }
                items.Add(good);
            }
            foreach (var section in order)
            {
                var items = sections[section];
                string title = SectionTitle(section);
                int pages = (items.Count + 8) / 9;
                for (int page = 0; page < pages; ++page)
                {
                    var count = pages == 1 ? items.Count.ToString() : (page + 1) + "/" + pages;
                    var card = new Card { Title = title + " (" + count + ")" };
                    for (int i = page * 9; i < Math.Min(items.Count, page * 9 + 9); ++i)
                        card.Cells.Add(new Cell { Product = items[i] });
                    AddCard(card);
                }
            }
            EnsureSelection();
        }

        private void RenderQuests()
        {
            if (tab == 4)
            {
                if (!G009Data.RandomCommissionSlotsBySlotId.ContainsKey(selection ?? ""))
                    selection = G009Data.RandomCommissionSlots[0].SlotId;
                int column = 0;
                foreach (var slot in G009Data.RandomCommissionSlots)
                    CommissionCard(column++, LincolnQuests.Read(slot.SlotId));
                return;
            }

            for (int level = 0; level < Lincoln.Thresholds.Length; ++level)
            {
                var card = new Card { Title = StageTitle(level) };
                foreach (var rule in G009Data.FixedQuests)
                    if (rule.MinLoyaltyLevel == level && Array.IndexOf(rule.TabIndices, tab) >= 0)
                        card.Cells.Add(new Cell { Task = LincolnQuests.Read(rule.QuestId) });
                if (card.Cells.Count > 0) AddCard(card);
            }
            EnsureSelection();
        }

        private void EnsureSelection()
        {
            if (selection != null)
                foreach (var row in rows)
                    foreach (var card in row.Cards)
                        if (card.Cells.Exists(cell => cell.Key == selection)) return;
            selection = rows.Count > 0 ? rows[0].Cards[0].Cells[0].Key : null;
        }

        // Record one height per row. Short cards leave the next row aligned with its tallest card.
        private void AddCard(Card card)
        {
            var row = rows.Count == 0 ? null : rows[rows.Count - 1];
            if (row == null || row.Cards.Count == 3)
            {
                int top = row == null ? 0 : row.Top + row.Height + CardGap;
                row = new CardRow { Top = top };
                rows.Add(row);
            }
            row.Cards.Add(card);
            row.Height = Math.Max(row.Height, card.Height);
        }

        private void Scrolled(Vector2 offset)
        {
            if (ready && !refreshing) VisibleRows();
        }

        private void VisibleRows()
        {
            if (rows.Count == 0) return;
            float y = frame.gridContent.anchoredPosition.y;
            int first = 0, last = rows.Count - 1;
            while (first < last && rows[first].Top + rows[first].Height <= y) ++first;
            while (last > first && rows[last].Top >= y + ViewHeight) --last;
            first = Math.Max(0, first - 1);
            last = Math.Min(rows.Count - 1, last + 1);
            if (first == firstVisible && last == lastVisible) return;
            firstVisible = first;
            lastVisible = last;
            for (int i = 0; i < rows.Count; ++i)
            {
                var row = rows[i];
                if (i >= first && i <= last)
                {
                    if (row.View != null) continue;
                    row.View = Rect(frame.gridContent, "Row", 0, row.Top, 1118, row.Height);
                    for (int column = 0; column < row.Cards.Count; ++column)
                        DrawCard(row.View, column, row.Cards[column]);
                }
                else if (row.View != null)
                {
                    row.View.gameObject.SetActive(false);
                    Destroy(row.View.gameObject);
                    row.View = null;
                    foreach (var card in row.Cards)
                    {
                        card.Header = null;
                        foreach (var cell in card.Cells) cell.Border = null;
                    }
                }
            }
        }

        private void Select(string id)
        {
            if (!Active || current != this || !ready || refreshing) return;
            if (id != selection) { group = 0; grade = Grade.Good; message = null; }
            selection = id;
            Details();
        }

        private WildNetworkSlot Interactive(Image image, string id)
        {
            image.raycastTarget = true;
            var listener = image.gameObject.AddComponent<WildNetworkSlot>();
            listener.id = id;
            listener.onClick = Select;
            return listener;
        }

        private TextMeshProUGUI CardHeader(Transform card, string text)
        {
            Picture(card, "Heading", 0, 0, CardWidth, 46, frame.cardHeaderPlate, Color.white);
            return Caption(card, text, 8, 0, CardWidth - 16, 46, 24, Heading, TextAlignmentOptions.Center,
                false, true);
        }

        private void DrawCard(Transform parent, int column, Card card)
        {
            var panel = Picture(parent, quests ? "Stage" : "Product", column * ColumnStep, 0, CardWidth,
                card.Height, frame.cardPlate, Color.white).transform;
            card.Header = CardHeader(panel, card.Title);
            int padded = ((card.Cells.Count + 2) / 3) * 3;
            for (int j = 0; j < padded; ++j)
            {
                int x = 31 + 108 * (j % 3), y = 74 + 116 * (j / 3);
                if (j >= card.Cells.Count)
                {
                    Picture(panel, "Empty", x, y, 84, 84, frame.slotInset, new Color(1, 1, 1, .20f));
                    continue;
                }
                var cell = card.Cells[j];
                if (cell.Task != null && j % 3 != 0 &&
                    Array.IndexOf(cell.Task.Rule.Prerequisites, card.Cells[j - 1].Key) >= 0)
                    Picture(panel, "Chain", x - 26, y + 40, 24, 4, null, Rgb(0x7c8794));
                DrawSlot(panel, cell, x, y);
            }
            UpdateCard(card);
        }

        private void UpdateCard(Card card)
        {
            bool selected = false;
            foreach (var cell in card.Cells)
            {
                if (cell.Key == selection) selected = true;
                PaintBorder(cell);
            }
            card.Header.color = selected ? Gold : Heading;
        }

        private void PaintBorder(Cell cell)
        {
            if (cell.Border == null || frame == null) return;
            cell.Border.sprite = cell.Hovered || cell.Key == selection ? frame.slotBorderHover :
                cell.Task != null && cell.Task.completed ? frame.slotBorderPurchased : frame.slotBorderNormal;
        }

        private void Badge(Transform parent, string text, bool available, bool commission = false)
        {
            int limit = commission ? 116 : 96;
            var image = Picture(parent, "Price", 0, 0, limit, 24,
                available ? frame.priceTagNormal : frame.priceTagUnavailable, Color.white);
            image.type = Image.Type.Sliced;
            image.raycastTarget = !commission;
            var label = Caption(image.transform, text, 0, 0, limit, 24, 14, available ? Ink : Rgb(0xd5d2b8),
                TextAlignmentOptions.Center, false, false, FontStyles.Bold);
            float width = Mathf.Clamp(Mathf.Ceil(label.preferredWidth) + (commission ? 16 : 14),
                commission ? 68 : 58, limit);
            WildNetworkUI.SetRect(image.rectTransform, commission ? 340 - width : (84 - width) * .5f,
                commission ? 57 : 73, width, 24);
            WildNetworkUI.SetRect(label.rectTransform, 5, 0, width - 10, 24);
        }

        private void DrawSlot(Transform parent, Cell cell, int x, int y)
        {
            bool locked, dim, available;
            string text, icon;
            if (cell.Task != null)
            {
                text = QuestTag(cell.Task, out available);
                locked = dim = !available;
                icon = LincolnQuests.Target(cell.Task);
            }
            else
            {
                var good = cell.Product;
                int left = LincolnGoods.Left(good);
                int price = LincolnGoods.Price(good, Grade.Good);
                locked = !LincolnGoods.Unlocked(good);
                dim = locked || left <= 0;
                available = !dim && LincolnGoods.Exists(good) && cash >= price && (good.QuotaExempt || quota > 0);
                text = left <= 0 ? Label("Sold out", "Нет", "Épuisé", "Agotado", "売切", "售罄") : price + "₵";
                icon = good.Pack != null ? good.Pack.Items[0].Split('@')[0] : good.ItemId;
            }
            var face = Picture(parent, "StockSlot", x, y, 84, 84, frame.slotFrame, Color.white);
            Picture(face.transform, "Recess", 4, 4, 76, 76, frame.slotInset, Color.white);
            Art(face.transform, icon, 6, 6, 72, 72, true, dim);
            if (locked) Picture(face.transform, "Lock", 52, 4, 28, 28, frame.padlock, Color.white);
            cell.Border = Picture(face.transform, "Border", 0, 0, 84, 84, frame.slotBorderNormal, Color.white);
            Badge(face.transform, text, available);
            cell.Hovered = false;
            var listener = Interactive(face, cell.Key);
            listener.onHover = (_, over) =>
            {
                if (cell.Border == null || face == null || cell.Border.transform.parent != face.transform) return;
                cell.Hovered = over;
                PaintBorder(cell);
            };
        }

        private static string Queued()
        {
            return Label("Queued", "К сдаче", "À retirer", "En entrega", "回収待ち", "待收件");
        }

        private static string CoolingDown()
        {
            return Label("Cooldown", "Пауза", "Attente", "Espera", "待機中", "冷却中");
        }

        private static string QuestTag(State st, out bool available)
        {
            available = true;
            if (st.completed) return Label("Done", "Готово", "Terminé", "Hecho", "完了", "已完成");
            if (st.until > Lincoln.Day())
            {
                available = false;
                return CoolingDown();
            }
            if (st.accepted) return st.armed || st.morning_pickup_due ? Queued() :
                Label("Active", "В работе", "En cours", "En curso", "進行中", "进行中");
            if (LincolnQuests.Block(st) != null)
            {
                available = false;
                return Label("Locked", "Закрыто", "Verrouillé", "Bloqueado", "未解放", "未解锁");
            }
            return Label("Open", "Доступно", "Disponible", "Disponible", "受注可", "可接取");
        }

        private static string Deadline(State st)
        {
            if (st.completed) return LincolnTexts.Date(st.finishDay);
            if (st.Deadline > 0)
                return Label("Due", "Срок", "Échéance", "Entrega", "期限", "截止") + " · " + LincolnTexts.Date(st.Deadline);
            int days = st.Random ? st.Slot.DurationDays : st.Rule.DeadlineDays;
            if (st.Loan && st.Rule.SameDayReturn)
                return Label("Return on receipt day", "Вернуть в день получения", "Retour le jour de réception",
                    "Devuelve el mismo día", "受取当日に返却", "收到当天交还");
            if (days == 0) return "";
            return string.Format(Label("{0} days", "{0} дн.", "{0} jours", "{0} días", "{0} 日", "{0} 天"), days);
        }

        private static string Speech(State st)
        {
            bool ava = Lincoln.AvaOnDuty();
            string line = st.Random ? G009Texts.CommissionOffer(st.id, ava) : G009Texts.QuestOffer(st.id, ava);
            return Lincoln.OnDutyName() + "  “" + line + "”";
        }

        private static string CommissionCycle()
        {
            return Label("Refreshes on restock", "При пополнении запасов", "Au réassort de Lincoln",
                "Al reponer existencias", "入荷時に更新", "随林肯补货周期刷新");
        }

        private static string CommissionReward(State st)
        {
            string value = LincolnQuests.Reward(st);
            return string.IsNullOrEmpty(value) ? Label("By order", "По заказу", "Selon la mission", "Por encargo",
                "依頼による", "按单结算") : value;
        }

        private void CommissionCard(int column, State st)
        {
            var card = Picture(frame.gridContent, "Commission", column * ColumnStep, 0, CardWidth, 848,
                frame.cardPlate, Color.white);
            var listener = Interactive(card, st.id);
            Transform parent = card.transform;
            var view = new CommissionView { Key = st.id, Header = CardHeader(parent, st.Title) };
            commissions.Add(view);
            var tag = QuestTag(st, out bool available);
            Caption(parent, CommissionCycle(), 22, 56, 194, 26, 15, Muted);
            Badge(parent, tag, available, true);
            Preview(parent, LincolnQuests.Target(st), true, !available);
            var objective = Caption(parent, LincolnQuests.Objective(st), 22, 262, 318, 235, 18,
                ObjectiveText, TextAlignmentOptions.TopLeft, true);
            float lineY = 276 + Mathf.Clamp(Mathf.Ceil(objective.preferredHeight), 24, 235);
            Picture(parent, "Divider", 22, lineY, 318, 1, null, new Color(.54f, .75f, .73f, .16f));
            Caption(parent, Speech(st), 22, lineY + 12, 318, 674 - lineY - 12, 16, Quote,
                TextAlignmentOptions.TopLeft, true, false, FontStyles.Italic);
            KeyValue(parent, 686, Label("Payout", "Награда", "Prime", "Pago", "報酬", "委托报酬"),
                CommissionReward(st), true);
            KeyValue(parent, 730, Label("Deadline", "Срок", "Délai", "Plazo", "納品期限", "交付期限"),
                Deadline(st), true);
            bool enabled = CanPerform(st);
            UseButton(parent, 22, 780, 318, Primary(st, enabled), () =>
            {
                selection = st.id;
                Perform(st);
            }, enabled);
            // Keep the border inside the card so the pane itself is the only full-sized hit target.
            view.Border = Outline(parent, 2, 2, CardWidth - 4, 844, Color.clear);
            listener.onHover = (_, over) =>
            {
                if (view.Border != null && selection != view.Key)
                    view.Border.color = over ? Rgb(0xfff09b, 115) : Color.clear;
            };
        }

        private void Details()
        {
            ++detailRevision;
            candidateArt = null;
            candidateName = currentScore = scoreResult = null;
            Empty(detail);
            foreach (var row in rows)
                if (row.View != null)
                    foreach (var card in row.Cards) UpdateCard(card);
            foreach (var pane in commissions)
            {
                bool active = pane.Key == selection;
                pane.Header.color = active ? Gold : Heading;
                pane.Border.color = active ? Gold : Color.clear;
            }
            if (string.IsNullOrEmpty(selection))
            {
                frame.infoTitle.text = frame.infoSubtitle.text = "";
                frame.useButton.gameObject.SetActive(false);
                return;
            }
            if (quests) QuestDetail(LincolnQuests.Read(selection));
            else ProductDetail(LincolnGoods.Find(selection));
        }

        private static string Category(Good good)
        {
            if (G009Data.TryGetAccessory(good.ItemId, out var a) && !string.IsNullOrEmpty(a.CategoryZh))
                return Text.ModCategoryName(a.CategoryZh);
            if (G009Data.TryGetHost(good.ItemId, out var h)) return Text.ClassName(h.WeaponClass);
            int i = Array.FindIndex(G009Data.LincolnCategoryTabs, row => row.Id == good.ShelfDef.Tab);
            return G009Texts.UI("category_" + Math.Max(i, 0));
        }

        private static string Stock(Good good)
        {
            return Label("Stock", "В наличии", "Stock", "Stock", "在庫", "库存") + " " +
                LincolnGoods.Left(good) + "/" + good.ShelfDef.StandardRestockQty;
        }

        private static string Description(Good good)
        {
            if (good.Pack != null) return Phone.PackName(good.Pack);
            string id = good.ItemId;
            if (G009Texts.TryGetWeaponDescription(id, out var value) ||
                G009Texts.TryGetAccessoryDescription(id, out value) ||
                G009Texts.TryGetItemDescription(id, out value)) return value;
            var gun = Array.Find(Catalog.Guns, g => g.Id == id);
            if (gun != null) return Text.GunDescription(gun);
            var part = Array.Find(Catalog.Mods, m => m.Id == id);
            if (part != null) return Text.ModDescription(part);
            if (!DirectoryMaster.Has<GameItem>(id)) return "";
            var probe = DirectoryMaster.Item(id, false);
            try { return probe?.shortDescription ?? ""; }
            finally { probe?.Destroy(); }
        }

        // Only the middle text scrolls. The preview, score controls, balances and actions stay fixed.
        private RectTransform Body(int top, int bottom)
        {
            var viewport = Rect(detail, "Description", 0, top, 448, bottom - top);
            return Rect(viewport, "Lines", 0, 0, 438, 0);
        }

        private void Paragraph(RectTransform body, string text, int size, Color color, bool italic = false)
        {
            if (string.IsNullOrEmpty(text)) return;
            float top = body.sizeDelta.y;
            var label = Caption(body, text, 0, top, 438, 40, size, color, TextAlignmentOptions.TopLeft, true,
                false, italic ? FontStyles.Italic : FontStyles.Normal);
            label.enableAutoSizing = false;
            label.overflowMode = TextOverflowModes.Overflow;
            label.lineSpacing = 4;
            float height = Mathf.Ceil(label.GetPreferredValues(text, 438, Mathf.Infinity).y) + 2;
            label.rectTransform.sizeDelta = new Vector2(438, height);
            body.sizeDelta = new Vector2(438, top + height + 10);
        }

        private void EndBody(RectTransform body)
        {
            var viewport = (RectTransform)body.parent;
            float height = viewport.sizeDelta.y;
            float overflow = body.sizeDelta.y - height;
            if (overflow <= 0) return;
            var hit = viewport.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            hit.raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.content = body;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = false;
            scroll.scrollSensitivity = 35;
            var track = Rect(viewport, "Scrollbar", 442, 0, 6, height);
            Picture(track, "Track", 2, 0, 2, height, frame.scrollTrack, Color.white);
            var grip = Picture(track, "Handle", 0, 0, 6, height, frame.scrollThumb, Color.white);
            var handle = grip.rectTransform;
            handle.anchorMin = Vector2.zero;
            handle.anchorMax = Vector2.one;
            handle.offsetMin = handle.offsetMax = Vector2.zero;
            grip.raycastTarget = true;
            var bar = track.gameObject.AddComponent<Scrollbar>();
            bar.handleRect = handle;
            bar.targetGraphic = grip;
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.navigation = new Navigation { mode = Navigation.Mode.None };
            scroll.verticalScrollbar = bar;
            if (!string.IsNullOrEmpty(message)) body.anchoredPosition = new Vector2(0, overflow);
        }

        private void ProductStats(RectTransform body, string id)
        {
            bool weapon = G009Data.TryGetHost(id, out var host) && host.IsFirearm;
            bool part = G009Data.TryGetAccessory(id, out var accessory);
            if (!weapon && !part) return;
            var values = weapon ? host.BareStats : accessory.FlatStats;
            var rates = part ? accessory.PctStats : null;
            if (values == null || values.Length < CurrentTags.Length) return;
            int index = 0;
            for (int i = 0; i < CurrentTags.Length; ++i)
            {
                int v = values[i], pct = rates != null && i < rates.Length ? rates[i] : 0;
                if (!weapon && v == 0 && pct == 0) continue;
                if (weapon) v = v * (grade == Grade.New ? 130 : grade == Grade.Excellent ? 115 : 100) / 100;
                string value = weapon ? v.ToString() : v == 0 ? "" : v.ToString("+0;-0;0");
                if (pct != 0) value += (v == 0 ? "" : " ") + pct.ToString("+0;-0;0") + "%";
                Color tone = weapon || v * pct < 0 ? ObjectiveText : v < 0 || pct < 0 ? Warning : Note;
                var chip = Picture(body, "Stat", 147 * (index % 3), body.sizeDelta.y + 31 * (index / 3),
                    143, 27, null, RowFill).transform;
                Caption(chip, Text.StatName(CurrentTags[i]) + " " + value, 4, 0, 135, 27, 16, tone, TextAlignmentOptions.Center);
                ++index;
            }
            if (index > 0) body.sizeDelta += new Vector2(0, ((index + 2) / 3) * 31 + 6);
        }

        private void ProductDetail(Good good)
        {
            if (good == null) return;
            Preview(detail, good.ItemId);
            frame.infoTitle.text = LincolnGoods.DisplayName(good.ItemId);
            string restriction = LincolnGoods.Restriction(good.ShelfDef.ContrabandTier);
            if (string.IsNullOrEmpty(restriction))
                restriction = Label("Unrestricted", "Без ограничений", "Libre", "Sin restricciones", "規制なし", "非管制");
            int[] cells = LincolnGoods.Cells(good);
            string size = cells == null ? "" : " · " + Label("Size", "Размер", "Taille", "Tamaño", "サイズ", "占格") +
                " " + cells[0] + "×" + cells[1];
            frame.infoSubtitle.text = Category(good) + " · " + restriction + size;

            int top = 234;
            if (LincolnGoods.IsGun(good))
            {
                var grades = LincolnGoods.PhoneConditions(Lincoln.Level());
                if (!grades.Contains(grade)) grade = Grade.Good;
                for (int i = 0; i < grades.Count; ++i)
                {
                    var next = grades[i];
                    string caption = LincolnGoods.ConditionName(next) + " (" + LincolnGoods.Price(good, next) + "₵)";
                    Pill(caption, 152 * i, top, 144, 36, next == grade, false,
                        () => { grade = next; message = null; Details(); });
                }
                top += 48;
            }
            int price = LincolnGoods.Price(good, grade);
            int left = LincolnGoods.Left(good);
            var body = Body(top, 638);
            Paragraph(body, Description(good), 19, DescriptionText);
            ProductStats(body, good.ItemId);
            string cost = good.QuotaExempt ? G009Texts.UI("quota_exempt_tag") : G009Texts.UI("header_phone_quota") + " -1";
            Paragraph(body, G009Texts.UI("phone_delivery_note") + " · " + cost + " · " + Stock(good), 18, Note);
            string reason = LincolnGoods.UnlockBlocker(good);
            if (reason == null && !good.QuotaExempt && quota <= 0)
                reason = LincolnTexts.Chat(Lincoln.AvaOnDuty(), Lincoln.Level(), "phone", "no_quota");
            if (reason == null && cash < price) reason = LincolnTexts.Insufficient();
            if (!string.IsNullOrEmpty(message)) Paragraph(body, message, 18, orderFailed ? Warning : Note);
            else Paragraph(body, reason, 18, Warning);
            EndBody(body);

            var quotedGrade = grade;
            string order = left <= 0
                ? Label("Sold out this cycle", "Распродано до поставки", "Épuisé pour ce cycle",
                    "Agotado este ciclo", "今期売り切れ", "本期已售罄")
                : Label("Place order", "Заказать", "Commander", "Pedir", "注文", "下单订购") + "  |  " + price + " ₵";
            UseButton(detail, 64, 798, 320, order, () =>
            {
                if (LincolnGoods.Price(good, quotedGrade) != price) { Render(false); return; }
                stockBeforeOrder = LincolnGoods.Left(good);
                try { LincolnPhone.PlaceOrder(good, quotedGrade, null); }
                finally { stockBeforeOrder = -1; }
            }, reason == null, true);
        }

        private static string Primary(State st, bool enabled)
        {
            if (!enabled)
            {
                if (st.completed) return Label("Settled", "Выплачено", "Réglé", "Liquidado", "精算済み", "已完成结算");
                if (st.morning_pickup_due) return Queued();
                if (st.until > Lincoln.Day()) return CoolingDown();
                if (st.accepted && st.Loan && st.sample == 0) return LincolnQuests.Status(st);
                return Label("Requirements not met", "Условия не выполнены", "Conditions non remplies",
                    "Faltan requisitos", "条件未達成", "尚未满足条件");
            }
            if (!st.accepted) return G009Texts.UI(st.failed ? "quest_btn_reaccept" : "quest_btn_accept");
            if (st.armed) return G009Texts.Extra("quest_submit_cancel");
            return G009Texts.UI(st.Physical ? "quest_btn_submit_arm" : "quest_btn_counter_handover");
        }

        private static bool CanPerform(State st)
        {
            if (st.completed || st.morning_pickup_due || st.until > Lincoln.Day() || LincolnQuests.Block(st) != null) return false;
            if (!st.accepted) return true;
            if (st.Loan && st.sample == 0 || st.Deadline > 0 && st.Deadline < Lincoln.Day()) return false;
            return st.Physical || LincolnQuests.EventReady(st);
        }

        private void Perform(State st)
        {
            if (!CanPerform(st)) return;
            if (!st.accepted) LincolnQuests.Accept(st);
            else if (st.armed) LincolnQuests.Cancel(st);
            else LincolnQuests.Submit(st, group);
            message = null;
            LincolnShop.Invalidate();
            Render(false);
        }

        private static string DeliveryBlocker(ScoreBlocker blocker)
        {
            switch (blocker)
            {
                case ScoreBlocker.NotOwned:
                    return Label("Not owned", "Чужой предмет", "Objet non acquis", "Sin adquirir", "未所有", "尚未持有");
                case ScoreBlocker.Loan:
                    return Label("On loan", "Выдано временно", "Objet prêté", "En préstamo", "貸出品", "委托样枪");
                case ScoreBlocker.Fault:
                    return Label("Unresolved fault", "Есть неисправность", "Défaut non résolu", "Avería pendiente",
                        "未修理の故障", "仍有未修复故障");
                case ScoreBlocker.UnmodifiedPurchase:
                    return Label("Unmodified Lincoln purchase", "Покупка у Линкольна без изменений",
                        "Achat chez Lincoln sans modification", "Compra de Lincoln sin modificar",
                        "リンカーンから購入後未改造", "林肯直购原件未改装");
                case ScoreBlocker.InvalidAssembly:
                    return Label("Invalid configuration", "Недопустимая сборка", "Configuration invalide",
                        "Configuración no válida", "構成が無効", "装配不符合要求");
                default: return "";
            }
        }

        private void BuildScorePanel(State st)
        {
            var groups = st.Rule.BestInClass;
            if (st.armed && st.group != 0) group = st.group;
            scoreGroup = group == groups[1].Caliber ? groups[1] : groups[0];
            group = scoreGroup.Caliber;
            Pill(G009Texts.UI("q16_group_a_label"), 8, 546, 212, 54, group == groups[0].Caliber, st.armed,
                () => { group = groups[0].Caliber; Details(); });
            Pill(G009Texts.UI("q16_group_b_label"), 228, 546, 212, 54, group == groups[1].Caliber, st.armed,
                () => { group = groups[1].Caliber; Details(); });

            var area = PreviewFrame(detail, false);
            candidateArt = Rect(area, "Candidate", 0, 0, 412, 82);
            candidateName = Caption(area, "", 0, 84, 412, 40, 17, ObjectiveText, TextAlignmentOptions.Center, true);
            var row = Picture(detail, "Score", 8, 608, 432, 26, null, RowFill).transform;
            Caption(row, Label("Required", "Нужно", "Requis", "Requerido", "必要合計", "所需总分") +
                " " + scoreGroup.Threshold, 2, 0, 118, 26, 16, KeyText, TextAlignmentOptions.Center);
            currentScore = Caption(row, "", 122, 0, 182, 26, 16, Color.white, TextAlignmentOptions.Center);
            scoreResult = Caption(row, "", 306, 0, 124, 26, 16, Muted, TextAlignmentOptions.Center);
            RefreshScore(true);
        }

        private void Update()
        {
            if (candidateArt == null || !ready || refreshing || current != this || !Active ||
                !window.IsVisible || Time.unscaledTime < nextScoreCheck) return;
            RefreshScore(false);
        }

        private void RefreshScore(bool initial)
        {
            nextScoreCheck = Time.unscaledTime + .5f;
            var result = LincolnQuests.BestCandidate(scoreGroup);
            bool changedItem = initial || result.ItemId != lastScore.ItemId;
            if (!changedItem && result.Total == lastScore.Total && result.Blocker == lastScore.Blocker) return;
            lastScore = result;
            bool present = result.ItemId != null;
            string waiting = Label("No candidate selected", "Предмет не выбран", "Aucun objet sélectionné",
                "Sin objeto seleccionado", "対象未選択", "待选物品");
            if (changedItem)
            {
                Empty(candidateArt);
                if (present) Art(candidateArt, result.ItemId, 0, 0, 412, 82);
                else Caption(candidateArt, waiting, 0, 0, 412, 124, 21, Muted, TextAlignmentOptions.Center);
            }
            // The score can meet the threshold even when the item cannot be handed over.
            string reason = DeliveryBlocker(result.Blocker);
            string name = present ? LincolnGoods.DisplayName(result.ItemId) : "";
            if (reason.Length > 0)
                name += "\n" + Label("Ineligible", "Не подходит", "Refusé", "No admisible", "納品不可", "不可交货") +
                    " · " + reason;
            candidateName.text = name;
            candidateName.color = reason.Length > 0 ? Warning : ObjectiveText;
            currentScore.text = Label("Current", "Сейчас", "Actuel", "Actual", "現在合計", "当前总分") + " " +
                (present ? result.Total.ToString() : waiting);
            string status = !present ? Label("Pending", "Ожидание", "En attente", "Pendiente", "未判定", "待判定") :
                result.MeetsThreshold ? Label("Met", "Да", "Atteint", "Sí", "達成", "达标") :
                Label("Unmet", "Нет", "Non atteint", "No", "未達成", "未达标");
            scoreResult.text = Label("Target", "Порог", "Seuil", "Meta", "基準", "是否达标") + " · " + status;
            scoreResult.color = !present ? Muted : result.MeetsThreshold ? Note : Warning;
        }

        private static string QuestSubtitle(State st)
        {
            string due = Deadline(st);
            string status = st.accepted || st.completed || st.failed ? LincolnQuests.Status(st) : QuestTag(st, out _);
            if (due.Length > 0) return status + " · " + due;
            if (st.Random) return G009Texts.UI("quest_tab_commissions") + " · " + CommissionCycle();
            return status + " · " + G009Texts.UI("header_loyalty") + " Lv." + st.Rule.MinLoyaltyLevel +
                " · " + Label("Permit", "Лицензия", "Permis", "Licencia", "許可", "许可证") + " " + st.Rule.PermitRequired;
        }

        private void QuestDetail(State st)
        {
            frame.infoTitle.text = st.Title;
            frame.infoSubtitle.text = QuestSubtitle(st);
            bool showScore = !st.Random && st.Rule.BestInClass.Length != 0;
            if (showScore) BuildScorePanel(st);
            else Preview(detail, LincolnQuests.Target(st));

            var body = Body(234, showScore ? 538 : 638);
            string objective = LincolnQuests.Objective(st);
            Paragraph(body, objective, 19, ObjectiveText);
            Paragraph(body, Speech(st), 18, Quote, true);
            string reward = st.Random ? CommissionReward(st) : LincolnQuests.Reward(st);
            Paragraph(body, Label("Reward", "Награда", "Récompense", "Recompensa", "報酬", "报酬") +
                " · " + reward, 18, Note);
            string blocker = st.until > Lincoln.Day() ? LincolnQuests.Wait(st) : LincolnQuests.Block(st);
            if (blocker != objective) Paragraph(body, blocker, 18, Warning);
            if (!showScore)
            {
                Paragraph(body, LincolnQuests.Progress(st), 17, Note);
                if (st.accepted && st.Physical && !st.morning_pickup_due && blocker == null)
                {
                    string help = st.Loan && st.Rule.SameDayReturn ?
                        Label("Return today in person or deposit the registered sample tonight.",
                            "Верните образец сегодня лично или оставьте его на ночь после регистрации.",
                            "Remise en main propre aujourd’hui ou dépôt enregistré ce soir.",
                            "Devuelve hoy la muestra o deposítala esta noche tras registrarla.",
                            "今日中に直接返却するか、登録して今夜預けてください。", "今天内交还原样枪，或登记后在今晚投递。")
                        : G009Texts.UI("quest_dual_track_tip");
                    Paragraph(body, help, 17, Note);
                }
            }
            Paragraph(body, message, 18, Warning);
            EndBody(body);
            bool enabled = CanPerform(st);
            bool split = st.accepted && !st.morning_pickup_due;
            bool loan = split && st.Loan && st.sample != 0;
            int width = loan ? 140 : split ? 212 : 320;
            UseButton(detail, split ? 8 : 64, 798, width, Primary(st, enabled), () => Perform(st), enabled, true);
            if (!split) return;
            UseButton(detail, loan ? 154 : 228, 798, width, G009Texts.UI("quest_btn_abandon"), () =>
            {
                message = null;
                LincolnQuests.Abandon(st);
                Render(false);
            }, true);
            if (loan)
                UseButton(detail, 300, 798, 140, G009Texts.UI("quest_btn_counter_handover"), () =>
                {
                    message = LincolnQuests.InPerson(st) ? null : LincolnQuests.Objective(st);
                    LincolnShop.Invalidate();
                    Render(false);
                }, enabled);
        }
    }
}
