using System;
using System.Collections.Generic;
using HarmonyLib;

namespace GunsmithExpansion
{
    // Only the five mod calibers need factories. The stock pools also use the game's
    // three shotgun variants, with a single caliber-based request for bulk buyers.
    internal static class Ammo
    {
        internal const int VendorPercent = 50;
        internal const int ThiefPercent = 20;
        internal const int CratePercent = 15;
        private static readonly Random rng = new Random();
        private static readonly HashSet<string> registered = new HashSet<string>();

        internal sealed class Family
        {
            internal string Id;
            internal string Picture;
            internal int Caliber;
            internal string NameZh;
            internal string NameEn;
            internal bool BlackMarket;
            internal int VanillaValue;
            internal int VanillaLevel;

            internal int Value
            {
                get { return Caliber == 12 ? VanillaValue : Catalog.Ammo[Caliber][0]; }
            }

            internal int Contraband
            {
                get { return Caliber == 12 ? VanillaLevel : Catalog.Ammo[Caliber][1]; }
            }
        }

        internal static readonly Family[] Families =
        {
            new Family { Id = "gse_ammo_556", Picture = "ammo_556", Caliber = 556, NameZh = "中间威力步枪弹", NameEn = "Intermediate rifle rounds" },
            new Family { Id = "gse_ammo_762", Picture = "ammo_762", Caliber = 762, NameZh = "全威力步枪弹", NameEn = "Full-power rifle rounds" },
            new Family { Id = "gse_ammo_50", Picture = "ammo_50", Caliber = 50, NameZh = "重型弹", NameEn = "Heavy rounds", BlackMarket = true },
            new Family { Id = "gse_ammo_40", Picture = "ammo_40", Caliber = 40, NameZh = "40 毫米榴弹", NameEn = "40 mm grenades", BlackMarket = true },
            new Family { Id = "gse_ammo_45", Picture = "ammo_45", Caliber = 45, NameZh = ".45 手枪弹", NameEn = ".45 rounds" },
        };

        private static Family Shell(string id, int value, int level)
        {
            return new Family
            {
                Id = id, Caliber = 12, VanillaValue = value, VanillaLevel = level,
                NameZh = "12 号霰弹", NameEn = "12-gauge shells",
            };
        }

        internal static readonly List<Family> StockFamilies = new List<Family>(Families)
        {
            Shell("shotgun_ammo", 40, 1),
            Shell("shotgun_ammo_p", 46, 2),
            Shell("shotgun_ammo_nl", 34, 0),
        };

        internal static void Register(ModItemDirectory directory)
        {
            registered.Clear();
            foreach (Family family in Families)
            {
                Family f = family;
                if (!ModHelper.ModFileExists(GunsmithMod.ModId, "Textures/Items/" + f.Picture + ".png"))
                    continue;
                directory.Add(f.Id, () => Create(directory, f));
                registered.Add(f.Id);
            }
            GunsmithMod.Log("registered " + registered.Count + " ammunition families");
        }

        internal static bool IsRegistered(Family f)
        {
            return f.Caliber == 12 ? DirectoryMaster.Has<GameItem>(f.Id) : registered.Contains(f.Id);
        }

        // Built like the game's GunsItemDirectory.SmallPistolRound, ammunition type tag included (the game's
        // AmmoBoxHelper.Package reads it from the rounds it boxes).
        private static GameItem Create(ModItemDirectory directory, Family f)
        {
            GameItem item = directory.Empty().SetSpriteAndShapeFromMod(GunsmithMod.ModId, f.Picture);
            item.name = Text.Pick(f.NameZh, f.NameEn);
            item.shortDescription = string.Format(Text.Pick("适用口径：{0}。", "Caliber: {0}."), GunHelper.GetCaliberName(f.Caliber));
            item.SetValue(f.Value);
            ContrabandHelper.InitContrabandItem(item, f.Contraband);
            item.SetGameItemType("AMMUNITION");
            int caliber = f.Caliber;
            item.ModifyTag("GUN_CALIBER_TAG", state => state.Enable().SetInt(caliber), false);
            item.ModifyTag("AMMO_TYPE_TAG", state => state.Enable().SetString("NORMAL_AMMO"), false);
            return item;
        }

        internal static int PermitTop()
        {
            for (int level = 3; level >= 1; level--)
            {
                if (PermitHelper.HavePermit("FIREARM", level))
                    return level;
            }
            return 0;
        }

        private static List<Family> Available(Func<Family, bool> which)
        {
            var list = new List<Family>();
            foreach (Family f in StockFamilies)
            {
                if (IsRegistered(f) && which(f))
                    list.Add(f);
            }
            return list;
        }

        private static void Put(Family f, int count)
        {
            for (int i = 0; i < count; i++)
                Sellers.Offer(f.Id);
        }

        // The game's lower level gunsmith: the families the permit covers.
        internal static void StockVendor(StoreClient client)
        {
            int top = Math.Max(1, PermitTop());
            List<Family> legal = Available(f => !f.BlackMarket && f.Contraband <= top);
            if (legal.Count == 0 || rng.Next(100) >= VendorPercent)
                return;
            Family pick = legal[rng.Next(legal.Count)];
            int count = 2 + rng.Next(3);
            Sellers.AfterStock(client, () =>
            {
                if (PlayerStore.Instance != null)
                    Put(pick, count);
            });
        }

        // Thieves: heavy rounds and grenades, stolen.
        internal static void StockThief(StoreClient client)
        {
            List<Family> heavy = Available(f => f.BlackMarket);
            if (client == null || heavy.Count == 0 || !RNG.Roll(ThiefPercent * Factions.ThiefGunFactor()))
                return;
            Family pick = heavy[rng.Next(heavy.Count)];
            int count = 1 + rng.Next(3);
            Sellers.AfterStock(client, () =>
            {
                if (PlayerStore.Instance == null)
                    return;
                for (int i = 0; i < count; i++)
                    Sellers.Offer(pick.Id, true);
            });
        }

