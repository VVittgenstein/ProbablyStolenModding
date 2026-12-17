using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace GunsmithExpansion
{
    // Lincoln's card, the hinged ammunition box and the reusable delivery case.
    internal static class LincolnItems
    {
        internal const string CardId = "gse_lincoln_card";
        internal const string CardFace = "gse_lincoln_card_open";
        internal const string AmmoBoxId = "gse_ammo_box";
        internal const string AmmoBoxClosed = "gse_ammo_box_closed";
        internal const string AmmoBoxOpen = "gse_ammo_box_open";
        internal const int AmmoBoxValue = 100;
        private const int AmmoBoxSize = 6;
        internal const string DeliveryCaseId = "gse_case_delivery";
        internal const string DeliveryCaseSprite = "gse_weapon_case_closed";
        internal const int DeliveryCaseValue = 240;
        internal const string QuestLoanTag = "GSE_QUEST_LOAN_TAG";

        private static readonly System.Collections.Generic.HashSet<string> AmmoSupplies =
            new System.Collections.Generic.HashSet<string>(G009Data.AmmoBoxWhitelistIds, StringComparer.Ordinal);

        private static GameObject cardPanel;

        private static bool Picture(string name)
        {
            return ModHelper.ModFileExists(GunsmithMod.ModId, "Textures/Items/" + name + ".png");
        }

        internal static void Register(ModItemDirectory directory)
        {
            int n = 0;
            if (Picture(CardId))
            {
                directory.Add(CardId, () => CreateCard(directory));
                n++;
            }
            if (Picture(AmmoBoxClosed) && Picture(AmmoBoxOpen))
            {
                directory.Add(AmmoBoxId, () => CreateAmmoBox(directory));
                n++;
            }
            if (Picture(DeliveryCaseSprite))
            {
                directory.Add(DeliveryCaseId, () => CreateDeliveryCase(directory));
                n++;
            }
            GunsmithMod.Log("registered " + n + " items of Lincoln Arms");
        }

        private static GameItem CreateCard(ModItemDirectory directory)
        {
            GameItem card = directory.Empty().SetSpriteAndShapeFromMod(GunsmithMod.ModId, CardId);
            card.name = LincolnTexts.CardName.Get();
            card.shortDescription = CardText();
            card.unitValue = 0;
            card.canActivateSlotItemFunc = (it, inventory, marker) => true;
            card.mayActivateSlotItemFunc = (it, inventory, marker) => true;
            card.onActivateSlotItemFunc = (it, inventory, marker) => ShowCard();
            card.SetGameItemType("DOCUMENT");
            AudioHelper.InitCartonCard(card);
            card.EnableTag("IMPORTANT_TAG", false);
            card.onLoaded = (Action<GameItem>)Delegate.Combine(card.onLoaded, new Action<GameItem>(c => Relabel(c)));
            return card;
        }

        private static string CardText()
        {
            return (Lincoln.Level() >= 1 ? LincolnTexts.CardDescriptionPhone : LincolnTexts.CardDescription).Get();
        }

        // A saved card keeps the text and name it was saved with (SaveManager.DecodeNodesInternal).
        private static void Relabel(GameItem card)
        {
            if (card == null)
                return;
            card.name = LincolnTexts.CardName.Get();
            card.shortDescription = CardText();
        }

        // When the phone line opens (Lincoln.AfterChange), the cards the store has say so.
        internal static void RelabelCards()
        {
            if (EmporiumEntry.Instance == null)
                return;
            foreach (GameItem item in EmporiumEntry.Instance.GetAllOwnedItems(false, true))
            {
                if (item?.identifier == CardId)
                    Relabel(item);
            }
        }

        internal static GameItem NewCard()
        {
            GameItem card = Picture(CardId) ? DirectoryMaster.Item(CardId, true) : null;
            if (card != null)
                GeneralHelper.SetItemOwned(card, true);
            return card;
        }

        private static Sprite Face()
        {
            Sprite face = CustomUIManager.Instance != null ? CustomUIManager.Instance.GetSprite(GunsmithMod.ModId + ":" + CardFace, true) : null;
            if (face != null && face.texture != null)
                face.texture.filterMode = FilterMode.Point;
            return face;
        }

        internal static void ShowCard()
        {
            try
            {
                PaperUIManager paper = PaperUIManager.Instance;
                if (paper == null || paper.cardRev == null)
                    return;
                if (cardPanel == null && !BuildCardPanel(paper))
                    return;
                cardPanel.SetActive(true);
                cardPanel.transform.SetAsLastSibling();
                if (paper.audioSourcePickup != null)
                    paper.audioSourcePickup.Play();
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("business card: " + e.Message);
            }
        }

        // The game's card panel copied: its largest picture shows the face, at the face's proportions and the panel's height; the copy's
        // buttons close the copy; its words are cleared (the face carries its own).
        private static bool BuildCardPanel(PaperUIManager paper)
        {
            Sprite face = Face();
            if (face == null)
            {
                GunsmithMod.Warn("business card: no picture " + CardFace);
                return false;
            }
            cardPanel = UnityEngine.Object.Instantiate(paper.cardRev, paper.cardRev.transform.parent);
            cardPanel.name = "GseLincolnCard";
            Image main = null;
            float area = -1;
            foreach (Image image in cardPanel.GetComponentsInChildren<Image>(true))
            {
                Rect r = image.rectTransform.rect;
                if (image.sprite != null && r.width * r.height > area)
                {
                    main = image;
                    area = r.width * r.height;
                }
            }
            if (main != null)
            {
                main.sprite = face;
                main.preserveAspect = true;
                float height = main.rectTransform.rect.height;
                if (height > 0)
                    main.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, height * face.rect.width / face.rect.height);
            }
            foreach (TMPro.TMP_Text text in cardPanel.GetComponentsInChildren<TMPro.TMP_Text>(true))
            {
                text.text = "";
                text.enabled = false;
            }
            Button[] buttons = cardPanel.GetComponentsInChildren<Button>(true);
            if (buttons.Length == 0)
                buttons = new[] { cardPanel.AddComponent<Button>() };
            foreach (Button button in buttons)
            {
                button.onClick = new Button.ButtonClickedEvent();
                button.onClick.AddListener(CloseCard);
            }
            cardPanel.SetActive(false);
            return true;
        }

        internal static void CloseCard()
        {
            if (cardPanel != null)
                cardPanel.SetActive(false);
            PaperUIManager paper = PaperUIManager.Instance;
            if (paper != null && paper.audioSourceDrop != null)
                paper.audioSourceDrop.Play();
        }

        internal static bool IsDeliveryCase(GameItem item)
        {
            return item?.identifier == DeliveryCaseId;
        }

        internal static GameInventory GetCaseInventory(GameItem item)
        {
            if (!IsDeliveryCase(item))
                return null;
            return GraphUtils.FindChildrenType<GameInventory>(item).Find(inv => inv is GameGridInventory);
        }

        private static bool MayPack(GameItem item, GameInventory target)
        {
            if (item == null || IsDeliveryCase(item) || HopperHelper.IsHopper(item))
                return false;
            if (!GeneralHelper.IsItemEffectivelyOwned(item) && !item.IsTag(QuestLoanTag))
                return false;
            return !item.FindAllChildItems().Exists(IsDeliveryCase);
        }

        private static bool MayMoveCase(GameItem item, GameInventory target)
        {
            for (var parent = target?.GetParentItem(); parent != null; parent = parent.parentInventory?.GetParentItem())
                if (IsDeliveryCase(parent))
                    return false;
            return true;
        }

        private static GameItem CreateDeliveryCase(ModItemDirectory directory)
        {
            var made = DirectoryUtils.CreateInventoryWindow(19, 14, true);
            GameItem box = directory.Empty().SetContentWindow(made.Item1)
                .SetSpriteAndShapeFromMod(GunsmithMod.ModId, DeliveryCaseSprite);
            box.name = G009Texts.ItemName(DeliveryCaseId);
            box.shortDescription = G009Texts.ItemDescription(DeliveryCaseId);
            box.unitValue = DeliveryCaseValue;
            box.EnableTag("IMPORTANT_TAG", false);
            box.EnableTag("CONTAINER_TAG", false);
            box.SetGameItemType("STORAGE");
            ContainerHelper.AddContainerTooltipTag(box);
            AudioHelper.InitCase(box);
            box.mayInventoryAddItemFunc = MayMoveCase;
            made.Item2.EnableTag("NO_HOPPER_INVENTORY_TAG");
            made.Item2.mayInventoryAddItemFunc = MayPack;
            made.Item1.SetTitle(box.name);
            made.Item1.Validate();
            return box;
        }

        private static bool MayStoreAmmo(GameItem item, GameInventory target)
        {
            return item != null && GeneralHelper.IsItemOwned(item) && !item.IsTag("PRINTER_CHIP_TAG")
                && (item.IsGameItemType("AMMUNITION") || AmmoSupplies.Contains(item.identifier));
        }

        private static GameItem CreateAmmoBox(ModItemDirectory directory)
        {
            var made = DirectoryUtils.CreateInventoryWindow(AmmoBoxSize, AmmoBoxSize, true);
            PixelWindow window = made.Item1;
            GameInventory inside = made.Item2;
            GameItem box = directory.Empty().SetContentWindow(window).SetSpriteAndShapeFromMod(GunsmithMod.ModId, AmmoBoxClosed);
            box.name = G009Texts.ItemName(AmmoBoxId);
            box.shortDescription = G009Texts.ItemDescription(AmmoBoxId);
            box.unitValue = AmmoBoxValue;
            box.EnableTag("IMPORTANT_TAG", false);
            box.EnableTag("CONTAINER_TAG", false);
            box.SetGameItemType("STORAGE");
            ContainerHelper.AddContainerTooltipTag(box);
            AudioHelper.InitCase(box);
            window.SetTitle(box.name);
            window.Validate();
            inside.mayInventoryAddItemFunc = MayStoreAmmo;
            inside.EnableTag("NO_HOPPER_INVENTORY_TAG");
            window.openCallback = (Action)Delegate.Combine(window.openCallback, new Action(() => box.SetSpriteAndShapeFromMod(GunsmithMod.ModId, AmmoBoxOpen)));
            window.closeCallback = (Action)Delegate.Combine(window.closeCallback, new Action(() => box.SetSpriteAndShapeFromMod(GunsmithMod.ModId, AmmoBoxClosed)));
            box.onLoaded = (Action<GameItem>)Delegate.Combine(box.onLoaded, new Action<GameItem>(b =>
            {
                if (b == null)
                    return;
                b.shortDescription = G009Texts.ItemDescription(AmmoBoxId);
                if (b.contentWindow == null || !b.contentWindow.IsVisible())
                    b.SetSpriteAndShapeFromMod(GunsmithMod.ModId, AmmoBoxClosed);
            }));
            return box;
        }
    }

    // PixelWindow.Hide (double-click toggle, CloseContentWindow, leaving the store) does not invoke closeCallback.
    [HarmonyPatch(typeof(PixelWindow), nameof(PixelWindow.Hide))]
    internal static class LincolnAmmoBoxHidePatch
    {
        private static void Postfix(PixelWindow __instance)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (__instance == null || __instance.parentItems == null)
                return;
            foreach (GameItem item in __instance.parentItems)
            {
                if (item?.identifier == LincolnItems.AmmoBoxId)
                    item.SetSpriteAndShapeFromMod(GunsmithMod.ModId, LincolnItems.AmmoBoxClosed);
            }
        }
    }
}
