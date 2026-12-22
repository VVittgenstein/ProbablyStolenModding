using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TMPro;
using UnityEngine;
using Host = GunsmithExpansion.G009Data.HostDef;
using Node = GunsmithExpansion.G009Data.SlotNodeDef;

namespace GunsmithExpansion
{
    // All state belongs to the original window. Only render nodes change parents.
    internal static class WeaponNativeWindowUI
    {
        private const int Margin = 6, MinCardW = 58, MaxLabelCardW = 88;
        private const int SiblingGap = 6, BranchGap = 8, VerticalWireGap = 16;
        private const int BandGap = 14, DefaultBandWidth = 332, MaxBandWidth = 460;
        private static readonly int[] BandLimits = { DefaultBandWidth, 390, MaxBandWidth };
        // At 960 x 540, reserve the 21 px header and 448 px for adjacent panels and gaps.
        private const int MinBannerWindowW = 194, MaxRowHeight = 540 - 21, MaxRowWidth = 960 - 448;
        private const int FittedCardW = (MaxBandWidth - 5 * BranchGap) / 6;
        // Two adjacent adapters with four leaves each can share a row on a tall tree.
        private const int DenseCardW = (MaxBandWidth - 7 * SiblingGap) / 8;
        private static readonly ConditionalWeakTable<MachineryPanelRow, State> states =
            new ConditionalWeakTable<MachineryPanelRow, State>();
        private static readonly Vector2 TopLeft = new Vector2(0, 1);

        private sealed class TreeSlotEntry
        {
            internal Node? Node;
            internal string PanelTag;
            internal GameSlotInventory Slot;
            internal int Depth, ParentIndex, SlotW, SlotH, LabelW, CardW, CardH, CardX, CardY;
            internal int SubtreeW, SubtreeH, BandIndex, WireX;
            internal readonly List<ChildRow> Rows = new List<ChildRow>();
            internal int CenterX => CardX + CardW / 2;
            internal readonly List<TreeSlotEntry> Children = new List<TreeSlotEntry>();
            internal Card View;
        }

        private sealed class Card
        {
            internal TreeNodeRender Frame, Title, Intake, SlotAnchor;
        }

        private sealed class OriginalView
        {
            internal TreeNodeRender Parent;
            internal bool Hidden;
            internal string Tooltip;
        }

        private sealed class State
        {
            internal readonly List<TreeSlotEntry> Entries = new List<TreeSlotEntry>();
            internal readonly Dictionary<GameSlotInventory, string> SlotToUid = new Dictionary<GameSlotInventory, string>();
            internal Dictionary<string, GameSlotInventory> UidToSlot = new Dictionary<string, GameSlotInventory>();
            internal readonly Dictionary<GameSlotInventory, OriginalView> Originals = new Dictionary<GameSlotInventory, OriginalView>();
            internal readonly Dictionary<MachineryPanel, bool> PanelHidden = new Dictionary<MachineryPanel, bool>();
            internal List<GameSlotInventory> AllSlots;
            internal GameSlotInventory CompanionSlot;
            internal readonly List<Card> Cards = new List<Card>();
            internal readonly List<TreeNodeRender> Wires = new List<TreeNodeRender>();
            internal readonly List<WireRect> WireRects = new List<WireRect>();
            internal int WireCount, LastW, LastH;
            internal TreeNodeRender VisualRoot, WireLayer, CardLayer, BannerLayer, BannerText, HiddenHost;
            internal bool Dirty = true, Binding, Invalid, Preparing, Rendering;
            internal string LockReason, Notice;
            internal UnityEngine.Localization.Locale Locale;
            internal float ClearNoticeAt;
        }

