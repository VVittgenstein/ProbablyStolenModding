using System;
using System.Collections.Generic;
using System.Globalization;
using Host = GunsmithExpansion.G009Data.HostDef;
using Node = GunsmithExpansion.G009Data.SlotNodeDef;
using Overlay = GunsmithExpansion.G009Data.OverlayDef;

namespace GunsmithExpansion
{
    internal static partial class CommunityCalibration
    {
        private static bool CatalogHost(Host h) => h.Moddable && h.IsFirearm && !h.IsElectricTool &&
            !h.Antique && h.RootSlots != null && h.RootSlots.Length != 0 &&
            !G009Data.Vanilla1015IndependentHostsByItemId.ContainsKey(h.ItemId);

        private static string Suffix(string uid) => uid.Substring(uid.LastIndexOf('>') + 1);

        private static bool Visible(Overlay r) => !r.IsInternal && string.IsNullOrEmpty(r.Hidden) &&
            !string.IsNullOrEmpty(r.ResolvedSpriteKey) && G009Data.ViewSpritesByKey.ContainsKey(r.ResolvedSpriteKey);

        private sealed class Template
        {
            internal Node Source;
            internal readonly SortedSet<string> Parts = new SortedSet<string>(StringComparer.Ordinal);
            internal int Sequence;
        }

        private sealed class Candidates
        {
            internal readonly List<Overlay> Rows = new List<Overlay>();
            internal readonly Dictionary<string, double[]> Anchors = new Dictionary<string, double[]>(StringComparer.Ordinal);
            internal double[] FirstAnchor;

            internal void Remember(string sprite, double[] uv)
            {
                if (uv == null || uv.Length != 2) return;
                if (FirstAnchor == null) FirstAnchor = uv;
                if (!Anchors.ContainsKey(sprite)) Anchors.Add(sprite, uv);
            }
            internal readonly Dictionary<string, int> Frequency = new Dictionary<string, int>(StringComparer.Ordinal);
        }

        // Initialized before the first override. Struct copies retain the original AllowedCodes arrays.
        private static class Baseline
        {
            internal static readonly Dictionary<string, Node> Slots = new Dictionary<string, Node>(StringComparer.Ordinal);
            internal static readonly Dictionary<string, Template> Templates = new Dictionary<string, Template>(StringComparer.Ordinal);
            internal static readonly Dictionary<string, Candidates> Parts = new Dictionary<string, Candidates>(StringComparer.Ordinal);
            internal static readonly Dictionary<string, int> Capacity = new Dictionary<string, int>(StringComparer.Ordinal);

            static Baseline()
            {
                var hosts = new List<Host>();
                foreach (var h in G009Data.Hosts) if (CatalogHost(h)) hosts.Add(h);
                hosts.Sort((a, b) => string.CompareOrdinal(a.Code, b.Code));
                foreach (var h in hosts)
                {
                    Capacity.Add(h.Code, 47 - StaticCount(h, h.RootSlots));
                    foreach (var branch in Branches(h))
                        foreach (var n in branch) Slots.Add(h.Code + "|" + n.SlotUid, n);
                    var keys = new List<string>(h.ChildSlotsByMount.Keys);
                    keys.Sort(StringComparer.Ordinal);
                    foreach (string key in keys)
                    {
                        string adapter = key.Substring(key.IndexOf('|') + 1);
                        foreach (var n in h.ChildSlotsByMount[key])
                        {
                            string id = adapter + "|" + Suffix(n.SlotUid);
                            if (!Templates.TryGetValue(id, out var t))
                                Templates.Add(id, t = new Template { Source = n, Sequence = Templates.Count });
                            t.Parts.UnionWith(n.AllowedCodes);
                        }
                    }
                }
                foreach (var t in Templates.Values) t.Source = WithCodes(t.Source, Codes(t.Parts));
                foreach (var r in G009Data.OverlayPlacements) Add(r);
                foreach (var r in G009Data.CompositionRules.WidthProfileRows) Add(r);
                // Explicit UVs take precedence even if a pin appeared earlier in the tables.
                foreach (var part in Parts.Values)
                    foreach (var r in part.Rows)
                        if (!part.Anchors.ContainsKey(r.ResolvedSpriteKey))
                            part.Remember(r.ResolvedSpriteKey, FromPin(r));
            }

