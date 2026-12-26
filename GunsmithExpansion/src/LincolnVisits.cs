using System;
using static GunsmithExpansion.G009UISystems;

namespace GunsmithExpansion
{
    // Yuri Lincoln's first visit to the player's store (final-strategy 306, 333, 343; the dialogue draft's section 1): on day 3, or
    // the day after loading a save past it, again the next day until he is received. He says his two lines, the player answers, and he
    // leaves his business card where the phone couriers leave a box (DeliveryBoxes: the front counter, else the counter top, the
    // inventory or the display case, which he names); with no room anywhere he waits until the player has made some. Once the card is
    // handed over, Lincoln Arms is on the night map (Lincoln.SetIntroduced). He brings no goods (343).
    internal static class LincolnVisits
    {
        internal const string IntroId = "gseLincolnIntro";

        internal static void Register()
        {
            if (!Active) return;
            StoreClientListDict.storeClientDict[IntroId] = CreateIntro;
        }

        private static StoreClient CreateIntro()
        {
            if (!Active || Lincoln.Introduced())
                return null;
            var c = new StoreClient();
            c.identifier = IntroId;
            c.displayName = Lincoln.DealerName();
            c.spriteName = Certificates.PortraitKey(Lincoln.DealerPortrait) ?? SpriteDict.GetRandomLowerLevelSpriteName();
            c.clientFaction = "FACTION_LOWER_LEVEL";
            c.isBargainAvailable = false;
            c.nonShootable = true;
            // as the phone couriers (Phone.CreateCourier): a visit without a sale
            c.clientIntent = (StoreClient.ClientIntent)2;
            c.isRegularSellDisable = true;
            string name = c.displayName;
            Dialogue second = c.mainDialogue.SetText(name, LincolnTexts.IntroFirst.Get()).NextDialogue().SetText(name, LincolnTexts.IntroSecond.Get());
            Dialogue reply = new Dialogue().SetText("PLAYER", LincolnTexts.IntroReply.Get());
            second.AddChoice(DirectoryMaster.Item("$", true), "", "", reply, () => GiveCard(c, reply.NextDialogue()));
            c.allDoneDialogue = new Dialogue().SetText(name, LincolnTexts.IntroCardOnCounter.Get()).SetEndAction(Leave);
            c.CompleteClientCreation(false);
            return c;
        }

        // As Phone.HandOver: the line is set by what happened; without room he asks for some and the choice tries again.
        private static void GiveCard(StoreClient client, Dialogue line)
        {
            string name = client.displayName;
            if (line.choices != null)
                line.choices.Clear();
            if (Lincoln.Introduced())
            {
                line.SetText(name, LincolnTexts.IntroCardOnCounter.Get()).SetEndAction(Leave);
                return;
            }
            string elsewhere = null;
            GameItem card = LincolnItems.NewCard();
            bool placed = card != null && DeliveryBoxes.PlaceItem(card, ref elsewhere);
            if (!placed)
            {
                card?.Destroy();
                line.SetText(name, LincolnTexts.IntroNoRoom.Get());
                line.SetEndAction(null);
                Dialogue cleared = new Dialogue().SetText("PLAYER", LincolnTexts.Cleared.Get());
                line.AddChoice(DirectoryMaster.Item("$", true), "", "", cleared, () => GiveCard(client, cleared.NextDialogue()));
                return;
            }
            Lincoln.SetIntroduced();
            line.SetText(name, elsewhere != null ? LincolnTexts.IntroCardElsewhere.Format(elsewhere) : LincolnTexts.IntroCardOnCounter.Get())
                .SetEndAction(Leave);
        }

