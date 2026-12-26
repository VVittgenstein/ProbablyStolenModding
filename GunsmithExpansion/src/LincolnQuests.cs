using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using static GunsmithExpansion.G009UISystems;
using ScoreGroup = GunsmithExpansion.G009Data.BestInClassDef;
using Fixed = GunsmithExpansion.G009Data.FixedQuestDef;
using Candidate = GunsmithExpansion.G009Data.CandidateDef;
using Commission = GunsmithExpansion.G009Data.RandomCommissionDef;
using Grade = ItemFeatureList.EquipmentCondition;

namespace GunsmithExpansion
{
    internal static class LincolnQuests
    {
        internal const string PickupId = "gseLincolnQuestPickup";
        private const string Mod = GunsmithMod.ModId;
        private const string Returns = "lincoln_morning_returns";
        private const string Showcase = "lincoln_quest_showcase";
        private const string Cooldown = "lincoln_quest_cooldown_until";
        private const string LoanUid = "GSE_LINCOLN_SAMPLE_UID";
        private const string Printed = "GSE_LINCOLN_PRINTED";
        private const string Cnc = "GSE_LINCOLN_CNC";
        private const string RepairReceipt = "GSE_LINCOLN_REPAIR_RECEIPT";
        private const string Checked = "GSE_LINCOLN_CHECKED_OFFER";
        private static readonly System.Random random = new System.Random();
        private static readonly List<GameItem> pendingMorningItems = new List<GameItem>();
        private static Dictionary<string, string> owner;
        private static string pendingRecord;
        private static bool processing;
        private static int bypass;
        private static int warning;
        private static readonly string[] Stats = { "FP", "STY", "REL", "REC", "ERG", "ACC" };

        // Offers, acceptances and completed submissions have separate identities. Unity serializes fields only.
        [Serializable]
        internal sealed class State
        {
            public string id;
            public bool accepted, completed, failed, expired, armed, morning_pickup_due, fameAtAccept;
            public int attempt_uid, penalized_attempt_uid, submission_uid, armed_day;
            public int pickupDay, until, issued, sample, finishDay;
            public int progress, credits, defaults, reservationStart, contractCount, contractDay;
            public int batch, members, expected;
            public string seen = "";
            public string survey = "";
            public int group;
            internal bool Random { get { return G009Data.RandomCommissionSlotsBySlotId.ContainsKey(id); } }
            internal Fixed Rule { get { return Random ? default(Fixed) : G009Data.FixedQuestsByQuestId[id]; } }
            internal Commission Slot { get { return G009Data.RandomCommissionSlotsBySlotId[id]; } }
            internal bool Physical { get { return Random || Rule.DeliveryRequired; } }
            internal bool Loan { get { return !Random && !string.IsNullOrEmpty(Rule.IssueItemId); } }
            internal string Key { get { return KeyOf(id); } }
            internal int Deadline
            {
                get
                {
                    if (!accepted) return 0;
                    if (Random) return ModHelper.GetModDataInt(Mod, Key + "_deadline", 0);
                    return Loan && issued > 0 ? issued + (Rule.SameDayReturn ? 0 : Rule.DeadlineDays) : 0;
                }
            }
            internal string Title { get { return Random ? G009Texts.CommissionTitle(id) : G009Texts.QuestTitle(id); } }
            internal void Save()
            {
                if (!Active) return;
                ModHelper.SetModData(Mod, Key, JsonUtility.ToJson(this));
                if (Random && !accepted)
                {
                    ModHelper.RemoveModData(Mod, Key + "_deadline");
                    ModHelper.RemoveModData(Mod, Key + "_shotgun_variant");
                }
            }
        }

        [Serializable]
        internal sealed class Offer
        {
            public int cycle, index, count, payout;
            public string item;
            public string[] ids;
            public int[] quantities;
            internal bool Available { get { return index >= 0 && ids != null && ids.Length > 0; } }
            internal Candidate Row(Commission slot) { return slot.CandidatePool[index]; }
        }

        private static string KeyOf(string id)
        {
            return (G009Data.RandomCommissionSlotsBySlotId.ContainsKey(id) ? "lincoln_commission_" : "lincoln_quest_") + id;
        }

        internal static State Read(string id)
        {
            string data = ModHelper.GetModData(Mod, KeyOf(id), "");
            return !string.IsNullOrEmpty(data) ? JsonUtility.FromJson<State>(data) : new State { id = id };
        }

        internal static bool IsCompleted(string id) { return Active && !string.IsNullOrEmpty(id) && Read(id).completed; }

        private static IEnumerable<State> Tasks()
        {
            foreach (var rule in G009Data.FixedQuests) yield return Read(rule.QuestId);
            foreach (var slot in G009Data.RandomCommissionSlots) yield return Read(slot.SlotId);
        }

        private static int Next()
        {
            int value = ModHelper.GetModDataInt(Mod, "lincoln_quest_sequence", 0) + 1;
            ModHelper.SetModDataInt(Mod, "lincoln_quest_sequence", value);
            return value;
        }

        internal static bool IsVisit(string id) { return id == PickupId; }
        private static bool Due(State state, int day)
        {
            return state.accepted && ((state.morning_pickup_due && day >= state.pickupDay) ||
                (state.Loan && state.sample == 0 && state.pickupDay > 0 && day >= state.pickupDay));
        }

        internal static bool HasPendingVisit(string id)
        {
            if (!Active || !IsVisit(id)) return false;
            foreach (var state in Tasks()) if (Due(state, Lincoln.Day())) return true;
            return false;
        }

        internal static void Enable()
        {
            if (!Active) return;
            StoreClientListDict.storeClientDict[PickupId] = LincolnVisits.CreatePickup;
            ModHook.OnGoingSleepEarly += Sleep;
            ModHook.OnWakingUpEarly += Morning;
            ModHook.OnShutterOpenedLate += Queue;
            Repair.OnGunRepairedInShop += Repaired;
            Stolen.OnContrabandOrSerialRefused += Refusal;
            Survey.OnGunSurveyed += Surveyed;
            Reservations.OnGunOrderCompleted += Order;
            Reservations.OnCounterGunSold += Sale;
            Reservations.OnReservationDefaulted += Defaulted;
            Contracts.OnContractCompleted += ContractDone;
        }

        internal static void Disable()
        {
            ModHook.OnGoingSleepEarly -= Sleep;
            ModHook.OnWakingUpEarly -= Morning;
            ModHook.OnShutterOpenedLate -= Queue;
            Repair.OnGunRepairedInShop -= Repaired;
            Stolen.OnContrabandOrSerialRefused -= Refusal;
            Survey.OnGunSurveyed -= Surveyed;
            Reservations.OnGunOrderCompleted -= Order;
            Reservations.OnCounterGunSold -= Sale;
            Reservations.OnReservationDefaulted -= Defaulted;
            Contracts.OnContractCompleted -= ContractDone;
            StoreClientListDict.storeClientDict.Remove(PickupId);
            ResetPending();
            warning = bypass = 0;
        }

        internal static void Restore(PlayerStore store)
        {
            if (!Active || store == null) return;
            warning = bypass = 0;
            LoadPending();
            if (store.storeState == PlayerStore.StoreState.MORNING) Morning();
            else if (store.storeState == PlayerStore.StoreState.OPEN)
            {
                ReturnItems();
                Queue();
            }
        }

        internal static Offer GetOffer(string id)
        {
            string data = ModHelper.GetModData(Mod, KeyOf(id) + "_offer", "");
            return string.IsNullOrEmpty(data) ? new Offer { index = -1 } : JsonUtility.FromJson<Offer>(data);
        }

        private static bool PrintReady(Candidate c, Commission slot, List<GameItem> owned)
        {
            if (slot.PrintGates.Length == 0) return true;
            if (!G009Data.TryGetHost(c.ItemId, out var h) || !h.Printable && !h.DirectPrintCompleteGun) return false;
            foreach (var gate in slot.PrintGates)
            {
                if (gate.Tier != c.Tier || Lincoln.Level() < gate.MinLevel || GunSupply.PermitTop() < gate.Permit) continue;
                foreach (var printer in owned)
                {
                    if (!printer.IsTag("PRINTER_TAG")) continue;
                    if (h.RequiresCncModule && !printer.IsTag("CNC Module")) continue;
                    if (h.RequiresMetalModule && !printer.IsTag("Metal Printing Module")) continue;
                    if (gate.Tier >= 3 && (!Precision.HasQualityModule(printer) ||
                        !owned.Exists(i => i.identifier == h.ChipItemId))) continue;
                    return true;
                }
            }
            return false;
        }

