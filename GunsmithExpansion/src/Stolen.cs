using System;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace GunsmithExpansion
{
    // Stolen guns with filed serial numbers (final-strategy 48; first proposed by the Agent in draft 1). Some guns
    // brought in for repair, by gun sellers or by scavengers carry a filed serial number (thieves' guns
    // already come with the game's stolen mark). It does not show until the gun's surface is checked with a magnifier
    // (Repair, the check that finds hidden surface faults); the check gives the gun the game's stolen mark
    // (StolenHelper.InitStolenItem), so it shows as stolen and the game's rules for stolen goods apply from then on:
    // reporting the customer with the counter's security button pays the game's reward for a customer selling stolen
    // goods (PlayerStore.OnCustomerReported, which looks for stolen items on the counter that the store does not own),
    // and security inspections take it. A security inspection also finds a filed serial nobody has checked
    // (ContrabandHelper.InspectItem). With a repair customer the store can refuse the job, repair the gun anyway for
    // 50% more pay, or report the customer. Both rolls stay at 15% throughout Q02.
    internal static class Stolen
    {
        internal const string FiledTag = "GSE_FILED_SERIAL_TAG";
        internal const string FoundTag = "GSE_FILED_SERIAL_FOUND_TAG";
        internal const int RepairPercent = 15;
        internal const int ScavengerPercent = 15;
        internal const int RepairBonusPercent = 50;
        private static readonly Random rng = new Random();
        internal static Action<int> OnContrabandOrSerialRefused = null;
        private static readonly ConditionalWeakTable<StoreClient, GameItem> inspected =
            new ConditionalWeakTable<StoreClient, GameItem>();

        internal static GameItem InspectedGun(StoreClient client)
        {
            return client != null && inspected.TryGetValue(client, out var gun) ? gun : null;
        }

        internal static void RestoreInspected(StoreClient client, GameItem gun)
        {
            inspected.Remove(client);
            inspected.Add(client, gun);
        }

        internal static void ClearInspected(StoreClient client)
        {
            if (client != null) inspected.Remove(client);
        }

        private static bool IsSeller(StoreClient client)
        {
            return client != null && (client.clientIntent == StoreClient.ClientIntent.SELL ||
                client.clientIntent == StoreClient.ClientIntent.SELLNBUY);
        }

        // ReleaseServiceGun may destroy the item during dismissal. Capture
        // the quest attempt before the call, then verify the outcome afterwards.
        internal sealed class Inspection
        {
            internal StoreClient Client;
            internal GameItem Gun;
            internal GunOrderData Service;
            internal int Attempt;
            internal bool Settled;
        }

        // Service orders start with hidden or known faults only. A seller's
        // Fair gun can already have emergency repairs when it arrives.
        private static bool RepairBegun(GameItem gun)
        {
            if (gun.IsTag(Faults.ShopRepairedTag)) return true;
            foreach (var state in Faults.Get(gun).Values)
                if (state == FaultState.Emergency || state == FaultState.Fixed) return true;
            return false;
        }

        private static bool Eligible(GameItem gun, bool service)
        {
            return gun != null && !(gun is GameItemElement element && element.IsDestroyed()) &&
                gun.IsGameItemType("FIREARM") && IsFound(gun) && !GeneralHelper.IsItemOwned(gun) &&
                !gun.IsTag(LincolnItems.QuestLoanTag) && gun.IsTag(Repair.ServiceTag) == service &&
                (!service || !RepairBegun(gun));
        }

        internal static Inspection Capture(PlayerStore store, bool waitingForSpace = false)
        {
            StoreClient client = store?.currentClientInstance?.GetClientBlueprint();
            if (client == null || client.reported) return null;
            bool seller = IsSeller(client);
            var order = client.gunOrderData;
            if (!seller && (client.clientIntent != StoreClient.ClientIntent.GUNSMITH ||
                order?.isServiceOrder != true)) return null;
            int? attempt = LincolnQuests.CurrentInspectionAttempt();
            if (!attempt.HasValue) return null;
            GameItem gun;
            if (seller)
            {
                if (waitingForSpace || EmporiumEntry.Instance == null) return null;
                // F5 retains one reference. Each inspected gun carries its own
                // attempt number, including guns held on other stock pages.
                var counter = EmporiumEntry.Instance.GetAllNonOwnedItem();
                var held = StockPageHelper.GetHeldItems(client);
                bool Matches(GameItem item) => Eligible(item, false) && LincolnQuests.CheckedAttempt(item) == attempt;
                gun = InspectedGun(client);
                if (!Matches(gun) || !(counter.Contains(gun) || held.Contains(gun)))
                    gun = counter.Find(Matches) ?? held.Find(Matches);
                if (gun == null) return null;
            }
            else
            {
                // On a space retry only the same unplaced service item can qualify.
                gun = waitingForSpace ? InspectedGun(client) : order.GetPlacedServiceGun();
                if (!Eligible(gun, true) || LincolnQuests.CheckedAttempt(gun) != attempt) return null;
                if (waitingForSpace && (gun.parentInventory != null || RepairOrders.OrderOf(gun) != order)) return null;
            }
            return new Inspection
            {
                Client = client,
                Gun = gun,
                Service = seller ? null : order,
                Attempt = attempt.Value
            };
        }

        internal static void RepairStarted(GameItem gun)
        {
            if (gun == null || !gun.IsTag(Repair.ServiceTag)) return;
            LincolnQuests.ClearCheckedAttempt(gun);
            StoreClient client = PlayerStore.Instance?.currentClientInstance?.GetClientBlueprint();
            if (InspectedGun(client) == gun) ClearInspected(client);
        }

        internal static void Accepted(GunOrderData order)
        {
            StoreClient client = PlayerStore.Instance?.currentClientInstance?.GetClientBlueprint();
            if (order?.isServiceOrder == true && client?.gunOrderData == order)
                RepairStarted(order.GetPlacedServiceGun());
        }

        internal static void Refused(Inspection offer)
        {
            if (offer == null || offer.Settled) return;
            offer.Settled = true;
            ClearInspected(offer.Client);
            try
            {
                OnContrabandOrSerialRefused?.Invoke(offer.Attempt);
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("gun refusal callback: " + e.Message);
            }
        }

        internal static void MaybeFile(GameItem gun, int percent)
        {
            if (gun != null && rng.Next(100) < percent)
            {
                gun.EnableTag(FiledTag, false);
                GunsmithMod.Log(gun.identifier + " has a filed serial number");
            }
        }

        internal static bool IsFiled(GameItem gun)
        {
            return gun != null && gun.IsTag(FiledTag);
        }

        internal static bool IsFound(GameItem gun)
        {
            return gun != null && gun.IsTag(FoundTag);
        }

        // After a magnifier check of the gun's surface.
        internal static void OnSurfaceCheck(GameItem gun)
        {
            if (!IsFiled(gun) || IsFound(gun))
                return;
            gun.EnableTag(FoundTag, false);
            if (!StolenHelper.IsStolenItem(gun))
                StolenHelper.InitStolenItem(gun, 0);
            StoreClient client = PlayerStore.Instance?.currentClientInstance?.GetClientBlueprint();
            if (IsSeller(client) && Eligible(gun, false) ||
                client?.clientIntent == StoreClient.ClientIntent.GUNSMITH &&
                client.gunOrderData?.isServiceOrder == true && client.gunOrderData.GetPlacedServiceGun() == gun &&
                Eligible(gun, true))
                RestoreInspected(client, gun);
            if (StoreUIManager.Instance != null)
                StoreUIManager.Instance.Notify(Text.Pick("序列号被磨掉了：这是一把赃枪。", "The serial number is filed off: this gun is stolen."), "default");
            GunsmithMod.Log(gun.identifier + ": filed serial number found, marked stolen");
        }

        internal static int RepairPay(GameItem gun, int pay)
        {
            return IsFound(gun) ? pay * (100 + RepairBonusPercent) / 100 : pay;
        }

        internal static void AppendTooltip(RichTextBuilder builder, GameItem item)
        {
            if (IsFound(item))
                builder.AddLine(Text.Pick("序列号被磨掉（赃枪）", "Serial number filed off (stolen)"), true, RenderHandler.ColorPalette.Red);
        }
    }

    // Cleanup also runs inside the player's dismissal, before its postfix
    // settles the offer captured for that specific action.
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.DismissCurrentClient))]
    internal static class SerialDeparturePatch
    {
        private static void Prefix(PlayerStore __instance, out StoreClient __state)
        {
            __state = GunsmithMod.VanillaReplaceOnlyMode ? null :
                __instance?.currentClientInstance?.GetClientBlueprint();
        }

        private static void Postfix(PlayerStore __instance, StoreClient __state)
        {
            if (!GunsmithMod.VanillaReplaceOnlyMode && __state != null &&
                __instance.currentClientInstance?.GetClientBlueprint() != __state)
                Stolen.ClearInspected(__state);
        }
    }

    // Only the player's dismissal counts. Failed bargaining calls
    // DismissCurrentClient directly and never enters this patch.
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.TryPlayerDismissCurrentClient))]
    internal static class SerialRefusalPatch
    {
        private static void Prefix(PlayerStore __instance, out Stolen.Inspection __state)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) { __state = default; return; }
            __state = Stolen.Capture(__instance);
        }

        private static void Postfix(PlayerStore __instance, Stolen.Inspection __state, bool __runOriginal)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode || !__runOriginal || __state == null) return;
            var client = __state.Client;
            // TryStayForMeleeWeapon releases the gun and converts this same
            // client to BUY, suppressing the usual dismissal.
            if (__instance.currentClientInstance?.GetClientBlueprint() != client ||
                __state.Service != null && client.clientIntent == StoreClient.ClientIntent.BUY &&
                __state.Service.GetPlacedServiceGun() == null)
                Stolen.Refused(__state);
        }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.OnCustomerReported))]
    internal static class SerialReportPatch
    {
        private static void Prefix(PlayerStore __instance, out Stolen.Inspection __state)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) { __state = default; return; }
            __state = Stolen.Capture(__instance);
        }

        private static void Postfix(Stolen.Inspection __state, bool __runOriginal)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (__runOriginal && __state != null && __state.Client.reported)
                Stolen.Refused(__state);
        }
    }


    // An inspection finds a filed serial number too; the gun then gets the game's stolen mark and is handled like the
    // other stolen goods it finds.
    [HarmonyPatch(typeof(ContrabandHelper), nameof(ContrabandHelper.InspectItem))]
    internal static class FiledSerialInspectionPatch
    {
        private static void Postfix(GameItem gameItem, ref bool __result)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (__result || !Stolen.IsFiled(gameItem) || gameItem.IsTag("ITEM_BEHIND_LOCK_TAG") || gameItem.IsTag("ITEM_HIDDEN_TAG") || gameItem.IsTag("LOCKED_TAG"))
                return;
            if (!StolenHelper.IsStolenItem(gameItem))
                StolenHelper.InitStolenItem(gameItem, 0);
            __result = true;
        }
    }
}
