using System;
using System.Collections.Generic;
using HarmonyLib;

namespace GunsmithExpansion
{
    internal static class Appointments
    {
        internal const string LegacyId = "gseNobody";

        internal static StoreClient NoVisit() { return null; }

        internal static bool LincolnDeliveryDue()
        {
            return LincolnPhone.Orders().Exists(order => order.Nights <= 0);
        }

        internal static bool RetiredDeliveryDue()
        {
            return BlindBoxes.AnyDue() || Phone.Orders().Exists(order => order.Nights <= 0);
        }

        internal static void AfterRestore(PlayerStore store)
        {
            if (store == null) return;
            if (store.currentClientInstance?.GetClientBlueprint()?.identifier == LegacyId)
                store.DismissCurrentClient(false);
            if (store.soldItemsTracker != null)
                foreach (SoldItem sale in store.soldItemsTracker)
                    if (sale?.clientId == LegacyId)
                        sale.CanReturn = sale.CanReturnAsBuyer = false;
            CleanFuture(store, false, true);
            G009UISystems.OnAfterRestore(store);
        }

        // The game stores the factory ID and countdown in parallel lists. Multiple customers may
        // share an ID, including one courier per gun in a contract batch.
        internal static void CleanFuture(PlayerStore store, bool opening, bool restoreMissing = false)
        {
            List<string> ids = store?.futurStoreClientIdQueue;
            List<int> days = store?.futurStoreClientDayQueue;
            if (ids == null || days == null) return;
            // A paid visit with no paired countdown can be reconstructed from its ledger.
            for (int i = ids.Count - 1; i >= days.Count; i--)
            {
                string id = ids[i];
                if (id == LegacyId || (id != null && (id.StartsWith(Reservations.PickupPrefix, StringComparison.Ordinal)
                    || id.StartsWith(Contracts.CourierPrefix, StringComparison.Ordinal))))
                    ids.RemoveAt(i);
            }
            if (days.Count > ids.Count) days.RemoveRange(ids.Count, days.Count - ids.Count);
            if (ids.Count != days.Count) return;
            List<Reservations.Reservation> pickups = Reservations.ReconcileRecords();
            Contracts.Contract contract = Contracts.Load();
            PruneWaiting(store, pickups, contract);
            store.storeClientManager?.chemicalFeedbackStack?.RemoveAll(c => c?.identifier == LegacyId);
            var active = Reservations.ActivePickups();
            pickups.RemoveAll(r => active.Contains(r.Id));
            int[] remaining = contract == null ? null : OutstandingCouriers(store, contract);
            var singleVisits = new HashSet<string>();
            bool morning = opening || store.storeState == PlayerStore.StoreState.MORNING;
            for (int i = 0; i < ids.Count;)
            {
                string id = ids[i];
                int day = days[i];
                bool due = opening && day <= 1;
                bool keep = true;
                if (id == LegacyId)
                    keep = false;
                else if (id != null && id.StartsWith(Reservations.PickupPrefix, StringComparison.Ordinal))
                {
                    string kind = id.Substring(Reservations.PickupPrefix.Length);
                    int index = pickups.FindIndex(r => r.Kind == kind && MatchesDay(r.Nights, day, morning, due));
                    keep = index >= 0;
                    if (keep)
                        pickups.RemoveAt(index);
                }
                else if (id != null && id.StartsWith(Contracts.CourierPrefix, StringComparison.Ordinal))
                {
                    keep = false;
                    if (contract != null && id == Contracts.CourierPrefix + contract.Kind)
                        for (int batch = 0; batch < remaining.Length; batch++)
                            if (remaining[batch] > 0 && MatchesDay(contract.Nights[batch], day, morning, due))
                            {
                                remaining[batch]--;
                                keep = true;
                                break;
                            }
                }
                else if (id != null && id.StartsWith(Contracts.OfferPrefix, StringComparison.Ordinal))
                {
                    Contracts.Kind kind = Contracts.Find(id.Substring(Contracts.OfferPrefix.Length));
                    keep = kind != null && contract == null && (!due || Contracts.Eligible(kind)) && singleVisits.Add(id);
                }
                else if (id != null && id.StartsWith(Reservations.RepairReturnPrefix, StringComparison.Ordinal))
                {
                    keep = Array.IndexOf(Reservations.Kinds, id.Substring(Reservations.RepairReturnPrefix.Length)) >= 0
                        && (!due || (Certificates.DisplayedCertificateId() != null && Repair.RepairableNow().Count > 0));
                }
                else if (G009UISystems.IsQuestVisit(id))
                    keep = (!due || G009UISystems.HasPendingQuestVisit(id)) && singleVisits.Add(id);
                else if (id == LincolnVisits.IntroId)
                    keep = !Lincoln.Introduced() && singleVisits.Add(id);
                else if (id == Phone.CourierId || id == LincolnPhone.CourierId)
                    keep = !due || ((id == Phone.CourierId ? RetiredDeliveryDue() : LincolnDeliveryDue()) && singleVisits.Add(id));

                if (keep)
                    i++;
                else
                {
                    ids.RemoveAt(i);
                    days.RemoveAt(i);
                }
            }
            // Paid reservations survive identifier-only saves. The existing open-store recovery
            // handles today's customer after F5 has restored the counter and waiting line.
            foreach (Reservations.Reservation r in pickups)
            {
                string id = Reservations.PickupPrefix + r.Kind;
                if (opening)
                {
                    ids.Add(id);
                    days.Add(r.Nights == int.MaxValue ? r.Nights : r.Nights + 1);
                }
                else if (restoreMissing && (r.Nights > 0 || store.storeState == PlayerStore.StoreState.MORNING))
                    store.QueueFuturClient(id, r.Nights);
            }
            if ((opening || restoreMissing) && contract != null)
                RestoreContractVisits(store, contract, remaining, opening);
        }

