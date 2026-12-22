using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static GunsmithExpansion.G009UISystems;
using Host = GunsmithExpansion.G009Data.HostDef;
using Node = GunsmithExpansion.G009Data.SlotNodeDef;
using Overlay = GunsmithExpansion.G009Data.OverlayDef;
using Move = GunsmithExpansion.Mounting.Move;
using Map = System.Collections.Generic.Dictionary<string, object>;
using Seq = System.Collections.Generic.List<object>;

namespace GunsmithExpansion
{
    internal static partial class CommunityCalibration
    {
        internal const string Hotfix = "GSE-CAL-v1:", Loadout = "GSE-LOADOUT-v1:";
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private static FormatException Error(string reason = "format") => new FormatException(reason);

        // This protocol permits only integer JSON numbers. Reject duplicate members at every depth.
        private sealed class Reader
        {
            private readonly string source;
            private int pos;
            private int budget = 60000;
            internal Reader(string s) { source = s; }
            private char Peek => pos < source.Length ? source[pos] : '\0';
            private bool Eat(char c) { if (Peek != c) return false; pos++; return true; }
            private void Need(char c) { if (!Eat(c)) throw Error(); }
            private void Space() { while (" \t\r\n".IndexOf(Peek) >= 0) pos++; }
            private string Str()
            {
                Need('"');
                var b = new StringBuilder();
                while (!Eat('"'))
                {
                    if (Peek < ' ') throw Error();
                    if (!Eat('\\')) { b.Append(source[pos++]); continue; }
                    if (Eat('u'))
                    {
                        if (pos + 4 > source.Length || !ushort.TryParse(source.Substring(pos, 4),
                            NumberStyles.AllowHexSpecifier, Invariant, out ushort u)) throw Error();
                        b.Append((char)u);
                        pos += 4;
                        continue;
                    }
                    int i = "\"\\/bfnrt".IndexOf(Peek);
                    if (i < 0) throw Error();
                    b.Append("\"\\/\b\f\n\r\t"[i]);
                    pos++;
                }
                string value = b.ToString();
                Utf8.GetByteCount(value);
                return value;
            }
            private object Value(int depth)
            {
                if (depth > 6 || --budget < 0) throw Error();
                Space();
                if (Peek == '"') return Str();
                if (Eat('{'))
                {
                    Space();
                    var map = new Map(StringComparer.Ordinal);
                    if (Eat('}')) return map;
                    do
                    {
                        Space();
                        var key = Str();
                        if (map.ContainsKey(key)) throw Error();
                        Space();
                        Need(':');
                        map.Add(key, Value(depth + 1));
                        Space();
                    } while (Eat(','));
                    Need('}');
                    return map;
                }
                if (Eat('['))
                {
                    Space();
                    var list = new Seq();
                    if (Eat(']')) return list;
                    do { list.Add(Value(depth + 1)); Space(); } while (Eat(','));
                    Need(']');
                    return list;
                }
                if (Peek == 'n' || Peek == 't' || Peek == 'f')
                {
                    string word = Peek == 'n' ? "null" : Peek == 't' ? "true" : "false";
                    foreach (char c in word) Need(c);
                    if (word == "null") return null;
                    return word == "true";
                }
                int start = pos;
                Eat('-');
                if (Peek < '0' || Peek > '9') throw Error();
                if (!Eat('0')) while (Peek >= '0' && Peek <= '9') pos++;
                if (Peek == '.' || Peek == 'E' || Peek == 'e' ||
                    !long.TryParse(source.Substring(start, pos - start), NumberStyles.AllowLeadingSign, Invariant, out long n))
                    throw Error("number");
                return n;
            }
            internal Map Read()
            {
                var map = Value(0) as Map;
                Space();
                if (map == null || pos != source.Length) throw Error();
                return map;
            }
        }

        private static string Quote(string s)
        {
            var result = new StringBuilder("\"");
            foreach (char c in s)
            {
                int i = "\"\\\b\f\n\r\t".IndexOf(c);
                if (i >= 0) result.Append('\\').Append("\"\\bfnrt"[i]);
                else if (c < 32) result.Append("\\u").Append(((int)c).ToString("x4", Invariant));
                else result.Append(c);
            }
            return result.Append('"').ToString();
        }

        private static string Json(object o)
        {
            if (o == null) return "null";
            if (o is bool flag) return flag ? "true" : "false";
            if (o is string str) return Quote(str);
            if (o is Seq list) return "[" + string.Join(",", list.ConvertAll(Json).ToArray()) + "]";
            if (o is Map map)
            {
                var members = new List<string>();
                foreach (string key in new[] { "v", "pack", "ts", "entries", "gunCode", "itemId", "parts", "cal",
                    "slotUid", "partCode", "dx", "dy", "layer", "allow" })
                    if (map.TryGetValue(key, out var value)) members.Add(Quote(key) + ":" + Json(value));
                return "{" + string.Join(",", members.ToArray()) + "}";
            }
            return Convert.ToString(o, Invariant);
        }

        private static string Crc(string ascii)
        {
            uint crc = uint.MaxValue;
            foreach (char c in ascii)
            {
                crc ^= c;
                for (int bit = 0; bit < 8; bit++)
                    crc = (crc >> 1) ^ ((crc & 1) == 1 ? 0xedb88320u : 0u);
            }
            return (~crc).ToString("x8", Invariant);
        }