        internal static StoreClient CreatePickup()
        {
            if (!Active || !LincolnQuests.HasPendingVisit(LincolnQuests.PickupId)) return null;
            var client = new StoreClient
            {
                identifier = LincolnQuests.PickupId,
                displayName = Lincoln.OnDutyName(),
                spriteName = Lincoln.OnDutyPortrait(),
                clientFaction = "FACTION_LOWER_LEVEL",
                clientIntent = StoreClient.ClientIntent.SELL,
                isBargainAvailable = false,
                nonShootable = true,
                dismissable = true,
                isRegularSellDisable = true
            };
            client.OnDismiss = LincolnQuests.Dismissed;
            client.OnArrival = Issue;
            bool pickup = LincolnQuests.AwaitingHandover();
            string greeting = pickup ? LincolnTexts.Chat(Lincoln.AvaOnDuty(), Lincoln.Level(), "morning", "pickup")
                : Label("I brought the sample for your shop.", "Образец для вашей мастерской здесь.",
                    "Voici l’échantillon pour votre atelier.", "Traigo la muestra para tu taller.",
                    "工房用の見本を届けに来ました。", "委托的样枪送来了。");
            if (pickup)
                greeting += "\n" + Label("Each missed pickup costs 2.00 favor. Register again on ",
                    "За каждый несданный заказ -2,00 репутации. Повторная заявка с ",
                    "Par commande non remise, -2,00 de faveur. Réinscription dès ",
                    "Por cada entrega pendiente, -2,00 de favor. Nuevo registro desde ",
                    "未提出の依頼ごとに好感度 -2.00。再登録開始 ", "每单未交扣 2.00 点好感度，可再次登记的日期为") +
                    LincolnTexts.Date(Lincoln.Day() + 3);
            client.mainDialogue.SetText(client.displayName, greeting + "\n" + LincolnQuests.VisitSummary());
            client.mainDialogue.SetStartAction(Issue);
            Options(client.mainDialogue);
            client.allDoneDialogue = new Dialogue().SetText(client.displayName, LincolnTexts.IntroCardOnCounter.Get()).SetEndAction(Leave);
            client.CompleteClientCreation(false);
            return client;
        }

        private static void Issue() { LincolnQuests.IssueLoans(); }

        private static void Options(Dialogue menu)
        {
            string label = LincolnQuests.AwaitingHandover() ? G009Texts.UI("quest_btn_counter_handover") :
                Label("Receive sample", "Принять образец", "Recevoir l’échantillon", "Recibir muestra", "見本を受け取る", "签收样枪");
            var take = new Dialogue().SetText("PLAYER", label);
            menu.AddChoice(DirectoryMaster.Item("$", true), "", "", take, () =>
            {
                Dialogue next = take.NextDialogue();
                if (LincolnQuests.InPerson())
                    next.SetText(Lincoln.OnDutyName(), LincolnTexts.IntroCardOnCounter.Get()).SetEndAction(Leave);
                else
                {
                    string message = LincolnQuests.AwaitingHandover()
                        ? Label("Place the required items on the counter and try again.",
                            "Положите нужные товары на прилавок и повторите попытку.",
                            "Posez les articles demandés sur le comptoir et réessayez.",
                            "Coloca los artículos solicitados en el mostrador e inténtalo de nuevo.",
                            "必要な品をカウンターに置いて、もう一度納品してください。", "请将符合要求的物品放在柜台上，再次交货。")
                        : Label("Check the goods and free up space before trying again.",
                            "Проверьте товар и освободите место.", "Vérifiez les articles et libérez de la place.",
                            "Comprueba los artículos y deja espacio.", "品物と空き容量を確認してください。", "请核对交货要求并腾出空间后重试。");
                    next.SetText(Lincoln.OnDutyName(), message);
                    Options(next);
                }
            });
            var decline = new Dialogue().SetText("PLAYER", Label("End visit", "Завершить визит", "Terminer la visite",
                "Finalizar visita", "応対を終える", "结束接待"));
            menu.AddChoice(DirectoryMaster.Item("$", true), "", "", decline, () =>
            {
                LincolnQuests.Dismissed();
                decline.NextDialogue().SetText(Lincoln.OnDutyName(), LincolnTexts.IntroCardOnCounter.Get()).SetEndAction(Leave);
            });
        }

        private static void Leave()
        {
            if (DialogUIManager.Instance != null)
                DialogUIManager.Instance.CurrentClientLeave(1f);
        }
    }
}
