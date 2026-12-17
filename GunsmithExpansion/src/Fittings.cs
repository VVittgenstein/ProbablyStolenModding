using System;
using System.Collections.Generic;
using Host = GunsmithExpansion.G009Data.HostDef;
using Part = GunsmithExpansion.G009Data.AccessoryDef;
using Node = GunsmithExpansion.G009Data.SlotNodeDef;

namespace GunsmithExpansion
{
    // The projections support existing order generators. An actual installation
    // always resolves the currently active branch and checks the complete build.
    internal static class Fittings
    {
        internal const string SlotUidTag = "GSE_SLOT_UID_STRING";
        internal static readonly Dictionary<string, string[]> Slots = new Dictionary<string, string[]>();
        internal static readonly Dictionary<string, string[]> Guns = new Dictionary<string, string[]>();
        internal static readonly Dictionary<string, string[]> GameMods = new Dictionary<string, string[]>();
        private static readonly HashSet<string> blocked = new HashSet<string>(StringComparer.Ordinal);

        static Fittings()
        {
            foreach (var row in G009Data.VanillaGunModPlacements)
                if (row.Blocked) blocked.Add(row.Gun + "|" + row.Mod);
            var fits = new Dictionary<string, HashSet<string>>();
            foreach (var a in G009Data.Accessories) fits[a.Code] = new HashSet<string>();
            foreach (var h in G009Data.Hosts)
            {
                var groups = new HashSet<string>();
                if (h.Moddable)
                {
                    Project(h, h.RootSlots, groups, fits);
                    foreach (var branch in h.ChildSlotsByMount.Values) Project(h, branch, groups, fits);
                }
                Slots[h.ItemId] = Sorted(groups);
            }
            foreach (var a in G009Data.Accessories)
            {
                var all = fits[a.Code];
                if (a.IsVanillaMod)
                {
                    foreach (var row in G009Data.VanillaGunModPlacements)
                        if (!row.Blocked && row.Mod == a.ItemId && G009Data.Vanilla1015IndependentHostsByItemId.ContainsKey(row.Gun))
                            all.Add(row.Gun);
                    GameMods[a.ItemId] = Sorted(all);
                }
                else Guns[a.ItemId] = Sorted(all);
            }
        }

        private static string[] Sorted(HashSet<string> set)
        {
            var result = new string[set.Count];
            set.CopyTo(result);
            Array.Sort(result, StringComparer.Ordinal);
            return result;
        }

        private static void Project(Host h, Node[] nodes, HashSet<string> groups, Dictionary<string, HashSet<string>> fits)
        {
            foreach (var node in nodes)
                foreach (string code in node.AllowedCodes)
                    if (G009Data.TryGetAccessory(code, out var part) && FitsNode(h, node, part))
                    {
                        fits[part.Code].Add(h.ItemId);
                        groups.Add(part.VanillaSlot == "barrel_suppressor" ? "barrel" : part.VanillaSlot);
                    }
        }

        internal static bool Below(string uid, string root)
        {
            return uid == root || (uid != null && root != null && uid.StartsWith(root + ">", StringComparison.Ordinal));
        }

        internal static List<Node> GetActiveSlotNodes(Host host, IDictionary<string, string> mountedCodes)
        {
            var nodes = new List<Node>();
            if (!host.Moddable || host.RootSlots == null) return nodes;
            var seen = new HashSet<string>();
            int internalCount = 0;
            foreach (Node root in host.RootSlots)
            {
                if (root.IsInternal && ++internalCount > host.InternalSlotCount) continue;
                Visit(host, root, mountedCodes, nodes, seen);
            }
            return nodes;
        }

        private static void Visit(Host host, Node node, IDictionary<string, string> load, List<Node> nodes, HashSet<string> seen)
        {
            if (!seen.Add(node.SlotUid)) return;
            nodes.Add(node);
            if (load == null || !load.TryGetValue(node.SlotUid, out string code)) return;
            if (host.ChildSlotsByMount.TryGetValue(node.SlotUid + "|" + code, out var children))
                foreach (var child in children)
                    Visit(host, child, load, nodes, seen);
        }

        private static bool Has(string[] keys, string value)
        {
            return keys != null && Array.IndexOf(keys, value) >= 0;
        }

        internal static bool FitsNode(Host h, Node slot, Part part)
        {
            if (!h.Moddable || !Has(slot.AllowedCodes, part.Code) || Has(h.CoreConflictingCodes, part.Code))
                return false;
            if (part.ItemId == "pistol_switch" && !h.AllowsPistolSwitch) return false;
            if (part.RequiresScopeRingMount && !Has(part.AllowedRingMountCodes, slot.ParentCode)) return false;
            if (part.IsVanillaMod && blocked.Contains(h.ItemId + "|" + part.ItemId)) return false;
            return !G009Data.TryGetOverlay(h.Code, slot.SlotUid, part.Code, out var row) || row.IsAllowed;
        }