        private static string B64(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        internal static string Encode(string prefix, Map map)
        {
            string head = prefix + B64(Utf8.GetBytes(Json(map)));
            return head + "." + Crc(head);
        }

        private static object Field(Map m, string name) => m.TryGetValue(name, out object value) ? value : null;
        private static string Id(Map m, string name) => Field(m, name) as string ?? throw Error();
        private static void Only(Map m, params string[] names)
        {
            foreach (string key in m.Keys) if (Array.IndexOf(names, key) < 0) throw Error();
        }
        private static int Number(Map m, string name, int max)
        {
            if (!(Field(m, name) is long n) || n < -max || n > max) throw Error("number");
            return (int)n;
        }

        private static Map Decode(string prefix, string input)
        {
            if (input == null || input.Length > 4000000) throw Error();
            string text = input.Trim();
            if (string.IsNullOrEmpty(text)) throw Error("empty");
            if (!text.StartsWith(prefix, StringComparison.Ordinal)) throw Error("prefix");
            text = text.Substring(prefix.Length).Replace(" ", "").Replace("\r", "").Replace("\n", "").Replace("\t", "");
            int sep = text.IndexOf('.');
            if (sep < 1 || sep != text.Length - 9 || sep % 4 == 1) throw Error();
            string raw = text.Substring(0, sep);
            foreach (char c in raw)
                if (!(c >= 'a' && c <= 'z') && !(c >= 'A' && c <= 'Z') && !(c >= '0' && c <= '9') &&
                    c != '-' && c != '_') throw Error();
            if (Crc(prefix + raw) != text.Substring(sep + 1)) throw Error("crc");
            byte[] bytes = Convert.FromBase64String(raw.Replace('-', '+').Replace('_', '/') + new string('=', (4 - sep % 4) % 4));
            if (B64(bytes) != raw) throw Error();
            Map map;
            try { map = new Reader(Utf8.GetString(bytes)).Read(); }
            catch (ArgumentException) { throw Error(); }
            if (!(Field(map, "v") is long v) || v != 1) throw Error("version");
            return map;
        }

        internal sealed class Change
        {
            internal Overlay Row;
            internal int Dx, Dy, Layer;
            internal bool? Allow;
            internal bool EffectiveAllow(bool fallback) => Allow ?? fallback;
            internal bool Default => Dx == Row.Dx && Dy == Row.Dy && Layer == Row.LayerAdjustment &&
                Allow != true && EffectiveAllow(Row.IsAllowed) == Row.IsAllowed;
            internal Map Fields(bool includeGun)
            {
                var m = new Map { { "slotUid", Row.SlotUid }, { "partCode", Row.PartCode },
                    { "dx", Dx }, { "dy", Dy }, { "layer", Layer } };
                if (includeGun) m.Add("gunCode", Row.GunCode);
                if (Allow.HasValue) m.Add("allow", Allow.Value);
                return m;
            }
        }

        private static IEnumerable<Node[]> Branches(Host h)
        {
            yield return h.RootSlots;
            foreach (var branch in h.ChildSlotsByMount.Values) yield return branch;
        }

        private static List<Change> Entries(Map map, string gun = null)
        {
            if (!(Field(map, gun == null ? "entries" : "cal") is Seq entries) ||
                (gun == null && entries.Count == 0) || entries.Count > 4000) throw Error();
            var result = new List<Change>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (object item in entries)
            {
                if (!(item is Map m)) throw Error();
                Only(m, "gunCode", "slotUid", "partCode", "dx", "dy", "layer", "allow");
                if (gun != null && m.ContainsKey("gunCode")) throw Error();
                var row = Base(Gun(gun ?? Id(m, "gunCode")), Id(m, "slotUid"), Id(m, "partCode"));
                if (!seen.Add(row.Key)) throw Error();
                object allow = Field(m, "allow");
                if (allow != null && !(allow is bool)) throw Error();
                result.Add(new Change { Row = row, Dx = Number(m, "dx", 512), Dy = Number(m, "dy", 512),
                    Layer = Number(m, "layer", 50), Allow = (bool?)allow });
            }
            return result;
        }

        internal static Map Verify(string prefix, string text, out List<Change> changes)
        {
            Map m = Decode(prefix, text);
            if (prefix == Hotfix)
            {
                Only(m, "v", "pack", "ts", "entries");
                if (m.ContainsKey("pack") && Id(m, "pack").Length > 64) throw Error();
                if (m.ContainsKey("ts") && (!(m["ts"] is long n) || n < 0 || n > 9007199254740991L)) throw Error();
                changes = Entries(m);
                DynamicCodes(changes);
            }
            else
            {
                Only(m, "v", "gunCode", "itemId", "parts", "cal");
                Host h = Gun(Id(m, "gunCode"));
                if (Id(m, "itemId") != h.ItemId || !(Field(m, "parts") is Seq parts)) throw Error();
                var installed = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (object value in parts)
                {
                    if (!(value is Seq pair) || pair.Count != 2 || !(pair[0] is string uid) ||
                        !(pair[1] is string code) || installed.ContainsKey(uid)) throw Error();
                    if (!Baseline.Slots.TryGetValue(h.Code + "|" + uid, out var original) ||
                        Array.IndexOf(original.AllowedCodes, code) < 0) Base(h, uid, code);
                    installed.Add(uid, code);
                }
                foreach (var pair in installed)
                {
                    var node = Slot(h, pair.Key, pair.Value);
                    if (!string.IsNullOrEmpty(node.ParentUid) && (!installed.TryGetValue(node.ParentUid, out string parent)
                        || parent != node.ParentCode)) throw Error("slot");
                }
                changes = Entries(m, h.Code);
                DynamicCodes(changes, h.Code, installed);
                parts.Sort((a, b) => string.CompareOrdinal((string)((Seq)a)[0], (string)((Seq)b)[0]));
                ((Seq)m["cal"]).Sort((a, b) => {
                    int order = string.CompareOrdinal(Id((Map)a, "slotUid"), Id((Map)b, "slotUid"));
                    return order == 0 ? string.CompareOrdinal(Id((Map)a, "partCode"), Id((Map)b, "partCode")) : order;
                });
            }
            return m;
        }

        private static Dictionary<string, Change> active = new Dictionary<string, Change>(StringComparer.Ordinal);
        private static Dictionary<string, Change> effective = active;
        private static readonly Dictionary<string, string[]> originals = new Dictionary<string, string[]>(StringComparer.Ordinal);
        private static bool dormant;
        private static GameItem inspected;
        private static int returned;
        internal static int Revision { get; private set; }
        internal static bool HasOverride(string key) => !dormant && key != null && active.ContainsKey(key);

        internal static bool TryGetAllowOverride(string gun, string uid, string code, out bool allow)
        {
            allow = false;
            if (dormant || effective.Count == 0 || !effective.TryGetValue(gun + "|" + uid + "|" + code, out var c) ||
                !c.Allow.HasValue) return false;
            allow = c.Allow.Value;
            return true;
        }

        internal static void AdjustOverlay(ref Overlay row)
        {
            if (dormant || effective.Count == 0 || !effective.TryGetValue(row.Key, out var c)) return;
            int x = c.Dx - row.Dx, y = c.Dy - row.Dy, z = c.Layer - row.LayerAdjustment;
            var pin = row.Pin;
            if (pin != null && pin.Length >= 2) pin = new[] { pin[0] + x, pin[1] + y };
            row = new Overlay(row.Key, row.GunCode, row.SlotUid, row.PartCode, row.View, row.Hidden,
                c.EffectiveAllow(row.IsAllowed), row.IsInternal, row.Layer, row.JointLayer, row.Offset,
                row.PartAnchorUv, row.SocketXY, row.ContactAdjustmentPx, row.RowSteps, row.RowBBox, row.Review,
                c.Dx, c.Dy, c.Layer, row.EditView, row.ResolvedSpriteKey, row.ResolvedView,
                row.ResolvedX + x, row.ResolvedY + y, row.ResolvedLayer + z, pin, row.ResolvedRowSteps);
        }

        private static Seq Sorted(Dictionary<string, Change> values, string gun = null)
        {
            var list = new List<Change>();
            foreach (var c in values.Values) if (gun == null || gun == c.Row.GunCode) list.Add(c);
            list.Sort((a, b) => {
                int order = string.CompareOrdinal(a.Row.GunCode, b.Row.GunCode);
                if (order == 0) order = string.CompareOrdinal(a.Row.SlotUid, b.Row.SlotUid);
                return order == 0 ? string.CompareOrdinal(a.Row.PartCode, b.Row.PartCode) : order;
            });
            return list.ConvertAll<object>(c => c.Fields(gun == null));
        }

        internal static string Export(Host h, IDictionary<string, string> load)
        {
            var slots = new List<string>(load.Keys);
            slots.Sort(StringComparer.Ordinal);
            var pairs = slots.ConvertAll<object>(uid => new Seq { uid, load[uid] });
            return Encode(Loadout, new Map { { "v", 1 }, { "gunCode", h.Code }, { "itemId", h.ItemId },
                { "parts", pairs }, { "cal", Sorted(active, h.Code) } });
        }

        internal static string Snapshot(Dictionary<string, Change> state = null)
        {
            state = state ?? active;
            return state.Count == 0 ? "" : Encode(Hotfix, new Map {
                { "v", 1 }, { "pack", "local" }, { "entries", Sorted(state) } });
        }

        private static Node WithCodes(Node n, string[] codes) =>
            new Node(n.SlotUid, n.SlotName, n.SlotLabelZh, n.TrayGroupId, n.FilterGroup, n.Orientation, n.Role,
                n.ParentUid, n.ParentCode, n.Required, n.IsInternal, codes, n.RedrawAllowedCodes, n.SocketXY,
                n.Uv, n.ParentChildUv, n.VisibleParentChildUv, n.SocketDelta);

        private sealed class Transaction
        {
            internal Dictionary<string, Change> Next;
            internal Dictionary<string, Expansion> NextSlots;
            internal Dictionary<string, Change> Effective;
            private readonly Dictionary<string, Change> previousEffective = effective;
            private readonly Dictionary<string, Expansion> previousSlots = expansions;
            internal readonly Dictionary<string, Change> Previous = active;
            internal readonly Dictionary<string, string[]> Backups = new Dictionary<string, string[]>(StringComparer.Ordinal);
            internal readonly List<(Node[] nodes, int index, Node before, Node after)> Writes =
                new List<(Node[], int, Node, Node)>();
            internal readonly List<GameItem> Guns = new List<GameItem>();
            internal readonly List<Move> Moves = new List<Move>();

            internal void Select(bool next)
            {
                foreach (var w in Writes) w.nodes[w.index] = next ? w.after : w.before;
                active = next ? Next : Previous;
                effective = next ? Effective : previousEffective;
                expansions = next ? NextSlots : previousSlots;
                Fittings.RebuildProjections();
            }

            internal void Audit(EmporiumEntry entry)
            {
                var items = StoreItems(entry);
                try
                {
                    Select(true);
                    foreach (var gun in items)
                    {
                        if (!Moddable(gun)) continue;
                        var rejected = RejectedMounts(gun);
                        if (rejected.Count == 0) continue;
                        if (!CanUnload(gun) || !rejected.TrueForAll(Removable)) throw Error("locked");
                        Guns.Add(gun);
                        foreach (var part in rejected) Moves.Add(new Move(part));
                    }
                    if (Moves.Count != 0 && !Mounting.ReserveReturns(Moves, ReturnGrids(entry))) throw Error("space");
                }
                finally { Select(false); }
            }

            internal void Finish(Action<string> persist, bool savedByWindow = false)
            {
                if (!savedByWindow) persist?.Invoke(Snapshot(Next));
                int attempted = 0;
                try
                {
                    Select(true);
                    foreach (var move in Moves)
                    {
                        attempted++;
                        if (!Return(move)) throw Error("space");
                    }
                    foreach (var gun in Guns) Mounting.Refresh(gun);
                }
                catch
                {
                    Select(false);
                    for (int i = attempted - 1; i >= 0; --i) Restore(Moves[i]);
                    foreach (var gun in Guns)
                        try { Mounting.Refresh(gun); } catch (Exception ex) { GunsmithMod.Warn(ex.ToString()); }
                    persist?.Invoke(Snapshot(Previous));
                    throw;
                }
                foreach (var backup in Backups) originals[backup.Key] = backup.Value;
                returned = Moves.Count;
                Revision++;
            }
        }

        private static Transaction Prepare(Dictionary<string, Change> next, bool audit)
        {
            if (dormant) throw Error("disabled");
            if (next.Count > 4000) throw Error();
            var edits = new Dictionary<string, List<Change>>(StringComparer.Ordinal);
            var applied = WithAncestors(next);
            foreach (Change c in applied.Values)
            {
                if (!c.Allow.HasValue) continue;
                string key = c.Row.GunCode + "|" + c.Row.SlotUid;
                if (!edits.TryGetValue(key, out var group)) edits[key] = group = new List<Change>();
                group.Add(c);
            }
            var tx = new Transaction { Next = next, Effective = applied, NextSlots = Expand(applied.Values) };
            foreach (var host in G009Data.Hosts)
                foreach (var nodes in Branches(host))
                    for (int i = 0; i < nodes.Length; i++)
                    {
                        Node n = nodes[i];
                        string key = host.Code + "|" + n.SlotUid;
                        bool saved = originals.TryGetValue(key, out string[] codes);
                        if (edits.TryGetValue(key, out var group))
                        {
                            if (!saved) tx.Backups[key] = codes = n.AllowedCodes;
                            var allowed = new SortedSet<string>(codes, StringComparer.Ordinal);
                            foreach (var c in group)
                                if (c.Allow.Value) allowed.Add(c.Row.PartCode);
                                else allowed.Remove(c.Row.PartCode);
                            allowed.CopyTo(codes = new string[allowed.Count]);
                        }
                        else if (!saved || ReferenceEquals(codes, n.AllowedCodes)) continue;
                        tx.Writes.Add((nodes, i, n, WithCodes(n, codes)));
                    }
            if (audit && PlayerStore.HasInstance && EmporiumEntry.Instance != null) tx.Audit(EmporiumEntry.Instance);
            return tx;
        }

        private static void Commit(Dictionary<string, Change> next, Action<string> persist)
            => Prepare(next, persist != null).Finish(persist);

        private static Dictionary<string, Change> Merge(string code, bool replace, out int count)
        {
            Verify(Hotfix, code, out var changes);
            var next = replace ? new Dictionary<string, Change>(StringComparer.Ordinal)
                : new Dictionary<string, Change>(active, StringComparer.Ordinal);
            foreach (var c in changes)
                if (c.Default) next.Remove(c.Row.Key);
                else next[c.Row.Key] = c;
            count = changes.Count;
            return next;
        }

        internal static int Apply(string code, Action<string> persist, bool replace = false)
        {
            Commit(Merge(code, replace, out int count), persist);
            return count;
        }

        internal static void Clear(string gun, Action<string> persist)
        {
            var next = new Dictionary<string, Change>(StringComparer.Ordinal);
            foreach (var p in active)
                if (gun != null && p.Value.Row.GunCode != gun) next.Add(p.Key, p.Value);
            Commit(next, persist);
        }

        private static bool Alive(GameItem item) => item != null && !(item is GameItemElement element && element.IsDestroyed())
            && !string.IsNullOrEmpty(item.identifier);

        private static bool Moddable(GameItem gun) => Alive(gun) &&
            G009Data.TryGetHost(gun.identifier, out var h) && h.Moddable && h.IsFirearm && !gun.IsTag("GUN_FRAME_TAG") &&
            !G009Data.Vanilla1015IndependentHostsByItemId.ContainsKey(gun.identifier);

        private static List<GameItem> RejectedMounts(GameItem gun)
        {
            Mounting.Resolve(gun, true, false, out var rejected);
            rejected.RemoveAll(item => item.parentInventory is GameSlotInventory slot &&
                slot.childItem == item && Mounting.IsCompanionSlot(gun, slot));
            return rejected;
        }

        private static bool CanUnload(GameItem gun) => GeneralHelper.IsItemEffectivelyOwned(gun) &&
            !Repair.LockedForDisassembly(gun) && WeaponModdingUI.GetLockReason(gun) == null;

        private static bool Removable(GameItem part) => Alive(part) && GeneralHelper.IsItemOwned(part) &&
            !ItemPinHelper.IsPinned(part) && part.parentInventory != null && !part.parentInventory.IsRemoveLocked() &&
            !Repair.LockedForDisassembly(part);

        private static HashSet<GameItem> StoreItems(EmporiumEntry entry)
        {
            var items = new HashSet<GameItem>(ItemShapes.CollectAllStoreItems(entry));
            void Include(GameItem gun)
            {
                if (!Alive(gun)) return;
                items.Add(gun);
                items.UnionWith(gun.FindAllChildItems());
            }
            Include(inspected);
            Include(PlayerStore.Instance?.currentClientInstance?.GetClientBlueprint()?.gunOrderData?.GetPlacedServiceGun());
            return items;
        }

        private static List<GameGridInventory> ReturnGrids(EmporiumEntry entry)
        {
            var owned = Mounting.GetOwnedReturnGrids();
            if (owned != null) return owned;
            var grids = new List<GameGridInventory>();
            var trash = TrashInventory(entry);
            var trashContainer = trash?.GetParentItem();
            var seen = new HashSet<GameInventory> { trash };
            void Visit(GameInventory inv)
            {
                if (inv == null || !seen.Add(inv) || inv.IsInsertLocked() || inv.IsRemoveLocked()) return;
                if (inv is GameGridInventory grid) grids.Add(grid);
                if (inv.childItems == null) return;
                foreach (var item in inv.childItems)
                {
                    if (!Alive(item) || item == entry.trashcan || item == trashContainer ||
                        item.contentWindow == null || item.contentWindow.isLocked || !GeneralHelper.IsItemOwned(item) ||
                        GeneralHelper.IsItemLocked(item) || GeneralHelper.IsDisplayOnly(item) ||
                        item.IsInsideContainerPlacedForSelling() || Repair.LockedForDisassembly(item)) continue;
                    if (LincolnItems.IsDeliveryCase(item)) Visit(LincolnItems.GetCaseInventory(item));
                    else if (item.IsTag("CONTAINER_TAG") || item.IsGameItemType("STORAGE") || Cabinets.IsCabinet(item))
                        foreach (var child in GraphUtils.FindChildrenType<GameInventory>(item)) Visit(child);
                }
            }
            Visit(entry.invElement);
            Visit(entry.backInvinvElement);
            Visit(entry.frontInvinvElement);
            Visit(entry.showcaseElement);
            return grids;
        }

        private static bool Return(Move move)
        {
            if (move.Item.parentInventory != move.From || !move.Detach()) return false;
            Mounting.ClearSlotUid(move.Item);
            return move.Place(move.Destination, move.After);
        }

        private static void Restore(Move move)
        {
            try { move.Restore(); }
            catch (Exception ex) { GunsmithMod.Warn(ex.ToString()); }
        }

        // EmporiumTryAdd can destroy an unplaced item. Protect only the exact item during this call.
        private static GameItem recovering;
        [HarmonyPatch(typeof(GraphUtils), nameof(GraphUtils.DestroyIfUnplaced))]
        private static class KeepUnplaced
        {
            private static bool Prefix(GameItem __0) => recovering == null || recovering != __0;
        }

        private static bool Recover(EmporiumEntry entry, List<GameGridInventory> grids, GameItem part)
        {
            var move = new Move(part);
            bool done = false;
            try
            {
                if (Mounting.ReserveReturns(new List<Move> { move }, grids))
                    return done = Return(move);
                // Let the native slot marker expel the part only once it has a destination.
                if (entry.invElement == null || !grids.Contains(entry.invElement)) return false;
                recovering = part;
                try { GraphUtils.EmporiumTryAdd(entry.invElement, part); }
                finally { recovering = null; }
                if (!(part.parentInventory is GameGridInventory grid) || !grids.Contains(grid)) return false;
                Mounting.ClearSlotUid(part);
                return done = true;
            }
            finally { if (!done) Restore(move); }
        }

        private static void RecoverGun(EmporiumEntry entry, List<GameGridInventory> grids, GameItem gun)
        {
            if (!Moddable(gun) || !GeneralHelper.IsItemEffectivelyOwned(gun)) return;
            var rejected = RejectedMounts(gun);
            bool changed = false;
            foreach (var part in rejected)
            {
                try
                {
                    if (CanUnload(gun) && Removable(part) && Recover(entry, grids, part)) changed = true;
                    else GunsmithMod.Warn("Calibration: retained " + part.identifier + " on " + gun.identifier);
                }
                catch (Exception ex) { GunsmithMod.Warn(ex.ToString()); }
            }
            if (changed) Mounting.Refresh(gun);
        }

        private static void OnLoaded()
        {
            if (dormant || !PlayerStore.HasInstance || EmporiumEntry.Instance == null) return;
            try
            {
                var entry = EmporiumEntry.Instance;
                var grids = ReturnGrids(entry);
                var items = StoreItems(entry);
                try { Rebind(items); }
                catch (Exception ex) { GunsmithMod.Warn(ex.ToString()); }
                foreach (var gun in items)
                {
                    try { RecoverGun(entry, grids, gun); }
                    catch (Exception ex) { GunsmithMod.Warn(ex.ToString()); }
                }
            }
            catch (Exception ex) { GunsmithMod.Warn(ex.ToString()); }
        }

        // DirectoryMaster.Item(id, false) invokes the registered factory and allocates an ID.
        // Track its results at the shared Bind call without creating extra items on refresh.
        private static readonly List<WeakReference<GameItem>> accessories = new List<WeakReference<GameItem>>();
        private static int tracked;
        internal static void TrackAccessory(GameItem item, string code)
        {
            if (dormant || item == null || code == null ||
                (code.StartsWith("VAN_", StringComparison.Ordinal) && code != "VAN_silencer_makeshift")) return;
            if (++tracked % 128 == 0) accessories.RemoveAll(r => !r.TryGetTarget(out _));
            accessories.Add(new WeakReference<GameItem>(item));
        }

        private static void Rebind(HashSet<GameItem> items)
        {
            var bound = new HashSet<GameItem>(items);
            accessories.RemoveAll(r => !r.TryGetTarget(out var item) || !Alive(item));
            foreach (var reference in accessories)
                if (reference.TryGetTarget(out var item) && !bound.Contains(item) && DirectoryMaster.Has<GameItem>(item.identifier))
                    bound.Add(item);
            foreach (var item in bound)
            {
                if (!Alive(item)) continue;
                if (item.identifier == ReedSuppressor.Id)
                    GunModHelper.AllowOnlyWeapon(Fittings.GameMods[VanillaMods.MakeshiftSuppressor], item);
                else if (Fittings.Guns.TryGetValue(item.identifier, out var allowedHostIds))
                    GunModHelper.AllowOnlyWeapon(allowedHostIds, item);
            }
        }

        private static void Refresh()
        {
            if (dormant) return;
            Mounting.ClearSprites();
            if (PlayerStore.HasInstance && EmporiumEntry.Instance != null)
            {
                var items = StoreItems(EmporiumEntry.Instance);
                Rebind(items);
                ItemShapes.OnGameLoaded();
                CounterCapacity.AlignVanillaGunsAfterLoad();
                foreach (var item in items)
                {
                    if (!Moddable(item)) continue;
                    item.Validate();
                    item.parentInventory?.Validate();
                    WeaponNativeWindowUI.NotifyGunChanged(item);
                }
                OverlayHandler.current?.UpdateInventoryStateUI();
            }
            else if (accessories.Count != 0) Rebind(new HashSet<GameItem>());
            WeaponModdingUI.RefreshLanguage();
        }

        private const string Key = "community_calibration_overrides";
        private const string Status = "gse_calibration_status";
        private const string Site = "https://gse-calibration.web.app/";
        private static ConfigEntry<string> setting;
        private static ModConfig config;
        private static string pending;
        // The game reports IO failures to the Unity log and returns normally.
        private sealed class SaveWatch : IDisposable
        {
            internal readonly string Previous = setting.Value;
            internal bool Failed;
            internal Transaction Edit;
            internal SaveWatch() { Application.logMessageReceived += Observe; }
            public void Dispose() { Application.logMessageReceived -= Observe; }
            private void Observe(string message, string trace, LogType type)
            {
                if ((type == LogType.Error || type == LogType.Exception) && message != null &&
                    message.Contains("[ModConfig] " + GunsmithMod.ModId + ": could not write")) Failed = true;
            }
            internal void Check()
            {
                if (!Failed) return;
                // ApplyBoxed is internal to Assembly-CSharp. It changes the entry without calling Save.
                ModReflect.Call(setting, "ApplyBoxed", new[] { typeof(object) }, Previous);
                throw Error("save");
            }
        }

        private static void Save(string code)
        {
            if (config == null || setting == null) throw Error("save");
            using (var watch = new SaveWatch())
            {
                try { if (watch.Previous == code) config.Save(); else setting.Set(code); }
                catch { watch.Failed = true; }
                watch.Check();
            }
        }

        internal static void DefineSettings()
        {
            dormant = GunsmithMod.VanillaReplaceOnlyMode;
            ModHook.OnGameLoadedLate -= OnLoaded;
            config = ModHelper.GetConfig(GunsmithMod.ModId);
            if (config == null) return;
            setting = config.Define(Key, "", "Community Calibration", () => Message("title"),
                choices: null, tooltip: () => Message(dormant ? "disabled" : "help"), requiresRestart: false);
            if (dormant) return;
            ModHook.OnGameLoadedLate += OnLoaded;
            if (setting.Value?.Length > 4000000 || !string.IsNullOrWhiteSpace(setting.Value))
            {
                try { Apply(setting.Value, null, true); Refresh(); }
                catch (FormatException ex) { pending = Message(ex.Message); }
                catch (Exception ex) { GunsmithMod.Warn(ex.ToString()); pending = Message("refresh"); }
            }
        }

        [HarmonyPatch(typeof(GunsmithMod), nameof(GunsmithMod.OnEnable))]
        private static class Enable
        {
            private static void Postfix() => DefineSettings();
        }

        [HarmonyPatch(typeof(GunsmithMod), nameof(GunsmithMod.OnDisable))]
        private static class Disable
        {
            private static void Postfix()
            {
                ModHook.OnGameLoadedLate -= OnLoaded;
                inspected = null;
                accessories.Clear();
                if (active.Count > 0) Clear(null, null);
                setting = null;
                config = null;
                pending = null;
            }
        }

        private static string Message(string id)
        {
            switch (id)
            {
                case "title": return Label("Part calibration", "Калибровка", "Calibrage", "Calibración", "パーツ調整", "配件校准");
                case "copy": return Label("Copy build", "Копировать сборку", "Copier la configuration", "Copiar configuración", "構成をコピー", "复制当前配装");
                case "paste": return Label("Apply hotfix", "Применить код", "Appliquer le correctif", "Aplicar ajuste", "修正を適用", "粘贴应用热修");
                case "clear": return Label("Reset this weapon", "Сбросить для оружия", "Réinitialiser cette arme", "Restablecer esta arma", "この銃をリセット", "还原本枪热修");
                case "all": return Label("Clear all hotfixes", "Сбросить всё", "Effacer les correctifs", "Borrar ajustes", "全修正を削除", "清除全部本地热修");
                case "site": return Label("Copy site and guide", "Скопировать ссылку", "Copier le lien et le guide", "Copiar enlace y guía", "サイトと手順をコピー", "复制校准网页说明");
                case "help": return Label("1 Copy your build. 2 Paste it on the site and adjust parts. 3 Copy the hotfix and apply it in game.",
                    "1 Скопируйте сборку. 2 Вставьте на сайте и настройте детали. 3 Скопируйте код и примените в игре.",
                    "1 Copiez la configuration. 2 Collez et réglez sur le site. 3 Copiez le correctif et appliquez-le en jeu.",
                    "1 Copia la configuración. 2 Pégala y ajusta las piezas en la web. 3 Copia el ajuste y aplícalo en el juego.",
                    "1 構成をコピー。2 サイトに貼り付けて調整。3 修正コードをコピーしてゲームで適用。", "1 复制配装。2 在网页粘贴并调整配件。3 复制热修码，回游戏粘贴应用。");
                case "native": return Label("Independent vanilla weapons use native mounts.", "У этого оружия штатные крепления.",
                    "Cette arme utilise les fixations d’origine.", "Esta arma usa anclajes originales.", "独立した標準武器は専用の取付位置を使用します。", "原版独立枪械使用原生挂点，无法导出校准配装。");
                case "copied": return Label("Build copied.", "Сборка скопирована.", "Configuration copiée.", "Configuración copiada.", "構成をコピーしました。", "已复制配装。");
                case "link": return Label("Link and guide copied.", "Ссылка и инструкция скопированы.", "Lien et guide copiés.", "Enlace y guía copiados.", "リンクと手順をコピーしました。", "已复制网址及操作说明。");
                case "ok": return Label("Applied {0}. Active {1}.", "Применено {0}. Активно {1}.", "{0} appliqués. {1} actifs.", "{0} aplicados. {1} activos.", "{0} 件適用、有効 {1} 件。", "已应用 {0} 条，当前共生效 {1} 条。");
                case "reset": return Label("Hotfixes cleared.", "Настройки сброшены.", "Correctifs effacés.", "Ajustes borrados.", "修正を削除しました。", "已还原本地热修。");
                case "none": return Label("No changes here. Clear all in mod settings.", "Нет изменений. Общий сброс в настройках мода.",
                    "Aucun changement ici. Effacement global dans les options du mod.", "Sin cambios. Borra todo en los ajustes del mod.", "変更なし。MOD 設定で全削除できます。", "本枪无热修。可在模组设置中清除全部。");
                case "empty": return Label("Clipboard empty.", "Буфер пуст.", "Presse-papiers vide.", "Portapapeles vacío.", "クリップボードは空です。", "剪贴板为空。");
                case "prefix": return Label("Expected GSE-CAL-v1.", "Нужен GSE-CAL-v1.", "GSE-CAL-v1 attendu.", "Se requiere GSE-CAL-v1.", "GSE-CAL-v1 が必要です。", "格式头不匹配，需要 GSE-CAL-v1。");
                case "crc": return Label("Checksum mismatch.", "Ошибка контрольной суммы.", "Somme de contrôle incorrecte.", "Suma de control incorrecta.", "チェックサムが一致しません。", "校验和错误。");
                case "version": return Label("Unsupported version.", "Версия не поддерживается.", "Version non prise en charge.", "Versión incompatible.", "未対応のバージョンです。", "协议版本不受支持。");
                case "gun": return Label("Unknown or fixed weapon.", "Неизвестное или неизменяемое оружие.", "Arme inconnue ou fixe.", "Arma desconocida o fija.", "不明または改造不可の銃です。", "枪械未知或不可改装。");
                case "slot": return Label("Unknown slot.", "Неизвестный разъём.", "Emplacement inconnu.", "Ranura desconocida.", "不明なスロットです。", "槽位未知。");
                case "part": return Label("Unknown part.", "Неизвестная деталь.", "Pièce inconnue.", "Pieza desconocida.", "不明なパーツです。", "配件未知。");
                case "sprite": return Label("Hidden part or missing sprite.", "Скрытая деталь или нет спрайта.", "Pièce masquée ou image absente.", "Pieza oculta o sin imagen.", "非表示または画像なし。", "内部、隐藏或无贴图配件不可校准。");
                case "number": return Label("Expected an integer in range.", "Нужно целое число в допустимых пределах.", "Entier hors limites ou invalide.", "Entero fuera de rango o inválido.", "範囲内の整数が必要です。", "数值越界或非整数。");
                case "save": return Label("Cannot save settings.", "Ошибка сохранения.", "Enregistrement impossible.", "Error al guardar.", "保存できません。", "配置保存失败。");
                case "disabled": return Label("Part calibration is disabled in Replace vanilla guns only mode. Turn it off and restart.",
                    "Калибровка отключена в режиме замены только штатного оружия. Отключите режим и перезапустите игру.",
                    "Calibrage désactivé en mode de remplacement des seules armes de base. Désactivez ce mode et redémarrez.",
                    "Calibración desactivada en el modo de sustituir solo armas originales. Desactiva el modo y reinicia.",
                    "標準武器のみを置換するモードでは調整は無効です。モードを解除して再起動してください。",
                    "当前开启了“只替换原版枪械”模式，配件校准已停用。关闭该模式并重启后生效。");
                case "space": return Label("No room for affected parts. Free space or remove them before applying or resetting.",
                    "Нет места для деталей. Освободите место или снимите их перед применением или сбросом.",
                    "Place insuffisante pour les pièces. Libérez de la place ou démontez les pièces avant de modifier les réglages.",
                    "Falta espacio para las piezas afectadas. Haz sitio o quítalas antes de aplicar o restablecer.",
                    "装着済みパーツを戻す空きがありません。空きを作るか、外してから適用またはリセットしてください。",
                    "已装配的冲突配件没有可用库存格位。请先腾出空位或手动卸下配件，再应用或还原热修。");
                case "locked": return Label("An affected weapon or part is locked or unowned. Remove the parts when permitted and retry.",
                    "Оружие или деталь заблокированы либо принадлежат другому владельцу. Снимите детали, когда это станет возможно, и повторите.",
                    "Arme ou pièce verrouillée ou appartenant à un tiers. Retirez les pièces dès que possible et réessayez.",
                    "El arma o la pieza está bloqueada o pertenece a otra persona. Retira las piezas cuando puedas y vuelve a intentarlo.",
                    "対象の銃やパーツがロック中、または他人の所有物です。取り外せる状態で外してから再試行してください。",
                    "装有冲突配件的枪械或配件已锁定或归他人所有。请在允许拆卸时手动卸下配件，再应用或还原热修。");
                case "returned": return Label("Returned {0} conflicting parts to inventory.", "Возвращено деталей в инвентарь: {0}.",
                    "Pièces incompatibles remises en inventaire : {0}.", "Piezas incompatibles devueltas al inventario: {0}.",
                    "競合パーツ {0} 個を所持品に戻しました。", "已自动卸回库存 {0} 件冲突配件。");
                case "refresh": return Label("Saved. Display refresh failed.", "Сохранено. Ошибка обновления.", "Enregistré. Échec de l’affichage.", "Guardado. Error de actualización.", "保存済み。再描画失敗。", "已保存，画面刷新失败。");
                default: return Label("Invalid code.", "Неверный код.", "Code incorrect.", "Código incorrecto.", "コードが無効です。", "编码或数据格式无效。");
            }
        }

        private static string WithReturns(string result) =>
            returned == 0 ? result : result + " " + string.Format(Message("returned"), returned);

        private static string Act(string id, GameItem gun = null, Host h = default, bool independent = false)
        {
            if (dormant) return Message("disabled");
            try
            {
                if (id == "site")
                {
                    GUIUtility.systemCopyBuffer = Site + "\n" + Message("help");
                    return Message("link");
                }
                if (independent && id != "paste") return Message("native");
                if (id == "copy")
                {
                    var load = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var p in Mounting.Resolve(gun, false, false, out _))
                        if (Mounting.TryGetPartCode(p.Value, out string code)) load.Add(p.Key, code);
                    GUIUtility.systemCopyBuffer = Export(h, load);
                    return Message("copied");
                }
                string result;
                if (id == "paste")
                {
                    int count = Apply(GUIUtility.systemCopyBuffer, Save);
                    result = string.Format(Message("ok"), count, active.Count);
                }
                else
                {
                    if (id == "clear" && Sorted(active, h.Code).Count == 0) return Message("none");
                    Clear(id == "clear" ? h.Code : null, Save);
                    result = Message("reset");
                }
                try { Refresh(); }
                catch (Exception ex) { GunsmithMod.Warn(ex.ToString()); return Message("refresh"); }
                return WithReturns(result);
            }
            catch (FormatException ex) { return Message(ex.Message); }
            catch (Exception ex) { GunsmithMod.Warn(ex.GetType().Name); return Message("format"); }
        }