        private static Offer Generate(Commission slot, int cycle)
        {
            var options = new List<int>();
            int level = Lincoln.Level(), permit = GunSupply.PermitTop();
            var owned = slot.PrintGates.Length > 0 && EmporiumEntry.Instance != null ?
                EmporiumEntry.Instance.GetAllOwnedItems(false, true) : new List<GameItem>();
            for (int i = 0; i < slot.CandidatePool.Length; i++)
            {
                Candidate c = slot.CandidatePool[i];
                if (c.MinLoyaltyLevel > level || (c.PermitRequired > permit && !c.PrivateIntake) ||
                    !string.IsNullOrEmpty(c.QuestUnlockId) && !IsCompleted(c.QuestUnlockId) ||
                    !PrintReady(c, slot, owned)) continue;
                options.Add(i);
            }
            var offer = new Offer { cycle = cycle, index = -1 };
            if (options.Count == 0) return offer;
            offer.index = options[random.Next(options.Count)];
            Candidate chosen = slot.CandidatePool[offer.index];
            var ids = new List<string>();
            var amounts = new List<int>();
            if (chosen.Contents.Count > 0)
            {
                ids.AddRange(chosen.Contents.Keys);
                ids.Sort(StringComparer.Ordinal);
                foreach (var key in ids) { amounts.Add(chosen.Contents[key]); offer.count += chosen.Contents[key]; }
            }
            else
            {
                offer.count = random.Next(chosen.MinQuantity, chosen.MaxQuantity + 1);
                ids.Add(chosen.ItemId);
                amounts.Add(offer.count);
            }
            offer.item = ids[0];
            offer.ids = ids.ToArray();
            offer.quantities = amounts.ToArray();
            if (chosen.Payouts.Length > 0)
                offer.payout = Array.Find(chosen.Payouts, r => r.Quantity == offer.count).Payout;
            else chosen.PayoutByCondition.TryGetValue(slot.SlotId == "slot_2" ? "NEW" : "GOOD", out offer.payout);
            return offer;
        }

        internal static void OnRestockCycle(int today)
        {
            if (!Active) return;
            int cycle = ModHelper.GetModDataInt(Mod, "lincoln_cycle_id", 0);
            foreach (var slot in G009Data.RandomCommissionSlots)
            {
                State old = Read(slot.SlotId);
                if (old.accepted || old.until > today || GetOffer(old.id).cycle == cycle) continue;
                var offer = Generate(slot, cycle);
                ModHelper.SetModData(Mod, old.Key + "_offer", JsonUtility.ToJson(offer));
                new State { id = old.id }.Save();
            }
        }

        internal static string Block(State st)
        {
            if (st.completed || st.accepted) return null;
            if (st.until > Lincoln.Day()) return Wait(st);
            int level = st.Random ? st.Slot.MinLoyaltyLevel : st.Rule.MinLoyaltyLevel;
            int permit = st.Random ? st.Slot.PermitRequired : st.Rule.PermitRequired;
            if (level > Lincoln.Level()) return G009Texts.UI("header_loyalty") + " Lv." + level;
            if (permit > GunSupply.PermitTop()) return LincolnGoods.PermitLabel(permit);
            if (st.Random)
                return GetOffer(st.id).Available ? null : Label("No eligible offer this cycle", "Нет доступных поручений",
                    "Aucune mission disponible", "Sin encargo disponible", "今回は依頼なし", "本期暂无符合条件的委托");
            foreach (var required in st.Rule.Prerequisites)
                if (!IsCompleted(required)) return Label("Complete ", "Выполните ", "Terminer ", "Completa ", "要達成 ", "需完成") +
                    G009Texts.QuestTitle(required);
            return null;
        }

        internal static string Wait(State st)
        {
            return string.Format(G009Texts.Extra("quest_cooldown_fmt"), Math.Max(0, st.until - Lincoln.Day()));
        }

        internal static string Status(State st)
        {
            if (st.completed) return Label("Completed", "Завершено", "Terminé", "Completado", "完了", "已完成");
            if (st.until > Lincoln.Day()) return Wait(st);
            if (st.failed && st.Random && st.expired)
                return Label("Expired", "Просрочено", "Expiré", "Caducado", "期限切れ", "已逾期");
            if (st.failed) return Label("Failed", "Провалено", "Échec", "Fallido", "失敗", "已失败");
            if (!st.accepted) return Block(st) ?? Label("Available", "Доступно", "Disponible", "Disponible", "受注可能", "可接取");
            if (st.Loan && st.sample == 0) return Label("Awaiting sample", "Ожидание образца", "En attente de l’échantillon",
                "Esperando la muestra", "見本待ち", "等待样枪");
            if (st.armed) return Label("Awaiting pickup", "Ожидает передачи", "À remettre", "Pendiente de recogida", "引渡し待ち", "待收件");
            return Label("In progress", "В работе", "En cours", "En curso", "進行中", "进行中");
        }

        internal static void Accept(State old)
        {
            if (!Active || !Lincoln.Introduced()) return;
            State prior = Read(old.id);
            if (prior.accepted || prior.completed || prior.attempt_uid != old.attempt_uid || Block(prior) != null) return;
            int day = Lincoln.Day();
            var s = new State { id = prior.id, accepted = true, attempt_uid = Next() };
            if (s.Random)
            {
                var offer = GetOffer(s.id);
                if (!offer.Available) return;
                ModHelper.SetModDataInt(Mod, s.Key + "_deadline", day + s.Slot.DurationDays);
                if (s.Slot.SingleVariantPerBatch && Array.IndexOf(s.Slot.ShotgunVariantIds, offer.item) >= 0)
                    ModHelper.SetModData(Mod, s.Key + "_shotgun_variant", offer.item);
            }
            else
            {
                if (s.Loan) s.pickupDay = day + 1;
                s.fameAtAccept = Workshop.Reputation >= s.Rule.MinWorkshopFame;
                if (s.id == "Q12") s.reservationStart = ModHelper.GetModDataInt(Mod, "reservation_next", 1);
            }
            s.Save();
        }

        private static State ActiveAttempt(State snapshot)
        {
            if (!Active) return null;
            State now = Read(snapshot.id);
            return now.accepted && now.attempt_uid == snapshot.attempt_uid ? now : null;
        }

        internal static void Submit(State snapshot, int group)
        {
            State s = ActiveAttempt(snapshot);
            if (s == null || s.armed || s.until > Lincoln.Day() || s.Loan && s.sample == 0 ||
                s.Deadline > 0 && Lincoln.Day() > s.Deadline) return;
            if (!s.Physical)
            {
                if (EventReady(s)) Complete(s, null);
                return;
            }
            if (s.id == "Q16") s.group = group;
            s.armed = true;
            s.submission_uid = Next();
            s.armed_day = Lincoln.Day();
            s.pickupDay = s.armed_day + 1;
            s.Save();
        }

        internal static void Cancel(State snapshot)
        {
            var s = ActiveAttempt(snapshot);
            if (s == null || !s.armed || s.morning_pickup_due || s.submission_uid != snapshot.submission_uid) return;
            s.armed = false;
            s.submission_uid = s.armed_day = s.pickupDay = s.group = 0;
            s.Save();
        }

        internal static void Abandon(State snapshot)
        {
            var s = ActiveAttempt(snapshot);
            if (s != null && !s.morning_pickup_due) Fail(s, false);
        }

