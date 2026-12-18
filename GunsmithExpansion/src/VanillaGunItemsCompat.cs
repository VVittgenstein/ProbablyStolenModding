using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Host = GunsmithExpansion.G009Data.HostDef;
using Part = GunsmithExpansion.G009Data.AccessoryDef;
using Slot = GunsmithExpansion.G009Data.SlotNodeDef;
using Window = GunsmithExpansion.WeaponModdingUI;

namespace GunsmithExpansion
{
    // Vanilla Gun Expansion 0.7.3 (3834135415). This adapter is local to the weapon
    // window. The game's placement registry and the gun's actual inventories own
    // compatibility, callbacks, shape, and persistence. No GSE catalog entries.
    internal static class VanillaGunItemsCompat
    {
        private const string ModId = "vanilla_gun_expansion";
        private static readonly ConditionalWeakTable<Window, View> views = new ConditionalWeakTable<Window, View>();
        private static readonly string[] roles = { "rail", "magazine", "under", "barrel", "special" };
        private static readonly string[] labels = { "顶部导轨", "弹匣", "下挂", "枪管", "" };
        private static readonly string[] trays = { "upper_optics", "mag_feed", "lower_forend", "front_muzzle_tac", "internal_mods" };
        private static readonly string[] stats = { "FIREPOWER", "STYLE", "RELIABILITY", "RECOIL", "ERGONOMICS", "ACCURACY" };

        private static bool Running => G009UISystems.Active && ModHelper.IsModRunning(ModId);

        private static bool CompanyGun(GameItem gun)
        {
            switch (gun?.identifier)
            {
                case "vge_lineguard": case "vge_watchtower": case "vge_breakbranch": case "vge_packhorse":
                case "vge_escort": case "vge_cordon": case "vge_hush": case "vge_boundary":
                    return Running && !(gun is GameItemElement e && e.IsDestroyed()) &&
                        gun.IsGameItemType("FIREARM") && gun.IsGameItemType("MODDABLE") && !gun.IsTag("GUN_FRAME_TAG") &&
                        gun.IsTag("MOD_ID_TAG") && gun.GetTagReadonly("MOD_ID_TAG").GetString() == ModId &&
                        gun.contentWindow?.childElement is MachineryPanelRow && GunModPlacements.IsListedOnly(gun.identifier);
                default: return false;
            }
        }

        private static GameSlotInventory Physical(GameItem gun, string name)
        {
            var row = gun.contentWindow?.childElement as MachineryPanelRow;
            var panel = row?.GetPanel("mech_gun_tag_" + name);
            if (panel == null || panel.isHidden || !(panel.content is GridPixelElement grid) ||
                grid.gridWidth != 1 || grid.gridHeight != 1) return null;
            var slot = (grid.GetElement(0, 0) as MachineryIntake)?.content as GameSlotInventory;
            return slot?.GetParentItem() == gun ? slot : null;
        }

        private static bool Listed(GameItem gun, string id)
        {
            if (gun.identifier == "revolver") return Revolver.Registered(id);
            return GunModPlacements.Find(gun.identifier, id)?.source == ModId &&
                GunModPlacements.GetFit(gun.identifier, id) == GunModFit.Yes;
        }

        // CompanyAttachments.RevolverWindow installs two slot-specific checks.
        // RegisterPlacements covers only company guns, so the game can legitimately
        // report Unknown for these three parts. A blank stock window is insufficient.
        private static class Revolver
        {
            internal const string Heavy = "vge_heavy_cylinder", Brass = "vge_brass_cylinder", Rib = "vge_vent_rib";
            private delegate bool Slots(GameItem gun, out GameSlotInventory cylinder, out GameSlotInventory barrel);
            private static readonly Lazy<Slots> sharedSlots = new Lazy<Slots>(() =>
            {
                // The companion file preserves the native repair entry and migration.
                // If removed, leave this shared gun to the unmodified catalog.
                var type = ModReflect.FindType("GunsmithExpansion.VanillaGunExpansionCompat");
                return type == null ? null : ModReflect.StaticMethod<Slots>(type, "TryGetRevolverSlots");
            });
            private static Assembly source;

            private static bool FromVge(Delegate callback)
            {
                if (callback == null || callback.GetInvocationList().Length != 1) return false;
                var owner = callback.Method.DeclaringType?.Assembly;
                if (owner == null) return false;
                if (owner == source) return true;
                if (ModLoader.ModIdOfAssembly(owner) != ModId) return false;
                source = owner;
                return true;
            }