        internal static int[] OutstandingCouriers(PlayerStore store, Contracts.Contract contract)
        {
            if (!HasBothBatches(contract)) return new int[2];
            var remaining = new[] { contract.Size[0] - contract.Done[0], contract.Size[1] - contract.Done[1] };
            CountActiveCourier(store?.currentClientInstance?.GetClientBlueprint(), contract, remaining);
            if (store?.storeClientManager?.clientStack != null)
                foreach (StoreClient client in store.storeClientManager.clientStack)
                    CountActiveCourier(client, contract, remaining);
            return remaining;
        }

        private static bool HasBothBatches(Contracts.Contract c)
        {
            return c != null && c.Size?.Length >= 2 && c.Done?.Length >= 2 && c.Nights?.Length >= 2;
        }

        private static void RestoreContractVisits(PlayerStore store, Contracts.Contract c, int[] remaining, bool opening)
        {
            if (!HasBothBatches(c) || remaining == null || remaining.Length < 2) return;
            // Contracts.Terms issues at most six guns across both batches.
            if (c.Size[0] < 0 || c.Size[1] < 0 || c.Done[0] < 0 || c.Done[1] < 0 || (long)c.Size[0] + c.Size[1] > 6)
                return;
            string id = Contracts.CourierPrefix + c.Kind;
            for (int b = 0; b < 2; b++)
            {
                if (c.Nights[b] < 0 || c.Nights[b] > Contracts.BatchNights[b]) continue;
                for (int n = 0; n < remaining[b]; n++)
                {
                    if (opening)
                    {
                        store.futurStoreClientIdQueue.Add(id);
                        store.futurStoreClientDayQueue.Add(c.Nights[b] + 1);
                    }
                    else if (c.Nights[b] > 0 || store.storeState == PlayerStore.StoreState.MORNING)
                        store.QueueFuturClient(id, c.Nights[b]);
                    else if (store.storeState == PlayerStore.StoreState.OPEN)
                    {
                        StoreClient client = Contracts.CreateCourier(c.Kind);
                        if (client != null) store.storeClientManager.AddClient(client);
                    }
                }
            }
        }