        private static void Fail(State st, bool breach)
        {
            var s = ActiveAttempt(st);
            if (s == null || breach && !s.morning_pickup_due) return;
            bool charge = s.penalized_attempt_uid != s.attempt_uid;
            s.armed = s.morning_pickup_due = false;
            s.armed_day = s.pickupDay = 0;
            if (breach)
            {
                s.until = Lincoln.Day() + (s.Random ? s.Slot.BreachCooldownDays : s.Rule.BreachCooldownDays);
                ModHelper.SetModDataInt(Mod, Cooldown, s.until);
            }
            else
            {
                s.expired = s.Deadline > 0 && Lincoln.Day() > s.Deadline;
                s.failed = true;
                s.accepted = false;
            }
            s.penalized_attempt_uid = s.attempt_uid;
            s.Save();
            if (!breach && s.Loan && s.sample != 0) RecallSample(s);
            if (!charge) return;
            float loss = breach ? (s.Random ? s.Slot.BreachLoyalty : s.Rule.BreachLoyalty)
                : (s.Random ? s.Slot.FailureLoyalty : s.Rule.FailureLoyalty);
            Lincoln.ApplyLoyaltyPenalty(Mathf.RoundToInt(Mathf.Abs(loss) * 100f));
            if (!breach) Workshop.Add(s.Random ? s.Slot.FailureFame : s.Rule.FailureFame, s.Title);
            Notify(breach ? LincolnTexts.Chat(Lincoln.AvaOnDuty(), Lincoln.Level(), "morning", "breach") :
                G009Texts.Dialogue("quest_failed_reaccept_notice"));
        }

        // Only the unmodified sample issued for this attempt can be reclaimed.
        private static void RecallSample(State s)
        {
            var entry = EmporiumEntry.Instance;
            if (entry == null) return;
            var items = new List<GameItem>(entry.GetAllOwnedItems(false, true));
            foreach (var p in Goods(true, true)) items.Add(p.Item);
            foreach (var item in items)
            {
                if (item == null || item.uniqueId != s.sample || !item.IsTag(LincolnItems.QuestLoanTag) ||
                    !item.IsTag(LoanUid) || item.ReadTagInt(LoanUid) != s.attempt_uid ||
                    item.identifier != s.Rule.IssueItemId || item.parentInventory == null ||
                    item.FindAllChildItems().Count != 0) continue;
                item.CloseContentWindow(true);
                if (item.parentInventory.Expel(item)) item.Destroy();
                return;
            }
        }

        private static void Notify(string message)
        {
            if (StoreUIManager.Instance != null && !string.IsNullOrEmpty(message))
                StoreUIManager.Instance.Notify(message, "default");
        }

        private static bool First(State state, string key)
        {
            string token = "|" + key + "|";
            if ((state.seen ?? "").Contains(token)) return false;
            state.seen += token;
            return true;
        }

        private static bool Clear(GameItem gun)
        {
            foreach (var value in Faults.Get(gun).Values) if (value != FaultState.Fixed) return false;
            return true;
        }

        private static void Repaired(GameItem gun)
        {
            if (!Active || gun == null || !Faults.AllFixed(gun)) return;
            gun.ModifyTag(RepairReceipt, t => t.Enable().SetInt(gun.GetUniqueID()), false);
        }

        [HarmonyPatch(typeof(Stolen), nameof(Stolen.OnSurfaceCheck))]
        private static class InspectionPatch
        {
            private static void Prefix(GameItem gun, out bool __state)
            {
                __state = Active && Stolen.IsFiled(gun) && !Stolen.IsFound(gun);
            }

            private static void Postfix(GameItem gun, bool __state)
            {
                if (!__state || !Stolen.IsFound(gun)) return;
                var client = PlayerStore.Instance?.currentClientInstance?.GetClientBlueprint();
                if (Stolen.InspectedGun(client) != gun) return;
                int? attempt = CurrentInspectionAttempt();
                if (attempt.HasValue)
                    gun.ModifyTag(Checked, tag => tag.Enable().SetInt(attempt.Value), false);
            }
        }

        internal static int? CurrentInspectionAttempt()
        {
            if (!Active) return null;
            var st = Read("Q02");
            return st.accepted ? st.attempt_uid : (int?)null;
        }

        internal static int? CheckedAttempt(GameItem gun)
        {
            return gun.IsTag(Checked) ? gun.GetTagReadonly(Checked).GetInt() : (int?)null;
        }

        internal static void ClearCheckedAttempt(GameItem gun)
        {
            if (gun.IsTag(Checked)) gun.DisableTag(Checked, false);
        }

        private static void Refusal(int attempt)
        {
            if (!Active) return;
            var st = Read("Q02");
            if (!st.accepted || attempt != st.attempt_uid || st.progress >= 1) return;
            st.progress = 1;
            st.Save();
        }

        private static void Surveyed(GameItem source, GameItem chip, int level)
        {
            if (!Active || source == null || chip == null || !chip.IsTag(Survey.SurveyedChipTag)) return;
            var state = Read(level == 1 ? "Q03" : level == 2 ? "Q08" : "Q13");
            if (!state.accepted || level != state.Rule.SurveyTier || !chip.IsTag(Survey.SurveyedGunTag) ||
                chip.GetTagReadonly(Survey.SurveyedGunTag).GetString() != source.identifier) return;
            string id = chip.GetTagReadonly(Survey.SurveyedChipTag).GetString();
            if (string.IsNullOrEmpty(id)) return;
            state.survey += "|" + id + ":" + source.identifier + "|";
            state.Save();
        }

        // Preserve actual production provenance across the frame-to-item conversion.
        [HarmonyPatch(typeof(MachinePrinter), nameof(MachinePrinter.HandlePrintedItemQuality))]
        private static class PrintedPatch
        {
            private static void Postfix(GameItem printedItem, GameItem printer)
            {
                if (!Active || printedItem == null || printer == null ||
                    !printedItem.IsTag("GUN_FRAME_TAG") && !printedItem.IsGameItemType("FIREARM")) return;
                printedItem.EnableTag(Printed, false);
                if (printer.IsTag("CNC Module")) printedItem.EnableTag(Cnc, false);
            }
        }

        [HarmonyPatch(typeof(MachinePrinter), nameof(MachinePrinter.CopyPrintMaterials))]
        private static class FramePatch
        {
            private static void Postfix(GameItem from, GameItem to)
            {
                if (!Active || from == null || to == null || !from.IsTag("GUN_FRAME_TAG") ||
                    !from.IsTag("GUN_FRAME_GUN_ID_STRING") ||
                    from.GetTagReadonly("GUN_FRAME_GUN_ID_STRING").GetString() != to.identifier) return;
                if (from.IsTag(Printed)) to.EnableTag(Printed, false);
                if (from.IsTag(Cnc)) to.EnableTag(Cnc, false);
            }
        }

        private static void Sale(GameItem item, StoreClient client, int credits)
        {
            if (!Active || credits <= 0 || item == null || !Clear(item) || item.IsTag(LincolnItems.QuestLoanTag) ||
                !G009Data.TryGetAnyHost(item.identifier, out var h) || !h.IsFirearm ||
                GunSupply.PermitTop() < Math.Max(1, Math.Min(3, h.ContrabandTier))) return;
            var st = Read("Q04");
            if (!st.accepted || !First(st, item.GetUniqueID().ToString(CultureInfo.InvariantCulture))) return;
            ++st.progress;
            st.credits += credits;
            st.Save();
        }

        private static void Order(GunOrderData order, GameItem gun, StoreClient client, int credits)
        {
            if (!Active || order == null || order.isServiceOrder || gun == null) return;
            Sale(gun, client, credits);
            var pickup = Reservations.PickupOf(order);
            if (pickup != null)
            {
                State st = Read("Q12");
                if (st.accepted && pickup.Id >= st.reservationStart && pickup.Nights == 0 &&
                    First(st, pickup.Id.ToString(CultureInfo.InvariantCulture)))
                {
                    ++st.progress;
                    st.Save();
                }
            }
            var courier = Contracts.CourierOf(order);
            if (courier == null) return;
            var state = Read("Q15");
            var contract = Contracts.Load();
            if (!state.accepted || state.contractDay <= 0 || contract == null ||
                (contract.Kind != "Sec" && contract.Kind != "Rev") || contract.Total < 2 ||
                Lincoln.Day() != state.contractDay + (courier.Batch == 0 ? 3 : 7)) return;
            string receipt = state.contractDay + ":" + courier.Batch + ":" + contract.Done[courier.Batch];
            if (!First(state, receipt)) return;
            state.expected = contract.Size[courier.Batch];
            state.members = contract.Done[courier.Batch] + 1;
            state.batch = courier.Batch + (state.members >= state.expected ? 1 : 0);
            if (G009Data.TryGetHost(gun.identifier, out var h) && h.ContrabandTier >= 3)
                state.credits += credits;
            state.Save();
        }

        [HarmonyPatch(typeof(Contracts), nameof(Contracts.Accept))]
        private static class ContractPatch
        {
            private static void Prefix(out bool __state)
            {
                __state = Active && PlayerStore.HasInstance && Contracts.Load() == null;
            }