        [HarmonyPatch(typeof(ModConfigWindow), "BuildEntry")]
        private static class Settings
        {
            private static void Postfix(CustomUIBuilder b, ModConfig config, ConfigEntry entry)
            {
                if (config?.ModId != GunsmithMod.ModId || entry?.Key != Key) return;
                var window = b.Handle;
                b.BeginRow(6f, TextAnchor.MiddleCenter);
                foreach (string id in new[] { "paste", "all", "site" })
                    b.AddButton(Message(id), () => {
                        string message = Act(id);
                        if (!dormant && id != "site") window.Get(Key)?.SetString(setting.Value, false);
                        window.Get(Status)?.SetText(message);
                    });
                b.End();
                b.AddLabel("", Status);
            }
        }

        // The window applies all widgets, saves once and fires its event inside Apply.
        [HarmonyPatch(typeof(ModConfigWindow), "Apply")]
        private static class CheckEdit
        {
            private static bool Prefix(CustomUIWindow window, ModConfig config, out SaveWatch __state)
            {
                __state = null;
                if (config?.ModId != GunsmithMod.ModId || window == null || !window.IsAlive || setting == null) return true;
                var widget = window.Get(Key);
                if (dormant)
                {
                    widget?.SetString(setting.Value, false);
                    window.Get(Status)?.SetText(Message("disabled"));
                    return true;
                }
                try
                {
                    string text = widget?.GetString();
                    Transaction edit = null;
                    if (text != null && text != setting.Value)
                    {
                        if (text.Length > 4000000) throw Error();
                        var next = string.IsNullOrWhiteSpace(text) ? new Dictionary<string, Change>(StringComparer.Ordinal)
                            : Merge(text, true, out _);
                        edit = Prepare(next, true);
                        widget.SetString(Snapshot(next), false);
                    }
                    __state = new SaveWatch { Edit = edit };
                    return true;
                }
                catch (FormatException ex) { window.Get(Status)?.SetText(Message(ex.Message)); return false; }
            }