        private static bool MutuallyExclusive(Part a, Part b)
        {
            if (a.Code == b.Code || Has(a.ConflictingCodes, b.Code) || Has(b.ConflictingCodes, a.Code)) return true;
            if (Has(G009Data.VanillaExclusiveGroup, a.ItemId) && Has(G009Data.VanillaExclusiveGroup, b.ItemId)) return true;
            return (G009Data.ConflictMatrix.TryGetValue(a.Code, out var left) && Has(left, b.Code)) ||
                (G009Data.ConflictMatrix.TryGetValue(b.Code, out var right) && Has(right, a.Code));
        }

        internal static string Conflict => PlayerStore.HasInstance
            ? Text.Pick("与当前配置互斥。", "Incompatible with the current configuration.")
            : "Incompatible with the current configuration.";

        // UIDs identify positions in the active tree. Codes identify catalog
        // parts. Replacing a parent removes its old subtree from the trial.
        internal static bool CanInstallCode(Host host, IDictionary<string, string> mountedCodes, string slotUid,
            string candidateCode, out string failReason)
        {
            failReason = Conflict;
            if (string.IsNullOrEmpty(slotUid) || !G009Data.TryGetAccessory(candidateCode, out var part)) return false;
            var trial = new Dictionary<string, string>(StringComparer.Ordinal);
            if (mountedCodes != null)
                foreach (var pair in mountedCodes)
                {
                    if (Below(pair.Key, slotUid)) continue;
                    if (!G009Data.TryGetAccessory(pair.Value, out var other) || MutuallyExclusive(part, other)) return false;
                    trial.Add(pair.Key, other.Code);
                }
            var slot = GetActiveSlotNodes(host, trial).Find(n => n.SlotUid == slotUid);
            if (!FitsNode(host, slot, part)) return false;
            trial.Add(slotUid, part.Code);
            if (host.IsEcosystem && SceneConflict(host, trial, slot)) return false;
            failReason = null;
            return true;
        }

        private static bool WitnessPair(Host h, string a, string b)
        {
            foreach (string[] load in h.WitnessLayerPairs)
                if (Has(load, a) && Has(load, b)) return true;
            return false;
        }

        private static bool SceneConflict(Host h, Dictionary<string, string> trial, Node candidate)
        {
            string uid = candidate.SlotUid;
            bool special = h.Code == "W093";
            if (!special && candidate.Orientation != "top12") return false;
            if (!Mounting.TryOverlay(h, trial, uid, trial[uid], out var a) || !Mounting.Box(a, out var ra)) return false;
            foreach (Node other in GetActiveSlotNodes(h, trial))
            {
                string key = other.SlotUid;
                if (Below(key, uid) || Below(uid, key) || !trial.TryGetValue(key, out string code)) continue;
                if (!Mounting.TryOverlay(h, trial, key, code, out var b) || !Mounting.Box(b, out var rb)) continue;
                if (special)
                {
                    if (CollidesWithRail(a, b, rb) || CollidesWithRail(b, a, ra)) return true;
                    if (uid == "spt:1:mod_mount" || key == "spt:1:mod_mount" || candidate.Orientation != "top12") continue;
                    if (other.Orientation == "top12")
                    {
                        string ca = G009Data.AccessoriesByCode[trial[uid]].FunctionalCategory;
                        string cb = G009Data.AccessoriesByCode[code].FunctionalCategory;
                        if ((ca.StartsWith("optic_", StringComparison.Ordinal) && cb == "tactical_laser_light") ||
                            (cb.StartsWith("optic_", StringComparison.Ordinal) && ca == "tactical_laser_light")) return true;
                    }
                }
                else
                {
                    string ka = G009Data.AccessoriesByCode[trial[uid]].FunctionalCategory;
                    string kb = G009Data.AccessoriesByCode[code].FunctionalCategory;
                    if (!(ka == "optic_magnified_scope" && kb == "tactical_laser_light" ||
                        kb == "optic_magnified_scope" && ka == "tactical_laser_light")) continue;
                    if (WitnessPair(h, uid + "|" + trial[uid], key + "|" + code)) continue;
                }
                if (other.Orientation == "top12" && ra.Overlaps(rb)) return true;
            }
            return false;
        }

        private static bool CollidesWithRail(G009Data.OverlayDef rail, G009Data.OverlayDef side, UnityEngine.RectInt bounds)
        {
            if (rail.PartCode != "M31" || rail.SlotUid != "spt:1:mod_mount" ||
                !(Below(side.SlotUid, "spt:3:mod_mount_000") || Below(side.SlotUid, "spt:4:mod_mount_001"))) return false;
            int x = rail.ResolvedX, y = rail.ResolvedY;
            return bounds.Overlaps(new UnityEngine.RectInt(x + 1, y + 1, 126, 5)) ||
                bounds.Overlaps(new UnityEngine.RectInt(x + 102, y + 1, 25, 20));
        }
    }
}