        // Crates: security crates hold legal long gun ammunition, evidence crates the rest.
        internal static void FillCrate(GameItem crate, bool evidence)
        {
            List<Family> fit = Available(f => evidence ? f.Contraband >= 3 : f.Contraband <= 2);
            if (crate == null || fit.Count == 0 || rng.Next(100) >= CratePercent)
                return;
            Family pick = fit[rng.Next(fit.Count)];
            for (int i = 0; i < 2; i++)
            {
                GameItem round = DirectoryMaster.Item(pick.Id, true);
                if (round != null && GraphUtils.TryAcceptAll(crate, round, -1) != 0)
                    round.Destroy();
            }
        }

        // The sign asks for a caliber. All three native variants satisfy a single request.
        internal static List<Family> Asked()
        {
            int top = PermitTop();
            return Available(f => f.Contraband <= top && (f.Caliber != 12 || f.Id == "shotgun_ammo"));
        }

        // A task of the gunsmith sign's customers (GunsmithSign.CreateCustomer), from the second firearm permit on: a batch of one family, as a lower
        // level buyer or a mercenary.
        internal static bool CanSellInBulk()
        {
            return PermitTop() >= 2 && Asked().Count > 0;
        }

        private static List<Family> FitFor(string kind, List<Family> families)
        {
            return families.FindAll(f => kind == "LL" ? f.Caliber == 12 || f.Caliber == 556 : f.Caliber != 12);
        }

        internal static StoreClient CreateSignCustomer()
        {
            List<Family> can = Asked();
            string kind = GunsmithSign.PickKind(2);
            List<Family> fit = FitFor(kind, can);
            // A family one kind does not ask for: the other kind comes.
            if (fit.Count == 0)
            {
                kind = kind == "LL" ? "Merc" : "LL";
                fit = FitFor(kind, can);
            }
            if (fit.Count == 0)
                return null;
            return CreateBuyer(GunsmithSign.Look(kind), fit[rng.Next(fit.Count)], 6 + rng.Next(7));
        }

        // Like the game's buyer who asks for ammunition after a gun (StoreClientListGun.ConvertToBuyer with
        // GetAmmoBudget) the line gives the budget only: the store's price adds the game's retail and controlled goods
        // markups at the counter (GameItem.IsApplyMarkUp), so the number of rounds the budget covers is known there.
        internal static StoreClient CreateBuyer(StoreClient look, Family f, int count)
        {
            var client = new StoreClient();
            client.identifier = "gseAmmoBuyer";
            client.displayName = look.displayName;
            client.spriteName = look.spriteName;
            client.clientFaction = look.clientFaction;
            client.clientIntent = StoreClient.ClientIntent.BUY;
            client.SetBudget(f.Value * count * 120 / 100);
            client.noAcceptingContraband = false;
            client.clientBuyingTagList.Clear();
            int caliber = f.Caliber;
            client.willAcceptItem = item => GunHelper.IsAmmunitionOfCaliber(item, caliber);
            client.mainDialogue.SetText(client.displayName, string.Format(Text.Pick("我想成批买些{0}，预算 {1} 信用点。", "I need {0} in bulk. My budget is {1} credits."),
                Text.Pick(f.NameZh, f.NameEn), client.GetBudget()));
            client.AddBasicDialog();
            client.CompleteClientCreation(false);
            GunsmithMod.Log("ammunition buyer for " + f.Id + " x " + count);
            return client;
        }
    }

    // Both CreateDeliveryFollowUp and the physical reward picker roll here. Filter the
    // result before it is applied or saved, leaving the gun and any launcher caliber intact.
    [HarmonyPatch(typeof(StoreClientListGun), nameof(StoreClientListGun.RollDeliveryFollowUp))]
    internal static class AmmoFollowUpPatch
    {
        private static bool Blocked(int caliber, int permit)
        {
            Ammo.Family family = Array.Find(Ammo.Families, f => f.Caliber == caliber);
            return family != null && family.Contraband > permit;
        }

        private static void Postfix(ref StoreClientListGun.DeliveryFollowUp __result)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (__result != null && __result.wantsAmmo)
                Filter(ref __result, Ammo.PermitTop());
        }

        internal static void Filter(ref StoreClientListGun.DeliveryFollowUp roll, int permit)
        {
            roll.modCalibers?.RemoveAll(caliber => Blocked(caliber, permit));
            if (!Blocked(roll.caliber, permit))
                return;
            if (roll.modCalibers != null && roll.modCalibers.Count > 0)
            {
                roll.caliber = roll.modCalibers[0];
                roll.modCalibers.RemoveAt(0);
                return;
            }
            roll.caliber = 0;
            roll.wantsAmmo = false;
            roll.budget = (roll.wantsMelee ? StoreClientListGun.GetMeleeBudget(roll.tier) : 0)
                + (roll.wantsMunition ? StoreClientListGun.GetMunitionBudget(roll.tier) : 0);
            if (!roll.wantsMelee && !roll.wantsMunition)
                roll = null;
        }
    }

    [HarmonyPatch(typeof(StoreClientList), nameof(StoreClientList.CreateGunsmith))]
    internal static class AmmoVendorPatch
    {
        private static void Postfix(StoreClient __result)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            Ammo.StockVendor(__result);
        }
    }

    [HarmonyPatch(typeof(StoreClientList), nameof(StoreClientList.CreateThief))]
    internal static class AmmoThiefPatch
    {
        private static void Postfix(StoreClient __result)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            Ammo.StockThief(__result);
        }
    }
}
