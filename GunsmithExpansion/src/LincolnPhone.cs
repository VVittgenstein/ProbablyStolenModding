using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using static GunsmithExpansion.G009UISystems;
using Grade = ItemFeatureList.EquipmentCondition;

namespace GunsmithExpansion
{
    internal static class LincolnPhone
    {
        internal const long Number = 3955L;
        internal const string DialogFuncId = "GseLincolnArms";
        internal const string CourierId = "gseLincolnCourier";
        internal const int DeliveryDays = G009Data.LincolnDeliveryDays;
        private const string OrdersKey = "lincoln_orders";
        private const string TickKey = "lincoln_orders_ticked";
        private static Dialogue root;
        private static bool paying;

        internal sealed class Order
        {
            internal string Key;
            internal int Condition;
            internal int Price;
            internal int Nights;
            internal string Id { get { return LincolnGoods.Find(Key)?.ItemId ?? Key; } }
            internal Phone.Pack Pack { get { return Phone.FindPack(Id); } }
        }

        internal static void Register()
        {
            if (!Active) return;
            PhoneClientList.DialogFuncs[DialogFuncId] = Call;
            StoreClientListDict.storeClientDict[CourierId] = CreateCourier;
            StoreClientListDict.storeClientDict["gseLincolnDelivery"] = CreateCourier;
        }

        internal static bool Connected()
        {
            return Active && PlayerStore.HasInstance && Lincoln.Introduced() && Lincoln.Level() >= 1;
        }

        internal static void EnsureContact()
        {
            if (!Connected()) return;
            var book = PlayerStore.Instance.PhoneClientDict;
            if (book == null) return;
            if (!book.TryGetValue(Number, out var client) || client == null)
                book[Number] = client = new StorePhoneClient();
            client.displayName = Lincoln.ShopName();
            client.locID = "";
            client.dialogFuncId = DialogFuncId;
            client.phoneClientType = StorePhoneClient.PhoneClientType.None;
            client.phoneState = StorePhoneClient.PhoneState.Regular;
            client.dialedBefore = true;
            client.alias = new List<string> { LincolnShop.LocationId };
        }

        internal static bool IsContact(StorePhoneClient contact)
        {
            return contact != null && contact.dialogFuncId == DialogFuncId;
        }

        internal static void ResetCall() { root = null; }

        internal static Dialogue Call(StorePhoneClient client)
        {
            if (!Connected()) return null;
            PhoneMenus.Clear();
            bool ava = Lincoln.AvaOnDuty();
            string message = LincolnTexts.Chat(ava, Lincoln.Level(), "phone",
                LeftThisWeek() == 0 ? "no_quota" : "greeting");
            root = new Dialogue().SetText(Lincoln.OnDutyName(), message);
            PhoneMenus.AddChoice(root, G009Texts.UI("browse"), _ => Go(false));
            PhoneMenus.AddChoice(root, G009Texts.UI("quests"), _ => Go(true));
            return root;
        }

        private static void Go(bool quests)
        {
            if (!Connected()) return;
            if (!(quests ? LincolnWildUI.OpenQuests() : LincolnWildUI.OpenShop())) return;
            var phone = PhoneUIManager.Instance;
            if (phone != null && (IsContact(phone.currentPhoneClient) ||
                root != null && DialoguePhoneUIManager.Instance?.currentDialog == root))
            {
                phone.OnPhoneDialogEnd(false);
                phone.CloseUI();
            }
            ResetCall();
        }

        private static bool Dial(PhoneUIManager phone)
        {
            if (Connected())
            {
                EnsureContact();
                return true;
            }
            phone.StopCall();
            phone.OnPhoneDialogEnd(false);
            phone.numberDisplay.text = "";
            phone.statusDisplay.text = G009Texts.UI("disconnected");
            phone.phoneNoNumber?.Play();
            ResetCall();
            return false;
        }

        [HarmonyPatch(typeof(PhoneUIManager), nameof(PhoneUIManager.HandleCall))]
        private static class ManualPatch
        {
            private static bool Prefix(PhoneUIManager __instance, long currentNumber)
            {
                if (!Active || currentNumber != Number) return true;
                if (Dial(__instance)) __instance.StartPhoneDialogSequence();
                return false;
            }
        }

