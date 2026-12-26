using System;
using System.Collections.Generic;
using System.Globalization;

namespace F5ForceSave
{
    // Shared queue format. The first entry backs up the counter customer in a snapshot.
    internal static class Legacy
    {
        internal const string ModId = "F5ForceSave";
        private const string DayKey = "save.day";
        private const string StateKey = "save.state";
        private const string FrontCounterKey = "save.frontCounter";
        private const string QueueKey = "save.customerQueue";
        private const string ReportFiledKey = "today.correctReportFile";
        private const string WantedVisitedKey = "today.wantedVisited";
        private const string WantedNameKey = "today.wantedName";
        private const string WantedIdKey = "today.wantedId";
        private const string CallNextKey = "today.callNextWhenPossible";
        internal static readonly string[] Keys = { DayKey, StateKey, FrontCounterKey, QueueKey, ReportFiledKey, WantedVisitedKey, WantedNameKey, WantedIdKey, CallNextKey };

        internal static void Write(PlayerStore store, StoreStation station, List<StoreClient> queue)
        {
            Set(store, DayKey, station.dayCounter.ToString(CultureInfo.InvariantCulture));
            Set(store, StateKey, ((int)store.storeState).ToString(CultureInfo.InvariantCulture));
            Set(store, QueueKey, CustomerQueue.Encode(queue));
            Set(store, ReportFiledKey, store.correctReportFileToday ? "1" : "0");
            Set(store, WantedVisitedKey, store.wantedPersonVisitedToday ? "1" : "0");
            Set(store, WantedNameKey, store.wantedPersonVisitedName ?? "");
            Set(store, WantedIdKey, store.wantedPersonVisitedId ?? "");
            Set(store, CallNextKey, store.callNextWhenPossible ? "1" : "0");
        }

        internal static void Clear(PlayerStore store)
        {
            foreach (string key in Keys)
                store.modData?.Remove(ModId + ":" + key);
        }

        internal static bool Present()
        {
            return ModHelper.HasModData(ModId, DayKey);
        }

        internal static bool Apply(PlayerStore store, EmporiumEntry entry, StoreStation station, out List<CustomerQueue.Entry> queue)
        {
            queue = null;
            int day = ParseInt(Get(DayKey), -1);
            int state = ParseInt(Get(StateKey), -1);
            if (day != station.dayCounter || state != (int)store.storeState)
            {
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "F5 data for day " + day + " state " + state
                    + " does not match the loaded day " + station.dayCounter + " state " + (int)store.storeState + "; not applied");
                return false;
            }

            store.correctReportFileToday = Get(ReportFiledKey) == "1";
            store.wantedPersonVisitedToday = Get(WantedVisitedKey) == "1";
            store.wantedPersonVisitedName = Get(WantedNameKey);
            store.wantedPersonVisitedId = Get(WantedIdKey);
            store.callNextWhenPossible = Get(CallNextKey) == "1";

            // A native front inventory is authoritative even when it contains no items.
            if (string.IsNullOrEmpty(store.frontInvJSON) && !QuickSave.HasItems(entry.frontInvinvElement))
            {
                string frontCounter = Get(FrontCounterKey);
                if (!string.IsNullOrEmpty(frontCounter)) store.DecodeSaveItem(frontCounter, entry.frontInvinvElement);
            }
            if (ModHelper.HasModData(ModId, QueueKey))
            {
                // Keep an empty ID in the backup so a failed restore counts this customer too.
                var decoded = CustomerQueue.Decode(Get(QueueKey), keepEmpty: true);
                if (decoded.Count > 0) queue = decoded;
            }
            return true;
        }

        private static void Set(PlayerStore store, string key, string value)
        {
            store.ModData()[ModId + ":" + key] = value ?? "";
        }

        private static string Get(string key)
        {
            return ModHelper.GetModData(ModId, key, "");
        }