            internal static bool Registered(string id)
            {
                return (id == Heavy || id == Brass || id == Rib) && FromVge(DirectoryMaster.GetFactory<GameItem>(id)) &&
                    GunModPlacements.GetFit("revolver", id) != GunModFit.No;
            }

            internal static bool PartMatches(GameItem part, string role)
            {
                return part != null && part.IsTag("MOD_ID_TAG") && part.GetTagReadonly("MOD_ID_TAG").GetString() == ModId &&
                    (role == "magazine" && (part.identifier == Heavy || part.identifier == Brass) && part.IsTag("MOD_MAGAZINE_TAG") ||
                     role == "barrel" && part.identifier == Rib && part.IsTag("MOD_BARREL_TAG"));
            }

            private static bool Bound(GameSlotInventory slot, string role)
            {
                var allow = slot.mayInventoryAddItemFunc;
                var limit = slot.maxSlotAddItemFunc;
                return FromVge(allow) && FromVge(limit) && allow.Target != null && ReferenceEquals(allow.Target, limit.Target) &&
                    (slot.childItem == null || PartMatches(slot.childItem, role) && Registered(slot.childItem.identifier));
            }

            internal static bool Ready(GameItem gun)
            {
                if (gun?.identifier != "revolver" || !Running || gun.contentWindow == null || gun.contentWindow.isLocked ||
                    gun is GameItemElement element && element.IsDestroyed() || gun.spritePath != "revolver" ||
                    !(ModConfig.Find(ModId)?.Get("gun_mod_view") is ConfigEntry<bool> enabled) || !enabled.Value) return false;
                var get = sharedSlots.Value;
                return get != null && get(gun, out var cylinder, out var barrel) &&
                    Bound(cylinder, "magazine") && Bound(barrel, "barrel") &&
                    Registered(Rib) && (Registered(Heavy) || Registered(Brass));
            }

            // VGE's GunLayers.Vanilla and GunParts.Fits use the game's 64x48
            // canvas. Never apply these offsets to GSE's 80x48 inventory sprite.
            internal static Vector2 Origin(string id) => id == Rib ? new Vector2(36, 4) : new Vector2(21, 10);
        }

        [HarmonyPatch(typeof(Window), nameof(Window.IsModdable))]
        private static class Recognition
        {
            private static void Postfix(GameItem item, ref bool __result)
            {
                if (__result) return;
                if (item?.identifier == "revolver") { __result = Revolver.Ready(item); return; }
                if (!CompanyGun(item)) return;
                // All eight have the native special panels. Require a real registered
                // match as well, so a disabled content module cannot expose a shell.
                __result = Physical(item, "special1") != null &&
                    (Listed(item, "trigger_group") || Listed(item, "internal_springs") || Listed(item, "grip_gel"));
            }
        }

        private static int[] Values(GameItem item, string prefix)
        {
            var result = new int[stats.Length];
            for (int i = 0; i < stats.Length; ++i)
            {
                var key = prefix + stats[i] + "_TAG";
                if (item.IsTag(key)) result[i] = item.GetTagReadonly(key).GetInt();
            }
            return result;
        }

        // The native independent-host path uses IsVanillaMod to select game slot
        // rules. Its UI-only descriptors never reach factories, shops or saves.
        private sealed class View
        {
            internal readonly GameItem Gun;
            internal readonly Host Host;
            internal readonly Dictionary<string, Part> Parts = new Dictionary<string, Part>();
            internal readonly Dictionary<string, Sprite> Icons = new Dictionary<string, Sprite>();
            internal readonly Dictionary<string, string> Names = new Dictionary<string, string>();
            internal readonly Dictionary<string, GameSlotInventory> Slots = new Dictionary<string, GameSlotInventory>();
            internal readonly Sprite RevolverBody;
            internal readonly Dictionary<string, Sprite> RevolverOverlays;

