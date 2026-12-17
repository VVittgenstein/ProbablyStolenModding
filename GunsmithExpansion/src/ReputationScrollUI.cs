using System;
using System.Globalization;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static GunsmithExpansion.G009UISystems;

namespace GunsmithExpansion
{
    // The original layout remains the manager's content and the owner of every column.
    internal sealed class ReputationScrollUI : MonoBehaviour
    {
        private static ReputationScrollUI current;
        private static readonly int[] FameSteps = { 5, 10, 15, 25, 30 };
        private static readonly int[] Limits = { 2, 3, 3, 4, 4, 5 };
        private static readonly int[] Counts = { 4, 4, 5, 5, 6, 6 };
        private static readonly Vector2 TopLeft = new Vector2(0, 1);
        private ReputationUIManager manager;
        private RectTransform content;
        private ScrollRect scroll;
        private RectTransform oldParent;
        private Vector2 oldMin, oldMax, oldPivot, oldPos, oldSize;
        private int oldIndex;
        private ReputationElement loyalty, workshop;
        private readonly ReputationNode[] nodes = new ReputationNode[10];
        private ReputationNode hover;
        private int lastPoints, lastFame;
        private bool left, right, opened;
        private float nextCheck;

        [HarmonyPatch(typeof(ReputationUIManager), nameof(ReputationUIManager.OpenUI))]
        private static class OpenPatch
        {
            private static void Prefix(ReputationUIManager __instance, out int __state)
            {
                __state = Active && __instance.layout != null ? __instance.layout.transform.childCount : 0;
            }

            private static void Postfix(ReputationUIManager __instance, int __state, bool __runOriginal)
            {
                if (!Active || !__runOriginal || __instance.uiPanel == null || __instance.layout == null ||
                    __instance.reputationPrefab == null || __instance.reputationPerkPrefab == null) return;
                try
                {
                    var panel = __instance.uiPanel;
                    current = panel.GetComponent<ReputationScrollUI>() ?? panel.AddComponent<ReputationScrollUI>();
                    current.Open(__instance, __state);
                }
                catch (Exception ex)
                {
                    GunsmithMod.Warn("Reputation layout: " + ex.Message);
                    Detach();
                }
            }
        }

        [HarmonyPatch(typeof(ReputationUIManager), nameof(ReputationUIManager.CloseUI))]
        private static class ClosePatch
        {
            private static void Postfix(ReputationUIManager __instance)
            {
                if (Active && current != null && current.manager == __instance) current.Stop();
            }
        }

        [HarmonyPatch(typeof(ReputationUIManager), nameof(ReputationUIManager.UpdateToolTipContent))]
        private static class NativeNotePatch
        {
            private static void Prefix(ReputationUIManager __instance)
            {
                if (Active && current != null && current.manager == __instance)
                    {
                    current.hover = null;
                    if (__instance.perkProgress != null) __instance.perkProgress.text = string.Empty;
                }
            }
        }

        private static RectTransform Child(Transform parent, string name)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.gameObject.layer = parent.gameObject.layer;
            rect.SetParent(parent, false);
            return rect;
        }

        private void Wrap()
        {
            oldParent = (RectTransform)content.parent;
            oldIndex = content.GetSiblingIndex();
            oldMin = content.anchorMin;
            oldMax = content.anchorMax;
            oldSize = content.sizeDelta;
            oldPivot = content.pivot;
            oldPos = content.anchoredPosition;
            var host = Child(oldParent, "ReputationScroll");
            host.SetSiblingIndex(oldIndex);
            host.anchorMin = host.anchorMax = host.pivot = TopLeft;
            host.anchoredPosition = new Vector2(18, -33);
            host.sizeDelta = new Vector2(762, 335);
            scroll = host.gameObject.AddComponent<ScrollRect>();
            var viewport = Child(host, "Viewport");
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = viewport.offsetMax = Vector2.zero;
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            viewport.gameObject.AddComponent<RectMask2D>();
            content.SetParent(viewport, false);
            content.anchorMin = content.anchorMax = content.pivot = TopLeft;
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = true;
            scroll.vertical = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = false;
            scroll.scrollSensitivity = 24f;
        }