            private static void Postfix(bool __state)
            {
                if (!Active || !__state || Contracts.Load() == null) return;
                var st = Read("Q15");
                if (!st.accepted) return;
                st.contractDay = Lincoln.Day();
                st.members = st.expected = st.batch = 0;
                st.Save();
            }
        }

        private static void ContractDone(Contracts.Contract c)
        {
            if (!Active || c == null || c.Total < 2 || (c.Kind != "Sec" && c.Kind != "Rev")) return;
            State st = Read("Q15");
            if (!st.accepted || st.contractDay < 1 || st.batch != 2 || c.Done[0] < c.Size[0] || c.Done[1] < c.Size[1]) return;
            ++st.contractCount;
            st.contractDay = 0;
            st.Save();
        }

        private static void Defaulted(Reservations.Reservation reservation)
        {
            if (!Active || reservation == null) return;
            var st = Read("Q12");
            if (!st.accepted || reservation.Id < st.reservationStart) return;
            st.defaults++;
            st.Save();
            Fail(st, false);
        }

        internal static bool EventReady(State state)
        {
            switch (state.id)
            {
                case "Q02": return state.progress >= 1;
                case "Q04": return state.progress >= 3 && state.credits >= 750;
                case "Q12": return state.progress >= 2 && state.defaults == 0;
                case "Q15": return state.contractCount >= 1 && state.credits >= 4500;
                default: return false;
            }
        }

        internal static string Progress(State s)
        {
            if (!s.accepted) return "";
            switch (s.id)
            {
                case "Q02": return s.progress + " / 1";
                case "Q04": return s.progress + " / 3 · " + s.credits + " / 750 ₵";
                case "Q12": return s.progress + " / 2 · " + Label("Defaults", "Срывы", "Défauts", "Incumplimientos", "違約", "违约") + " " + s.defaults;
                case "Q15": return s.members + "/" + s.expected + " · " + s.batch + "/2 · " +
                    s.contractCount + "/1 · " + s.credits + "/4500 ₵";
            }
            if (s.Loan && s.sample == 0) return LincolnTexts.Date(s.pickupDay);
            if (!s.Physical || EmporiumEntry.Instance == null) return "";
            var stock = Goods(false);
            stock.AddRange(Goods(true));
            Offer offer = s.Random ? GetOffer(s.id) : null;
            int needed = s.Random ? 1 : s.Rule.DeliveryQuantity;
            int matched = 0;
            if (s.id == "slot_0" && offer.Available)
            {
                needed = offer.count;
                for (int i = 0; i < offer.ids.Length; ++i)
                {
                    int count = 0;
                    foreach (var p in stock)
                        if (p.Item.identifier == offer.ids[i] && Matches(s, p.Item, offer)) count += p.Item.unitCount;
                    matched += Math.Min(offer.quantities[i], count);
                }
            }
            else if (s.id == "Q18") matched = Select(s, stock) == null ? 0 : 2;
            else
                foreach (var p in stock)
                    if (Matches(s, p.Item, offer) && ++matched >= needed) break;
            string result = Label("Eligible", "Подходит", "Conformes", "Aptos", "条件一致", "符合要求") + " " + matched + "/" + needed;
            if (!s.Random && s.Rule.VerifySurveyChip)
                result += " · " + Label("Survey", "Исследование", "Relevé", "Estudio", "測定", "测绘") + " " +
                    (string.IsNullOrEmpty(s.survey) ? "0/1" : "1/1");
            if (!s.Random && s.Rule.FameAtAcceptanceOrDelivery)
                result += " · " + G009Texts.Extra("reputation_workshop_col") + " " +
                    (s.fameAtAccept ? Label("Met", "Выполнено", "Atteint", "Alcanzado", "達成", "达标") :
                        Workshop.Reputation + "/" + s.Rule.MinWorkshopFame);
            return result;
        }

        private static int Score(GameItem item, int index)
        {
            return item.IsTag(CurrentTags[index]) ? item.GetTagReadonly(CurrentTags[index]).GetInt() : 0;
        }

        internal enum ScoreBlocker { None, NotOwned, Loan, Fault, UnmodifiedPurchase, InvalidAssembly }

        internal readonly struct CandidateScore
        {
            internal readonly string ItemId;
            internal readonly int Total;
            internal readonly bool MeetsThreshold;
            internal readonly ScoreBlocker Blocker;
            internal bool Eligible { get { return MeetsThreshold && Blocker == ScoreBlocker.None; } }

            internal CandidateScore(string itemId, int total, int threshold, ScoreBlocker blocker)
            {
                ItemId = itemId;
                Total = total;
                MeetsThreshold = total >= threshold;
                Blocker = blocker;
            }

            internal bool PreferredTo(CandidateScore other)
            {
                if (ItemId == null) return false;
                if (other.ItemId == null) return true;
                if (Eligible != other.Eligible) return Eligible;
                if ((Blocker == ScoreBlocker.NotOwned) != (other.Blocker == ScoreBlocker.NotOwned))
                    return Blocker != ScoreBlocker.NotOwned;
                return Total > other.Total;
            }
        }

        // Preview and handover evaluate the same instance without stamping its slot tags.
        private static CandidateScore EvaluateCandidate(GameItem item, ScoreGroup group)
        {
            if (item == null || !G009Data.TryGetHost(item.identifier, out var host) || !host.IsFirearm ||
                host.Caliber != group.Caliber || host.ContrabandTier != group.Tier ||
                Array.IndexOf(group.HostItemIds, item.identifier) < 0 || item.IsTag("GUN_FRAME_TAG") ||
                GeneralHelper.IsDisplayOnly(item)) return default;
            int total = 0;
            for (int i = 0; i < CurrentTags.Length; ++i) total += Score(item, i);
            ScoreBlocker blocker = ScoreBlocker.None;
            if (!GeneralHelper.IsItemOwned(item)) blocker = ScoreBlocker.NotOwned;
            else if (item.IsTag(LincolnItems.QuestLoanTag)) blocker = ScoreBlocker.Loan;
            else if (!Clear(item)) blocker = ScoreBlocker.Fault;
            else if (total >= group.Threshold)
            {
                var mounted = Mounting.Resolve(item, true, false, out var invalid);
                if (invalid.Count != 0) blocker = ScoreBlocker.InvalidAssembly;
                else if (mounted.Count == 0 && item.IsTag(LincolnGoods.Purchased))
                    blocker = ScoreBlocker.UnmodifiedPurchase;
            }
            return new CandidateScore(item.identifier, total, group.Threshold, blocker);
        }

        internal static CandidateScore BestCandidate(ScoreGroup group)
        {
            var state = Read("Q16");
            var stock = state.morning_pickup_due ? Goods(false, countersOnly: true) : Goods(true);
            if (!state.armed && !state.morning_pickup_due) stock.AddRange(Goods(false));
            return RankCandidates(group, stock, out _);
        }

        private static CandidateScore RankCandidates(ScoreGroup group, List<Parcel> stock, out Parcel chosen)
        {
            chosen = null;
            var best = default(CandidateScore);
            foreach (var parcel in stock)
            {
                if (parcel.Item.parentInventory == null) continue;
                var candidate = EvaluateCandidate(parcel.Item, group);
                // Night shop merchandise is outside the player's delivery stock.
                if (candidate.Blocker == ScoreBlocker.NotOwned && LincolnShop.Here()) continue;
                if (!candidate.PreferredTo(best)) continue;
                best = candidate;
                chosen = parcel;
            }
            return best;
        }

        private static bool IsAuxiliaryExternalRoot(string slotUid)
        {
            if (string.IsNullOrEmpty(slotUid)) return false;
            int end = slotUid.Length;
            while (end > 0 && slotUid[end - 1] >= '0' && slotUid[end - 1] <= '9') --end;
            if (end < slotUid.Length)
            {
                if (end == 0 || slotUid[end - 1] != '_') return false;
                --end;
            }
            const string mount = ":mod_mount", tactical = ":mod_tactical";
            return (end >= mount.Length && string.CompareOrdinal(slotUid, end - mount.Length, mount, 0, mount.Length) == 0) ||
                (end >= tactical.Length && string.CompareOrdinal(slotUid, end - tactical.Length, tactical, 0, tactical.Length) == 0);
        }

