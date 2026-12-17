using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using static GunsmithExpansion.G009UISystems;
using Grade = ItemFeatureList.EquipmentCondition;

namespace GunsmithExpansion
{
    internal static class LincolnGoods
    {
        internal enum Kind
        {
            Gun,
            RareGun,
            GunMod,
            Rounds,
            Reloading,
            Material,
            Pack,
            Chip,
            Module,
            Storage,
            Book,
        }

        internal enum Pricing
        {
            Markup,
            PhoneCatalog,
            Pack,
        }

        internal sealed class Good
        {
            internal string Key;
            internal string ItemId;
            internal Kind Kind;
            internal Pricing Pricing;
            internal G009Data.ShelfDef ShelfDef;
            internal Phone.Pack Pack;
            internal bool QuotaExempt { get { return ShelfDef.QuotaExempt; } }
            internal bool OccupiesPhoneQuota { get { return ShelfDef.OccupiesPhoneQuota; } }
        }

        private const string Mod = GunsmithMod.ModId;
        private const string StartKey = "lincoln_cycle_start";
        private const string NextKey = "lincoln_next_restock";
        private const string CycleKey = "lincoln_cycle_id";
        internal const string PhoneUsed = "lincoln_phone_used";
        internal const string Purchased = "GSE_LINCOLN_PURCHASE_TAG";
        private static readonly Random rng = new Random();
        private static readonly Dictionary<string, Good> index = new Dictionary<string, Good>(StringComparer.Ordinal);
        private static readonly Dictionary<string, int[]> shapes = new Dictionary<string, int[]>(StringComparer.Ordinal);
        private static List<Good> catalog;

        private static Kind Classify(G009Data.ShelfDef r)
        {
            switch (r.Tab)
            {
                case "firearms": return r.NightDisplayOnly ? Kind.RareGun : Kind.Gun;
                case "accessories_and_magazines": return Kind.GunMod;
                case "ammo_and_reloading": return r.SubCategory == "finished_ammo" ? Kind.Rounds : Kind.Reloading;
                case "chips_and_modules": return r.SubCategory == "printer_module" ? Kind.Module : Kind.Chip;
                default:
                    switch (r.SubCategory)
                    {
                        case "fixed_material_pack": return Kind.Pack;
                        case "loose_repair_material": return Kind.Material;
                        case "manual": return Kind.Book;
                        default: return Kind.Storage;
                    }
            }
        }

        internal static List<Good> All()
        {
            if (catalog != null) return catalog;
            var result = new List<Good>(G009Data.LincolnShelves.Length);
            index.Clear();
            foreach (var row in G009Data.LincolnShelves)
            {
                if (G009Data.TryGetRetiredItem(row.ItemId, out _)) continue;
                var good = new Good {
                    Key = row.SkuKey, ItemId = row.ItemId, ShelfDef = row, Kind = Classify(row),
                    Pricing = row.PricingMode == "PhoneCatalog" ? Pricing.PhoneCatalog :
                        row.PricingMode == "Pack" ? Pricing.Pack : Pricing.Markup,
                    Pack = Phone.FindPack(row.ItemId)
                };
                index.Add(good.Key, good);
                if (good.Key != good.ItemId) index.Add(good.ItemId, good);
                result.Add(good);
            }
            catalog = result;
            return result;
        }

        internal static Good Find(string id)
        {
            All();
            return id != null && index.TryGetValue(id, out var row) ? row : null;
        }

        internal static bool Exists(Good g)
        {
            if (g == null || g.ShelfDef.RequiresAddOn2077 && !AddOn2077.Enabled()) return false;
            return g.Kind == Kind.Pack ? g.Pack != null && DeliveryBoxes.Registered(DeliveryBoxes.CartonId) :
                DirectoryMaster.Has<GameItem>(g.ItemId);
        }

        internal static int[] Cells(Good g)
        {
            return g == null ? null : Probe(g.Kind == Kind.Pack ? DeliveryBoxes.CartonId : g.ItemId);
        }

        private static int[] FastCells(string id)
        {
            if (ItemShapes.TryGetSize(id, out int cols, out int rows)) return new[] { cols, rows };
            if (id.StartsWith("printer_chip_", StringComparison.Ordinal) || id.StartsWith("gse_chip_", StringComparison.Ordinal))
                return new[] { 1, 1 };
            return null;
        }