        private void Open(ReputationUIManager ui, int previous)
        {
            Stop();
            manager = ui;
            content = (RectTransform)ui.layout.transform;
            if (scroll == null) Wrap();
            // OpenUI uses delayed Destroy. Only the new native instances participate in layout.
            int native = PlayerStore.Instance.storeReputations.Count;
            int pending = Math.Min(previous, content.childCount - native);
            for (int i = 0; i < pending; ++i) content.GetChild(i).gameObject.SetActive(false);
            loyalty = Column(false);
            workshop = Column(true);
            content.sizeDelta = new Vector2(Math.Max(762, 98 * (native + 2) + 20 * (native + 1)), 313);
            content.anchoredPosition = new Vector2(0, -22);
            opened = true;
            Refresh();
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)scroll.transform);
            scroll.horizontalNormalizedPosition = 0;
        }

        private ReputationElement Column(bool fame)
        {
            var go = Instantiate(manager.reputationPrefab, content, false);
            go.name = fame ? "WorkshopFame" : "LincolnLoyalty";
            ((RectTransform)go.transform).sizeDelta = new Vector2(98, 288);
            var column = go.GetComponent<ReputationElement>();
            column.reputationTitle.color = fame ? new Color32(90, 87, 139, 255) : new Color32(145, 74, 37, 255);
            foreach (var label in new[] { column.reputationTitle, column.reputationNumber, column.reputationStatus })
            {
                label.enableAutoSizing = true;
                label.fontSizeMin = 5f;
                label.fontSizeMax = label == column.reputationTitle ? 13f : 10f;
                label.enableWordWrapping = false;
            }
            for (int i = 0; i < 5; i++)
            {
                GameObject icon = Instantiate(manager.reputationPerkPrefab, go.transform, false);
                var original = icon.GetComponent<PerkElement>();
                original.enabled = false;
                Image image = original.image;
                image.sprite = i == 4 ? manager.spriteStar : i >= 2 ? manager.spriteHappy : manager.spriteSmile;
                image.raycastTarget = true;
                var rect = (RectTransform)icon.transform;
                rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * 0.5f;
                // Leave room above the top node for the native number label.
                int value = fame ? (i + 1) * 36 : G009Data.LincolnTierThresholds[i] * 180 / 100;
                rect.anchoredPosition = new Vector2(-19f, column.GetBarHeight(value));
                var node = icon.AddComponent<ReputationNode>();
                node.Initialize(this, fame, i, image);
                nodes[(fame ? 5 : 0) + i] = node;
            }
            return column;
        }

        internal static string Tier(int i)
        {
            string title;
            switch (i)
            {
                case 0: title = Label("New customer", "Новый клиент", "Nouveau client", "Cliente nuevo", "新規客", "新客"); break;
                case 1: title = Label("Regular", "Завсегдатай", "Habitué", "Cliente habitual", "常連客", "常客"); break;
                case 2: title = Label("Trusted customer", "Свой клиент", "Client fidèle", "Cliente de confianza", "得意客", "熟客"); break;
                case 3: title = Label("Close friend", "Близкий друг", "Ami proche", "Amigo íntimo", "親友", "密友"); break;
                default: title = Label("Partner", "Партнёр", "Partenaire", "Socio", "相棒", "搭档"); break;
            }
            return "Lv." + i + " " + title;
        }

        private static string WorkshopRank(int stage)
        {
            string title;
            switch (stage)
            {
                case 0: title = Label("Unknown", "Безвестная", "Inconnu", "Desconocido", "無名", "默默无闻"); break;
                case 1: title = Label("Local", "Местная", "Local", "Local", "地元", "初露头角"); break;
                case 2: title = Label("Known", "Известная", "Connu", "Conocido", "有名", "小有名气"); break;
                case 3: title = Label("Respected", "Уважаемая", "Respecté", "Respetado", "信頼", "备受信赖"); break;
                case 4: title = Label("Renowned", "Прославленная", "Renommé", "De renombre", "名門", "声名远扬"); break;
                default: title = Label("Master", "Элитная", "Maître", "Maestro", "名匠", "名匠工坊"); break;
            }
            return "Lv." + stage.ToString(CultureInfo.InvariantCulture) + " " + title;
        }

        private static string Points(int hundredths)
        {
            return (hundredths / 100m).ToString("0.00", CultureInfo.InvariantCulture);
        }

        private static string MaxLevel()
        {
            return Label("Max", "Макс.", "Max.", "Máx.", "最高", "满级");
        }

        private void Refresh()
        {
            if (!opened || loyalty == null || workshop == null || !PlayerStore.HasInstance) return;
            int[] thresholds = G009Data.LincolnTierThresholds;
            int level = Lincoln.Level();
            lastPoints = Lincoln.Hundredths();
            lastFame = Workshop.Reputation;
            loyalty.reputationTitle.text = G009Texts.Extra("reputation_lincoln_col");
            loyalty.reputationStatus.text = Tier(level);
            loyalty.reputationNumber.text = Points(lastPoints) + " / " +
                (level == 4 ? MaxLevel() : Points(thresholds[level + 1] * 100));
            loyalty.UpdateBar(Mathf.Clamp(Mathf.RoundToInt(lastPoints * .018f), 0, 180));
            workshop.reputationTitle.text = G009Texts.Extra("reputation_workshop_col");
            int reached = 0;
            for (int i = 0; i < 5; ++i)
            {
                if (lastFame >= FameSteps[i]) ++reached;
                nodes[i].SetReached(level >= i);
                nodes[5 + i].SetReached(lastFame >= FameSteps[i]);
            }
            workshop.reputationStatus.text = WorkshopRank(reached);
            workshop.reputationNumber.text = lastFame.ToString(CultureInfo.InvariantCulture) + " / " +
                (reached == FameSteps.Length ? MaxLevel() : FameSteps[reached].ToString(CultureInfo.InvariantCulture));
            float partial = reached == 5 ? 0f : Mathf.InverseLerp(reached == 0 ? 0 : FameSteps[reached - 1],
                FameSteps[reached], lastFame);
            workshop.UpdateBar(Mathf.RoundToInt((reached + partial) * 36f));
            if (hover != null) Enter(hover);
        }

        internal void Enter(ReputationNode node)
        {
            if (!opened || !Active) return;
            hover = node;
            if (manager.perkProgress != null)
                manager.perkProgress.text = node.Fame ? workshop.reputationNumber.text : loyalty.reputationNumber.text;
            int i = node.Index;
            string status = LocHelper.GetLocalizedUI(node.Reached ? "ui_rep_active" : "ui_rep_inactive");
            if (node.Fame)
            {
                manager.perkTitle.text = workshop.reputationTitle.text + " " + FameSteps[i] + " " + status;
                manager.perkdescription.text = string.Format(Label(
                    "Reservation limit {0} -> {1} · Standard contract size {2} -> {3}",
                    "Лимит заказов {0} -> {1} · Обычный контракт {2} -> {3}",
                    "Réservations {0} -> {1} · Armes par contrat standard {2} -> {3}",
                    "Reservas {0} -> {1} · Armas por contrato normal {2} -> {3}",
                    "予約上限 {0} -> {1} 件 · 通常契約 {2} -> {3} 丁",
                    "同时预订上限 {0} -> {1} 单 · 常规长期合同 {2} -> {3} 把"),
                    Limits[i], Limits[i + 1], Counts[i], Counts[i + 1]);
                manager.perkFlavorText.text = Label(
                    "Shop-made orders and contracts +1, reservation pickups +2. Fixed quests vary. Failure or expiry -1.",
                    "Свои изделия по заказу и контракту +1, по брони +2. Награда зависит от задания. Провал или просрочка -1.",
                    "Fabrication maison en commande ou contrat +1, réservation retirée +2. Missions selon récompense. Échec ou expiration -1.",
                    "Encargo o contrato de fabricación propia +1, reserva recogida +2. Las misiones varían. Fallo o vencimiento -1.",
                    "自店製の注文・契約納品 +1、予約引渡し +2。固定依頼は報酬に応じて加算。失敗・期限切れ -1。",
                    "本店自造的定制单或合同交付 +1，预订取货 +2。固定任务按奖励增加，任务失败或委托逾期 -1。");
            }
            else
            {
                int level = Lincoln.Level();
                int[] thresholds = G009Data.LincolnTierThresholds;
                string gap = level == 4 ? MaxLevel() : string.Format(Label(
                    "{0} to next level", "До следующего уровня {0}", "Encore {0} avant le niveau suivant",
                    "Faltan {0} para subir", "次のレベルまで {0}", "距下一级还差 {0} 点"),
                    Points(Math.Max(0, thresholds[level + 1] * 100 - lastPoints)));
                manager.perkTitle.text = Tier(i) + "   " + Points(thresholds[i] * 100) + "   " + status;
                manager.perkdescription.text = string.Format(Label(
                    "Discount {0}% · Restock every {1} days · Phone quota {2} · {3}",
                    "Скидка {0}% · Поставка раз в {1} дн. · Лимит по телефону {2} · {3}",
                    "Remise {0}% · Réassort tous les {1} jours · Quota téléphonique {2} · {3}",
                    "Descuento {0}% · Reposición cada {1} días · Cupo telefónico {2} · {3}",
                    "割引 {0}% · {1} 日ごとに補充 · 電話注文枠 {2} · {3}",
                    "折扣 {0}% · 每 {1} 天补货 · 普通电话配额 {2} 件 · {3}"),
                    G009Data.LincolnDiscountPctByLevel[i], G009Data.LincolnRestockIntervalByLevel[i],
                    G009Data.LincolnPhoneQuotaByLevel[i], gap);
                manager.perkFlavorText.text = Label(
                    "Spend 100 ₵ at Lincoln Arms or sell guns worth 500 ₵ to earn +1.00 favor.",
                    "Каждые 100 ₵ у Линкольна или 500 ₵ за проданное оружие дают +1,00 расположения.",
                    "Chaque dépense de 100 ₵ chez Lincoln ou vente d’armes de 500 ₵ rapporte +1,00 de faveur.",
                    "Cada 100 ₵ gastados en Lincoln o 500 ₵ en ventas de armas suman +1,00 de favor.",
                    "リンカーンでの購入 100 ₵ または銃の売上 500 ₵ ごとに好感度 +1.00。",
                    "在林肯处每消费 100 信用点或每售出 500 信用点的枪械，好感度 +1.00。");
            }
        }

        internal void Exit(ReputationNode node)
        {
            if (hover != node) return;
            hover = null;
            if (manager == null) return;
            if (manager.perkProgress != null) manager.perkProgress.text = string.Empty;
            manager.perkTitle.text = manager.perkdescription.text = manager.perkFlavorText.text = string.Empty;
        }

        private void Stop()
        {
            opened = left = right = false;
            if (scroll != null) scroll.StopMovement();
            if (hover != null) Exit(hover);
        }

        private void OnDisable() { Stop(); }
        private void OnApplicationFocus(bool focused) { if (!focused) left = right = false; }
        private void OnDestroy() { if (current == this) current = null; }

        private void Update()
        {
            if (!opened || manager == null || !manager.uiPanel.activeInHierarchy) return;
            if (!Active) { Detach(); return; }
            if (Time.unscaledTime >= nextCheck)
            {
                nextCheck = Time.unscaledTime + 0.2f;
                if (PlayerStore.HasInstance && (lastPoints != Lincoln.Hundredths() || lastFame != Workshop.Reputation))
                    Refresh();
            }
            if (!Application.isFocused || StoreUIManager.IsTextFieldFocused())
            {
                left = right = false;
                return;
            }
            bool l = Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A);
            bool r = Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D);
            left = l || (left && (Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.A)));
            right = r || (right && (Input.GetKey(KeyCode.RightArrow) || Input.GetKey(KeyCode.D)));
            if (left == right) return;
            float step = l || r ? 24f : 1160f * Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            float limit = Mathf.Max(0, content.rect.width - scroll.viewport.rect.width);
            Vector2 pos = content.anchoredPosition;
            pos.x = Mathf.Clamp(pos.x + (left ? step : -step) * 0.5f, -limit, 0);
            content.anchoredPosition = pos;
        }

        internal static void RefreshLanguage() { if (current != null && Active) current.Refresh(); }
        internal static void Close()
        {
            if (current == null) return;
            if (current.opened && current.manager != null) current.manager.CloseUI();
            if (current != null) current.Stop();
        }

        internal static void Detach()
        {
            var c = current;
            current = null;
            if (c == null) return;
            c.Stop();
            if (c.content != null && c.oldParent != null)
            {
                c.content.SetParent(c.oldParent, false);
                c.content.SetSiblingIndex(c.oldIndex);
                c.content.anchorMin = c.oldMin;
                c.content.anchorMax = c.oldMax;
                c.content.pivot = c.oldPivot;
                c.content.sizeDelta = c.oldSize;
                c.content.anchoredPosition = c.oldPos;
                if (c.loyalty != null) Destroy(c.loyalty.gameObject);
                if (c.workshop != null) Destroy(c.workshop.gameObject);
                LayoutRebuilder.ForceRebuildLayoutImmediate(c.content);
            }
            if (c.scroll != null) Destroy(c.scroll.gameObject);
            Destroy(c);
        }
    }

    internal sealed class ReputationNode : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private ReputationScrollUI owner;
        private Image icon;
        internal bool Fame { get; private set; }
        internal int Index { get; private set; }
        internal bool Reached { get; private set; }

        internal void Initialize(ReputationScrollUI panel, bool fame, int index, Image image)
        {
            owner = panel;
            Fame = fame;
            Index = index;
            icon = image;
        }

        internal void SetReached(bool value)
        {
            Reached = value;
            icon.color = value ? Color.white : new Color(1, 1, 1, 0.35f);
        }

        public void OnPointerEnter(PointerEventData data) { if (owner != null) owner.Enter(this); }
        public void OnPointerExit(PointerEventData data) { if (owner != null) owner.Exit(this); }
    }
}