        private static bool Features(Fixed rule, G009Data.HostDef host, Dictionary<string, string> mods)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            int depth = 0;
            foreach (var pair in mods)
            {
                if (!G009Data.TryGetAnyAccessory(pair.Value, out var part)) return false;
                string category = part.FunctionalCategory ?? "";
                int d = pair.Key.Split('>').Length;
                depth = Math.Max(depth, d);
                if (part.SuppressorLevel > 0 || category == "suppressor") names.Add("suppressed");
                if (category.StartsWith("optic_", StringComparison.Ordinal))
                {
                    names.Add("optic");
                    if (d > 1) names.Add("scope_on_mount");
                }
                if (category == "tactical_laser_light") names.Add("laser");
                if (category == "muzzle_device" || category == "stock" || category == "suppressor")
                    names.Add("muzzle_or_stock");
                if (category == "handguard")
                    foreach (string key in mods.Keys)
                        if (key.StartsWith(pair.Key + ">", StringComparison.Ordinal)) names.Add("handguard_child");
                if (part.Code == "A035" || part.Code == "A055" || part.ItemId == "bipod") names.Add("bipod");
                if (part.Code == "A057" || part.Code == "A109" || part.Code == "M21" || part.Code == "M23" ||
                    part.ItemId.EndsWith("_high", StringComparison.Ordinal)) names.Add("high_cap_mag");
            }
            if (depth >= 3) names.Add("bridge_3");
            if (depth < rule.MinDepth) return false;
            foreach (var feature in rule.RequiredFeatures) if (!names.Contains(feature)) return false;
            if (rule.FullExternalRoots)
                foreach (var root in host.RootSlots)
                    if (!root.IsInternal && root.AllowedCodes.Length > 0 && !IsAuxiliaryExternalRoot(root.SlotUid) &&
                        !mods.ContainsKey(root.SlotUid)) return false;
            return true;
        }

        private static bool MeetsGrade(GameItem item, string grade)
        {
            if (string.IsNullOrEmpty(grade)) return true;
            int actual = (int)GunFrameHelper.GetCondition(item);
            return actual <= (grade == "NEW" ? 0 : grade == "GREAT" ? 1 : grade == "GOOD" ? 2 : grade == "FAIR" ? 3 : 4);
        }

        private static bool Made(GameItem item)
        {
            return Workshop.IsSelfMade(item) && (item.IsTag(Printed) ||
                MachinePrinter.TryGetPrintMaterials(item, out var debit) && debit != null && debit.Count > 0);
        }

        private static bool RepairedHere(GameItem item)
        {
            if (!item.IsTag(Faults.ShopRepairedTag) || !Clear(item)) return false;
            return item.IsTag(RepairReceipt) ? item.GetTagReadonly(RepairReceipt).GetInt() == item.uniqueId :
                Faults.AllFixed(item);
        }

        private static bool Matches(State s, GameItem item, Offer offer)
        {
            if (!s.Random && s.Rule.BestInClass.Length > 0)
            {
                foreach (var group in s.Rule.BestInClass)
                    if ((s.group == 0 || s.group == group.Caliber) && EvaluateCandidate(item, group).Eligible)
                        return true;
                return false;
            }
            if (item == null || !GeneralHelper.IsItemOwned(item) || GeneralHelper.IsDisplayOnly(item) ||
                item.IsTag("GUN_FRAME_TAG") || item.IsTag(LincolnItems.QuestLoanTag) &&
                (!s.Loan || item.uniqueId != s.sample)) return false;
            if (s.id == "slot_0")
                return offer.Available && Array.IndexOf(offer.ids, item.identifier) >= 0 &&
                    (!item.IsTag("CURRENT_USE_COUNT_INT") || !item.IsTag("MAX_USE_COUNT_INT") ||
                     item.ReadTagInt("CURRENT_USE_COUNT_INT") >= item.ReadTagInt("MAX_USE_COUNT_INT"));
            if (!Clear(item) || !G009Data.TryGetHost(item.identifier, out var h) || !h.IsFirearm) return false;
            bool supplier = item.IsTag(LincolnGoods.Purchased);
            if (s.Random)
                return offer.Available && item.identifier == offer.item && !supplier && (s.id == "slot_1" ?
                    RepairedHere(item) && MeetsGrade(item, "GOOD") : Made(item) && MeetsGrade(item, "NEW"));
            var rule = s.Rule;
            if (!rule.DeliveryRequired || rule.HostItemIds.Length > 0 && Array.IndexOf(rule.HostItemIds, item.identifier) < 0 ||
                rule.Tiers.Length > 0 && Array.IndexOf(rule.Tiers, h.ContrabandTier) < 0 ||
                rule.ClassCodes.Length > 0 && Array.IndexOf(rule.ClassCodes, h.ClassCode) < 0 ||
                !MeetsGrade(item, rule.MinCondition)) return false;
            if (s.Loan)
            {
                if (s.sample == 0 || s.sample != item.uniqueId || !item.IsTag(LoanUid) ||
                    item.ReadTagInt(LoanUid) != s.attempt_uid || !RepairedHere(item) ||
                    !item.IsTag(Faults.SurfaceCheckedTag) || !item.IsTag(Faults.InternalCheckedTag)) return false;
                var faults = Faults.Get(item);
                foreach (string id in rule.BoundFaults)
                    if (!faults.TryGetValue(ToFault(id), out var value) || value != FaultState.Fixed) return false;
                return Lincoln.Day() <= s.Deadline;
            }
            var shape = item.modifiedShape;
            if (rule.MaxGrid.Length == 2 && (shape == null || shape.width > rule.MaxGrid[0] || shape.height > rule.MaxGrid[1]))
                return false;
            for (int i = 0; i < Stats.Length; ++i)
                if (rule.MinStats.TryGetValue(Stats[i], out int floor) && Score(item, i) < floor) return false;
            var mounted = Mounting.Resolve(item, true, false, out var invalid);
            if (invalid.Count > 0) return false;
            var mods = new Dictionary<string,string>(StringComparer.Ordinal);
            foreach (var pair in mounted) if (Mounting.TryGetPartCode(pair.Value, out string code)) mods.Add(pair.Key, code);
            if (supplier && mods.Count == 0 && !RepairedHere(item)) return false;
            if (rule.Mechanism == "assembly" || Array.IndexOf(rule.Events, "assembly") >= 0)
                if (mods.Count == 0) return false;
            if (!Features(rule, h, mods)) return false;
            if (rule.ShopRepairRequired && (!RepairedHere(item) || !item.IsTag(Faults.SurfaceCheckedTag) ||
                !item.IsTag(Faults.InternalCheckedTag))) return false;
            if (rule.VerifySurveyChip && string.IsNullOrEmpty(s.survey)) return false;
            if (rule.BindSurveyToProduction)
            {
                if (!item.IsTag(Survey.SurveyedOriginTag)) return false;
                string token = item.GetTagReadonly(Survey.SurveyedOriginTag).GetString();
                if (!s.survey.Contains("|" + token + ":" + item.identifier + "|")) return false;
            }
            if (rule.SelfMadeRequired && !Made(item)) return false;
            if (s.id == "Q08" && !RepairedHere(item) && !(Made(item) && (item.IsTag(Cnc) || h.RequiresCncModule))) return false;
            if (Array.IndexOf(rule.Events, "precision") >= 0 && !item.IsTag(Survey.PrecisionPrintTag)) return false;
            if (rule.FameAtAcceptanceOrDelivery && !s.fameAtAccept && Workshop.Reputation < rule.MinWorkshopFame) return false;
            return true;
        }

        private sealed class Parcel
        {
            internal GameItem Item, Box;
            internal int Count;
        }

        private static void Collect(GameInventory inventory, GameItem box, bool warningOnly,
            HashSet<GameItem> seen, List<Parcel> result, bool root = true, bool counterRoot = false)
        {
            if (inventory == null) return;
            foreach (var item in inventory.childItems)
            {
                if (item == null || !seen.Add(item)) continue;
                bool isBox = LincolnItems.IsDeliveryCase(item);
                if (isBox)
                {
                    Collect(LincolnItems.GetCaseInventory(item), item, warningOnly, seen, result, false);
                    continue;
                }
                // Goods selects the roots. Nested items qualify inside a delivery case or for warnings.
                if (root || box != null || warningOnly)
                    result.Add(new Parcel { Item = item, Box = box, Count = 1 });
                if (counterRoot || item.contentWindow == null || item.IsGameItemType("FIREARM")) continue;
                if (warningOnly || box != null || item.IsTag("CONTAINER_TAG"))
                    foreach (var sub in GraphUtils.FindChildrenType<GameInventory>(item))
                        Collect(sub, box, warningOnly, seen, result, false);
            }
        }