        [HarmonyPatch(typeof(PhoneUIManager), nameof(PhoneUIManager.AutoCall))]
        private static class BookPatch
        {
            private static bool Prefix(PhoneUIManager __instance, long number)
            {
                return !Active || number != Number || Dial(__instance);
            }
        }

        [HarmonyPatch(typeof(PhoneUIManager), nameof(PhoneUIManager.StartPhoneDialog))]
        private static class ConnectPatch
        {
            private static bool Prefix(PhoneUIManager __instance, long currentNumber)
            {
                return !Active || currentNumber != Number || Dial(__instance);
            }
        }

        // SelectChoice reads the old dialogue after invoking Item3. Own this transition in full.
        [HarmonyPatch(typeof(DialoguePhoneUIManager), nameof(DialoguePhoneUIManager.SelectChoice))]
        private static class ChoicePatch
        {
            private static bool Prefix(DialoguePhoneUIManager __instance, int index)
            {
                if (!Active || __instance.currentDialog == null ||
                    (__instance.currentDialog != root && !IsContact(PhoneUIManager.Instance?.currentPhoneClient))) return true;
                var dialog = __instance.currentDialog;
                if (dialog.choices == null || dialog.choices.Count != 2) return true;
                if (index >= 0 && index < 2 && dialog.IsChoiceEnabledAt(index)) Go(index == 1);
                return false;
            }
        }

        internal static int OrderedThisWeek()
        {
            LincolnGoods.EnsureCycle();
            return Math.Max(0, ModHelper.GetModDataInt(GunsmithMod.ModId, LincolnGoods.PhoneUsed, 0));
        }

        internal static int LeftThisWeek()
        {
            return Math.Max(0, Lincoln.WeeklyPhoneItems() - OrderedThisWeek());
        }

