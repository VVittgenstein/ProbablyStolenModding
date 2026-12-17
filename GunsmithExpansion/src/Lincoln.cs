using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;

namespace GunsmithExpansion
{
    internal static class Lincoln
    {
        internal const long Number = 3955;
        internal const int FirstVisitDay = 3;
        internal const string DealerPortrait = "gse_arms_dealer";
        internal const string DaughterPortrait = "gse_arms_dealer_daughter";
        internal static readonly int[] Thresholds = { 0, 10, 30, 60, 100 };
        internal static readonly int[] PhoneWeekly = { 0, 2, 3, 4, 5 };
        internal const int CreditsPerPointSpent = 100;
        internal const int CreditsPerPointSold = 500;

        private const string IntroducedKey = "lincoln_introduced";
        private const string SpentKey = "lincoln_spent";
        private const string SalesKey = "lincoln_gun_sales";
        private const string NotifiedKey = "lincoln_notified";
        private const string GreetedYuriKey = "lincoln_greeted_yuri";
        private const string GreetedAvaKey = "lincoln_greeted_ava";
        private const string AvaMetKey = "lincoln_ava_met";
        private const string OffPrefix = "lincoln_off_";
        private static readonly Random rng = new Random();

        internal static string DealerName()
        {
            return LincolnTexts.Yuri.Get();
        }

        internal static string DaughterName()
        {
            return LincolnTexts.Ava.Get();
        }

        internal static string ShopName()
        {
            return LincolnTexts.ShopName.Get();
        }

        internal static int Day()
        {
            return StoreStation.GetDayCounter();
        }

        internal static bool Introduced()
        {
            return ModHelper.GetModDataBool(GunsmithMod.ModId, IntroducedKey, false);
        }

        internal static void SetIntroduced()
        {
            if (!G009UISystems.Active || Introduced()) return;
            ModHelper.SetModDataBool(GunsmithMod.ModId, IntroducedKey, true);
            if (Level() >= 1) LincolnPhone.EnsureContact();
            GunsmithMod.Log("Yuri Lincoln introduced on day " + Day());
        }

        private const string QuestKey = "lincoln_quest_loyalty";

        // Keep the sale remainder in lifetime credits, including across save/load.
        internal static int Hundredths()
        {
            long spent = Math.Max(0, ModHelper.GetModDataInt(GunsmithMod.ModId, SpentKey, 0));
            long sold = Math.Max(0, ModHelper.GetModDataInt(GunsmithMod.ModId, SalesKey, 0));
            long quests = ModHelper.GetModDataInt(GunsmithMod.ModId, QuestKey, 0);
            long units = spent * 100 / CreditsPerPointSpent + sold * 100 / CreditsPerPointSold + quests;
            return (int)Math.Max(0L, Math.Min(int.MaxValue, units));
        }

        internal static string PointsText()
        {
            int h = Hundredths();
            return (h / 100).ToString(CultureInfo.InvariantCulture) + "." + (h % 100).ToString("00", CultureInfo.InvariantCulture);
        }

        internal static int Level()
        {
            int score = Hundredths();
            for (int i = Thresholds.Length - 1; i > 0; i--)
                if (score >= Thresholds[i] * 100) return i;
            return 0;
        }

        internal static int DiscountPercent() { return G009Data.LincolnDiscountPctByLevel[Level()]; }
        internal static int Discount() { return DiscountPercent(); }
        internal static int WeeklyPhoneItems() { return PhoneWeekly[Level()]; }
        internal static int RestockInterval() { return G009Data.LincolnRestockIntervalByLevel[Level()]; }

        internal static void ApplyLoyaltyPenalty(int lossHundredths)
        {
            if (!G009UISystems.Active) return;
            int old = Hundredths();
            int floor = Thresholds[Level()] * 100;
            AdjustQuest((int)Math.Max(floor, old - Math.Abs((long)lossHundredths)) - old);
        }

        internal static void AddQuestLoyalty(int gainHundredths)
        {
            if (!G009UISystems.Active || gainHundredths <= 0) return;
            int level = Level();
            AdjustQuest(gainHundredths);
            AfterChange(level);
        }

        private static void AdjustQuest(int delta)
        {
            long total = (long)ModHelper.GetModDataInt(GunsmithMod.ModId, QuestKey, 0) + delta;
            ModHelper.SetModDataInt(GunsmithMod.ModId, QuestKey, (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, total)));
        }

        internal static string StatusLine()
        {
            return LincolnTexts.StatusLine[Level()].Format(PointsText());
        }

        // Credits paid to him, at the shop (LincolnShop.OnBought) or on 3955 (LincolnPhone).
        internal static void AddSpent(int credits, string what)
        {
            if (!G009UISystems.Active || credits <= 0)
                return;
            int before = Level();
            int total = Add(SpentKey, credits);
            GunsmithMod.Log("Lincoln favor: " + credits + " credits spent (" + what + "), " + total + " in all, favor " + PointsText());
            AfterChange(before);
        }

        // Credits of a gun the store sold (338): at the counter, a custom order, a reservation picked up, a contract's gun.
        internal static void AddGunSale(int credits, string what)
        {
            if (!G009UISystems.Active || credits <= 0 || !Introduced())
                return;
            int before = Level();
            int total = Add(SalesKey, credits);
            GunsmithMod.Log("Lincoln favor: gun sold for " + credits + " (" + what + "), " + total + " in all, favor " + PointsText());
            AfterChange(before);
        }

        private static int Add(string key, int credits)
        {
            long total = (long)Math.Max(0, ModHelper.GetModDataInt(GunsmithMod.ModId, key, 0)) + credits;
            int stored = (int)Math.Min(int.MaxValue, total);
            ModHelper.SetModDataInt(GunsmithMod.ModId, key, stored);
            return stored;
        }