            // Count only the largest static branch at a mount. Different adapters share its backing slots.
            private static int StaticCount(Host h, Node[] nodes)
            {
                int count = nodes.Length;
                foreach (var n in nodes)
                {
                    int most = 0;
                    foreach (var branch in h.ChildSlotsByMount)
                        if (branch.Key.StartsWith(n.SlotUid + "|", StringComparison.Ordinal))
                            most = Math.Max(most, StaticCount(h, branch.Value));
                    count += most;
                }
                return count;
            }

            private static void Add(Overlay row)
            {
                if (!Capacity.ContainsKey(row.GunCode) || !Visible(row) ||
                    !G009Data.AccessoriesByCode.ContainsKey(row.PartCode)) return;
                if (!Parts.TryGetValue(row.PartCode, out var part)) Parts.Add(row.PartCode, part = new Candidates());
                part.Rows.Add(row);
                part.Remember(row.ResolvedSpriteKey, row.PartAnchorUv);
                part.Frequency.TryGetValue(row.ResolvedSpriteKey, out int count);
                part.Frequency[row.ResolvedSpriteKey] = count + 1;
            }
        }

        private static string[] Codes(SortedSet<string> values)
        {
            var result = new string[values.Count];
            values.CopyTo(result);
            return result;
        }

        private static int CustomIndex(string uid)
        {
            if (uid == null || !uid.StartsWith("custom:", StringComparison.Ordinal) || uid.Length < 8 || uid.Length > 9)
                return 0;
            int i = uid[7] - '0';
            if (i < 1 || i > 9) return 0;
            if (uid.Length == 9)
            {
                if (uid[8] < '0' || uid[8] > '9') return 0;
                i = 10 * i + uid[8] - '0';
            }
            return i <= 20 ? i : 0;
        }

        private static Node CustomRoot(int index, string[] allowed)
        {
            string tray = "upper_optics", filter = "gear";
            if (allowed.Length != 0)
            {
                switch (G009Data.AccessoriesByCode[allowed[0]].FunctionalCategory)
                {
                    case "stock": case "pistol_grip": case "buffer_tube_adapter":
                        tray = "rear_stock_grip"; filter = "vital"; break;
                    case "muzzle_device": case "suppressor": case "tactical_laser_light":
                        tray = "front_muzzle_tac"; break;
                    case "magazine": tray = "mag_feed"; filter = "vital"; break;
                    case "handguard": case "foregrip": tray = "lower_forend"; filter = "functional"; break;
                }
            }
            string number = index.ToString(CultureInfo.InvariantCulture);
            var empty = Array.Empty<double>();
            return new Node("custom:" + number, "custom_" + number, "自由挂点 " + number, tray, filter, null,
                "custom", null, null, false, false, allowed, Array.Empty<string>(), empty, empty, empty, empty, empty);
        }

        private static Template ChildTemplate(string suffix)
        {
            int colon = suffix.IndexOf(':');
            return colon > 0 && Baseline.Templates.TryGetValue(suffix.Substring(0, colon) + "|" + suffix, out var t)
                ? t : null;
        }