        private static int[] Probe(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;
            int[] cells;
            if (shapes.TryGetValue(id, out cells))
                return cells;
            if (!DirectoryMaster.Has<GameItem>(id))
            {
                shapes[id] = null;
                return null;
            }
            cells = FastCells(id);
            if (cells != null)
            {
                shapes[id] = cells;
                return cells;
            }
            GameItem probe = null;
            try
            {
                probe = DirectoryMaster.Item(id, false);
                GridShape s = probe != null ? probe.modifiedShape ?? probe.shape : null;
                cells = s != null ? new[] { Math.Max(1, s.width), Math.Max(1, s.height) } : null;
            }
            catch (Exception)
            {
                cells = null;
            }
            if (probe != null)
                probe.Destroy();
            shapes[id] = cells;
            return cells;
        }

        internal static void Forget()
        {
            shapes.Clear();
            catalog = null;
            index.Clear();
        }

        // Only scalar stock records are stored. A cycle change invalidates every previous sale count.
        internal static int EnsureCycle()
        {
            if (!Active || !PlayerStore.HasInstance) return 0;
            int today = Lincoln.Day();
            int cycle = ModHelper.GetModDataInt(Mod, CycleKey, 0);
            int next = ModHelper.GetModDataInt(Mod, NextKey, 0);
            if (cycle > 0 && today < next) return cycle;
            cycle++;
            ModHelper.SetModDataInt(Mod, CycleKey, cycle);
            ModHelper.SetModDataInt(Mod, StartKey, today);
            ModHelper.SetModDataInt(Mod, NextKey, today + Lincoln.RestockInterval());
            ModHelper.SetModDataInt(Mod, PhoneUsed, 0);
            LincolnQuests.OnRestockCycle(today);
            return cycle;
        }

        internal static void OnLevelChanged(int level)
        {
            if (!Active || !ModHelper.HasModData(Mod, StartKey)) return;
            int today = Lincoln.Day();
            int start = ModHelper.GetModDataInt(Mod, StartKey, today);
            int next = ModHelper.GetModDataInt(Mod, NextKey, today + 1);
            int proposed = Math.Max(today + 1, start + G009Data.LincolnRestockIntervalByLevel[level]);
            ModHelper.SetModDataInt(Mod, NextKey, Math.Min(next, proposed));
        }

        internal static int DaysUntilRestock()
        {
            EnsureCycle();
            return Math.Max(1, ModHelper.GetModDataInt(Mod, NextKey, 0) - Lincoln.Day());
        }

        private static int Sold(Good g, int cycle)
        {
            string record = ModHelper.GetModData(Mod, "lincoln_stock_" + g.Key, "");
            if (string.IsNullOrEmpty(record)) return 0;
            string[] fields = record.Split('|');
            return fields.Length == 2 && int.TryParse(fields[0], out int id) && id == cycle &&
                int.TryParse(fields[1], out int sold) ? Math.Max(0, sold) : 0;
        }

        internal static int Left(Good g)
        {
            return !Active || g == null ? 0 : Math.Max(0, g.ShelfDef.StandardRestockQty - Sold(g, EnsureCycle()));
        }

        internal static void Take(Good g, int count)
        {
            if (!Active || g == null || count < 1) return;
            int cycle = EnsureCycle();
            int used = Sold(g, cycle);
            int n = used + Math.Min(count, Math.Max(0, g.ShelfDef.StandardRestockQty - used));
            ModHelper.SetModData(Mod, "lincoln_stock_" + g.Key, cycle + "|" + n);
        }

        internal static bool Unlocked(Good g)
        {
            return g != null && g.ShelfDef.MinLoyaltyLevel <= Lincoln.Level() &&
                g.ShelfDef.PermitRequired <= GunSupply.PermitTop() &&
                (string.IsNullOrEmpty(g.ShelfDef.QuestUnlockId) || LincolnQuests.IsCompleted(g.ShelfDef.QuestUnlockId));
        }

        internal static string UnlockBlocker(Good g)
        {
            var r = g.ShelfDef;
            if (!string.IsNullOrEmpty(r.QuestUnlockId) && !LincolnQuests.IsCompleted(r.QuestUnlockId))
                return Label("Complete ", "Выполните ", "Terminer ", "Completa ", "要達成 ", "需完成") + G009Texts.QuestTitle(r.QuestUnlockId);
            if (Lincoln.Level() < r.MinLoyaltyLevel) return G009Texts.UI("header_loyalty") + " Lv." + r.MinLoyaltyLevel;
            if (GunSupply.PermitTop() < r.PermitRequired) return PermitLabel(r.PermitRequired);
            if (!Exists(g)) return Label("Unavailable", "Недоступно", "Indisponible", "No disponible", "取扱なし", "暂未供应");
            if (Left(g) == 0) return G009Texts.UI("sold_out_wait_restock");
            return null;
        }