        private static void AfterChange(int before)
        {
            int now = Level();
            if (now <= before)
                return;
            LincolnGoods.OnLevelChanged(now);
            int told = ModHelper.GetModDataInt(GunsmithMod.ModId, NotifiedKey, 0);
            if (now > told)
            {
                ModHelper.SetModDataInt(GunsmithMod.ModId, NotifiedKey, now);
                if (StoreUIManager.Instance != null)
                    StoreUIManager.Instance.Notify(LincolnTexts.LevelNotice[now].Get(), "default");
                GunsmithMod.Log("Lincoln favor level " + now + " reached");
            }
            if (now >= 1)
            {
                LincolnPhone.EnsureContact();
                LincolnItems.RelabelCards();
            }
        }

        // The first night lines (4-1, 5-1): the level each of them last greeted at, -1 when never.
        internal static int Greeted(bool ava)
        {
            return ModHelper.GetModDataInt(GunsmithMod.ModId, ava ? GreetedAvaKey : GreetedYuriKey, -1);
        }

        internal static void SetGreeted(bool ava, int level)
        {
            if (!G009UISystems.Active) return;
            ModHelper.SetModDataInt(GunsmithMod.ModId, ava ? GreetedAvaKey : GreetedYuriKey, level);
        }

        internal static bool AvaMet()
        {
            return ModHelper.GetModDataBool(GunsmithMod.ModId, AvaMetKey, false);
        }

        internal static void SetAvaMet()
        {
            if (!G009UISystems.Active) return;
            ModHelper.SetModDataBool(GunsmithMod.ModId, AvaMetKey, true);
        }

        // Who is at the shop, answers 3955 and brings its orders on a day (350 ③ ④).
        internal static bool AvaOnDuty()
        {
            return AvaOnDuty(Day());
        }

        internal static bool AvaOnDuty(int day)
        {
            if (!G009UISystems.Active || day < 8)
                return false;
            return DayOff((day - 1) / 7) == day;
        }

        internal static int DayOff(int period)
        {
            if (!G009UISystems.Active || period < 1) return 0;
            string key = OffPrefix + period.ToString(CultureInfo.InvariantCulture);
            int first = period * 7 + 1;
            int day = ModHelper.GetModDataInt(GunsmithMod.ModId, key, 0);
            if (day < first || day > first + 6)
            {
                day = first + rng.Next(7);
                ModHelper.SetModDataInt(GunsmithMod.ModId, key, day);
                GunsmithMod.Log("Yuri Lincoln takes day " + day + " off");
            }
            return day;
        }

        internal static string OnDutyName()
        {
            return AvaOnDuty() ? DaughterName() : DealerName();
        }

        internal static string OnDutyPortrait()
        {
            string key = Certificates.PortraitKey(AvaOnDuty() ? DaughterPortrait : DealerPortrait);
            return key ?? SpriteDict.GetRandomMercSpriteName();
        }

        // Each night (StorePhoneClient.OnEndDay): his first visit is queued for the next day from the night before day 3 on, and
        // again after a day he was not received (306).
        internal static void OnNight()
        {
            PlayerStore store = PlayerStore.Instance;
            if (!G009UISystems.Active || store == null || Introduced() || Day() < FirstVisitDay - 1)
                return;
            if (store.futurStoreClientIdQueue != null && store.futurStoreClientIdQueue.Contains(LincolnVisits.IntroId))
                return;
            store.QueueFuturClient(LincolnVisits.IntroId, 0);
            GunsmithMod.Log("Yuri Lincoln's first visit queued for tomorrow");
        }

        // A save loaded on or after day 3 that never received him: he comes the next day (the night queues him). Nothing else to do here.
        internal static void OnGameLoaded()
        {
            if (G009UISystems.Active && PlayerStore.HasInstance && Introduced() && Level() >= 1)
                LincolnPhone.EnsureContact();
        }

        // Gun sales (338) at the counter: the game's StoreClient.OnItemBought(item, price) from PlayerStore.SellItem. A gun
        // cabinet counts the guns inside it only, their share of the price by their value (338: 整柜出售枪柜时只计柜内枪械的成交额).
        internal static void OnClientBought(GameItem item, int price)
        {
            if (item == null || price <= 0)
                return;
            if (item.IsGameItemType("FIREARM"))
            {
                AddGunSale(price, "sold at the counter: " + item.identifier);
                return;
            }
            if (!Cabinets.IsCabinet(item))
                return;
            long guns = 0, all = Math.Max(1, item.GetNegociatedValue());
            foreach (GameSlotInventory slot in Cabinets.SlotsOf(item))
            {
                if (slot == null)
                    continue;
                foreach (GameItem inside in slot.childItems)
                {
                    if (inside != null && inside.IsGameItemType("FIREARM"))
                        guns += inside.GetNegociatedValue();
                }
            }
            if (guns > 0)
                AddGunSale((int)Math.Min(price, price * guns / all), "guns in a cabinet sold at the counter");
        }
    }

    [HarmonyPatch(typeof(StoreClient), nameof(StoreClient.OnItemBought))]
    internal static class LincolnGunSalePatch
    {
        private static void Postfix(GameItem item, int cost)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            try
            {
                Lincoln.OnClientBought(item, cost);
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("Lincoln favor from a sale: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(StorePhoneClient), nameof(StorePhoneClient.OnEndDay))]
    internal static class LincolnNightPatch
    {
        private static void Postfix()
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            try
            {
                Lincoln.OnNight();
                BlindBoxes.OnNight();
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("Lincoln at night: " + e.Message);
            }
        }
    }
}