        private static bool ResolveSlot(Host h, string uid, out Node node)
        {
            if (Baseline.Slots.TryGetValue(h.Code + "|" + uid, out node)) return true;
            if (string.IsNullOrEmpty(uid) || uid.Length > 128) return false;
            int index = CustomIndex(uid);
            if (index != 0) { node = CustomRoot(index, Array.Empty<string>()); return true; }
            int split = uid.LastIndexOf('>');
            if (split < 1 || uid.Split('>').Length > 4) return false;
            string parent = uid.Substring(0, split), suffix = uid.Substring(split + 1);
            var template = ChildTemplate(suffix);
            if (template == null || !ResolveSlot(h, parent, out var p) || p.IsInternal) return false;
            var n = template.Source;
            var empty = Array.Empty<double>();
            node = new Node(uid, n.SlotName, n.SlotLabelZh, n.TrayGroupId, n.FilterGroup, n.Orientation, n.Role,
                parent, suffix.Substring(0, suffix.IndexOf(':')), false, false, n.AllowedCodes, Array.Empty<string>(),
                empty, empty, empty, empty, empty);
            return true;
        }

        private static Host Gun(string code)
        {
            if (!G009Data.HostsByCode.TryGetValue(code, out var h) || !CatalogHost(h)) throw Error("gun");
            return h;
        }

        private static Node Slot(Host h, string uid, string part)
        {
            if (!G009Data.AccessoriesByCode.ContainsKey(part)) throw Error("part");
            if (!ResolveSlot(h, uid, out var n)) throw Error("slot");
            return n;
        }

        private static bool Existing(string gun, string uid, string part, out Overlay row)
        {
            foreach (var alt in G009Data.CompositionRules.WidthProfileRows)
                if (alt.GunCode == gun && alt.SlotUid == uid && alt.PartCode == part)
                { row = alt; return true; }
            return G009Data.TryGetOverlay(gun, uid, part, out row);
        }

        private static Overlay Base(Host h, string uid, string part)
        {
            Node node = Slot(h, uid, part);
            if (node.IsInternal) throw Error("sprite");
            if (!Existing(h.Code, uid, part, out var row)) return SynthesizeOverlay(h, node, part);
            if (!Visible(row)) throw Error("sprite");
            return row;
        }

        private static int Tier(string suffix, string uid)
        {
            bool child = uid.IndexOf('>') >= 0;
            if (suffix.Length > 0 && child && Suffix(uid) == suffix) return 0;
            return suffix.Length == 0 && !child ? 1 : 2;
        }

        private static double[] FromPin(Overlay row)
        {
            if (row.Pin == null || row.Pin.Length != 2 || !G009Data.TryGetViewSprite(row.ResolvedSpriteKey, out var v))
                return null;
            int width = v.BBoxRight - v.BBoxLeft, height = v.BBoxBottom - v.BBoxTop;
            if (width <= 0 || height <= 0) return null;
            return new[] { (row.Pin[0] - row.ResolvedX - v.BBoxLeft) / width,
                           (row.Pin[1] - row.ResolvedY - v.BBoxTop) / height };
        }

        internal static double[] AnchorUv(Overlay row)
        {
            if (row.PartAnchorUv != null && row.PartAnchorUv.Length == 2) return row.PartAnchorUv;
            if (Baseline.Parts.TryGetValue(row.PartCode, out var part))
            {
                if (part.Anchors.TryGetValue(row.ResolvedSpriteKey, out var uv)) return uv;
                if (part.FirstAnchor != null) return part.FirstAnchor;
            }
            return FromPin(row) ?? new[] { 0.5, 0.5 };
        }