            private static Exception Finalizer(CustomUIWindow window, SaveWatch __state, Exception __exception)
            {
                if (__state == null) return __exception;
                string result = null;
                try
                {
                    using (__state)
                    {
                        __state.Failed |= __exception != null;
                        __state.Check();
                    }
                    var edit = __state.Edit;
                    if (edit == null || setting.Value != Snapshot(edit.Next)) return __exception;
                    edit.Finish(Save, true);
                    result = WithReturns(edit.Next.Count == 0 ? Message("reset") :
                        string.Format(Message("ok"), edit.Next.Count, active.Count));
                    try { Refresh(); }
                    catch (Exception ex) { GunsmithMod.Warn(ex.ToString()); result = Message("refresh"); }
                }
                catch (FormatException ex) { result = Message(ex.Message); }
                finally
                {
                    if (window != null && window.IsAlive)
                    {
                        window.Get(Key)?.SetString(setting.Value, false);
                        if (result != null) window.Get(Status)?.SetText(result);
                    }
                }
                return null;
            }
        }

        private static RectTransform Box(RectTransform parent, string name, int x, int y, int w, int h)
        {
            var rt = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rt.SetParent(parent, false);
            rt.gameObject.layer = parent.gameObject.layer;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        private static void Caption(RectTransform parent, string text, TMP_FontAsset font, Color color)
        {
            var t = Box(parent, "Label", 3, 0, (int)parent.sizeDelta.x - 6, 40).gameObject.AddComponent<TextMeshProUGUI>();
            t.font = font;
            t.text = text;
            t.color = color;
            t.alignment = TextAlignmentOptions.Center;
            t.enableAutoSizing = true;
            t.fontSizeMin = 12;
            t.fontSizeMax = 20;
            t.raycastTarget = false;
        }

        [HarmonyPatch(typeof(WeaponModdingUI), "Header")]
        private static class Header
        {
            private static void Postfix(WeaponModdingUI __instance, GameItem ___gun, Host ___host, bool ___independent,
                RectTransform ___screen, RectTransform ___popup, RectTransform ___filters, TMP_FontAsset ___font)
            {
                if (dormant || ___screen == null) return;
                inspected = ___gun;
                var old = ___screen.Find("CommunityCalibration");
                if (old != null)
                {
                    old.gameObject.SetActive(false);
                    old.SetParent(null, false);
                    UnityEngine.Object.Destroy(old.gameObject);
                }
                var panel = Box(___screen, "CommunityCalibration", 18, 716, 264, 236);
                if (___popup != null) panel.SetSiblingIndex(___popup.GetSiblingIndex());
                panel.gameObject.AddComponent<Image>().color = new Color32(36, 31, 26, 249);
                Caption(panel, Message("title") + "   " + Sorted(active, ___host.Code).Count, ___font, new Color32(255, 202, 116, 255));
                int y = 43;
                foreach (string id in new[] { "copy", "paste", "clear", "site" })
                {
                    var face = Box(panel, id, 8, y, 248, 40);
                    var image = face.gameObject.AddComponent<Image>();
                    image.color = id == "paste" ? new Color32(147, 79, 40, 255) : new Color32(83, 66, 52, 255);
                    var button = face.gameObject.AddComponent<Button>();
                    button.targetGraphic = image;
                    button.onClick.AddListener(() => pending = Act(id, ___gun, ___host, ___independent));
                    Caption(face, Message(id), ___font, Color.white);
                    y += 47;
                }
            }
        }

        [HarmonyPatch(typeof(WeaponModdingUI), "Release")]
        private static class Release
        {
            private static void Postfix(GameItem ___gun) { if (inspected == ___gun) inspected = null; }
        }

        [HarmonyPatch(typeof(WeaponModdingUI), "Update")]
        private static class Notice
        {
            private static void Postfix(WeaponModdingUI __instance, TextMeshProUGUI ___notice, ref float ___clearNoticeAt)
            {
                if (pending == null || ___notice == null) return;
                ___notice.text = pending;
                ___clearNoticeAt = Time.unscaledTime + 4.5f;
                pending = null;
            }
        }
    }
}