            internal View(GameItem gun)
            {
                Gun = gun;
                if (gun.identifier == "revolver")
                {
                    var original = RenderHandler.TryLoadFromAtlas("Items/items_weapons_ranged_energy", "revolver");
                    if (original != null && original.rect.width == 64 && original.rect.height == 48)
                        RevolverBody = original;
                    RevolverOverlays = new Dictionary<string, Sprite>();
                    foreach (var id in new[] { Revolver.Heavy, Revolver.Brass, Revolver.Rib })
                        if (Revolver.Registered(id)) AddNativePart(id);
                }
                else foreach (var source in GunModPlacements.Sources)
                {
                    if (source.id != ModId) continue;
                    foreach (var row in source.placements)
                    {
                        if (row.gun != gun.identifier || row.blocked || Parts.ContainsKey(row.mod) ||
                            !Listed(gun, row.mod) || !DirectoryMaster.Has<GameItem>(row.mod)) continue;
                        if (G009Data.TryGetAnyAccessory(row.mod, out var part) && part.IsVanillaMod)
                            Parts.Add(row.mod, part);
                        else AddNativePart(row.mod);
                    }
                }
                var nodes = new List<Slot>();
                for (int i = 0; i < roles.Length; i++)
                {
                    var role = roles[i];
                    // VGE seals the factory stock on all eight, and one additional
                    // external position on each of these three models.
                    if (role == "rail" && gun.identifier == "vge_cordon" ||
                        role == "under" && gun.identifier == "vge_boundary" ||
                        role == "barrel" && gun.identifier == "vge_escort") continue;
                    var keys = new List<string>();
                    double[] pin = Array.Empty<double>();
                    foreach (var pair in Parts)
                    {
                        if (pair.Value.VanillaSlot != role) continue;
                        keys.Add(pair.Key);
                        var mount = GunModPlacements.Find(gun.identifier, pair.Key);
                        if (pin.Length == 0 && mount != null && (mount.x != 0 || mount.y != 0))
                            pin = new double[] { mount.x, -mount.y };
                        else if (RevolverBody != null && RevolverOverlays.TryGetValue(pair.Key, out var overlay))
                        {
                            var center = Revolver.Origin(pair.Key) + overlay.rect.size * .5f;
                            pin = new double[] { center.x, center.y };
                        }
                    }
                    if (keys.Count == 0) continue;
                    keys.Sort(StringComparer.Ordinal);
                    bool special = role == "special";
                    for (int n = 1; n <= (special ? 3 : 1); n++)
                    {
                        string name = special ? role + n : role == "under" ? "underbarrel" : role;
                        var slot = Physical(gun, name);
                        if (slot == null) continue;
                        string uid = special ? "internal:special_" + n : "game:" + role;
                        Slots.Add(uid, slot);
                        var empty = Array.Empty<double>();
                        nodes.Add(new Slot(uid, name, labels[i], trays[i], null, null, null, null, null,
                            false, special, keys.ToArray(), Array.Empty<string>(), pin, empty, empty, empty, empty));
                    }
                }
                var sprite = RevolverBody ?? Window.ItemSprite(gun);
                if (sprite == null || nodes.Count == 0) throw new InvalidOperationException("Incomplete VGE gun: " + gun.identifier);
                int caliber = gun.IsTag("GUN_CALIBER_TAG") ? gun.GetTagReadonly("GUN_CALIBER_TAG").GetInt() : 0;
                Host = new Host(gun.identifier, gun.identifier, null, ModId, null, null, null, null, null, null, null,
                    ContrabandHelper.GetContrabandLevel(gun), 0, true, false, false, false, false, true,
                    nodes.FindAll(s => s.IsInternal).Count, 0, 0, 0, caliber, 0, false, false, false, false,
                    Values(gun, "GUN_"), 0, gun.spritePath, (int)sprite.rect.width, (int)sprite.rect.height,
                    0, 0, 0, false, null, 0, 0, false, false, null, null, null, null,
                    0, 0, 0, 0, 0, 0, false, false, 0, 0, 0, Array.Empty<string>(), Array.Empty<string>(),
                    nodes.ToArray(), new Dictionary<string, Slot[]>(), null, null);
            }