        private static Overlay SynthesizeOverlay(Host h, Node node, string part)
        {
            if (!Baseline.Parts.TryGetValue(part, out var candidates)) throw Error("sprite");
            string uid = node.SlotUid;
            string suffix = !string.IsNullOrEmpty(node.ParentCode) && uid.IndexOf('>') >= 0 ? Suffix(uid) : "";
            int score = int.MaxValue;
            Overlay best = default;
            bool pistol = h.ClassCode == "CLASS_05";
            // Keep the first equal row, including ties between regular rows and width profiles.
            foreach (var r in candidates.Rows)
            {
                var rh = G009Data.HostsByCode[r.GunCode];
                int tier = Tier(suffix, r.SlotUid);
                if (tier > score) continue;
                if (tier == score)
                {
                    var bh = G009Data.HostsByCode[best.GunCode];
                    int order = ((rh.ClassCode == "CLASS_05") != pistol).CompareTo((bh.ClassCode == "CLASS_05") != pistol);
                    if (order == 0) order = Math.Abs(rh.ScaleStepK - h.ScaleStepK).CompareTo(Math.Abs(bh.ScaleStepK - h.ScaleStepK));
                    if (order == 0) order = (rh.Heavy != h.Heavy).CompareTo(bh.Heavy != h.Heavy);
                    if (order == 0) order = candidates.Frequency[best.ResolvedSpriteKey].CompareTo(candidates.Frequency[r.ResolvedSpriteKey]);
                    if (order == 0) order = string.CompareOrdinal(r.ResolvedSpriteKey, best.ResolvedSpriteKey);
                    if (order >= 0) continue;
                }
                score = tier;
                best = r;
            }
            string sprite = best.ResolvedSpriteKey;
            string resolved = string.IsNullOrEmpty(best.ResolvedView) ? sprite : best.ResolvedView;
            var view = G009Data.ViewSpritesByKey[sprite];
            var spec = G009Data.HostCompositionSpecsByGunCode[h.Code];
            double[] uv = AnchorUv(best);
            int x = (int)Math.Floor((spec.CanvasWidth - view.Width) / 2.0);
            int y = (int)Math.Floor((spec.CanvasHeight - view.Height) / 2.0);
            int layer = score == 0 ? best.ResolvedLayer - best.LayerAdjustment : 2;
            var pin = new[] { x + view.BBoxLeft + uv[0] * (view.BBoxRight - view.BBoxLeft),
                              y + view.BBoxTop + uv[1] * (view.BBoxBottom - view.BBoxTop) };
            var empty = Array.Empty<int>();
            return new Overlay(h.Code + "|" + uid + "|" + part, h.Code, uid, part, resolved, null, false, false,
                layer, null, empty, uv, empty, empty, empty, empty, null, 0, 0, 0, null, sprite, resolved,
                x, y, layer, pin, empty);
        }

        internal static bool TryGetSynthesizedOverlay(Host h, string uid, string part, out Overlay row)
        {
            row = default;
            if (dormant || !CatalogHost(h) || string.IsNullOrEmpty(part) || !Baseline.Capacity.ContainsKey(h.Code) ||
                !Baseline.Parts.ContainsKey(part)) return false;
            if (!effective.TryGetValue(h.Code + "|" + uid + "|" + part, out var change))
            {
                if (!ResolveSlot(h, uid, out var n) || n.IsInternal) return false;
                if (!Existing(h.Code, uid, part, out row)) row = SynthesizeOverlay(h, n, part);
            }
            else row = change.Row;
            AdjustOverlay(ref row);
            return true;
        }

        internal static bool ExplicitlyAllowed(string gun, string uid, string part)
            => TryGetAllowOverride(gun, uid, part, out bool allow) && allow;

        // Parent grants are derived for each transaction. Never persist them as user edits.
        private static Dictionary<string, Change> WithAncestors(Dictionary<string, Change> changes)
        {
            var result = new Dictionary<string, Change>(changes, StringComparer.Ordinal);
            foreach (var c in changes.Values)
            {
                if (!c.EffectiveAllow(c.Row.IsAllowed) || c.Row.SlotUid.IndexOf('>') < 0) continue;
                var h = Gun(c.Row.GunCode);
                var n = Slot(h, c.Row.SlotUid, c.Row.PartCode);
                while (!string.IsNullOrEmpty(n.ParentUid))
                {
                    string part = n.ParentCode, uid = n.ParentUid, key = h.Code + "|" + uid + "|" + part;
                    n = Slot(h, uid, part);
                    if (result.TryGetValue(key, out var prior) && prior.Allow.HasValue) continue;
                    if (!IsDynamicSlot(h.Code, uid) && Fittings.BaselineFits(h, n, G009Data.AccessoriesByCode[part])) continue;
                    var row = Base(h, uid, part);
                    result[key] = new Change { Row = row, Allow = true, Dx = prior?.Dx ?? row.Dx,
                        Dy = prior?.Dy ?? row.Dy, Layer = prior?.Layer ?? row.LayerAdjustment };
                }
            }
            return result;
        }