        internal static bool ShouldManage(GameItem gun)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode || gun == null ||
                gun is GameItemElement element && element.IsDestroyed() || !gun.IsGameItemType("FIREARM") ||
                gun.IsTag("GUN_FRAME_TAG") || !WeaponModdingUI.IsModdable(gun) ||
                gun.contentWindow == null || gun.contentWindow.isLocked ||
                !(gun.contentWindow.childElement is MachineryPanelRow)) return false;
            return G009Data.TryGetHost(gun.identifier, out var host) && host.Moddable &&
                Mounting.HasExclusiveSlotControl(gun);
        }

        private static GameItem Owner(PixelWindow window)
        {
            var items = window?.parentItems;
            if (items == null || items.Count == 0) return null;
            var gun = items[0];
            return gun?.contentWindow == window ? gun : null;
        }

        private static State GetState(MachineryPanelRow row) => states.GetValue(row, key => new State());

        private static void ClaimPanels(MachineryPanelRow row, State state)
        {
            var panels = row?.Panels;
            if (panels == null) return;
            foreach (var panel in panels)
                if (panel != null && !state.PanelHidden.ContainsKey(panel))
                    state.PanelHidden.Add(panel, panel.isHidden);
            // Mark the custom layout before validation or open callbacks. Keep the shared intakes visible.
            var marker = row?.GetPanel("mech_gun_tag_special3");
            if (marker != null && !marker.isHidden) ModReflect.Set(marker, "isHidden", true);
        }

        private static void Visit(Host host, Node node, int depth, int parentIndex,
            Dictionary<string, string> codes, HashSet<string> activeSet, List<TreeSlotEntry> entries)
        {
            if (node.AllowedCodes == null || node.AllowedCodes.Length == 0 || !activeSet.Remove(node.SlotUid)) return;
            int index = entries.Count;
            entries.Add(new TreeSlotEntry { Node = node, Depth = depth, ParentIndex = parentIndex });
            if (codes.TryGetValue(node.SlotUid, out var code) &&
                Fittings.TryGetChildSlots(host, node.SlotUid + "|" + code, out var children))
                foreach (var child in children) Visit(host, child, depth + 1, index, codes, activeSet, entries);
        }

        private static void Bind(State state, TreeSlotEntry entry, GameSlotInventory slot)
        {
            entry.Slot = slot;
            state.SlotToUid.Add(slot, entry.Node.Value.SlotUid);
            state.UidToSlot.Add(entry.Node.Value.SlotUid, slot);
        }

        internal static void EnsureBindings(GameItem gun)
        {
            if (!ShouldManage(gun)) return;
            var row = (MachineryPanelRow)gun.contentWindow.childElement;
            var state = GetState(row);
            ClaimPanels(row, state);
            if (Mounting.IsMoving(gun) || !state.Dirty || state.Binding) return;
            state.Binding = true;
            try
            {
                G009Data.TryGetHost(gun.identifier, out var host);
                var mounted = Mounting.ResolveTree(gun, !SaveManager.IsDecoding, out var rejected);
                var codes = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var pair in mounted)
                    if (Mounting.TryGetPartCode(pair.Value, out var code)) codes.Add(pair.Key, code);
                var activeSet = new HashSet<string>(StringComparer.Ordinal);
                foreach (var node in Mounting.GetActiveSlotNodes(host, codes))
                    if (node.AllowedCodes != null && node.AllowedCodes.Length != 0) activeSet.Add(node.SlotUid);
                state.Entries.Clear();
                foreach (var root in Fittings.GetRootSlots(host)) Visit(host, root, 0, -1, codes, activeSet, state.Entries);
                state.Invalid = rejected.Count != 0 || activeSet.Count != 0;
                AssignSlots(state, mounted, Mounting.Backing(gun), host, gun);
                state.Dirty = false;
            }
            finally { state.Binding = false; }
        }

        private static void AssignSlots(State state, Dictionary<string, GameItem> mounted,
            List<GameSlotInventory> allSlots, Host host, GameItem gun)
        {
            state.AllSlots = allSlots;
            bool companion = Mounting.TryGetCompanionSlot(gun, out var companionSlot, out var companionPanelTag);
            state.CompanionSlot = companionSlot;
            var previous = state.UidToSlot;
            state.UidToSlot = new Dictionary<string, GameSlotInventory>(StringComparer.Ordinal);
            state.SlotToUid.Clear();

            // Occupied slots keep their items. Reserve all surviving empty bindings before
            // assigning a newly expanded branch, even when the branch precedes a sibling.
            foreach (var entry in state.Entries)
            {
                if (!mounted.TryGetValue(entry.Node.Value.SlotUid, out var part)) continue;
                if (part.parentInventory is GameSlotInventory slot && slot != companionSlot && allSlots.Contains(slot) &&
                    slot.childItem == part && !state.SlotToUid.ContainsKey(slot)) Bind(state, entry, slot);
                else state.Invalid = true;
            }
            // Reserve all available native positions before using a fallback for any one role.
            if (!host.IsEcosystem)
                foreach (var entry in state.Entries)
                {
                    if (entry.Slot != null) continue;
                    int index = Mounting.LegacySlotIndex(entry.Node.Value.SlotUid);
                    if (index < 0 || index >= allSlots.Count) continue;
                    var preferred = allSlots[index];
                    if (preferred != companionSlot && preferred.childItem == null && !state.SlotToUid.ContainsKey(preferred))
                        Bind(state, entry, preferred);
                }
            foreach (var entry in state.Entries)
                if (entry.Slot == null && previous.TryGetValue(entry.Node.Value.SlotUid, out var prevSlot) && prevSlot != companionSlot &&
                    allSlots.Contains(prevSlot) && prevSlot.childItem == null && !state.SlotToUid.ContainsKey(prevSlot))
                    Bind(state, entry, prevSlot);
            foreach (var entry in state.Entries)
            {
                if (entry.Slot != null) continue;
                var free = allSlots.Find(slot => slot != companionSlot && slot.childItem == null && !state.SlotToUid.ContainsKey(slot));
                if (free != null) Bind(state, entry, free);
                else state.Invalid = true;
            }
            if (companion)
                state.Entries.Add(new TreeSlotEntry { Node = null, Slot = companionSlot, PanelTag = companionPanelTag,
                    Depth = 0, ParentIndex = -1 });
        }

        internal static bool TryGetBoundSlotUid(GameItem gun, GameSlotInventory slot, out string uid)
        {
            uid = null;
            EnsureBindings(gun);
            return slot != null && gun?.contentWindow?.childElement is MachineryPanelRow row &&
                states.TryGetValue(row, out var state) && !state.Dirty && !state.Invalid &&
                state.SlotToUid.TryGetValue(slot, out uid);
        }

        internal static GameSlotInventory GetBoundSlot(GameItem gun, string uid)
        {
            EnsureBindings(gun);
            var state = GetState((MachineryPanelRow)gun.contentWindow.childElement);
            return !state.Dirty && !state.Invalid && state.UidToSlot.TryGetValue(uid, out var slot) ? slot : null;
        }

        internal static void PrepareForOpen(GameItem gun)
        {
            if (!ShouldManage(gun)) return;
            var row = (MachineryPanelRow)gun.contentWindow.childElement;
            var state = GetState(row);
            ClaimPanels(row, state);
            if (SaveManager.IsDecoding || Mounting.IsMoving(gun) || state.Preparing || state.Rendering || state.Binding) return;
            state.Preparing = true;
            try
            {
                state.Dirty = true;
                EnsureBindings(gun);
                row.Validate();
                // The parent also validates its child. Reuse the dimensions just calculated.
                state.Rendering = true;
                try { gun.contentWindow.Validate(); }
                finally { state.Rendering = false; }
                CheckBounds(gun.contentWindow, state);
            }
            finally { state.Preparing = false; }
        }

        internal static void NotifyGunChanged(GameItem gun)
        {
            if (SaveManager.IsDecoding || gun?.contentWindow == null ||
                !(gun.contentWindow.childElement is MachineryPanelRow row)) return;
            if (!ShouldManage(gun))
            {
                if (states.TryGetValue(row, out var old) && old.VisualRoot != null) row.Validate();
                return;
            }
            var state = GetState(row);
            state.Dirty = true;
            if (state.Binding || state.Rendering || Mounting.IsMoving(gun)) return;
            if (gun.contentWindow.IsVisible() || state.VisualRoot != null) PrepareForOpen(gun);
            else EnsureBindings(gun);
        }

        internal static void ShowNotice(GameItem gun, string text)
        {
            if (!ShouldManage(gun)) return;
            var row = (MachineryPanelRow)gun.contentWindow.childElement;
            var state = GetState(row);
            if (state.Notice == null && text == null) return;
            state.Notice = text;
            state.ClearNoticeAt = string.IsNullOrEmpty(text) ? 0 : Time.unscaledTime + 3f;
            if (gun.contentWindow.IsVisible()) row.Validate();
        }

        internal static void Poll(GameItem gun)
        {
            if (gun?.contentWindow == null || !gun.contentWindow.IsVisible() ||
                !(gun.contentWindow.childElement is MachineryPanelRow row) || !states.TryGetValue(row, out var state)) return;
            if (!ShouldManage(gun)) { row.Validate(); return; }
            if (state.LockReason != WeaponModdingUI.GetLockReason(gun, state.Invalid) ||
                state.ClearNoticeAt > 0 && Time.unscaledTime >= state.ClearNoticeAt ||
                state.Locale != ModHelper.GetCurrentLocale()) row.Validate();
            CheckBounds(gun.contentWindow, state);
        }

        private static void CheckBounds(PixelWindow window, State state)
        {
            if (!window.IsVisible() || state.LastW == window.widthPixels && state.LastH == window.heightPixels) return;
            state.LastW = window.widthPixels;
            state.LastH = window.heightPixels;
            window.FixBounds();
        }

        private static TreeNodeRender Layer(TreeNodeRender parent, string name)
        {
            var node = TreeNodeRender.Instantiate().SetParent(parent);
            node.gameObject.name = name;
            node.image.enabled = false;
            node.image.raycastTarget = false;
            return node;
        }

        private static TreeNodeRender Label(TreeNodeRender parent, int size)
        {
            var node = TreeNodeRender.InstantiateText().SetParent(parent);
            MachineryStyle.InitText(node, size, MachineryStyle.LABEL_TEXT, HorizontalAlignmentOptions.Center, false);
            node.text.raycastTarget = false;
            return node;
        }

        private static void InitLayers(State state, MachineryPanelRow row, GameItem gun)
        {
            if (state.VisualRoot == null)
            {
                state.VisualRoot = Layer(row.inner, "GseNativeTreeRoot");
                state.WireLayer = Layer(state.VisualRoot, "WireLayer");
                state.CardLayer = Layer(state.VisualRoot, "CardLayer");
                state.BannerLayer = Layer(state.VisualRoot, "BannerLayer");
                state.BannerText = Label(state.BannerLayer, 11);
                state.BannerText.text.enableWordWrapping = true;
                state.BannerText.text.overflowMode = TextOverflowModes.Ellipsis;
                state.BannerText.text.color = Color.white;
                state.HiddenHost = Layer(state.VisualRoot, "HiddenHost");
                state.HiddenHost.gameObject.SetActive(false);
                state.VisualRoot.gameObject.AddComponent<NativeGunWindowWatcher>().Gun = gun;
            }
            state.VisualRoot.gameObject.SetActive(true);
            foreach (var slot in state.AllSlots)
            {
                if (!state.Originals.ContainsKey(slot))
                    state.Originals.Add(slot, new OriginalView {
                        Parent = slot.handler.parent, Hidden = slot.isHidden,
                        Tooltip = ModReflect.Get<string>(slot, "tooltipName")
                    });
                if (state.SlotToUid.ContainsKey(slot) || slot == state.CompanionSlot) continue;
                if (slot.childItem == null && !slot.isHidden) ModReflect.Set(slot, "isHidden", true);
                if (slot.handler.parent != state.HiddenHost) slot.handler.SetParent(state.HiddenHost);
                slot.handler.gameObject.SetActive(false);
            }
        }

        private static void RestorePanels(MachineryPanelRow row, State state, TreeNodeRender separatorHost)
        {
            if (state.PanelHidden.Count != 0)
            {
                foreach (var pair in state.PanelHidden)
                {
                    ModReflect.Set(pair.Key, "isHidden", pair.Value);
                    if (pair.Key.handler != null) pair.Key.handler.gameObject.SetActive(!pair.Value);
                }
                state.PanelHidden.Clear();
                state.Dirty = true;
            }
            if (state.VisualRoot != null)
            {
                if (!state.VisualRoot.gameObject.activeSelf) return;
                state.VisualRoot.gameObject.SetActive(false);
            }
            else if (!state.Rendering) return;
            foreach (var pair in state.Originals)
            {
                var slot = pair.Key;
                var original = pair.Value;
                if (slot.handler == null || original.Parent == null) continue;
                slot.handler.SetParent(original.Parent);
                slot.SetTooltipName(original.Tooltip);
                ModReflect.Set(slot, "isHidden", original.Hidden);
                slot.handler.gameObject.SetActive(!original.Hidden);
            }
            foreach (var panel in row.Panels)
                if (panel?.handler != null) panel.handler.gameObject.SetActive(!panel.isHidden);
            if (separatorHost != null) separatorHost.gameObject.SetActive(true);
            state.Originals.Clear();
            state.Dirty = true;
        }

        private static Card NewCard(State state)
        {
            var frame = Layer(state.CardLayer, "SlotCard");
            MachineryStyle.SetSliced(frame, MachineryStyle.BevelFrame);
            var intake = Layer(frame, "Intake");
            MachineryStyle.SetSliced(intake, MachineryStyle.Intake);
            return new Card { Frame = frame, Title = Label(frame, 10), Intake = intake,
                SlotAnchor = Layer(frame, "SlotAnchor") };
        }

        private sealed class Band
        {
            internal readonly List<TreeSlotEntry> Roots = new List<TreeSlotEntry>();
            internal int Width, Height, TopY, RuleY;
            internal bool HasExternal;
        }

        private sealed class TreeLayout
        {
            internal readonly List<Band> Bands = new List<Band>();
            internal int BandLimit;
            internal int Width, Height, ContentLeft, BannerX, BannerH;
        }

        private static int CardWidth(TreeSlotEntry entry, int labelLimit)
        {
            int intakeW = entry.SlotW + 8;
            int rawW = Math.Max(Math.Min(MinCardW, labelLimit), Math.Max(intakeW + 8, Math.Min(labelLimit, entry.LabelW + 8)));
            // Even widths and gaps keep card and subtree centers on integer coordinates.
            return (rawW + 1) & ~1;
        }

        private static void MeasureCard(TreeSlotEntry entry, int slotW, int slotH, int labelW)
        {
            entry.SlotW = Math.Max(16, slotW);
            entry.SlotH = Math.Max(16, slotH);
            entry.LabelW = labelW;
            entry.CardW = CardWidth(entry, MaxLabelCardW);
            entry.CardH = 16 + (entry.SlotH + 8) + 4;
        }

        private static void Measure(State state, TMP_FontAsset font)
        {
            int used = 0;
            foreach (var entry in state.Entries)
            {
                var slot = entry.Slot;
                if (slot == null)
                {
                    entry.View = null;
                    entry.CardW = entry.CardH = 0;
                    continue;
                }
                if (used == state.Cards.Count) state.Cards.Add(NewCard(state));
                var card = entry.View = state.Cards[used++];
                card.Frame.gameObject.SetActive(true);
                if (slot.handler.parent != card.SlotAnchor) slot.handler.SetParent(card.SlotAnchor);
                string title = entry.Node.HasValue ? WeaponModdingUI.GetLocalizedSlotTitle(entry.Node.Value) :
                    LocHelper.GetLocalizedMechanic(entry.PanelTag);
                // A pooled title can still have the fitted size of its previous text.
                var label = card.Title.text;
                if (font != null) label.font = font;
                label.enableWordWrapping = false;
                label.enableAutoSizing = false;
                label.fontSize = 10f;
                label.overflowMode = TextOverflowModes.Ellipsis;
                label.text = (entry.Depth + 1).ToString() + " " + title;
                int labelW = MachineryStyle.TextWidth(card.Title);
                slot.SetTooltipName(title);
                slot.SetMachineryStyle();
                if (slot.isHidden) ModReflect.Set(slot, "isHidden", false);
                slot.handler.gameObject.SetActive(true);
                slot.Validate();
                MeasureCard(entry, slot.widthPixels, slot.heightPixels, labelW);
            }
            for (int i = used; i < state.Cards.Count; ++i) state.Cards[i].Frame.gameObject.SetActive(false);
        }

        private sealed class ChildRow
        {
            internal int Width, Height;
            internal readonly List<TreeSlotEntry> Children = new List<TreeSlotEntry>();
        }

        private static void MeasureSubtree(TreeSlotEntry entry)
        {
            entry.Rows.Clear();
            entry.SubtreeW = entry.CardW;
            entry.SubtreeH = entry.CardH;
            ChildRow row = null;
            foreach (var child in entry.Children)
            {
                MeasureSubtree(child);
                if (row == null || row.Children.Count == 4 || row.Width + SiblingGap + child.SubtreeW > MaxBandWidth)
                {
                    row = new ChildRow();
                    entry.Rows.Add(row);
                }
                if (row.Children.Count > 0) row.Width += SiblingGap;
                row.Children.Add(child);
                row.Width += child.SubtreeW;
                row.Height = Math.Max(row.Height, child.SubtreeH);
            }
            // A wrapped branch has its own left margin for the line between rows.
            int gutter = entry.Rows.Count > 1 ? BranchGap : 0;
            foreach (var line in entry.Rows)
            {
                entry.SubtreeW = Math.Max(entry.SubtreeW, line.Width + gutter);
                entry.SubtreeH += VerticalWireGap + line.Height;
            }
        }

        private static bool IsAuxRoot(TreeSlotEntry root) => !root.Node.HasValue || root.Node.Value.IsInternal;

        private static TreeLayout PackBands(List<TreeSlotEntry> entries, int minTotalW, int bandLimit)
        {
            // Keep indices from Visit intact even if a physical slot is unavailable.
            var roots = new List<TreeSlotEntry>();
            foreach (var entry in entries) entry.Children.Clear();
            foreach (var entry in entries)
            {
                if (entry.CardW == 0) continue;
                int index = entry.ParentIndex;
                if (index >= 0 && index < entries.Count && entries[index].CardW > 0)
                    entries[index].Children.Add(entry);
                else roots.Add(entry);
            }
            foreach (var root in roots) MeasureSubtree(root);

            var layout = new TreeLayout { BandLimit = bandLimit };
            Band band = null;
            int maxBandW = 0;
            for (int i = 0; i < roots.Count; ++i)
            {
                var root = roots[i];
                bool aux = IsAuxRoot(root);
                bool wrap = band == null || band.Width + BranchGap + root.SubtreeW > bandLimit;
                if (!wrap && band.HasExternal && aux)
                {
                    // Move the entire auxiliary tail together when it would split across bands.
                    int tailEndW = band.Width;
                    for (int j = i; j < roots.Count; ++j) tailEndW += BranchGap + roots[j].SubtreeW;
                    wrap = tailEndW > bandLimit;
                }
                if (wrap)
                {
                    band = new Band();
                    layout.Bands.Add(band);
                }
                if (band.Roots.Count > 0) band.Width += BranchGap;
                band.Roots.Add(root);
                band.HasExternal |= !aux;
                band.Width += root.SubtreeW;
                band.Height = Math.Max(band.Height, root.SubtreeH);
                maxBandW = Math.Max(maxBandW, band.Width);
            }
            layout.Width = Math.Max(minTotalW, Margin * 2 + Math.Max(MinCardW, maxBandW));
            layout.ContentLeft = (layout.Width - maxBandW) / 2;
            return layout;
        }

        private static void PlaceSubtree(TreeSlotEntry entry, int left, int top, int bandIndex)
        {
            entry.BandIndex = bandIndex;
            entry.CardX = left + (entry.SubtreeW - entry.CardW) / 2;
            entry.CardY = top;
            int gutter = entry.Rows.Count > 1 ? BranchGap : 0;
            entry.WireX = left + gutter / 2;
            int childY = top + entry.CardH + VerticalWireGap;
            foreach (var row in entry.Rows)
            {
                int childX = left + (entry.SubtreeW + gutter - row.Width) / 2;
                foreach (var child in row.Children)
                {
                    PlaceSubtree(child, childX, childY, bandIndex);
                    childX += child.SubtreeW + SiblingGap;
                }
                childY += row.Height + VerticalWireGap;
            }
        }

        private static TreeLayout ComputeLayout(List<TreeSlotEntry> entries, Func<int, int> measureBanner)
        {
            int minTotalW = measureBanner == null ? 0 : MinBannerWindowW;
            TreeLayout layout = null;
            for (int pass = 0; pass < 3; ++pass)
            {
                // Exhaust the natural widths before fitting titles. Preserve intake space and LabelW.
                if (pass > 0)
                {
                    int limit = pass == 1 ? FittedCardW : DenseCardW;
                    foreach (var entry in entries)
                        if (entry.CardW > limit) entry.CardW = CardWidth(entry, limit);
                }
                foreach (int bandLimit in BandLimits)
                {
                    layout = PackBands(entries, minTotalW, bandLimit);
                    PlaceBands(layout, measureBanner);
                    if (layout.Height <= MaxRowHeight && layout.Width <= MaxRowWidth) return layout;
                }
            }
            return layout;
        }

        // Reflow the warning only after packing determines its available text width.
        private static void PlaceBands(TreeLayout layout, Func<int, int> measureBanner)
        {
            int y = Margin;
            layout.BannerX = Margin;
            if (measureBanner != null)
            {
                layout.BannerH = measureBanner(layout.Width - 2 * Margin);
                int height = Margin * 3 + layout.BannerH + Math.Max(0, layout.Bands.Count - 1) * BandGap;
                foreach (var band in layout.Bands) height += band.Height;
                // A deep tree can fill the 540 px canvas including the 21 px window header.
                // In that case use clear space beside the first band for the warning.
                if (height > MaxRowHeight && layout.Bands.Count > 0)
                {
                    int sideX = layout.ContentLeft + layout.Bands[0].Width + BranchGap;
                    int sideW = layout.Width - Margin - sideX;
                    if (sideW >= MinBannerWindowW - 2 * Margin)
                    {
                        int sideH = measureBanner(sideW);
                        if (sideH <= layout.Bands[0].Height)
                        {
                            layout.BannerX = sideX;
                            layout.BannerH = sideH;
                        }
                    }
                }
                if (layout.BannerX == Margin) y += layout.BannerH + Margin;
            }
            for (int i = 0; i < layout.Bands.Count; ++i)
            {
                var band = layout.Bands[i];
                if (i > 0) y += BandGap;
                band.TopY = y;
                band.RuleY = i == 0 ? -1 : y - BandGap + BandGap / 2;
                int x = layout.ContentLeft;
                foreach (var root in band.Roots)
                {
                    PlaceSubtree(root, x, y, i);
                    x += root.SubtreeW + BranchGap;
                }
                y += band.Height;
            }
            layout.Height = y + Margin;
        }

        private static void PlaceCard(TreeSlotEntry entry)
        {
            var card = entry.View;
            MachineryStyle.Place(card.Frame, entry.CardX, entry.CardY, entry.CardW, entry.CardH);
            MachineryStyle.Place(card.Title, 3, 1, entry.CardW - 6, 15);
            var label = card.Title.text;
            if (entry.LabelW > entry.CardW - 6)
            {
                label.fontSizeMin = 7f;
                label.fontSizeMax = 10f;
                label.enableAutoSizing = true;
            }
            else
            {
                label.enableAutoSizing = false;
                label.fontSize = 10f;
            }
            int intakeW = entry.SlotW + 8, intakeH = entry.SlotH + 8;
            int intakeX = (entry.CardW - intakeW) / 2;
            MachineryStyle.Place(card.Intake, intakeX, 16, intakeW, intakeH);
            MachineryStyle.Place(card.SlotAnchor, intakeX + 4, 20, entry.SlotW, entry.SlotH);
            var rect = entry.Slot.handler.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = TopLeft;
            rect.anchoredPosition = Vector2.zero;
        }

        private static Color Hex(int rgb)
        {
            return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        }

        private static void Block(State state, int x, int y, int w, int h, Color color)
        {
            if (state.WireCount == state.Wires.Count) state.Wires.Add(Layer(state.WireLayer, "Wire"));
            var node = state.Wires[state.WireCount++];
            node.gameObject.SetActive(true);
            MachineryStyle.SetFlat(node, color);
            node.image.raycastTarget = false;
            MachineryStyle.Place(node, x, y, w, h);
        }

        private readonly struct WireRect
        {
            internal readonly int X, Y, W, H;
            internal readonly int? Rgb; // A null color selects the native machinery rule.

            internal WireRect(int x, int y, int w, int h) : this(x, y, w, h, null, 0, y, y + h) { }

            internal WireRect(int x, int y, int w, int h, int? rgb, int pad, int startY, int childY)
            {
                int top = Math.Max(startY, y - pad);
                int bottom = Math.Min(childY, y + h + pad);
                X = x - pad;
                Y = top;
                W = w + 2 * pad;
                H = bottom - top;
                Rgb = rgb;
            }
        }

        private static void ArrowDown(List<WireRect> wires, int cx, int startY, int childY, int rgb, int pad)
        {
            wires.Add(new WireRect(cx - 3, childY - 5, 6, 2, rgb, pad, startY, childY));
            wires.Add(new WireRect(cx - 2, childY - 3, 4, 2, rgb, pad, startY, childY));
            wires.Add(new WireRect(cx - 1, childY - 1, 2, 1, rgb, pad, startY, childY));
        }

        private static void Wires(List<TreeSlotEntry> entries, List<WireRect> wires, bool locked, bool backing)
        {
            int pad = backing ? 1 : 0;
            foreach (var parent in entries)
            {
                var rows = parent.Rows;
                if (rows.Count == 0) continue;
                int rgb = backing ? 0x14181f : locked ? 0xa14939 : parent.Depth == 0 ? 0x73b0cc : 0xdba873;
                int startX = parent.CenterX, startY = parent.CardY + parent.CardH;
                int endY = rows[0].Children[0].CardY;
                wires.Add(new WireRect(startX - 2, startY, 4, 2, rgb, pad, startY, endY));
                if (parent.Children.Count == 1)
                {
                    wires.Add(new WireRect(startX - 1, startY, 2, endY - startY - 2, rgb, pad, startY, endY));
                    ArrowDown(wires, startX, startY, endY, rgb, pad);
                    continue;
                }

                int midY = startY + 6;
                wires.Add(new WireRect(startX - 1, startY, 2, midY - startY + 2, rgb, pad, startY, endY));
                if (rows.Count > 1)
                {
                    int lastY = rows[rows.Count - 1].Children[0].CardY;
                    wires.Add(new WireRect(parent.WireX - 1, midY, 2, lastY - endY + 2, rgb, pad, startY, lastY));
                }
                foreach (var row in rows)
                {
                    var children = row.Children;
                    int bottom = children[0].CardY;
                    int y = bottom - VerticalWireGap + 6;
                    int left = rows.Count > 1 ? parent.WireX : Math.Min(startX, children[0].CenterX);
                    int right = children[children.Count - 1].CenterX;
                    if (row == rows[0]) right = Math.Max(startX, right);
                    wires.Add(new WireRect(left - 1, y, right - left + 2, 2, rgb, pad, startY, bottom));
                    foreach (var child in children)
                    {
                        wires.Add(new WireRect(child.CenterX - 1, y, 2, bottom - y - 2, rgb, pad, startY, bottom));
                        ArrowDown(wires, child.CenterX, startY, bottom, rgb, pad);
                    }
                }
            }
        }

        private static void BuildWires(TreeLayout layout, List<TreeSlotEntry> entries, bool locked, List<WireRect> wires)
        {
            wires.Clear();
            foreach (var band in layout.Bands)
                if (band.RuleY >= 0)
                    wires.Add(new WireRect(Margin, band.RuleY, layout.Width - Margin * 2, 1));
            Wires(entries, wires, locked, true);
            Wires(entries, wires, locked, false);
        }

        private static void Layout(State state, GameItem gun, MachineryPanelRow row, PixelWindow window)
        {
            InitLayers(state, row, gun);
            var locale = ModHelper.GetCurrentLocale();
            state.Locale = locale;
            var font = FontLoader.Instance?.GetFontByRole(FontLoader.FontRole.Noto_Sans, locale);
            state.LockReason = WeaponModdingUI.GetLockReason(gun, state.Invalid);
            if (state.ClearNoticeAt > 0 && Time.unscaledTime >= state.ClearNoticeAt)
            {
                state.Notice = null;
                state.ClearNoticeAt = 0;
            }
            Measure(state, font);
            string banner = state.LockReason ?? state.Notice;
            bool hasBanner = !string.IsNullOrEmpty(banner);
            state.BannerLayer.gameObject.SetActive(hasBanner);
            Func<int, int> measureBanner = null;
            if (hasBanner)
            {
                var text = state.BannerText.text;
                if (font != null) text.font = font;
                text.text = banner;
                measureBanner = width => Math.Max(20, Mathf.CeilToInt(text.GetPreferredValues(banner, width - 10, 1000).y) + 8);
            }
            var layout = ComputeLayout(state.Entries, measureBanner);
            int totalW = layout.Width, totalH = layout.Height;
            if (hasBanner)
            {
                int width = totalW - layout.BannerX - Margin, bannerH = layout.BannerH;
                MachineryStyle.SetFlat(state.BannerLayer, Hex(0xa14939));
                MachineryStyle.Place(state.BannerLayer, layout.BannerX, Margin, width, bannerH);
                MachineryStyle.Place(state.BannerText, 5, 2, width - 10, bannerH - 4);
            }

            foreach (var entry in state.Entries)
                if (entry.View != null) PlaceCard(entry);
            BuildWires(layout, state.Entries, state.LockReason != null, state.WireRects);
            state.WireCount = 0;
            foreach (var wire in state.WireRects)
                Block(state, wire.X, wire.Y, wire.W, wire.H, wire.Rgb.HasValue ? Hex(wire.Rgb.Value) : MachineryStyle.RULE);
            for (int i = state.WireCount; i < state.Wires.Count; ++i) state.Wires[i].gameObject.SetActive(false);
            ModReflect.Set(row, "widthPixels", totalW);
            ModReflect.Set(row, "heightPixels", totalH);
            MachineryStyle.Place(row.inner, 0, 0, totalW, totalH);
            MachineryStyle.Place(state.VisualRoot, 0, 0, totalW, totalH);
            MachineryStyle.Place(state.WireLayer, 0, 0, totalW, totalH);
            MachineryStyle.Place(state.CardLayer, 0, 0, totalW, totalH);
            var parentStorage = row.handler?.parent?.FindParentElement<GraphNodeStorage>();
            if (parentStorage != null) parentStorage.Validate();
            CheckBounds(window, state);
        }

        [HarmonyPatch(typeof(MachineryPanelRow), nameof(MachineryPanelRow.Validate))]
        private static class RowPatch
        {
            [HarmonyPriority(Priority.First)]
            private static bool Prefix(MachineryPanelRow __instance, TreeNodeRender ___separatorHost,
                List<RectInt> ___emptyAreas, ref bool ___validateLock)
            {
                var window = __instance.parent as PixelWindow ?? __instance.handler?.FindParentWindow();
                var gun = Owner(window);
                if (window == null || window.childElement != __instance || !ShouldManage(gun))
                {
                    if (states.TryGetValue(__instance, out var previous)) RestorePanels(__instance, previous, ___separatorHost);
                    return true;
                }
                var state = GetState(__instance);
                ClaimPanels(__instance, state);
                if (SaveManager.IsDecoding || ___validateLock || Mounting.IsMoving(gun) || state.Binding || state.Rendering)
                    return false;
                // Defer allocation for closed guns during creation and store population.
                if (!state.Preparing && state.VisualRoot == null && !window.IsVisible()) return false;
                ___validateLock = true;
                state.Rendering = true;
                try
                {
                    EnsureBindings(gun);
                    foreach (var panel in __instance.Panels) panel.handler.gameObject.SetActive(false);
                    if (___separatorHost != null) ___separatorHost.gameObject.SetActive(false);
                    ___emptyAreas?.Clear();
                    Layout(state, gun, __instance, window);
                    return false;
                }
                catch (Exception ex)
                {
                    RestorePanels(__instance, state, ___separatorHost);
                    GunsmithMod.Warn("Native gun window: " + ex.Message);
                    return true;
                }
                finally
                {
                    state.Rendering = false;
                    ___validateLock = false;
                }
            }
        }

        // Show(Vector2, bool) delegates to the three-argument overload.
        private static void PrepareWindow(PixelWindow window)
        {
            if (!(window.childElement is MachineryPanelRow)) return;
            var gun = Owner(window);
            if (ShouldManage(gun)) PrepareForOpen(gun);
        }

        [HarmonyPatch(typeof(PixelWindow), nameof(PixelWindow.Show), new Type[0])]
        private static class ShowPatch
        {
            private static void Prefix(PixelWindow __instance) => PrepareWindow(__instance);
        }

        [HarmonyPatch(typeof(PixelWindow), nameof(PixelWindow.Show), new[] { typeof(Vector2), typeof(Vector2), typeof(bool) })]
        private static class ShowAtPatch
        {
            private static void Prefix(PixelWindow __instance) => PrepareWindow(__instance);
        }

        // The native preview checks only the gun's current footprint. For bound slots the
        // transaction validates the completed build and can move it to a different owned grid.
        [HarmonyPatch(typeof(GameInventory), nameof(GameInventory.CheckAcceptParentShapeStateModifier))]
        private static class GrowthPatch
        {
            private static void Postfix(GameInventory __instance, GameItem __0, SlotMarker __1, ref bool __result)
            {
                if (__result || !(__instance is GameSlotInventory slot) || __1?.inventory != slot || SaveManager.IsDecoding) return;
                var gun = slot.GetParentItem();
                if (ShouldManage(gun) && (gun.parentInventory is GameGridInventory ||
                    gun.parentInventory is GameGridScrollableInventory) && Mounting.CanEnterSlot(gun, __0, slot))
                    __result = true;
            }
        }

        private static GameItem openingManagedGun;

        [HarmonyPatch(typeof(WeaponModdingUI), nameof(WeaponModdingUI.Open))]
        private static class OpenScopePatch
        {
            [HarmonyPriority(Priority.First)]
            private static void Prefix(GameItem item)
            {
                openingManagedGun = ShouldManage(item) && WeaponModdingUI.CanOpen(item) ? item : null;
            }

            private static void Postfix() { openingManagedGun = null; }
            private static void Finalizer() { openingManagedGun = null; }
        }

        [HarmonyPatch(typeof(GameItem), nameof(GameItem.CloseContentWindow))]
        private static class KeepWindowPatch
        {
            private static bool Prefix(GameItem __instance)
            {
                return __instance == null || __instance != openingManagedGun;
            }
        }

        private static bool ManagedSlot(GameInventory inventory)
        {
            return inventory is GameSlotInventory slot && ShouldManage(slot.GetParentItem());
        }

        [HarmonyPatch(typeof(ItemMultiSelectHandler), "IsBandSource")]
        private static class BandSourcePatch
        {
            private static void Postfix(GameInventory inventory, ref bool __result)
            {
                if (__result && (WeaponModdingUI.IsOpen || ManagedSlot(inventory))) __result = false;
            }
        }

        [HarmonyPatch(typeof(ItemMultiSelectHandler), "ComputeBandItems")]
        private static class BandItemsPatch
        {
            private static void Postfix(List<GameItemElement> __result)
            {
                if (__result == null) return;
                if (WeaponModdingUI.IsOpen) __result.Clear();
                else __result.RemoveAll(item => item != null && ManagedSlot(item.parentInventory));
            }
        }

        [HarmonyPatch(typeof(ItemMultiSelectHandler), "CommitPrecisePlacement")]
        private static class PrecisePlacementPatch
        {
            private static bool Prefix(ItemMultiSelectHandler __instance, GameInventory inventory, int deltaX, int deltaY,
                List<GameItemElement> ___selectedItems)
            {
                bool managedTo = ManagedSlot(inventory);
                bool managedFrom = false;
                GameItemElement singleItem = null;
                int count = 0;
                if (___selectedItems != null)
                    foreach (var item in ___selectedItems)
                    {
                        if (item == null || item.IsDestroyed()) continue;
                        ++count;
                        singleItem = item;
                        if (ManagedSlot(item.parentInventory)) managedFrom = true;
                    }
                if (!managedFrom && !managedTo) return true;

                // EndGroupDrag restores ghosts and clears the selection after this call.
                if (count != 1 || inventory == null || WeaponModdingUI.IsOpen) return false;
                var fromSlot = singleItem.parentInventory as GameSlotInventory;
                var toSlot = inventory as GameSlotInventory;
                var fromGun = managedFrom ? fromSlot.GetParentItem() : null;
                var toGun = managedTo ? toSlot.GetParentItem() : null;
                if (Mounting.IsCompanionSlot(fromGun, fromSlot)) managedFrom = false;
                if (Mounting.IsCompanionSlot(toGun, toSlot)) managedTo = false;
                // A tree branch cannot move directly into or out of an independent intake.
                if (fromGun != null && !managedFrom && managedTo || toGun != null && !managedTo && managedFrom)
                    return false;
                try
                {
                    var shape = ModReflect.Call(__instance, "FormationShape", singleItem, deltaX, deltaY) as GridShape;
                    if (shape == null) return false;
                    if (!managedFrom && !managedTo)
                    {
                        // A stale selection can still contain a companion. Rebuild its native marker
                        // so both the slot delegate and the normal single-drop lock checks run.
                        if (singleItem.parentInventory == inventory || singleItem.unitCount != 1 ||
                            !singleItem.MayRemove() || !GeneralHelper.MayPlayerInsertInto(inventory)) return false;
                        var native = inventory.TryInventorySlot(singleItem, shape, singleItem.modifiedState);
                        if (native != null && native.item == singleItem && native.inventory == inventory &&
                            native.targetItem == null && native.numTransfer == 1) native.TryAcceptOnce(1);
                        return false;
                    }
                    var marker = new SlotMarker { item = singleItem, inventory = inventory,
                        itemGridShape = shape, numTransfer = singleItem.unitCount };
                    TryDrop(marker, fromGun, toGun);
                }
                catch (Exception ex) { GunsmithMod.Warn("Gun precise placement: " + ex.Message); }
                return false;
            }
        }

        private static bool TryDrop(SlotMarker marker, GameItem fromGun, GameItem toGun)
        {
            bool moved = Mounting.TryMovePart(marker, fromGun, toGun, out var reason);
            try
            {
                if (fromGun != null) ShowNotice(fromGun, moved ? null : WeaponModdingUI.GetLockReason(fromGun) ?? reason);
                if (toGun != null && toGun != fromGun)
                    ShowNotice(toGun, moved ? null : WeaponModdingUI.GetLockReason(toGun) ?? reason);
            }
            catch (Exception ex) { GunsmithMod.Warn("Gun slot notice: " + ex.Message); }
            return moved;
        }

        private static bool CompanionLocked(GameItem gun)
        {
            var reason = WeaponModdingUI.GetLockReason(gun);
            if (reason == null && Mounting.Editable(gun)) return false;
            ShowNotice(gun, reason);
            return true;
        }

        [HarmonyPatch(typeof(SlotMarker), nameof(SlotMarker.TryAcceptOnce))]
        private static class DropPatch
        {
            private static bool Prefix(SlotMarker __instance, int amount, ref int __result)
            {
                if (__instance?.item == null || SaveManager.IsDecoding) return true;
                if (__instance.item.parentInventory == null)
                {
                    var targetSlot = __instance.inventory as GameSlotInventory;
                    var targetGun = targetSlot?.GetParentItem();
                    if (ShouldManage(targetGun) && !Mounting.IsCompanionSlot(targetGun, targetSlot) &&
                        Mounting.GetSlotUid(__instance.item) == null &&
                        TryGetBoundSlotUid(targetGun, targetSlot, out var boundUid))
                        Mounting.SetSlotUid(__instance.item, boundUid);
                    return true;
                }
                var fromSlot = __instance.item.parentInventory as GameSlotInventory;
                var toSlot = __instance.inventory as GameSlotInventory;
                var fromGun = fromSlot?.GetParentItem();
                var toGun = toSlot?.GetParentItem();
                bool managedFrom = ShouldManage(fromGun);
                bool managedTo = ShouldManage(toGun);
                if (managedFrom && Mounting.IsCompanionSlot(fromGun, fromSlot))
                {
                    if (CompanionLocked(fromGun)) { __result = 0; return false; }
                    managedFrom = false;
                }
                if (managedTo && Mounting.IsCompanionSlot(toGun, toSlot))
                {
                    if (CompanionLocked(toGun)) { __result = 0; return false; }
                    managedTo = false;
                }
                if (!managedFrom && !managedTo) return true;

                __result = 0;
                if (__instance.targetItem != null || amount == 0 || fromSlot != null && fromSlot == toSlot) return false;
                if (!managedFrom) fromGun = null;
                if (!managedTo) toGun = null;
                try
                {
                    if (TryDrop(__instance, fromGun, toGun)) __result = 1;
                }
                catch (Exception ex)
                {
                    GunsmithMod.Warn("Gun slot drop: " + ex);
                }
                return false;
            }
        }
    }

    internal sealed class NativeGunWindowWatcher : MonoBehaviour
    {
        internal GameItem Gun;
        private float nextCheck;

        private void Update()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + .25f;
            WeaponNativeWindowUI.Poll(Gun);
        }
    }
}