            private void AddNativePart(string id)
            {
                bool cell = id == "energy_credit" || id == "energy_credit_ext" ||
                    id == "energy_credit_breeder" || id == "energy_credit_dis";
                if (!cell && !id.StartsWith("vge_", StringComparison.Ordinal)) return;
                // Create is the directory factory without Item's ownership, unique
                // ID assignment or permit events. Retain only read-only display data.
                var sample = DirectoryMaster.Create<GameItem>(id);
                if (sample == null) return;
                try
                {
                    string role = cell || sample.IsTag("MOD_MAGAZINE_TAG") ? "magazine" :
                        sample.IsTag("MOD_BARREL_TAG") ? "barrel" : sample.IsTag("MOD_SPECIAL_TAG") ? "special" : null;
                    if (role == null || sample.identifier != id) return;
                    if (Gun.identifier == "revolver")
                    {
                        if (!Revolver.PartMatches(sample, role)) return;
                        var overlay = CustomUIManager.Instance.GetModSprite(ModId, id + "_revolver", true);
                        if (overlay != null) RevolverOverlays.Add(id, overlay);
                    }
                    Icons[id] = Window.ItemSprite(sample);
                    Names[id] = sample.GetDisplayName(true);
                    // Also suppress incompatible hover previews when the item is
                    // unowned and there is no live candidate for the slot callback.
                    var conflicts = id == "vge_vent_rib" && G009Data.TryGetAnyAccessory("match_barrel", out var match)
                        ? new[] { match.Code } : Array.Empty<string>();
                    Parts.Add(id, new Part(id, id, null, null, null, null, role, role, true, false, false, false,
                        Array.Empty<string>(), 0, 0, 0, Values(sample, "MOD_BASE_"), Values(sample, "GUN_"),
                        sample.spritePath, null, null, 0, 0, 0, 0, conflicts, 0, 0));
                }
                finally { sample.Destroy(); }
            }

            internal GameSlotInventory Target(object node)
            {
                if (node == null) return null;
                var s = ModReflect.Get<Slot>(node, "Slot");
                if (Gun.identifier == "revolver" && (!Revolver.Ready(Gun) || !GunModHelper.MayModGun(Gun) ||
                    !GeneralHelper.MayPlayerInsertInto(Gun) || Repair.LockedForDisassembly(Gun))) return null;
                return Slots.TryGetValue(s.SlotUid, out var slot) && Physical(Gun, s.SlotName) == slot ? slot : null;
            }

            internal bool Accepts(GameSlotInventory slot, GameItem item)
            {
                if (slot == null || item == null || item.unitCount != 1 || !Removable(item) ||
                    item.IsTag("ITEM_BEHIND_LOCK_TAG") || !Parts.TryGetValue(item.identifier, out var def) ||
                    Gun.identifier == "revolver" && (!Revolver.PartMatches(item, def.VanillaSlot) ||
                        Physical(Gun, def.VanillaSlot) != slot) ||
                    !Listed(Gun, item.identifier) || !GeneralHelper.MayPlayerInsertInto(slot) ||
                    !slot.MayHaveValidInventorySlot(item)) return false;
                var marker = slot.GetIncompleteItemInventorySlot(item);
                marker.itemGridShape = new GridShapeBuilder(item.modifiedShape)
                    .SetTransform(0, 0, false, slot.defaultOrientation).Build();
                return item.MaxNumAdd(marker) >= 1 &&
                    item.CheckIsStateValid(slot, marker, item.modifiedShape, item.modifiedState);
            }
        }

        private static bool For(Window window, out View view)
        {
            view = null;
            return window != null && views.TryGetValue(window, out view) && Running;
        }