        private static void PruneWaiting(PlayerStore store, List<Reservations.Reservation> records, Contracts.Contract contract)
        {
            Contracts.Kind ck = contract == null ? null : Contracts.Find(contract.Kind);
            var stack = store.storeClientManager?.clientStack;
            if (stack == null) return;
            var occupied = new HashSet<int>();
            var current = store.currentClientInstance?.GetClientBlueprint();
            var atCounter = Reservations.PickupOf(current?.gunOrderData);
            if (atCounter != null) occupied.Add(atCounter.Id);
            int[] capacity = ck != null && HasBothBatches(contract)
                ? new[] { contract.Size[0] - contract.Done[0], contract.Size[1] - contract.Done[1] } : null;
            if (capacity != null) CountActiveCourier(current, contract, capacity);
            stack.RemoveAll(client =>
            {
                if (client?.identifier == LegacyId) return true;
                Reservations.Reservation pickup = Reservations.PickupOf(client?.gunOrderData);
                if (pickup != null)
                    return !records.Exists(r => r.Id == pickup.Id && r.Kind == pickup.Kind && r.Gun == pickup.Gun && r.Nights == 0)
                        || !occupied.Add(pickup.Id);
                Contracts.Courier courier = Contracts.CourierOf(client?.gunOrderData);
                if (courier == null) return false;
                int b = courier.Batch;
                if (capacity == null || b < 0 || b >= capacity.Length || contract.Nights[b] != 0
                    || capacity[b] <= 0 || client.clientFaction != ck.Faction)
                    return true;
                capacity[b]--;
                return false;
            });
        }
        private static bool MatchesDay(int nights, int day, bool morning, bool due)
        {
            if (due)
                return nights == 0;
            // EndNight advances the order ledger before opening advances the vanilla countdown.
            return nights == (morning && day > 0 ? day - 1 : Math.Max(0, day));
        }

        private static void CountActiveCourier(StoreClient client, Contracts.Contract contract, int[] remaining)
        {
            Contracts.Kind ck = contract == null ? null : Contracts.Find(contract.Kind);
            Contracts.Courier courier = Contracts.CourierOf(client?.gunOrderData);
            if (ck != null && courier != null && !client.isBusinessComplete && client.clientFaction == ck.Faction
                && courier.Batch >= 0 && courier.Batch < remaining.Length)
                remaining[courier.Batch]--;
        }
    }

    // The vanilla name cache dereferences the factory result. Looking up an appointment's name
    // must also leave the reservation available for the actual customer.
    [HarmonyPatch(typeof(StoreClientListDict), nameof(StoreClientListDict.GetClientDisplayName))]
    internal static class AppointmentNamePatch
    {
        private static bool Prefix(string identifier, ref string __result)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return true;
            string questName = G009UISystems.QuestVisitName(identifier);
            if (!string.IsNullOrEmpty(questName))
            {
                __result = questName;
                return false;
            }
            if (identifier == Appointments.LegacyId)
                __result = "";
            else if (identifier == LincolnVisits.IntroId)
                __result = Lincoln.DealerName();
            else if (identifier == LincolnPhone.CourierId)
                __result = Lincoln.OnDutyName();
            else if (identifier == Phone.CourierId)
                __result = Text.Pick("送货员", "Courier");
            else if (identifier != null && identifier.StartsWith(Reservations.PickupPrefix, StringComparison.Ordinal))
                __result = Text.Pick("预订取枪", "Reservation pickup");
            else if (identifier != null && identifier.StartsWith(Reservations.RepairReturnPrefix, StringComparison.Ordinal))
                __result = Text.Pick("修枪顾客", "Repair customer");
            else
            {
                foreach (Contracts.Kind k in Contracts.Kinds)
                    if (identifier == Contracts.OfferPrefix + k.Key || identifier == Contracts.CourierPrefix + k.Key)
                    {
                        __result = Contracts.ContactName(k);
                        return false;
                    }
                return true;
            }
            return false;
        }
    }
}