        private static List<Parcel> Goods(bool trash, bool warningOnly = false, bool countersOnly = false)
        {
            var result = new List<Parcel>();
            var e = EmporiumEntry.Instance;
            if (e == null) return result;
            var seen = new HashSet<GameItem>();
            if (trash) Collect(TrashInventory(e), null, warningOnly, seen, result);
            else
            {
                Collect(e.backInvinvElement, null, false, seen, result, counterRoot: countersOnly);
                Collect(e.frontInvinvElement, null, false, seen, result, counterRoot: countersOnly);
                if (countersOnly) return result;
                Collect(e.invElement, null, false, seen, result);
                Collect(e.showcaseElement, null, false, seen, result);
            }
            return result;
        }

        private static bool SameCase(Parcel a, Parcel b)
        {
            if (a.Box == null || a.Box != b.Box || a.Item == b.Item || a.Box.modifiedShape.orientation != 0) return false;
            var grid = LincolnItems.GetCaseInventory(a.Box) as GameGridInventory;
            if (grid == null || grid.inventoryShape.width != 19 || grid.inventoryShape.height != 14 ||
                a.Item.parentInventory != grid || b.Item.parentInventory != grid) return false;
            GridShape first = a.Item.modifiedShape, second = b.Item.modifiedShape;
            if (first == null || second == null || first.Intersects(second, (x, y) => x != 0 && y != 0)) return false;
            var ignored = new List<GameItem>();
            return grid.CheckShapePlacement(a.Item, first, ignored) && grid.CheckShapePlacement(b.Item, second, ignored);
        }

        private static List<Parcel> Select(State state, List<Parcel> candidates)
        {
            if (state.id == "Q16")
            {
                foreach (var group in state.Rule.BestInClass)
                    if (group.Caliber == state.group && RankCandidates(group, candidates, out var chosen).Eligible)
                        return new List<Parcel> { chosen };
                return null;
            }
            var offer = state.Random ? GetOffer(state.id) : null;
            var eligible = candidates.FindAll(p => p.Item.parentInventory != null && Matches(state, p.Item, offer));
            if (state.id == "Q18")
            {
                foreach (var a in eligible)
                {
                    if (!G009Data.TryGetHost(a.Item.identifier, out var east) || Array.IndexOf(state.Rule.EastCodes, east.Code) < 0) continue;
                    foreach (var b in eligible)
                        if (G009Data.TryGetHost(b.Item.identifier, out var west) &&
                            Array.IndexOf(state.Rule.WestCodes, west.Code) >= 0 && SameCase(a, b))
                            return new List<Parcel> { a, b };
                }
                return null;
            }
            if (state.id != "slot_0")
            {
                int n = state.Random ? 1 : state.Rule.DeliveryQuantity;
                return n > 0 && eligible.Count >= n ? eligible.GetRange(0, n) : null;
            }
            if (!offer.Available) return null;
            var batch = new List<Parcel>();
            for (int i = 0; i < offer.ids.Length; ++i)
            {
                int left = offer.quantities[i];
                foreach (var p in eligible)
                {
                    if (p.Item.identifier != offer.ids[i]) continue;
                    int take = Math.Min(left, p.Item.unitCount);
                    if (take <= 0) continue;
                    batch.Add(new Parcel { Item = p.Item, Box = p.Box, Count = take });
                    left -= take;
                    if (left == 0) break;
                }
                if (left != 0) return null;
            }
            return batch;
        }

        internal static bool IsLocked(GameItem item)
        {
            if (!Active || item == null || !PlayerStore.HasInstance || EmporiumEntry.Instance == null) return false;
            if (item.IsTag(LincolnItems.QuestLoanTag)) return true;
            var bin = TrashInventory();
            if (bin == null || !GraphUtils.FindParentEquals(item, bin)) return false;
            foreach (var st in Tasks())
                if (st.accepted && st.armed && st.Physical && Matches(st, item, st.Random ? GetOffer(st.id) : null))
                    return true;
            return false;
        }

        private static bool HasLoan(GameItem item)
        {
            return item != null && (item.IsTag(LincolnItems.QuestLoanTag) ||
                item.contentWindow != null && item.FindAllChildItems().Exists(x => x.IsTag(LincolnItems.QuestLoanTag)));
        }