        // Redirect only the window's lookups. In particular TryGetAnyHost is also
        // used by quests, which must never classify company guns as GSE products.
        [HarmonyPatch]
        private static class WindowCalls
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                foreach (string name in new[] { "Begin", "ReadSlots", "Header", "DrawBody", "ChangeIndependent" })
                    yield return AccessTools.DeclaredMethod(typeof(Window), name);
            }

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var lookup = AccessTools.DeclaredMethod(typeof(G009Data), nameof(G009Data.TryGetAnyHost));
                var composition = AccessTools.DeclaredMethod(typeof(G009Data), nameof(G009Data.TryGetComposition));
                var read = AccessTools.DeclaredMethod(typeof(Mounting), nameof(Mounting.GetSlotUid));
                var write = AccessTools.DeclaredMethod(typeof(Mounting), nameof(Mounting.SetSlotUid));
                var body = AccessTools.DeclaredMethod(typeof(Window), nameof(Window.ItemSprite));
                var title = AccessTools.DeclaredMethod(typeof(LincolnGoods), nameof(LincolnGoods.DisplayName));
                foreach (var ins in instructions)
                {
                    string redirect = ins.Calls(lookup) ? nameof(Lookup) : ins.Calls(composition) ? nameof(Composition) :
                        ins.Calls(read) ? nameof(SlotUid) : ins.Calls(write) ? nameof(SetUid) :
                        ins.Calls(body) ? nameof(Body) : ins.Calls(title) ? nameof(Title) : null;
                    if (redirect == null) { yield return ins; continue; }
                    yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(ins).MoveBlocksFrom(ins);
                    if (redirect == nameof(Lookup)) yield return new CodeInstruction(OpCodes.Ldarg_1);
                    yield return CodeInstruction.Call(typeof(WindowCalls), redirect);
                }
            }

            private static bool Lookup(string key, out Host host, Window window, GameItem item)
            {
                bool known = G009Data.TryGetAnyHost(key, out host);
                if (item?.identifier != key || !(known ? !host.Moddable && Revolver.Ready(item) : CompanyGun(item)))
                    return known;
                var view = new View(item);
                views.Add(window, view);
                host = view.Host;
                return true;
            }

            private static bool Composition(string key, out G009Data.CompositionDef value, Window window)
            {
                if (!For(window, out var view)) return G009Data.TryGetComposition(key, out value);
                value = new G009Data.CompositionDef(key, null, null, view.Host.CanvasWidth, view.Host.CanvasHeight,
                    null, null, null, null, null, null, false, 0, 0);
                return true;
            }

            private static Sprite Body(GameItem item, Window window)
            {
                // Resolve through the game's item renderer for VGE's fitted body.
                if (For(window, out var view) && item == view.Gun)
                {
                    if (view.RevolverBody != null) return view.RevolverBody;
                    if (item is GameItemElement element)
                        return ModReflect.Call(element, "ResolveItemSprite") as Sprite ?? Window.ItemSprite(item);
                }
                return Window.ItemSprite(item);
            }

            private static string Title(string id, Window window)
            {
                // GetDisplayNameFromID creates another owned item on a cache miss.
                return For(window, out var view) ? view.Gun.GetDisplayName(true) : LincolnGoods.DisplayName(id);
            }

            private static string SlotUid(GameItem item, Window window)
            {
                if (!For(window, out var view)) return Mounting.GetSlotUid(item);
                foreach (var pair in view.Slots)
                    if (pair.Value == item.parentInventory) return pair.Key;
                return "unmapped"; // ReadSlots leaves this pending and locks the layout.
            }

            private static void SetUid(GameItem item, string uid, Window window)
            {
                if (!For(window, out _)) Mounting.SetSlotUid(item, uid);
            }
        }

        [HarmonyPatch(typeof(Window), "ReadSlots")]
        private static class NativeSlots
        {
            private static void Prefix(Window __instance, ref bool ___independent)
            {
                if (For(__instance, out _)) ___independent = true;
            }
        }

        [HarmonyPatch(typeof(Window), "TryPart")]
        private static class ReadPart
        {
            private static bool Prefix(Window ___live, string key, ref Part def, ref bool __result)
            {
                if (!For(___live, out var view)) return true;
                __result = view.Parts.TryGetValue(key, out def);
                return false;
            }
        }

        [HarmonyPatch(typeof(Window), nameof(Window.InventorySprite))]
        private static class Icon
        {
            private static bool Prefix(Window ___live, Part part, ref Sprite __result)
            {
                if (!For(___live, out var view) || !view.Icons.TryGetValue(part.ItemId, out var sprite)) return true;
                __result = sprite;
                return false;
            }
        }

        [HarmonyPatch(typeof(Window), "PartName")]
        private static class PartTitle
        {
            private static bool Prefix(Window ___live, Part part, GameItem item, ref string __result)
            {
                if (!For(___live, out var view) || !view.Names.TryGetValue(part.ItemId, out var name)) return true;
                __result = item?.GetDisplayName(true) ?? name;
                return false;
            }
        }

        [HarmonyPatch(typeof(Window), "SlotTitle")]
        private static class CylinderTitle
        {
            private static void Postfix(Window ___live, Slot slot, ref string __result)
            {
                if (slot.SlotName != "magazine" || !For(___live, out var view) || view.Gun.identifier != "revolver") return;
                var row = view.Gun.contentWindow?.childElement as MachineryPanelRow;
                string title = row?.GetPanel("mech_gun_tag_magazine")?.label?.GetText();
                if (!string.IsNullOrEmpty(title)) __result = title;
            }
        }

        private static bool Removable(GameItem old)
        {
            return old == null || old.MayRemove() && old.MaxNumRemove() >= old.unitCount &&
                GeneralHelper.IsItemOwned(old) && !GeneralHelper.IsItemLocked(old) && !ItemPinHelper.IsPinned(old) &&
                !G009UISystems.IsQuestItemLocked(old);
        }

        [HarmonyPatch(typeof(Window), "Choices")]
        private static class Candidates
        {
            private static void Postfix(Window __instance, object node, object __result)
            {
                if (!For(__instance, out var view)) return;
                var slot = view.Target(node);
                bool locked = slot == null || !Removable(slot.childItem);
                foreach (var choice in (IEnumerable)__result)
                {
                    if (ModReflect.Get<bool>(choice, "Installed")) continue;
                    var piece = ModReflect.Get(choice, "Part");
                    var item = piece == null ? null : ModReflect.Get<GameItem>(piece, "Item");
                    if (locked || item != null && !view.Accepts(slot, item))
                        ModReflect.Set(choice, "Conflict", true);
                }
            }
        }

        // Recheck the exact inventory item immediately before the existing atomic
        // swap. The independent window otherwise trusts the old slot on replacement
        // and chooses the first free internal slot for any of the three positions.
        [HarmonyPatch(typeof(Window), "TargetSlot")]
        private static class Destination
        {
            private static bool Prefix(Window __instance, object node, object part, ref GameSlotInventory __result)
            {
                if (!For(__instance, out var view)) return true;
                var slot = view.Target(node);
                __result = view.Accepts(slot, ModReflect.Get<GameItem>(part, "Item")) ? slot : null;
                return false;
            }
        }

        [HarmonyPatch(typeof(Window), "ChangeIndependent")]
        private static class CheckRemoval
        {
            private static bool Prefix(Window __instance, object node, ref string __result)
            {
                if (!For(__instance, out var view)) return true;
                var slot = view.Target(node);
                if (slot != null && Removable(slot.childItem)) return true;
                __result = (string)ModReflect.CallStatic(typeof(Window), "Conflict");
                return false;
            }
        }

        // Moving sights, lasers and charge indicators have no static placement
        // sprite. Ask the physical slot for overlays without moving the candidate.
        [HarmonyPatch(typeof(Window), "DrawBody")]
        private static class DynamicLayers
        {
            private static void Draw(Sprite sprite, Vector2 position, RectTransform stage, Vector2 origin, int scale)
            {
                if (sprite == null) return;
                var image = new GameObject("NativeOverlay", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                image.gameObject.layer = stage.gameObject.layer;
                image.sprite = sprite;
                image.raycastTarget = false;
                var rect = image.rectTransform;
                rect.SetParent(stage, false);
                rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
                rect.anchoredPosition = new Vector2(origin.x, -origin.y) + position * scale;
                rect.sizeDelta = sprite.rect.size * scale;
            }

            private static void Postfix(Window __instance, object pieces, RectTransform ___stage,
                Vector2 ___bodyOrigin, int ___scale)
            {
                if (!For(__instance, out var view)) return;
                foreach (var piece in (IEnumerable)pieces)
                {
                    if (view.Gun.identifier == "revolver")
                    {
                        var id = ModReflect.Get<Part>(piece, "Def").ItemId;
                        if (view.RevolverBody != null && view.RevolverOverlays.TryGetValue(id, out var sprite) &&
                            GunModPlacements.Find("revolver", id)?.HasSprite != true)
                        {
                            var point = Revolver.Origin(id);
                            Draw(sprite, new Vector2(point.x, -point.y), ___stage, ___bodyOrigin, ___scale);
                        }
                        continue;
                    }
                    string uid = ModReflect.Get<string>(piece, "Uid");
                    var item = ModReflect.Get<GameItem>(piece, "Item");
                    if (item == null || !view.Slots.TryGetValue(uid, out var slot) ||
                        slot.parentItemSpriteModifierForItemFunc == null || !Listed(view.Gun, item.identifier) ||
                        GunModPlacements.Find(view.Gun, item).HasSprite) continue;
                    var overlays = slot.parentItemSpriteModifierForItemFunc(item, slot, slot.GetIncompleteItemInventorySlot(item),
                        item.modifiedShape, item.modifiedState, view.Gun);
                    if (overlays == null) continue;
                    foreach (var overlay in overlays)
                        Draw(overlay.sprite, overlay.position, ___stage, ___bodyOrigin, ___scale);
                }
            }
        }
    }
}