        internal static string PermitLabel(int level)
        {
            return string.Format(Label("Class {0} permit required", "Нужна лицензия {0}", "Permis {0} requis",
                "Se requiere licencia {0}", "クラス {0} の許可が必要", "需要{0}级武器许可证"), level == 1 ? "I" : level == 2 ? "II" : "III");
        }

        internal static string Restriction(int level)
        {
            if (level <= 0) return "";
            if (level > 3) return Label("Critical contraband", "Особо опасная контрабанда", "Contrebande critique",
                "Contrabando crítico", "特級禁制品", "特级违禁");
            return Text.TierName(level == 1 ? "一档" : level == 2 ? "二档" : "三档");
        }

        internal static List<Good> RollRare(int level, int permit)
        {
            var found = new List<Good>();
            foreach (string group in new[] { "antique", "special", "addon_t3", "addon_t4" })
            {
                var pool = All().FindAll(g => g.ShelfDef.NightPool == group && permit >= g.ShelfDef.PermitRequired &&
                    Unlocked(g) && Exists(g) && Left(g) > 0);
                if (pool.Count > 0 && rng.Next(100) < pool[0].ShelfDef.NightSpawnProbByLevel[level])
                    found.Add(pool[rng.Next(pool.Count)]);
            }
            var showcase = LincolnQuests.TakeShowcase();
            if (showcase != null && !found.Contains(showcase)) found.Insert(0, showcase);
            return found;
        }

        internal static bool IsRegularGun(Good g) { return g != null && g.Kind == Kind.Gun; }

        // A gun's condition at the shop (342 ② to ⑥) and the conditions the phone offers.
        internal static ItemFeatureList.EquipmentCondition RollCondition(Good g, int level)
        {
            int roll = rng.Next(100);
            if (level >= 4 && g.Kind == Kind.Gun)
                return roll < 50 ? ItemFeatureList.EquipmentCondition.Excellent : ItemFeatureList.EquipmentCondition.New;
            if (level >= 3)
                return roll < 30 ? ItemFeatureList.EquipmentCondition.Good : roll < 70 ? ItemFeatureList.EquipmentCondition.Excellent : ItemFeatureList.EquipmentCondition.New;
            if (level >= 2)
                return roll < 50 ? ItemFeatureList.EquipmentCondition.Good : ItemFeatureList.EquipmentCondition.Excellent;
            return ItemFeatureList.EquipmentCondition.Good;
        }

        internal static List<ItemFeatureList.EquipmentCondition> PhoneConditions(int level)
        {
            var list = new List<ItemFeatureList.EquipmentCondition> { ItemFeatureList.EquipmentCondition.Good };
            if (level >= 2)
                list.Add(ItemFeatureList.EquipmentCondition.Excellent);
            if (level >= 3)
                list.Add(ItemFeatureList.EquipmentCondition.New);
            return list;
        }

        internal static bool IsGun(Good g)
        {
            return g != null && (g.Kind == Kind.Gun || g.Kind == Kind.RareGun);
        }

        // The item of a good, not owned, with its condition; a pack in its labelled carton. null when it cannot be made.
        internal static GameItem Make(Good g, ItemFeatureList.EquipmentCondition condition)
        {
            if (g == null)
                return null;
            if (g.Kind == Kind.Pack)
                return MakePack(g);
            GameItem item = DirectoryMaster.Item(g.ItemId, true);
            if (item == null)
                return null;
            if (IsGun(g))
                GunHelper.SetEquipmentCondition(item, condition);
            GeneralHelper.SetItemOwned(item, false);
            return item;
        }

        private static GameItem MakePack(Good g)
        {
            GameItem box = DeliveryBoxes.FilledPack(g.Pack);
            if (box == null)
                return null;
            GeneralHelper.SetItemOwned(box, false);
            DeliveryBoxes.SetContentsOwned(box, false);
            // The carton is worth what the pack costs less what is in it, so that the pack costs its price (GameItem.GetNegociatedValue
            // adds the contents); its contents keep their own values.
            long inside = DeliveryBoxes.ContentsValue(box);
            box.SetValue(Math.Max(0, Phone.PackPrice(g.Pack) - inside));
            return box;
        }

        internal const string MarkupFeature = "gseLincolnMarkup";
        internal const string CatalogFeature = "gseLincolnCatalog";
        internal const string DiscountFeature = "gseLincolnDiscount";

        internal static int Markup()
        {
            return Difficulty.Rules != null ? Difficulty.Rules.retiredSupplierMarkup : 15;
        }