        internal static List<Order> Orders()
        {
            var list = new List<Order>();
            string text = ModHelper.GetModData(GunsmithMod.ModId, OrdersKey, "") ?? "";
            foreach (string entry in text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = entry.Split('|');
                int condition, price, nights;
                if (parts.Length == 4 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out condition)
                    && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out price)
                    && int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out nights))
                    list.Add(new Order { Key = parts[0], Condition = condition, Price = price, Nights = nights });
            }
            return list;
        }

        private static void SaveOrders(List<Order> orders)
        {
            var entries = new List<string>();
            foreach (Order o in orders)
                entries.Add(o.Key + "|" + o.Condition.ToString(CultureInfo.InvariantCulture) + "|" + o.Price.ToString(CultureInfo.InvariantCulture)
                    + "|" + o.Nights.ToString(CultureInfo.InvariantCulture));
            ModHelper.SetModData(GunsmithMod.ModId, OrdersKey, string.Join(";", entries.ToArray()));
        }

        internal static void PlaceOrder(LincolnGoods.Good good, Grade condition, Dialogue after)
        {
            if (!Connected()) return;
            string message = TryOrder(good, condition);
            if (after != null) after.SetText(Lincoln.OnDutyName(), message);
            LincolnWildUI.OrderResult(message);
        }

        private static string TryOrder(LincolnGoods.Good good, Grade condition)
        {
            string unavailable = G009Texts.UI("sold_out_wait_restock");
            if (paying || good == null || !good.ShelfDef.PhoneOrderable || good.ShelfDef.NightDisplayOnly) return unavailable;
            string blocker = LincolnGoods.UnlockBlocker(good);
            if (blocker != null) return blocker;
            if (LincolnGoods.IsGun(good) && !LincolnGoods.PhoneConditions(Lincoln.Level()).Contains(condition)) return unavailable;
            int used = OrderedThisWeek();
            if (good.OccupiesPhoneQuota && used >= Lincoln.WeeklyPhoneItems())
                return LincolnTexts.Chat(Lincoln.AvaOnDuty(), Lincoln.Level(), "phone", "no_quota");
            int cost = LincolnGoods.Price(good, condition);
            var store = PlayerStore.Instance;
            if (cost < 1 || store.GetCash() < cost) return LincolnTexts.Insufficient();
            paying = true;
            try
            {
                var orders = Orders();
                orders.Add(new Order { Key = good.Key, Price = cost, Condition = (int)condition, Nights = DeliveryDays });
                store.ModCash(-cost, true);
                SaveOrders(orders);
                LincolnGoods.Take(good, 1);
                if (good.OccupiesPhoneQuota) ModHelper.SetModDataInt(GunsmithMod.ModId, LincolnGoods.PhoneUsed, used + 1);
                Lincoln.AddSpent(cost, "Lincoln phone order");
                return Label("Order paid", "Заказ оплачен", "Commande payée", "Pedido pagado", "注文支払済み", "订购成功") +
                    " · " + LincolnGoods.DisplayName(good.ItemId) + " · " + LincolnTexts.Date(Lincoln.Day() + DeliveryDays);
            }
            finally { paying = false; }
        }

        internal static void OnNight()
        {
            if (!Active || !PlayerStore.HasInstance) return;
            int day = Lincoln.Day();
            if (ModHelper.GetModDataInt(GunsmithMod.ModId, TickKey, -1) == day) return;
            var list = Orders();
            if (list.Count == 0) return;
            foreach (var order in list) if (order.Nights > 0) --order.Nights;
            SaveOrders(list);
            ModHelper.SetModDataInt(GunsmithMod.ModId, TickKey, day);
        }

        internal static void Restore(PlayerStore store)
        {
            if (Active && store.storeState == PlayerStore.StoreState.MORNING) OnMorning();
        }

        internal static void OnMorning()
        {
            if (!Active || !PlayerStore.HasInstance || EmporiumEntry.Instance == null) return;
            if (!Appointments.LincolnDeliveryDue()) return;
            int remaining = Deliver(out string elsewhere);
            var store = PlayerStore.Instance;
            if (remaining > 0 && !store.futurStoreClientIdQueue.Contains(CourierId))
                store.QueueFuturClient(CourierId, 0);
            if (StoreUIManager.Instance == null) return;
            bool ava = Lincoln.AvaOnDuty();
            int level = Math.Max(1, Lincoln.Level());
            string line = remaining > 0 ? (ava ? LincolnTexts.AvaNoRoom : LincolnTexts.YuriNoRoom)[level].Get()
                : elsewhere == null ? (ava ? LincolnTexts.AvaDelivered : LincolnTexts.YuriDelivered)[level].Get()
                : (ava ? LincolnTexts.AvaDeliveredElsewhere : LincolnTexts.YuriDeliveredElsewhere)[level].Format(elsewhere);
            StoreUIManager.Instance.Notify(Lincoln.OnDutyName() + " · " + line, "default");
        }

        // The delivery: Yuri, or Ava on his day off; Ava first says who she is to a player who never met her (3-1).
        internal static StoreClient CreateCourier()
        {
            if (!Appointments.LincolnDeliveryDue())
                return null;
            bool ava = Lincoln.AvaOnDuty();
            var c = new StoreClient();
            c.identifier = CourierId;
            c.displayName = ava ? Lincoln.DaughterName() : Lincoln.DealerName();
            c.spriteName = Lincoln.OnDutyPortrait();
            c.clientFaction = "FACTION_LOWER_LEVEL";
            c.isBargainAvailable = false;
            c.nonShootable = true;
            c.clientIntent = (StoreClient.ClientIntent)2;
            c.isRegularSellDisable = true;
            string name = c.displayName;
            Dialogue line = c.mainDialogue;
            if (ava && !Lincoln.AvaMet())
            {
                LincolnTexts.Line[] intro = LincolnTexts.AvaIntro[Lincoln.Level() >= 2 ? 1 : 0];
                line = c.mainDialogue.SetText(name, intro[0].Get()).SetStartAction(Lincoln.SetAvaMet).NextDialogue().SetText(name, intro[1].Get()).NextDialogue();
            }
            else if (ava)
                c.mainDialogue.SetStartAction(Lincoln.SetAvaMet);
            Dialogue delivery = line;
            delivery.SetText(name, (ava ? LincolnTexts.AvaDelivered : LincolnTexts.YuriDelivered)[Math.Max(1, Lincoln.Level())].Get());
            Action handOver = () => HandOver(c, ava, delivery);
            delivery.startAction = (Action)Delegate.Combine(delivery.startAction, handOver);
            c.allDoneDialogue = new Dialogue().SetText(name, (ava ? LincolnTexts.AvaDeliveryBye : LincolnTexts.YuriDeliveryBye)[Math.Max(1, Lincoln.Level())].Get())
                .SetEndAction(Leave);
            c.CompleteClientCreation(false);
            return c;
        }

        // Every order that is due, as Phone.HandOver: without room for a box the one on duty waits until the player has made some.
        private static void HandOver(StoreClient courier, bool ava, Dialogue line)
        {
            int level = Math.Max(1, Lincoln.Level());
            string name = courier.displayName;
            string elsewhere;
            int noRoom = Deliver(out elsewhere);
            if (line.choices != null)
                line.choices.Clear();
            if (noRoom > 0)
            {
                line.SetText(name, (ava ? LincolnTexts.AvaNoRoom : LincolnTexts.YuriNoRoom)[level].Get());
                line.SetEndAction(null);
                Dialogue cleared = new Dialogue().SetText("PLAYER", LincolnTexts.Cleared.Get());
                line.AddChoice(DirectoryMaster.Item("$", true), "", "", cleared, () => HandOver(courier, ava, cleared.NextDialogue()));
                return;
            }
            line.SetText(name, elsewhere != null
                ? (ava ? LincolnTexts.AvaDeliveredElsewhere : LincolnTexts.YuriDeliveredElsewhere)[level].Format(elsewhere)
                : (ava ? LincolnTexts.AvaDelivered : LincolnTexts.YuriDelivered)[level].Get());
            line.NextDialogue().SetText(name, (ava ? LincolnTexts.AvaDeliveryBye : LincolnTexts.YuriDeliveryBye)[level].Get()).SetEndAction(Leave);
        }

        internal static int Deliver(out string elsewhere)
        {
            elsewhere = null;
            if (!Active) return 0;
            var orders = Orders();
            int remaining = 0;
            foreach (var order in new List<Order>(orders))
            {
                if (order.Nights > 0) continue;
                var good = LincolnGoods.Find(order.Key);
                if (good == null)
                {
                    PlayerStore.Instance.ModCash(order.Price, false);
                }
                else
                {
                    if (!LincolnGoods.Exists(good)) { remaining++; continue; }
                    GameItem item = good.Pack == null ? LincolnGoods.Make(good, (Grade)order.Condition)
                        : DeliveryBoxes.FilledPack(good.Pack);
                    if (item == null) { remaining++; continue; }
                    GeneralHelper.SetItemOwned(item, true);
                    GeneralHelper.TrackBuyPrice(item, order.Price);
                    item.EnableTag(LincolnGoods.Purchased, false);
                    if (!DeliveryBoxes.PlaceItem(item, ref elsewhere))
                    {
                        item.Destroy();
                        remaining++;
                        continue;
                    }
                }
                orders.Remove(order);
                SaveOrders(orders);
            }
            return remaining;
        }

        private static void Leave()
        {
            if (DialogUIManager.Instance != null)
                DialogUIManager.Instance.CurrentClientLeave(1f);
        }
    }

    // The phone book names the line by the game's client names (StorePhoneClient.GetLocalizedDisplayName); this one has none there.
    [HarmonyPatch(typeof(StorePhoneClient), nameof(StorePhoneClient.GetLocalizedDisplayName))]
    internal static class LincolnContactNamePatch
    {
        private static void Postfix(StorePhoneClient __instance, ref string __result)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (LincolnPhone.IsContact(__instance))
                __result = Lincoln.ShopName();
            else if (__instance != null && __instance.dialogFuncId == Phone.DialogFuncId)
                __result = Phone.Name();
        }
    }
}