        [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.CanSellThisItem))]
        private static class PreventSale
        {
            private static void Postfix(GameItem gameItem, ref bool __result)
            {
                if (Active && __result && HasLoan(gameItem)) __result = false;
            }
        }

        [HarmonyPatch(typeof(GunOrderData), nameof(GunOrderData.IsAccepted))]
        private static class PreventLoanOrder
        {
            private static void Postfix(GunOrderData __instance, ref bool __result)
            {
                if (Active && __result && !__instance.isServiceOrder && HasLoan(GunOrderData.ResolveOrderGun())) __result = false;
            }
        }

        private static bool Guard(int source, Action resume, Action back)
        {
            if (!Active || bypass == source || !PlayerStore.HasInstance || EmporiumEntry.Instance == null) return true;
            if (warning != 0)
            {
                if (GenericConfirmationUIManager.Instance != null && GenericConfirmationUIManager.Instance.panel.activeSelf) return false;
                warning = 0;
            }
            var items = Goods(true, true);
            if (items.Count == 0) return true;
            var matches = new List<string>();
            foreach (var state in Tasks())
            {
                if (!state.accepted || !state.Physical || state.armed) continue;
                var offer = state.Random ? GetOffer(state.id) : null;
                if (items.Exists(p => Matches(state, p.Item, offer))) matches.Add(state.Title);
            }
            if (matches.Count == 0) return true;
            var ui = GenericConfirmationUIManager.Instance;
            if (ui == null || ui.panel.activeSelf) return false;
            warning = source;
            var store = PlayerStore.Instance;
            int day = Lincoln.Day();
            ui.OpenPanel(G009Texts.Dialogue("bedroll_unsubmitted_warning") + "\n" + string.Join(" · ", matches.ToArray()),
                G009Texts.UI("bedroll_btn_continue"), G009Texts.UI("bedroll_btn_return"),
                () =>
                {
                    if (!Active || warning != source || PlayerStore.Instance != store || day != Lincoln.Day()) return;
                    warning = 0;
                    bypass = source;
                    try { resume(); } finally { bypass = 0; }
                },
                () => { warning = 0; if (Active && store == PlayerStore.Instance) back?.Invoke(); });
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(ui.cancelButton);
            return false;
        }

        [HarmonyPatch(typeof(StoreBedroll), nameof(StoreBedroll.OnClick))]
        private static class BedrollPatch
        {
            private static bool Prefix(StoreBedroll __instance)
            {
                return !Active || Guard(1, __instance.OnClick, null);
            }
        }

        [HarmonyPatch(typeof(MapUIManager), nameof(MapUIManager.Sleep))]
        private static class MapSleepPatch
        {
            private static bool Prefix(MapUIManager __instance)
            {
                return !Active || Guard(2, __instance.Sleep, () =>
                {
                    if (TransitUI.IsOpen || __instance.mapPanel != null && __instance.mapPanel.activeSelf)
                        __instance.CloseUI(true);
                });
            }
        }

        [Serializable]
        private sealed class ReturnRecord
        {
            public List<string> snapshots = new List<string>();
        }

        private static void ResetPending()
        {
            owner = null;
            pendingMorningItems.Clear();
            pendingRecord = null;
        }

        private static void LoadPending()
        {
            string data = ModHelper.GetModData(Mod, Returns, "");
            if (ReferenceEquals(owner, PlayerStore.Instance.modData) && data == pendingRecord) return;
            var restored = new List<GameItem>();
            if (!string.IsNullOrEmpty(data))
            {
                var record = JsonUtility.FromJson<ReturnRecord>(data);
                foreach (string saved in record.snapshots)
                {
                    var nodes = JsonUtility.FromJson<SaveState>(saved);
                    var item = SaveManager.DecodeNodes(nodes.saveItems);
                    if (item == null) throw new InvalidOperationException("Unable to restore a Lincoln delivery");
                    restored.Add(item);
                }
            }
            // Publish the cache only after every graph has decoded successfully.
            ResetPending();
            owner = PlayerStore.Instance.modData;
            pendingRecord = data;
            pendingMorningItems.AddRange(restored);
        }

        private static void SavePending()
        {
            if (pendingMorningItems.Count == 0)
            {
                pendingRecord = "";
                ModHelper.RemoveModData(Mod, Returns);
                return;
            }
            var record = new ReturnRecord();
            foreach (var item in pendingMorningItems)
                record.snapshots.Add(JsonUtility.ToJson(new SaveState { saveItems = SaveManager.EncodeNodes(item) }));
            pendingRecord = JsonUtility.ToJson(record);
            ModHelper.SetModData(Mod, Returns, pendingRecord);
        }

        private static void Hold(GameItem item)
        {
            if (item == null || pendingMorningItems.Contains(item)) return;
            item.CloseContentWindow(true);
            if (item.parentInventory != null && !item.parentInventory.Expel(item))
                throw new InvalidOperationException("Cannot detach an item scheduled for delivery");
            pendingMorningItems.Add(item);
        }

        private static void HoldContents(GameInventory grid)
        {
            if (grid == null) return;
            foreach (var other in new List<GameItem>(grid.childItems))
            {
                // Unpack nested storage grids. Attached parts remain part of the returned item.
                if (other.contentWindow != null && other.IsTag("CONTAINER_TAG") && !other.IsGameItemType("FIREARM"))
                {
                    other.contentWindow.Hide();
                    foreach (var inner in GraphUtils.FindChildrenType<GameInventory>(other))
                        if (inner is GameGridInventory) HoldContents(inner);
                }
                Hold(other);
            }
        }

        private static void EmptyCase(GameItem box)
        {
            box.contentWindow?.Hide();
            HoldContents(LincolnItems.GetCaseInventory(box));
            Hold(box);
        }

        private static bool PlaceIntact(GameItem item, GameGridInventory grid)
        {
            if (grid == null || grid.IsInsertLocked() || !grid.MayHaveValidInventorySlot(item)) return false;
            var before = item.modifiedShape;
            var at = Locate(grid, item, before, null, new List<GameItem>(), null);
            if (at == null) return false;
            item.modifiedShape = at;
            if (grid.UncheckedAccept(item) && item.parentInventory == grid) return true;
            item.modifiedShape = before;
            return false;
        }

        private static void ReturnItems(List<GameItem> inPersonCases = null)
        {
            var entry = EmporiumEntry.Instance;
            if (entry == null || processing || LincolnShop.Here()) return;
            LoadPending();
            if (pendingMorningItems.Count == 0) return;
            // Place entire containers first. A full store retains the pending graph for retry.
            var ordered = new List<GameItem>(pendingMorningItems);
            ordered.Sort((x, y) => LincolnItems.IsDeliveryCase(y).CompareTo(LincolnItems.IsDeliveryCase(x)));
            string elsewhere = null;
            string inPersonPlace = null;
            bool returned = false;
            foreach (var item in ordered)
            {
                string place = null;
                // Keep the exact detached instance, including when a matching stack exists.
                if (item.parentInventory == null && !PlaceIntact(item, entry.frontInvinvElement))
                {
                    if (PlaceIntact(item, entry.backInvinvElement))
                        place = Label("Counter", "Прилавок", "Comptoir", "Mostrador", "カウンター", "柜台台面");
                    else if (PlaceIntact(item, entry.invElement))
                        place = Label("Inventory", "Инвентарь", "Inventaire", "Inventario", "所持品", "物品栏");
                    else continue;
                }
                if (inPersonCases != null && inPersonCases.Contains(item))
                    inPersonPlace = place ?? Label("Front counter", "Передний прилавок", "Comptoir avant",
                        "Mostrador delantero", "フロントカウンター", "前柜台");
                else
                {
                    elsewhere = place ?? elsewhere;
                    returned |= LincolnItems.IsDeliveryCase(item);
                }
                pendingMorningItems.Remove(item);
            }
            SavePending();
            if (inPersonPlace != null) Notify(LincolnGoods.DisplayName(LincolnItems.DeliveryCaseId) + " · " + inPersonPlace);
            if (returned) Notify(elsewhere == null ? G009Texts.Dialogue("trash_settled_notice") :
                LincolnGoods.DisplayName(LincolnItems.DeliveryCaseId) + " · " + elsewhere);
        }

        private static bool Consume(State state, List<Parcel> parcels, List<GameItem> boxes)
        {
            State current = ActiveAttempt(state);
            if (current == null || current.submission_uid != state.submission_uid || parcels == null || parcels.Count == 0) return false;
            foreach (var p in parcels)
                if (p.Item.parentInventory == null || p.Item.unitCount < p.Count) return false;
            Grade grade = state.id == "slot_1" ? GunFrameHelper.GetCondition(parcels[0].Item) : Grade.Good;
            var moved = new List<Tuple<GameItem, GameInventory, GridShape>>();
            foreach (var p in parcels)
            {
                if (p.Item.unitCount > p.Count) continue;
                var parent = p.Item.parentInventory;
                var place = p.Item.modifiedShape.Clone();
                p.Item.CloseContentWindow(true);
                if (!parent.Expel(p.Item))
                {
                    foreach (var old in moved)
                    {
                        old.Item1.modifiedShape = old.Item3;
                        old.Item2.UncheckedAccept(old.Item1);
                    }
                    return false;
                }
                moved.Add(Tuple.Create(p.Item, parent, place));
            }
            foreach (var p in parcels)
            {
                if (p.Box != null && !boxes.Contains(p.Box)) boxes.Add(p.Box);
                if (p.Item.unitCount > p.Count) p.Item.GetSplitItem(p.Count).Destroy();
                else p.Item.Destroy();
            }
            Complete(current, grade);
            return true;
        }

        private static void Complete(State st, Grade? grade)
        {
            var s = ActiveAttempt(st);
            if (s == null) return;
            int cash, favor = 0, fame = 0;
            if (s.Random)
            {
                var offer = GetOffer(s.id);
                cash = offer.payout;
                if (s.id == "slot_1" && grade.HasValue)
                {
                    var prices = offer.Row(s.Slot).PayoutByCondition;
                    string key = grade == Grade.New ? "NEW" : grade == Grade.Excellent ? "GREAT" : "GOOD";
                    if (prices.TryGetValue(key, out int amount)) cash = amount;
                }
            }
            else
            {
                cash = s.Rule.Credits;
                favor = Mathf.RoundToInt(s.Rule.Loyalty * 100f);
                fame = s.Rule.WorkshopFame;
            }
            s.accepted = s.armed = s.morning_pickup_due = false;
            s.armed_day = s.pickupDay = 0;
            s.completed = true;
            s.finishDay = Lincoln.Day();
            s.Save();
            PlayerStore.Instance.ModCash(cash, false);
            Lincoln.AddQuestLoyalty(favor);
            Workshop.Add(fame, s.Title);
            if (s.id == "Q18") ModHelper.SetModDataInt(Mod, Showcase, Lincoln.Day() + 1);
            if (!s.Random)
            {
                LoadPending();
                foreach (var gift in s.Rule.BonusItems)
                    for (int i = 0; i < gift.Value; ++i)
                        if (DirectoryMaster.Has<GameItem>(gift.Key)) Hold(DirectoryMaster.Item(gift.Key, true));
                SavePending();
                if (!processing) ReturnItems();
            }
            Notify(s.Title + " · +" + cash + " ₵");
        }

        internal static LincolnGoods.Good TakeShowcase()
        {
            if (!Active || !ModHelper.HasModData(Mod, Showcase) || Lincoln.Day() < ModHelper.GetModDataInt(Mod, Showcase, 0)) return null;
            var item = LincolnGoods.Find("gse_w006");
            if (!LincolnGoods.Unlocked(item) || !LincolnGoods.Exists(item) || LincolnGoods.Left(item) == 0) return null;
            ModHelper.RemoveModData(Mod, Showcase);
            return item;
        }

        private static void Sleep()
        {
            if (!Active || processing || !PlayerStore.HasInstance || EmporiumEntry.Instance == null) return;
            int day = Lincoln.Day();
            if (ModHelper.GetModDataInt(Mod, "lincoln_quest_slept", -1) == day) return;
            LoadPending();
            processing = true;
            var boxes = new List<GameItem>();
            try
            {
                foreach (State s in Tasks())
                {
                    if (!s.accepted || !s.Physical) continue;
                    if (s.morning_pickup_due && s.pickupDay <= day) { Fail(s, true); continue; }
                    if (s.armed && (s.Deadline == 0 || day <= s.Deadline) && Consume(s, Select(s, Goods(true)), boxes)) continue;
                    if (s.Loan && s.sample != 0 && day >= s.Deadline) { Fail(s, false); continue; }
                    if (!s.armed || s.morning_pickup_due) continue;
                    s.morning_pickup_due = true;
                    s.pickupDay = day + 1;
                    s.Save();
                }
                ModHelper.SetModDataInt(Mod, "lincoln_quest_slept", day);
            }
            finally
            {
                try
                {
                    foreach (var box in boxes) EmptyCase(box);
                    SavePending();
                }
                finally { processing = false; }
            }
        }

        private static void Morning()
        {
            if (!Active || !PlayerStore.HasInstance) return;
            int day = Lincoln.Day();
            ReturnItems();
            foreach (var s in Tasks())
            {
                if (!s.accepted || s.Deadline <= 0 || day <= s.Deadline) continue;
                Fail(s, false);
            }
            if (ModHelper.GetModDataInt(Mod, Cooldown, 0) <= day) ModHelper.RemoveModData(Mod, Cooldown);
            LincolnGoods.EnsureCycle();
        }

        private static void Queue()
        {
            if (!Active || !PlayerStore.HasInstance) return;
            ReturnItems();
            var store = PlayerStore.Instance;
            if (!HasPendingVisit(PickupId) || store.currentClientInstance?.GetClientBlueprint()?.identifier == PickupId) return;
            var manager = store.storeClientManager;
            if (manager?.clientStack == null) return;
            var existing = manager.clientStack.Find(c => c?.identifier == PickupId);
            if (existing != null)
            {
                manager.clientStack.RemoveAll(c => c?.identifier == PickupId);
                manager.clientStack.Insert(0, existing);
            }
            else
            {
                var client = LincolnVisits.CreatePickup();
                if (client != null) manager.AddNextClient(client);
            }
        }

        // The first loan can use a native host. Limit fault integration to tagged samples.
        [HarmonyPatch(typeof(Faults), nameof(Faults.IsModGun))]
        private static class LoanPatch
        {
            private static void Postfix(GameItem item, ref bool __result)
            {
                if (Active && !__result && item != null && item.IsTag(LincolnItems.QuestLoanTag) &&
                    item.IsGameItemType("FIREARM")) __result = true;
            }
        }

        private static Fault ToFault(string id)
        {
            switch (id)
            {
                case "fault_surface_01": return Fault.Screws;
                case "fault_surface_02": return Fault.Wiring;
                case "fault_surface_03": return Fault.Rust;
                case "fault_internal_01": return Fault.PartWear;
                case "fault_internal_02": return Fault.Weld;
                case "fault_internal_03": return Fault.Barrel;
                default: throw new ArgumentException("Unknown sample fault");
            }
        }

        internal static bool IssueLoans()
        {
            if (!Active) return false;
            bool all = true;
            foreach (var st in Tasks())
            {
                if (!st.Loan || st.sample != 0 || !Due(st, Lincoln.Day())) continue;
                if (!DirectoryMaster.Has<GameItem>(st.Rule.IssueItemId)) { all = false; continue; }
                var sample = DirectoryMaster.Item(st.Rule.IssueItemId, true);
                if (sample == null) { all = false; continue; }
                sample.EnableTag(LincolnItems.QuestLoanTag, false);
                sample.ModifyTag(LoanUid, tag => tag.Enable().SetInt(st.attempt_uid), false);
                var faults = new Dictionary<Fault, FaultState>();
                foreach (var id in st.Rule.BoundFaults) faults[ToFault(id)] = FaultState.Hidden;
                Faults.Set(sample, faults);
                string elsewhere = null;
                if (!DeliveryBoxes.PlaceItem(sample, ref elsewhere))
                {
                    sample.Destroy();
                    all = false;
                    continue;
                }
                st.sample = sample.GetUniqueID();
                st.issued = Lincoln.Day();
                st.pickupDay = 0;
                st.Save();
                Notify(st.Title + " · " + LincolnTexts.Date(st.Deadline));
            }
            return all;
        }

        internal static string VisitSummary()
        {
            var result = new List<string>();
            foreach (var s in Tasks()) if (Due(s, Lincoln.Day())) result.Add(s.Title);
            return string.Join(" · ", result.ToArray());
        }

        internal static bool AwaitingHandover()
        {
            if (!Active) return false;
            foreach (var s in Tasks()) if (s.morning_pickup_due && Due(s, Lincoln.Day())) return true;
            return false;
        }

        internal static void Dismissed()
        {
            if (!Active || processing) return;
            foreach (var st in Tasks())
                if (st.morning_pickup_due && Due(st, Lincoln.Day())) Fail(st, true);
        }

        internal static bool InPerson(State selected = null)
        {
            if (!Active || processing) return false;
            LoadPending();
            processing = true;
            bool done = true;
            var boxes = new List<GameItem>();
            try
            {
                if (selected != null)
                {
                    var st = ActiveAttempt(selected);
                    if (st == null || !st.Loan || st.sample == 0 || st.Deadline < Lincoln.Day() ||
                        st.until > Lincoln.Day()) return false;
                    done = Consume(st, Select(st, Goods(false)), boxes);
                }
                else
                {
                    done = IssueLoans();
                    foreach (var st in Tasks())
                        if (st.morning_pickup_due && Due(st, Lincoln.Day()) &&
                            !Consume(st, Select(st, Goods(false, countersOnly: true)), boxes))
                            done = false;
                }
            }
            finally
            {
                try
                {
                    foreach (var box in boxes) EmptyCase(box);
                    SavePending();
                }
                finally { processing = false; }
                ReturnItems(boxes);
            }
            return done;
        }

        internal static string Target(State s)
        {
            if (!s.Random) return s.Rule.PreviewItemId;
            var offer = GetOffer(s.id);
            if (offer.Available) return offer.item;
            foreach (var candidate in s.Slot.CandidatePool)
                if (!string.IsNullOrEmpty(candidate.ItemId)) return candidate.ItemId;
            return null;
        }

        internal static string Objective(State s)
        {
            if (!s.Random) return G009Texts.QuestObjective(s.id);
            Offer offer = GetOffer(s.id);
            if (!offer.Available) return Block(s) ?? "";
            var fields = new List<string>();
            for (int i = 0; i < offer.ids.Length; ++i)
                fields.Add(LincolnGoods.DisplayName(offer.ids[i]) + " ×" + offer.quantities[i]);
            return string.Join(" · ", fields.ToArray()) + "\n" + G009Texts.CommissionBrief(s.id);
        }

        internal static string Reward(State s)
        {
            if (s.Random)
            {
                Offer offer = GetOffer(s.id);
                if (!offer.Available) return "";
                if (s.id == "slot_1")
                {
                    var prices = offer.Row(s.Slot).PayoutByCondition;
                    if (prices.ContainsKey("NEW")) return offer.payout + " ~ " + prices["NEW"] + " ₵";
                }
                return offer.payout + " ₵";
            }
            Fixed rule = s.Rule;
            string line = rule.Credits + " ₵ · " + G009Texts.UI("header_loyalty") + " +" +
                rule.Loyalty.ToString("0.00", CultureInfo.InvariantCulture) + " · " +
                G009Texts.Extra("reputation_workshop_col") + " +" + rule.WorkshopFame;
            foreach (var bonus in rule.BonusItems) line += "\n+" + LincolnGoods.DisplayName(bonus.Key) + " ×" + bonus.Value;
            if (rule.UnlockedItemIds.Length > 0)
            {
                string[] names = Array.ConvertAll(rule.UnlockedItemIds, LincolnGoods.DisplayName);
                line += "\n" + Label("Unlocks", "Открывает", "Débloque", "Desbloquea", "解放", "解锁") +
                    " · " + string.Join(" · ", names);
            }
            return line;
        }
    }
}