        internal sealed class Expansion
        {
            internal Node[] Roots;
            internal readonly Dictionary<string, Node[]> Children = new Dictionary<string, Node[]>(StringComparer.Ordinal);
        }

        private static Dictionary<string, Expansion> expansions = new Dictionary<string, Expansion>(StringComparer.Ordinal);
        internal static bool IsDynamicSlot(string gun, string uid)
            => !Baseline.Slots.ContainsKey(gun + "|" + uid);

        internal static Expansion SlotsFor(string gun)
            => !dormant && gun != null && expansions.TryGetValue(gun, out var value) ? value : null;

        // Count each dynamic UID once across both the loadout and calibration entries.
        private static Dictionary<string, Dictionary<string, SortedSet<string>>> DynamicCodes(
            IEnumerable<Change> changes, string gun = null, IDictionary<string, string> mounted = null)
        {
            var all = new Dictionary<string, Dictionary<string, SortedSet<string>>>(StringComparer.Ordinal);
            void Include(string g, string uid, string part)
            {
                while (!string.IsNullOrEmpty(uid) && IsDynamicSlot(g, uid))
                {
                    if (!all.TryGetValue(g, out var slots))
                        all.Add(g, slots = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal));
                    if (!slots.TryGetValue(uid, out var allowed))
                    {
                        if (slots.Count >= Baseline.Capacity[g]) throw Error("slot");
                        slots.Add(uid, allowed = new SortedSet<string>(StringComparer.Ordinal));
                    }
                    if (part != null) allowed.Add(part);
                    int split = uid.LastIndexOf('>');
                    if (split < 0) break;
                    uid = uid.Substring(0, split);
                    part = null; // WithAncestors has already resolved each parent's grant or explicit denial.
                }
            }
            if (mounted != null)
                foreach (var pair in mounted) Include(gun, pair.Key, pair.Value);
            foreach (var change in changes)
                if (change.EffectiveAllow(change.Row.IsAllowed))
                    Include(change.Row.GunCode, change.Row.SlotUid, change.Row.PartCode);
            return all;
        }

        private static Dictionary<string, Expansion> Expand(IEnumerable<Change> changes)
        {
            var result = new Dictionary<string, Expansion>(StringComparer.Ordinal);
            foreach (var group in DynamicCodes(changes))
            {
                var h = Gun(group.Key);
                var roots = new List<Node>();
                var children = new Dictionary<string, List<Node>>(StringComparer.Ordinal);
                foreach (var pair in group.Value)
                {
                    var allowed = Codes(pair.Value);
                    int index = CustomIndex(pair.Key);
                    if (index != 0) { roots.Add(CustomRoot(index, allowed)); continue; }
                    if (!ResolveSlot(h, pair.Key, out var node)) throw Error("slot");
                    string key = node.ParentUid + "|" + node.ParentCode;
                    if (!children.TryGetValue(key, out var branch)) children.Add(key, branch = new List<Node>());
                    branch.Add(WithCodes(node, allowed));
                }
                roots.Sort((a, b) => CustomIndex(a.SlotUid).CompareTo(CustomIndex(b.SlotUid)));
                var expansion = new Expansion { Roots = roots.ToArray() };
                foreach (var branch in children)
                {
                    branch.Value.Sort((a, b) => ChildTemplate(Suffix(a.SlotUid)).Sequence.CompareTo(
                        ChildTemplate(Suffix(b.SlotUid)).Sequence));
                    expansion.Children.Add(branch.Key, branch.Value.ToArray());
                }
                result.Add(h.Code, expansion);
            }
            return result;
        }
    }
}
