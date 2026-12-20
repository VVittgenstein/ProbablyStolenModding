using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace F5SnapshotSave
{
    // Read only the data stored in this save. No live store, client factories or graph reconstruction.
    internal static class LegacyEvidence
    {
        private const string LegacyPrefix = "F5ForceSave:save.";
        private const string Snap = "F5SnapshotSave:snap.";

        private static bool Integer(string value, out int number)
        {
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
        }

        internal static bool TryRead(PlayerStore store, int dayCount, DateTime time, out SaveDetails.Record record)
        {
            record = null;
            var data = store?.modData;
            if (data == null || time.Year <= 1 || dayCount <= 0 ||
                !data.TryGetValue(LegacyPrefix + "day", out string dayText) || !Integer(dayText, out int day) ||
                !data.TryGetValue(LegacyPrefix + "state", out string stateText) || !Integer(stateText, out int state) ||
                day != dayCount || state < 0 || state > 2 || state != (int)store.storeState) return false;

            record = new SaveDetails.Record { State = state };
            if (state == 0) record.WentOut = store.lastAfterhourOutingDay == day ? 1 : 0;
            if (state == 1) record.Waiting = Waiting(data, day, state, time);
            return true;
        }

        // Use only complete, independently dated saves as negative evidence. Preserve malformed markers.
        internal static bool ConfirmedNonQuick(PlayerStore store, int day)
        {
            if (store == null || day <= 0 || (int)store.storeState < 0 || (int)store.storeState > 2) return false;
            var data = store.modData;
            if (data == null) return true;
            bool hasDay = data.TryGetValue(LegacyPrefix + "day", out string dayText);
            bool hasState = data.TryGetValue(LegacyPrefix + "state", out string stateText);
            if (!hasDay && !hasState)
            {
                foreach (string key in data.Keys)
                    if (key.StartsWith(Snap, StringComparison.Ordinal) || key.StartsWith(LegacyPrefix, StringComparison.Ordinal))
                        return false;
                return true;
            }
            if (data.TryGetValue(Snap + "day", out string snapshotDay) &&
                (!Integer(snapshotDay, out int snapDay) || snapDay <= 0 || snapDay == day)) return false;
            return Integer(dayText, out int savedDay) && savedDay > 0 && Integer(stateText, out int state) &&
                state >= 0 && state <= 2 && (day != savedDay || (int)store.storeState != state);
        }

        internal static int Waiting(Dictionary<string, string> data, int day, int state, DateTime time)
        {
            if (data == null || !data.TryGetValue(LegacyPrefix + "customerQueue", out string encoded) ||
                !TryQueueCount(encoded, out int total)) return -1;

            bool hasSnapshot = false;
            foreach (string key in data.Keys)
                if (key.StartsWith(Snap, StringComparison.Ordinal)) { hasSnapshot = true; break; }
            if (!hasSnapshot) return total;

            data.TryGetValue(Snap + "day", out string dayText);
            data.TryGetValue(Snap + "state", out string stateText);
            bool knownDay = Integer(dayText, out int snapDay);
            bool knownState = Integer(stateText, out int snapState);
            // A clearly older snapshot may survive an ordinary F5 save.
            if ((knownDay && day != snapDay) || (knownState && state != snapState)) return total;
            if (!knownDay || !knownState || !data.TryGetValue(Snap + "time", out string timestamp) ||
                !long.TryParse(timestamp, NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks) ||
                ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks ||
                Math.Abs(ticks - time.Ticks) > 120L * TimeSpan.TicksPerSecond ||
                !data.TryGetValue(Snap + "format", out string version) || version == null || version.Length != 1 ||
                !Integer(version, out int format) || !data.TryGetValue(Snap + "dialog", out string dialog) ||
                !data.TryGetValue(Snap + "graph", out string graph) ||
                !TryRoots(graph, format, out int waiting, out bool counter)) return -1;

            if (dialog != "none" && (!counter || (dialog != "wait" && dialog != "choice"))) return -1;
            return total - (counter ? 1 : 0) == waiting ? waiting : -1;
        }

        internal static bool TryQueueCount(string value, out int count)
        {
            count = -1;
            if (string.IsNullOrEmpty(value)) return false;
            string[] entries = value.Split('|');
            if (entries[0] != "v1") return false;
            for (int i = 1; i < entries.Length; i++)
            {
                // Delimiters in data are still encoded as %3B and %7C here.
                string[] fields = entries[i].Split(';');
                if (fields.Length != 6 || fields[0].Length == 0 || (fields[1] != "0" && fields[1] != "1") ||
                    !Integer(fields[2], out int _)) return false;
            }
            count = entries.Length - 1;
            return true;
        }

        private static bool Number(string text, int start, int end, out int result)
        {
            result = 0;
            if (start >= end) return false;
            for (int i = start; i < end; i++)
            {
                int digit = text[i] - '0';
                if (digit < 0 || digit > 9 || result > (int.MaxValue - digit) / 10) return false;
                result = result * 10 + digit;
            }
            return true;
        }

        private struct ObjectInfo
        {
            internal char Kind;
            internal int TypeId;
        }

        private sealed class TypeInfo
        {
            internal int AssemblyId;
            internal string Name;
            internal bool? Client;
        }

        private static bool TypeRow(string[] fields, Dictionary<int, TypeInfo> types, HashSet<int> used)
        {
            if (fields.Length < 4 || !Number(fields[1], 0, fields[1].Length, out int id) ||
                types.ContainsKey(id) || !Number(fields[3], 0, fields[3].Length, out int source)) return false;
            var type = new TypeInfo { AssemblyId = -1 };
            switch (fields[2])
            {
                case "n":
                case "g":
                    if (fields.Length != (fields[2] == "n" ? 5 : 6) || fields[4].Length == 0) return false;
                    type.AssemblyId = source;
                    type.Name = fields[4];
                    if (fields[2] == "g")
                    {
                        foreach (string argument in fields[5].Split(','))
                        {
                            if (!Number(argument, 0, argument.Length, out int part)) return false;
                            used.Add(part);
                        }
                    }
                    break;
                case "a":
                    if (fields.Length != 5 || !Number(fields[4], 0, fields[4].Length, out int rank) || rank < 1)
                        return false;
                    used.Add(source);
                    break;
                case "b":
                    if (fields.Length != 4) return false;
                    used.Add(source);
                    break;
                default: return false;
            }
            types.Add(id, type);
            return true;
        }

        private static bool PossibleClientType(string name)
        {
            return !string.IsNullOrEmpty(name) && name != "StoreClientInstance" &&
                !name.StartsWith("System.", StringComparison.Ordinal);
        }

        private static bool Client(int id, int counter, Dictionary<int, ObjectInfo> objects,
            Dictionary<int, TypeInfo> types, Dictionary<int, string> assemblies)
        {
            if (id == counter || !objects.TryGetValue(id, out var obj) || "cxYP".IndexOf(obj.Kind) < 0) return false;
            var type = types[obj.TypeId];
            if (!PossibleClientType(type.Name)) return false;
            if (assemblies[type.AssemblyId] != "Assembly-CSharp") return true;
            if (!type.Client.HasValue)
            {
                try
                {
                    Type resolved = ModReflect.FindType(type.Name);
                    type.Client = resolved != null && resolved.Assembly == typeof(StoreClient).Assembly &&
                        typeof(StoreClient).IsAssignableFrom(resolved);
                }
                catch (Exception) { type.Client = false; }
            }
            return type.Client.Value;
        }

        private static bool ObjectRow(string graph, int start, int end, Dictionary<int, ObjectInfo> objects,
            HashSet<int> usedTypes, List<int> blueprints)
        {
            int tab = graph.IndexOf('\t', start, end - start);
            if (!Number(graph, start, tab, out int id) || tab + 3 >= end || graph[tab + 2] != '\t' ||
                objects.ContainsKey(id)) return false;
            char kind = graph[tab + 1];
            int typeStart = tab + 3;
            int tail = graph.IndexOf('\t', typeStart, end - typeStart);
            if (!Number(graph, typeStart, tail < 0 ? end : tail, out int type)) return false;
            usedTypes.Add(type);
            objects.Add(id, new ObjectInfo { Kind = kind, TypeId = type });
            int first = tail + 1;
            int next = tail < 0 ? -1 : graph.IndexOf('\t', first, end - first);
            switch (kind)
            {
                case 'o': return tail < 0;
                case 'I':
                    if (tail < 0 || first >= end || graph[first] != 'r' ||
                        !Number(graph, first + 1, end, out int blueprint)) return false;
                    blueprints.Add(blueprint);
                    return true;
                case 'x': case 'G': return tail >= 0 && first < end && next < 0;
                case 'Y': case 'w': case 'u': return tail >= 0 && next < 0;
                case 'g': return tail >= 0 && Number(graph, first < end && graph[first] == '-' ? first + 1 : first, end, out int _);
                case 'P':
                    if (tail < 0 || first >= end || graph[first] != 'S') return false;
                    tail = next;
                    break;
                case 'a':
                    if (tail < 0 || !Number(graph, first, next < 0 ? end : next, out int length)) return false;
                    int count = 0;
                    for (int i = first; i < end; i++) if (graph[i] == '\t') count++;
                    if (length != count) return false;
                    tail = next;
                    break;
                case 'd': case 'h':
                    if (tail < 0 || (next < 0 ? end : next) != first + 1 || "DOINn".IndexOf(graph[first]) < 0) return false;
                    tail = next;
                    break;
                case 'l': case 'q': case 'k': case 'c': case 's': break;
                case 'v': if (tail < 0) return false; break;
                default: return false;
            }
            int fields = 0;
            while (tail >= 0)
            {
                int at = tail + 1;
                tail = graph.IndexOf('\t', at, end - at);
                int limit = tail < 0 ? end : tail;
                if (at == limit) return false;
                if (kind == 'c' || kind == 's' || kind == 'P' || kind == 'v')
                {
                    int split = graph.IndexOf(kind == 'v' ? '@' : '=', at, limit - at);
                    if (split + 1 >= limit || !Number(graph, at, split, out int _)) return false;
                }
                fields++;
            }
            return kind != 'd' || fields % 2 == 0;
        }

        private static bool SingleClient(string token)
        {
            var decoded = new StringBuilder(token.Length);
            for (int i = 1; i < token.Length; i++)
            {
                char c = token[i];
                if (c == '\\')
                {
                    if (++i == token.Length) return false;
                    switch (token[i])
                    {
                        case '\\': c = '\\'; break;
                        case 'n': c = '\n'; break;
                        case 't': c = '\t'; break;
                        case 'r': c = '\r'; break;
                        default: return false;
                    }
                }
                decoded.Append(c);
            }
            return TryQueueCount(decoded.ToString(), out int count) && count == 1;
        }

        // Validate object identities and declared roles without reconstructing the snapshot.
        internal static bool TryRoots(string graph, int format, out int waiting, out bool counter)
        {
            waiting = -1;
            counter = false;
            if (format < 1 || format > 4 || string.IsNullOrEmpty(graph)) return false;
            var objects = new Dictionary<int, ObjectInfo>();
            var blueprints = new List<int>();
            var types = new Dictionary<int, TypeInfo>();
            var assemblies = new Dictionary<int, string>();
            var usedTypes = new HashSet<int>();
            string[] queue = null, slots = null, service = null;
            for (int start = 0; start < graph.Length; )
            {
                int end = graph.IndexOf('\n', start);
                if (end < 0) end = graph.Length;
                int next = end + 1;
                if (end > start && graph[end - 1] == '\r') end--;
                if (start == 0)
                {
                    if (graph.Substring(0, end) != "H\tF5SnapshotSave\t" + format.ToString(CultureInfo.InvariantCulture))
                        return false;
                }
                else if (end > start)
                {
                    if (end - start < 3 || graph[start + 1] != '\t') return false;
                    char tag = graph[start];
                    if (tag == 'O')
                    {
                        if (!ObjectRow(graph, start + 2, end, objects, usedTypes, blueprints)) return false;
                    }
                    else if (tag == 'A')
                    {
                        var fields = graph.Substring(start, end - start).Split('\t');
                        if (fields.Length < 3 || fields[2].Length == 0 || !Number(fields[1], 0, fields[1].Length, out int id) ||
                            assemblies.ContainsKey(id)) return false;
                        assemblies.Add(id, fields[2]);
                    }
                    else if (tag == 'T')
                    {
                        if (!TypeRow(graph.Substring(start, end - start).Split('\t'), types, usedTypes)) return false;
                    }
                    else if (tag == 'R')
                    {
                        int tab = graph.IndexOf('\t', start + 2, end - start - 2);
                        string name = graph.Substring(start + 2, (tab < 0 ? end : tab) - start - 2);
                        if (name == "queue" || name == "queueSlots" || name == "counter")
                        {
                            string[] root = graph.Substring(start, end - start).Split('\t');
                            if (name == "queue" && queue == null) queue = root;
                            else if (name == "queueSlots" && slots == null) slots = root;
                            else if (name == "counter" && service == null) service = root;
                            else return false;
                        }
                    }
                    else if ("FME".IndexOf(tag) < 0) return false;
                }
                start = next;
            }

            if (queue == null || types.Count == 0 || !usedTypes.IsSubsetOf(types.Keys)) return false;
            foreach (var type in types.Values)
                if (type.AssemblyId >= 0 && !assemblies.ContainsKey(type.AssemblyId)) return false;
            int counterId = -1;
            if (service != null)
            {
                if (service.Length != 3 || service[2].Length < 2 || service[2][0] != 'r' ||
                    !Number(service[2], 1, service[2].Length, out counterId) ||
                    !objects.TryGetValue(counterId, out var obj)) return false;
                var type = types[obj.TypeId];
                if (obj.Kind == 'I')
                {
                    if (type.Name != "StoreClientInstance" || assemblies[type.AssemblyId] != "Assembly-CSharp") return false;
                }
                else if (obj.Kind != 'Y' || !PossibleClientType(type.Name)) return false;
            }
            foreach (int blueprint in blueprints)
                if (!Client(blueprint, counterId, objects, types, assemblies)) return false;
            int saved = 0;
            for (int i = 2; i < queue.Length; i++)
            {
                if (format <= 2 && queue[i] == "n") continue;
                var token = queue[i];
                if (token.Length < 2 || token[0] != 'r' || !Number(token, 1, token.Length, out int id) ||
                    !Client(id, counterId, objects, types, assemblies)) return false;
                saved++;
            }
            if (format <= 2)
            {
                if (slots != null) return false;
                waiting = saved;
            }
            else
            {
                if (slots == null) return false;
                int index = 0;
                for (int i = 2; i < slots.Length; i++)
                {
                    string token = slots[i];
                    if (token.Length < 2) return false;
                    if (token[0] == 's')
                    {
                        if (!SingleClient(token)) return false;
                    }
                    else
                    {
                        int colon = token.IndexOf(':');
                        if (token[0] != 'i' || !Number(token, 1, colon, out int intTypeId) ||
                            !types.TryGetValue(intTypeId, out var type) || type.Name != "System.Int32" ||
                            !Number(token, colon + 1, token.Length, out int position) || position != index++) return false;
                    }
                }
                if (index != saved) return false;
                waiting = slots.Length - 2;
            }
            counter = service != null;
            return true;
        }
    }
}