        internal static int ParseInt(string text, int fallback)
        {
            int value;
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) ? value : fallback;
        }
    }

    // Customers by identifier (the F5ForceSave 1.2.x format "v1|<customer>|<customer>..."), re-created after loading
    // with the game's own factories; values a factory rolls, such as budgets, are rolled again.
    internal static class CustomerQueue
    {
        // StoreClientManager.AddAugClient appends this to the identifier of a display-case buyer it turns into a
        // disguised aug.
        private const string DisguisedAugSuffix = "_disguised_aug";

        // Customers that StoreClientManager queues but StoreClientListDict cannot create.
        private const string AugMedId = "aug_med";
        private const string AugMaterialId = "aug_material";
        private const string FlexiBuyerId = "lower_level_flexi_buyer";
        private const string RevRaiderId = "revRaider";
        private const string RevQuartermasterId = "revQuartermaster";

        internal sealed class Entry
        {
            internal string Identifier;
            internal bool IsAug;
            internal int AugTier;
            internal string AttractedItemId;
            internal string AttractedType;
            internal string SourceModId;
        }

        internal static int Count(StoreClientManager manager)
        {
            return manager != null && manager.clientStack != null ? manager.clientStack.Count : 0;
        }

        // A regular save needs the original data of these customers. Keep their positions before
        // skipping nulls or splitting the line into objects and identifiers.
        internal sealed class Required
        {
            internal StoreClient Client;
            internal int Position, Total;
            internal bool Feedback;
            internal string Name, Error;

            private static string Value(string s)
            {
                return s == null ? "<null>" : s.Length == 0 ? "<empty>" : "'" + s.Replace('\r', ' ').Replace('\n', ' ') + "'";
            }

            internal void Log(int day, string problem = null)
            {
                string id = Client.identifier;
                string line = F5ForceSaveMod.LogPrefix + (Feedback ? "chemical feedback" : "waiting") + " customer "
                    + Position + "/" + Total + " identifier=" + Value(id) + " name=" + Value(Name) + " sourceModId=" + Value(Client.sourceModId);
                if (problem == null)
                    UnityEngine.Debug.Log(line + " saved in full");
                else
                    UnityEngine.Debug.LogWarning(line + " day=" + day + " factoryKey=" + Value(id == null ? null : FactoryKey(id))
                        + " customer_snapshot=" + SaveSettings.Snapshots + " refused: " + problem.Replace('\r', ' ').Replace('\n', ' '));
            }
        }

        internal static List<Required> RequiredCustomers(StoreClientManager manager)
        {
            List<Required> required = null;
            Collect(ref required, manager?.clientStack, false);
            Collect(ref required, manager?.chemicalFeedbackStack, true);
            return required;
        }

        private static void Collect(ref List<Required> required, List<StoreClient> clients, bool feedback)
        {
            if (clients == null) return;
            for (int i = 0; i < clients.Count; i++)
            {
                StoreClient client = clients[i];
                if (client == null || (!feedback && CanCreate(client.identifier))) continue;
                if (required == null) required = new List<Required>();
                required.Add(new Required { Client = client, Position = i + 1, Total = clients.Count,
                    Feedback = feedback, Name = Text.CustomerName(client.displayName) });
            }
        }

        private static bool CanCreate(string identifier)
        {
            if (string.IsNullOrEmpty(identifier))
                return false;
            string key = FactoryKey(identifier);
            return InDictionary(key) || key == AugMedId || key == AugMaterialId || key == FlexiBuyerId
                || key == RevRaiderId || key == RevQuartermasterId;
        }

        private static string FactoryKey(string identifier)
        {
            return identifier.EndsWith(DisguisedAugSuffix, StringComparison.Ordinal)
                ? identifier.Substring(0, identifier.Length - DisguisedAugSuffix.Length)
                : identifier;
        }

        private static bool InDictionary(string key)
        {
            Dictionary<string, Func<StoreClient>> factories = StoreClientListDict.storeClientDict;
            return factories != null && factories.ContainsKey(key);
        }

        private static StoreClient Create(Entry entry)
        {
            if (string.IsNullOrEmpty(entry.Identifier)) return null;
            string key = FactoryKey(entry.Identifier);
            StoreClient client;
            if (InDictionary(key))
                client = StoreClientListDict.CreateStoreClient(key);
            else if (key == AugMedId)
                client = StoreClientList.CreateAugMed(entry.AugTier);
            else if (key == AugMaterialId)
                client = StoreClientList.CreateAugMaterial(entry.AugTier);
            else if (key == FlexiBuyerId)
                client = StoreClientList.CreateFlexiBuyer();
            // Also needed when loading a basic F5 save, or when a snapshot must use its legacy queue.
            else if (key == RevRaiderId)
                client = StoreClientListRev.CreateRevRaider();
            else if (key == RevQuartermasterId)
                client = StoreClientListRev.CreateRevQuartermaster();
            else
                return null;
            if (client == null)
                return null;

            // Set by StoreClientManager after the factory returns.
            client.identifier = entry.Identifier;
            if (!string.IsNullOrEmpty(entry.AttractedItemId))
                client.attractedItemId = entry.AttractedItemId;
            if (!string.IsNullOrEmpty(entry.AttractedType))
                client.attractedType = entry.AttractedType;
            if (entry.IsAug && !client.isAug)
                AugHelper.MakeDisguisedAug(client, entry.AugTier);
            if (string.IsNullOrEmpty(client.sourceModId) && !string.IsNullOrEmpty(entry.SourceModId))
                client.sourceModId = entry.SourceModId;
            return client;
        }

        internal static List<StoreClient> CreateAll(List<Entry> entries, out int failed)
        {
            var created = new List<StoreClient>();
            failed = 0;
            foreach (Entry entry in entries)
            {
                StoreClient client = null;
                try
                {
                    client = Create(entry);
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "creating the customer '" + entry.Identifier + "' failed: " + e);
                }
                if (client == null)
                    failed++;
                else
                    created.Add(client);
            }
            return created;
        }

        internal static string Encode(List<StoreClient> clients)
        {
            var parts = new List<string> { "v1" };
            foreach (StoreClient client in clients)
            {
                if (client == null)
                    continue;
                parts.Add(string.Join(";", new[]
                {
                    Escape(client.identifier),
                    client.isAug ? "1" : "0",
                    client.augTier.ToString(CultureInfo.InvariantCulture),
                    Escape(client.attractedItemId),
                    Escape(client.attractedType),
                    Escape(client.sourceModId),
                }));
            }
            return string.Join("|", parts.ToArray());
        }

        internal static List<Entry> Decode(string text, bool keepEmpty = false)
        {
            var entries = new List<Entry>();
            string[] parts = (text ?? "").Split('|');
            if (parts[0] != "v1")
            {
                UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "unknown waiting-customer data '" + parts[0] + "'; not restored");
                return entries;
            }
            for (int i = 1; i < parts.Length; i++)
            {
                string[] fields = parts[i].Split(';');
                if (fields.Length < 6 || (!keepEmpty && fields[0].Length == 0))
                    continue;
                int tier;
                int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out tier);
                entries.Add(new Entry
                {
                    Identifier = Unescape(fields[0]),
                    IsAug = fields[1] == "1",
                    AugTier = tier,
                    AttractedItemId = Unescape(fields[3]),
                    AttractedType = Unescape(fields[4]),
                    SourceModId = Unescape(fields[5]),
                });
            }
            return entries;
        }

        private static string Escape(string value)
        {
            return (value ?? "").Replace("%", "%25").Replace(";", "%3B").Replace("|", "%7C");
        }

        private static string Unescape(string value)
        {
            return value.Replace("%7C", "|").Replace("%3B", ";").Replace("%25", "%");
        }
    }
}