        // The price features of the shop on an item of it (as Dr. Jackson's, ItemFeatureList.InventorMarkup): the supplier markup in
        // the market stage, which the game adds to the item's other market changes, and the phone's 1.3 and the discount in the final
        // stage, which the game multiplies.
        internal static void AddPriceFeatures(GameItem item, Good g, int discount)
        {
            if (item == null || g == null || GeneralHelper.IsItemOwned(item))
                return;
            if (g.Pricing != Pricing.Pack && !item.IsAlreadyContainFeatureWithId(MarkupFeature) && Markup() != 0)
                item.AddItemFeature(Feature(MarkupFeature, ItemFeature.ValueStage.Market, Markup()));
            if (g.Pricing == Pricing.PhoneCatalog && !item.IsAlreadyContainFeatureWithId(CatalogFeature))
                item.AddItemFeature(Feature(CatalogFeature, ItemFeature.ValueStage.Final, (int)Math.Round((Phone.PriceFactor - 1) * 100)));
            if (discount > 0 && !item.IsAlreadyContainFeatureWithId(DiscountFeature))
                item.AddItemFeature(Feature(DiscountFeature, ItemFeature.ValueStage.Final, -discount));
        }

        private static ItemFeature Feature(string id, ItemFeature.ValueStage stage, int percent)
        {
            var f = new ItemFeature((ItemFeature.FeatureType)6);
            f.identifier = id;
            f.category = id;
            f.valueStage = stage;
            string text = LocHelper.GetLocalizedMechanic(percent < 0 ? "item_feature_discount" : "item_feature_supplier_markup", new object[0]);
            f.SetPublicDisplay(text);
            f.SetActualDisplay(text);
            f.isFeatureMatch = true;
            f.SetPreExposedValueMod(percent, true);
            return f;
        }


        internal static int Price(Good g, Grade condition)
        {
            if (g == null) return -1;
            decimal basePrice = g.ShelfDef.BaseValue;
            if (g.Kind == Kind.Pack) basePrice = Phone.PackPrice(g.Pack);
            else
            {
                if (IsGun(g)) basePrice *= condition == Grade.New ? 1.25m : condition == Grade.Excellent ? 1.12m : 1m;
                if (g.Pricing == Pricing.PhoneCatalog) basePrice *= 1.3m;
                basePrice *= (100 + Markup()) / 100m;
            }
            return (int)Math.Ceiling(basePrice * (100 - Lincoln.Discount()) / 100m);
        }

        internal static string DisplayName(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            if (G009Texts.TryGetWeaponName(id, out var value) || G009Texts.TryGetAccessoryName(id, out value) ||
                G009Texts.TryGetItemName(id, out value)) return value;
            var gun = Array.Find(Catalog.Guns, x => x.Id == id);
            if (gun != null) return Text.GunName(gun);
            var part = Array.Find(Catalog.Mods, x => x.Id == id);
            if (part != null) return Text.ModName(part);
            var pack = Phone.FindPack(id);
            if (pack != null) return Phone.PackTitle(pack);
            if (DirectoryMaster.Has<GameItem>(id))
            {
                string gameName = GeneralHelper.GetDisplayNameFromID(id);
                if (!string.IsNullOrEmpty(gameName) && gameName != id && !gameName.StartsWith("[Unknown", StringComparison.Ordinal))
                    return gameName;
            }
            return Label("Item", "Предмет", "Objet", "Artículo", "アイテム", "物品");
        }

        internal static string Name(Good good, Grade grade)
        {
            string name = DisplayName(good.ItemId);
            return IsGun(good) ? name + " · " + ConditionName(grade) : name;
        }

        internal static string ConditionName(ItemFeatureList.EquipmentCondition condition)
        {
            switch (condition)
            {
                case ItemFeatureList.EquipmentCondition.New: return Text.Pick("全新", "new");
                case ItemFeatureList.EquipmentCondition.Excellent: return Text.Pick("极佳", "excellent");
                case ItemFeatureList.EquipmentCondition.Fair: return Text.Pick("一般", "fair");
                case ItemFeatureList.EquipmentCondition.Poor: return Text.Pick("较差", "poor");
                default: return Text.Pick("良好", "good");
            }
        }
    }

    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetNegociatedValue))]
    internal static class LincolnPriceRoundingPatch
    {
        private static void Postfix(GameItem __instance, ref long __result)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode || !LincolnShop.Here()) return;
            if (LincolnShop.TryQuote(__instance, out int value)) __result = value;
        }
    }
}
