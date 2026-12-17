using System;
using System.Collections.Generic;
using HarmonyLib;

namespace GunsmithExpansion
{
    // T-072 print recipes. Native pistol and handmade frame chips retain their own factories.
    internal static class Production
    {
        // Level one keeps the id of the one blank chip there was until 0.6.2, so that those in old saves are of level one.
        internal const string BlankId = "gse_blank_chip";
        private const string FramePrefix = "gse_frame_";
        private static readonly int[] BlankValues = { 348, 870, 1565 };
        private static readonly int[] ChipValues = { 524, 1294, 2353 };

        internal static string BlankIdOf(int level)
        {
            return level <= 1 ? BlankId : BlankId + "_" + level;
        }

        // 1 to 3; 0 for anything else than a blank chip.
        internal static int BlankLevel(GameItem item)
        {
            if (item == null)
                return 0;
            for (int level = 1; level <= 3; level++)
            {
                if (item.identifier == BlankIdOf(level))
                    return level;
            }
            return 0;
        }

        internal static string BlankName(int level)
        {
            return level <= 1 ? Text.Pick("一级空白3D打印机芯片", "Restricted I Blank 3D Printer Chip")
                : level == 2 ? Text.Pick("二级空白3D打印机芯片", "Restricted II Blank 3D Printer Chip")
                : Text.Pick("三级空白3D打印机芯片", "Restricted III Blank 3D Printer Chip");
        }

        private static string BlankDescription(int level)
        {
            return level <= 1
                ? Text.Pick("没有写入图纸的3D打印机芯片。拖到店里一把一级管制枪械上测绘，就成了这种枪的3D打印机芯片，枪还在。店里要有放大镜。",
                    "A 3D printer chip with no blueprint on it. Drag it onto a Restricted I gun of the store to survey the gun and get its 3D printer chip; the gun is kept. Needs a magnifying glass in the store.")
                : level == 2
                ? Text.Pick("没有写入图纸的3D打印机芯片。拖到店里一把二级管制枪械上测绘，就成了这种枪的3D打印机芯片，枪还在。店里要有便携式X射线扫描仪。",
                    "A 3D printer chip with no blueprint on it. Drag it onto a Restricted II gun of the store to survey the gun and get its 3D printer chip; the gun is kept. Needs a portable X-ray scanner in the store.")
                : Text.Pick("没有写入图纸的3D打印机芯片。拖到店里一把三级管制枪械上测绘，就成了这种枪的3D打印机芯片，枪还在。店里要有便携式X射线扫描仪。",
                    "A 3D printer chip with no blueprint on it. Drag it onto a Restricted III gun of the store to survey the gun and get its 3D printer chip; the gun is kept. Needs a portable X-ray scanner in the store.");
        }

        // This mod's level of a gun of tiers one to three.
        internal static int Level(GunDef d)
        {
            if (G009Data.TryGetHost(d.Id, out var host) && host.Printable)
                return host.ContrabandTier;
            return d.Tier == "一档" ? 1 : d.Tier == "二档" ? 2 : 3;
        }

        internal static int ChipValueOfLevel(int level)
        {
            return ChipValues[level - 1];
        }

        internal static bool HasChip(GunDef d)
        {
            if (d == null || d.AddOn)
                return false;
            return G009Data.TryGetHost(d.Id, out var host) ? host.Printable : d.Tier != "特殊" && !d.Antique;
        }

        internal static string ChipId(GunDef d)
        {
            return G009Data.HostsByItemId[d.Id].ChipItemId;
        }

        internal static string FrameId(GunDef d)
        {
            return G009Data.HostsByItemId[d.Id].FrameItemId;
        }

        // ProgrammableChipHelper.ApplyRecipe copies the active blueprint's progress
        // and machine requirements. Its active id names the chip, not its output.
        internal static string PrintTarget(GameItem chip)
        {
            if (chip == null || !chip.IsTag("PROGRESS_ITEM_TAG"))
                return null;
            if (ProgrammableChipHelper.IsProgrammableChip(chip))
            {
                string active = ProgrammableChipHelper.GetActiveId(chip);
                if (string.IsNullOrEmpty(active) || !DirectoryMaster.Has<GameItem>(active))
                    return null;
            }
            return chip.IsTag("PROGRESS_ITEM_TARGET_ITEM_ID_TAG")
                ? chip.GetTagReadonly("PROGRESS_ITEM_TARGET_ITEM_ID_TAG").GetString() : null;
        }

        internal static bool IsModFrameChip(GameItem chip)
        {
            return PrintTarget(chip)?.StartsWith(FramePrefix, StringComparison.Ordinal) == true;
        }

        internal static string PrintedGunId(GameItem chip)
        {
            string id = PrintTarget(chip);
            if (string.IsNullOrEmpty(id))
                return null;
            if (id.StartsWith(FramePrefix, StringComparison.Ordinal))
                id = "gse_" + id.Substring(FramePrefix.Length);
            return id.StartsWith("gse_", StringComparison.Ordinal) ? id : null;
        }

        internal static int ChipValue(GunDef d) => G009Data.HostsByItemId[d.Id].ChipPrice;
        internal static int FrameValue(GunDef d) => G009Data.HostsByItemId[d.Id].FrameValue;
        internal static int Plastic(GunDef d) => G009Data.HostsByItemId[d.Id].PlasticCost;
        internal static int Ingots(GunDef d) => G009Data.HostsByItemId[d.Id].MetalCost;
        internal static int Progress(GunDef d) => G009Data.HostsByItemId[d.Id].PrintWork;

        // The printer's output tray has to hold the widest frame a chip prints.
        internal static int OutputWidth()
        {
            int widest = MachinePrinter.OUTPUT_WIDTH;
            foreach (GunDef d in Catalog.Guns)
            {
                if (!HasChip(d))
                    continue;
                string[] parts = (d.Size ?? "").Split('x');
                int w;
                if (parts.Length == 2 && int.TryParse(parts[0], out w) && w > widest)
                    widest = w;
            }
            return widest;
        }

        // Expand the printer's output tray without shrinking dimensions enlarged by another mod.
        // GameGridInventory.SetShape replaces inventoryShape and revalidates existing items in place.
        internal static bool EnsureOutputTraySize(PixelWindow window, GameGridInventory outputTray, int minWidth, int minHeight)
        {
            if (outputTray == null)
                return false;
            int curW = outputTray.inventoryShape != null ? outputTray.inventoryShape.width : 0;
            int curH = outputTray.inventoryShape != null ? outputTray.inventoryShape.height : 0;
            int targetW = Math.Max(curW, minWidth);
            int targetH = Math.Max(curH, minHeight);
            if (curW >= targetW && curH >= targetH)
                return false;
            outputTray.SetShape(targetW, targetH);
            if (window != null)
                window.Validate();
            return true;
        }

        internal static bool EnsureOutputTraySize(GameItem printer, GameGridInventory outputTray, int minWidth, int minHeight)
        {
            if (printer == null)
                return false;
            if (outputTray == null)
                outputTray = MachineHelper.GetBodyStorage(printer, 4) as GameGridInventory;
            return EnsureOutputTraySize(printer.contentWindow, outputTray, minWidth, minHeight);
        }

        internal static void Register(ModItemDirectory directory)
        {
            int chips = 0;
            for (int level = 1; level <= 3; level++)
            {
                int blankLevel = level;
                directory.Add(BlankIdOf(blankLevel), () => CreateBlank(directory, blankLevel));
            }
            foreach (var recipe in G009Data.PrintRecipes)
            {
                // The four native recipes include two batch sizes of printed_gun.
                if (!recipe.ChipItemId.StartsWith("gse_", StringComparison.Ordinal)) continue;
                var host = G009Data.HostsByCode[recipe.GunCode];
                if (!host.Printable || host.DirectPrintCompleteGun) continue;
                directory.Add(host.ChipItemId, () => CreateChip(directory, host, recipe));
                directory.Add(host.FrameItemId, () => CreateFrame(directory, host));
                chips++;
            }
            GunsmithMod.Log("registered 3 blank chips and " + chips + " frame recipes");
            Precision.Register();
        }

        private static GameItem CreateBlank(ModItemDirectory directory, int level)
        {
            GameItem item = directory.Empty().SetSpriteAndShapeFromMod(GunsmithMod.ModId, BlankId + "_" + level);
            item.name = BlankName(level);
            item.shortDescription = BlankDescription(level);
            item.unitValue = BlankValues[level - 1];
            AudioHelper.InitSmallModule(item);
            return item;
        }

        private static string ModelName(G009Data.HostDef h)
        {
            if (h.IsVanillaHost)
                return LocHelper.GetLocalizedItem("item_" + h.ItemId + "_name", Array.Empty<object>());
            return Text.GunName(RepairOrders.Find(h.ItemId));
        }

        internal static void SetRecipe(GameItem chip, G009Data.HostDef h, G009Data.PrintRecipeDef recipe)
        {
            chip.unitValue = h.ChipPrice;
            chip.EnableTag("PRINTER_CHIP_TAG", false);
            if (!h.DirectPrintCompleteGun) chip.EnableTag("PRINTER_FRAME_CHIP_TAG", false);
            var inputs = new List<(string, int)>();
            foreach (var input in recipe.Inputs)
            {
                // high_ingot represents the purity filter on metal_ingot.
                string material = input.Key == "high_ingot" ? "metal_ingot" : input.Key;
                if (input.Value > 0) inputs.Add((material, input.Value));
            }
            MachineProgressHelper.SetAdditionalRequiredItems(chip, inputs);
            MachineProgressHelper.InitProgressSourceItem(chip, recipe.Work, recipe.OutputId, true,
                recipe.Units, h.RequiresMetalModule ? "Metal Printing Module" : null);
            if (h.RequiresCncModule) MachineProgressHelper.AddRequiredMachineTag(chip, "CNC Module");
            if (h.HighIngotCost > 0) MachineProgressHelper.AddRequiredMachineTag(chip, Precision.QualityTag);
        }

        private static GameItem CreateChip(ModItemDirectory directory, G009Data.HostDef h, G009Data.PrintRecipeDef recipe)
        {
            GameItem chip = directory.Empty().SetSpriteAndShape("Items/items_tool", h.ChipSpriteKey);
            chip.name = string.Format(Text.Pick("{0}3D打印机芯片", "{0} 3D Printer Chip"), ModelName(h));
            chip.shortDescription = LocHelper.GetLocalizedItem("item_printer_chip_desc", Array.Empty<object>());
            SetRecipe(chip, h, recipe);
            AudioHelper.InitSmallModule(chip);
            return chip;
        }

        internal static string FrameSprite(G009Data.HostDef h)
        {
            return h.Moddable && h.HasMinimalState ? h.FrameSpriteKey : h.BareSpriteKey;
        }

        private static GameItem CreateFrame(ModItemDirectory directory, G009Data.HostDef h)
        {
            GameItem frame = directory.Empty().SetSpriteAndShapeFromMod(GunsmithMod.ModId, FrameSprite(h));
            frame.name = string.Format(Text.Pick("{0}机匣", "{0} Frame"), ModelName(h));
            if (!string.IsNullOrEmpty(h.Maker)) frame.EnableManufacturer(h.Maker);
            frame.unitValue = h.FrameValue;
            GunFrameHelper.InitFrame(frame, h.ItemId, h.ContrabandTier);
            return frame;
        }
    }

    // The printer's output tray. The game builds it 9 x 5 cells (MachinePrinter.CreateMachineInventoryWindow); since the
    // guns got their real sizes (0.5.14) 70 of the 121 chips print a frame wider than that (VVittgenstein 2026-11-05 13:05, current/008
    // quote 3 point 6). Before game 1.0.0.12 FinishPrinting did not check that the print went
    // in (read 2026-11-05), so such a frame was lost and the tray stayed empty. From 1.0.0.12 it places the print with
    // GraphUtils.EmporiumTryAdd: the tray, an owned intake hopper lying in it, the after-hours inventory while the player is
    // out, the counter top, the inventory, the display case, the front counter; with all of them full it is destroyed. The
    // tray is widened to the widest frame, so the frame stays in the printer; a saved printer is built by the same code, so it
    // gets the wider tray on loading.
    [HarmonyPatch(typeof(MachinePrinter), nameof(MachinePrinter.CreateMachineInventoryWindow))]
    internal static class PrinterOutputPatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(ValueTuple<PixelWindow, GameSlotInventory, GameGridInventory, GameGridInventory, GameSlotInventory, GameGridInventory, GameSlotInventory> __result)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (__result.Item6 == null)
                return;
            Production.EnsureOutputTraySize(__result.Item1, __result.Item6, Production.OutputWidth(), MachinePrinter.OUTPUT_HEIGHT);
        }
    }

    // Zero-loss finish guard for this mod's frame chips (T-041 B-05). Ensures the output tray meets the required width
    // before placement (even if another mod narrowed it after window creation), and when the tray cannot accept a printed
    // gse_frame_* directly, routes it safely through store overflow and a 3x2 Gun Carton without calling EmporiumTryAdd's
    // DestroyIfUnplaced. If the entire store cannot fit even a carton, holds the printer at full progress in STATE_WORKING
    // so the finished frame is delivered on the next cycle once space is cleared instead of being destroyed.
    [HarmonyPatch(typeof(MachinePrinter), nameof(MachinePrinter.FinishPrinting))]
    internal static class PrinterFinishGuardPatch
    {
        [HarmonyPriority(Priority.High)]
        private static bool Prefix(GameItem item, GameSlotInventory chipInv, GameGridInventory itemInventoryRight, GameGridInventory itemInventoryModule)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return true;
            try
            {
                if (item == null)
                    return true;
                int minW = Production.OutputWidth();
                int minH = MachinePrinter.OUTPUT_HEIGHT;
                Production.EnsureOutputTraySize(item, itemInventoryRight, minW, minH);

                GameItem chip = chipInv != null ? chipInv.childItem : null;
                if (!Production.IsModFrameChip(chip))
                    return true;

                List<GameItem> finished = MachineProgressHelper.GetFinishedItem(chip);
                if (finished == null || finished.Count == 0)
                    return true;

                int needW = minW;
                int needH = minH;
                for (int i = 0; i < finished.Count; i++)
                {
                    GameItem f = finished[i];
                    if (f == null || f.modifiedShape == null)
                        continue;
                    if (f.modifiedShape.width > needW)
                        needW = f.modifiedShape.width;
                    if (f.modifiedShape.height > needH)
                        needH = f.modifiedShape.height;
                }
                Production.EnsureOutputTraySize(item, itemInventoryRight, needW, needH);

                // Fast path: output tray directly accepts the single frame; let vanilla FinishPrinting run normally.
                if (finished.Count == 1 && itemInventoryRight != null && finished[0] != null
                    && GraphUtils.CanAccept(itemInventoryRight, finished[0]))
                {
                    finished[0].Destroy();
                    return true;
                }

                MachinePrinter.StampPrintMaterials(chip, finished);
                var placedBare = new List<GameItem>();
                var placedInCarton = new List<GameItem>();
                var openCartons = new Dictionary<string, GameItem>();
                string cartonPlace = null;
                bool allPlaced = true;
                int failedIndex = -1;

                for (int i = 0; i < finished.Count; i++)
                {
                    GameItem frame = finished[i];
                    if (frame == null)
                        continue;
                    if (!item.IsTag("PRINTER_INGOT_QUALITY_BONUS_INT"))
                        item.ModifyTag("PRINTER_INGOT_QUALITY_BONUS_INT", s => { s.Enable(); s.SetInt(0); }, false);
                    MachinePrinter.HandlePrintedItemQuality(frame, item, itemInventoryModule, false);
                    if (TryPlaceBare(itemInventoryRight, frame))
                    {
                        placedBare.Add(frame);
                        continue;
                    }
                    if (DeliveryBoxes.Hand(frame, openCartons, ref cartonPlace))
                    {
                        placedInCarton.Add(frame);
                        continue;
                    }
                    // DeliveryBoxes.Hand already destroyed frame on failure.
                    allPlaced = false;
                    failedIndex = i;
                    break;
                }

                if (allPlaced)
                {
                    MachineProgressHelper.FinishProgressTypeMachine(item);
                    GeneralHelper.UnlockItem(chip);
                    MachineHelper.UnlockModuleInv(item);
                    item.SetSpriteAndShape("Items/items_tool2", "printer_off");
                    if (placedInCarton.Count > 0)
                    {
                        string where = string.IsNullOrEmpty(cartonPlace) ? Text.Pick("前柜台", "the front counter") : cartonPlace;
                        GunsmithMod.Log("printer output tray full: packed printed frame for " + chip.identifier + " into a carton at " + where);
                        if (PlayerStore.Instance != null)
                        {
                            PlayerStore.Instance.AddNightLog(
                                string.Format(
                                    Text.Pick("3D打印机输出托盘已满，已将打印完成的机匣装入枪械盒并放至{0}。",
                                        "The 3D printer output tray was full. The printed frame was packed into a Gun Carton and placed at {0}."),
                                    where),
                                "#F5C542");
                        }
                    }
                    else
                    {
                        GunsmithMod.Log("printer output tray full: routed printed frame for " + chip.identifier + " into store overflow");
                    }
                    return false;
                }

                // Roll back any un-iterated or earlier placed frames so the next cycle retries cleanly with zero duplication.
                for (int i = failedIndex + 1; i < finished.Count; i++)
                {
                    if (finished[i] != null)
                        finished[i].Destroy();
                }
                for (int i = 0; i < placedBare.Count; i++)
                {
                    if (placedBare[i] != null)
                        placedBare[i].Destroy();
                }
                for (int i = 0; i < placedInCarton.Count; i++)
                {
                    if (placedInCarton[i] != null)
                        placedInCarton[i].Destroy();
                }
                foreach (GameItem box in openCartons.Values)
                {
                    if (box != null)
                        box.Destroy();
                }

                if (item.IsTag("MACHINE_PROGRESS_TARGET_TAG"))
                {
                    int target = item.GetTagReadonly("MACHINE_PROGRESS_TARGET_TAG").GetInt();
                    item.ModifyTag("MACHINE_PROGRESS_CURRENT_TAG", s => s.SetInt(target), false);
                }

                GunsmithMod.Warn("printer output tray and store full: held finished frame for " + chip.identifier + " in printer");
                if (PlayerStore.Instance != null)
                {
                    PlayerStore.Instance.AddNightLog(
                        Text.Pick("3D打印机输出托盘和店铺空间均已满，已完成打印的机匣暂留在打印机内。清理空间后将在下一周期自动输出。",
                            "The 3D printer output tray and store are full. The finished frame is held in the printer and will be delivered on the next cycle once space is cleared."),
                        "#F5C542");
                }
                return false;
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("printer finish guard: " + e.Message);
                return true;
            }
        }

        private static bool TryAddInto(GraphNodeStorage place, GameItem item)
        {
            if (place == null || !GraphUtils.CanAccept(place, item))
                return false;
            if (GraphUtils.TryAcceptAll(place, item, -1) > 0)
                return false;
            if (item.parentInventory == null)
                GraphUtils.DestroyIfUnplaced(item);
            return true;
        }

        private static bool TryPlaceBare(GameGridInventory outputTray, GameItem item)
        {
            if (item == null)
                return false;
            if (outputTray != null && TryAddInto(outputTray, item))
                return true;
            if (outputTray != null && HopperHelper.TryRouteOverflow(outputTray, item))
                return true;
            EmporiumEntry store = EmporiumEntry.Instance;
            if (store == null)
                return false;
            if (MapUIManager.Instance != null && MapUIManager.Instance.isOutside
                && item.parentInventory != store.afterhourInventory
                && store.afterhourWindow != null
                && TryAddInto(store.afterhourWindow, item))
                return true;
            if (TryAddInto(store.backInvinvElement, item))
                return true;
            if (TryAddInto(store.invElement, item))
                return true;
            if (TryAddInto(store.showcaseElement, item))
                return true;
            if (TryAddInto(store.frontInvinvElement, item))
                return true;
            return false;
        }
    }

    // Precision printing of tier three chips (final-strategy 37): the printer needs a module that raises quality in its
    // module bay and takes only metal ingots of high purity or better. The module is asked for as a machine tag, like
    // the game's metal printing and CNC modules (MachineProgressHelper.AddRequiredMachineTag, listed in the chip's
    // tooltip). The tag is synchronized whenever module effects are recalculated (ModuleHelper.ApplyBasicModuleEffect),
    // when the printer refreshes its module tags at cycle start (MachinePrinter.SyncModuleTags), and before checking
    // start eligibility (MachineProgressHelper.CanStart). Any positive total machine quality bonus or any installed
    // module/node with static (BONUS_PERCENTAGE_QUALITY_INT) or computed temporary (TEMP_PERCENTAGE_QUALITY_INT)
    // quality bonus above 0 counts. Ingots of lower purity are left out of what the printer counts and consumes for
    // these chips, so the frame's quality comes from the high purity ingots (MachinePrinter.CaptureIngotQuality reads
    // the same list). Agent's decisions: "high purity" is the game's high grade or better (high, very high, perfect),
    // and which modules count.
    internal static class Precision
    {
        internal const string QualityTag = "GSE Quality Module";
        private const string QualityBonus = "BONUS_PERCENTAGE_QUALITY_INT";
        private const string TempQualityBonus = "TEMP_PERCENTAGE_QUALITY_INT";
        private const string TotalQualityBonus = "TOTAL_PERCENTAGE_QUALITY_BONUS_INT";
        private static readonly string[] HighPurity = { "INGOT_PURITY_HIGH", "INGOT_PURITY_VERY_HIGH", "INGOT_PURITY_PERFECT" };

        internal static void Register()
        {
            MachineProgressHelper.SetMachineTagDisplayName(QualityTag, () => Text.Pick("提高品质的模组", "A module that raises quality"));
        }

        internal static bool IsPrecisionChip(GameItem chip)
        {
            string id = Production.PrintedGunId(chip);
            if (string.IsNullOrEmpty(id))
                return false;
            return G009Data.TryGetHost(id, out var host)
                ? host.Printable && host.HighIngotCost > 0
                : RepairOrders.Find(id)?.Tier == "三档";
        }

        private static List<GameItem> SafeModules(GameItem machine, GameInventory moduleBay)
        {
            if (moduleBay != null)
                return moduleBay.childItems;
            if (machine == null)
                return null;
            var inv = MachineHelper.GetBodyStorage(machine, 1) as GameGridInventory;
            return inv != null ? inv.childItems : null;
        }

        internal static bool HasQualityModule(GameItem machine)
        {
            return HasQualityModule(machine, null);
        }

        internal static bool HasQualityModule(GameItem machine, GameInventory moduleBay)
        {
            if (machine == null)
                return false;
            if (machine.IsTag(TotalQualityBonus) && machine.GetTagReadonly(TotalQualityBonus).GetInt() > 0)
                return true;
            List<GameItem> modules = SafeModules(machine, moduleBay);
            if (modules == null)
                return false;
            foreach (GameItem m in modules)
            {
                if (m == null)
                    continue;
                if (m.IsTag(QualityBonus) && m.GetTagReadonly(QualityBonus).GetInt() > 0)
                    return true;
                if (m.IsTag(TempQualityBonus) && m.GetTagReadonly(TempQualityBonus).GetInt() > 0)
                    return true;
            }
            return false;
        }

        internal static bool IsHighPurity(GameItem ingot)
        {
            return Array.IndexOf(HighPurity, IngotPurityHelper.GetPurity(ingot)) >= 0;
        }

        // What the printer may count and consume for a precision chip: everything except metal ingots below high purity.
        internal static List<GameItem> Usable(List<GameItem> items)
        {
            return items == null ? null : items.FindAll(i => i?.identifier != "metal_ingot" || IsHighPurity(i));
        }

        internal static void SyncTag(GameItem machine)
        {
            SyncTag(machine, null);
        }

        internal static void SyncTag(GameItem machine, GameInventory moduleBay)
        {
            if (machine == null)
                return;
            if (HasQualityModule(machine, moduleBay))
                machine.EnableTag(QualityTag, false);
            else if (machine.IsTag(QualityTag))
                machine.DisableTag(QualityTag, false);
        }
    }

    [HarmonyPatch(typeof(MachinePrinter), nameof(MachinePrinter.SyncModuleTags))]
    internal static class PrecisionSyncTagsPatch
    {
        private static void Postfix(GameItem printer, GameGridInventory moduleBay)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (printer == null)
                return;
            Precision.SyncTag(printer, moduleBay);
            Production.EnsureOutputTraySize(printer, null, Production.OutputWidth(), MachinePrinter.OUTPUT_HEIGHT);
        }
    }

    [HarmonyPatch(typeof(ModuleHelper), nameof(ModuleHelper.ApplyBasicModuleEffect))]
    internal static class PrecisionModuleEffectPatch
    {
        private static void Postfix(GameInventory invModule, GameItem system)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (system != null && system.IsTag("PRINTER_TAG"))
                Precision.SyncTag(system, invModule);
        }
    }

    [HarmonyPatch(typeof(MachineProgressHelper), nameof(MachineProgressHelper.CanStart))]
    internal static class PrecisionStartPatch
    {
        private static void Prefix(GameItem sourceItem, GameItem machine)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (machine != null
                && (Precision.IsPrecisionChip(sourceItem) || machine.IsTag("PRINTER_TAG")))
                Precision.SyncTag(machine);
        }

        // Vanilla ApplyBasicModuleEffect does not clamp CURRENT_PROCESSING_SPEED_TAG; starting a print at <= 0 speed
        // consumes materials and locks both chip and module bay indefinitely. Prevent mod frame chips from starting
        // while processing speed is non-positive.
        private static void Postfix(GameItem sourceItem, GameItem machine, ref bool __result)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (!__result || machine == null)
                return;
            if (Precision.IsPrecisionChip(sourceItem) && !Precision.HasQualityModule(machine))
            {
                __result = false;
                return;
            }
            if (Production.IsModFrameChip(sourceItem) && machine.IsTag("CURRENT_PROCESSING_SPEED_TAG")
                && machine.GetTagReadonly("CURRENT_PROCESSING_SPEED_TAG").GetInt() <= 0)
                __result = false;
        }
    }

    [HarmonyPatch(typeof(MachineProgressHelper), nameof(MachineProgressHelper.HasRequiredAdditionalItems))]
    internal static class PrecisionIngotCountPatch
    {
        private static void Prefix(GameItem sourceItem, ref List<GameItem> providedItems)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (Precision.IsPrecisionChip(sourceItem))
                providedItems = Precision.Usable(providedItems);
        }
    }

    [HarmonyPatch(typeof(MachineProgressHelper), nameof(MachineProgressHelper.GetItemsToConsume))]
    internal static class PrecisionIngotUsePatch
    {
        private static void Prefix(GameItem sourceItem, ref List<GameItem> inventory)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (Precision.IsPrecisionChip(sourceItem))
                inventory = Precision.Usable(inventory);
        }
    }

    [HarmonyPatch(typeof(MachineProgressHelper), nameof(MachineProgressHelper.AddAdditionalItemRequirementsTooltip))]
    internal static class PrecisionTooltipPatch
    {
        private static void Postfix(RichTextBuilder builder, GameItem item)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (Precision.IsPrecisionChip(item))
                builder.AddLine(Text.Pick("精密打印：金属锭须为高纯度或更高，打印机须装有提高品质的模组。",
                    "Precision printing: the metal ingots must be of high purity or better, and the printer needs a module that raises quality."),
                    true, RenderHandler.ColorPalette.Yellow);
        }
    }

    internal static class GameGunChips
    {
        internal static string ChipFor(string id)
        {
            return G009Data.TryGetHost(id, out var host) && host.IsVanillaHost && host.Printable
                ? host.ChipItemId : null;
        }
    }

    internal sealed class SurveyPlan
    {
        internal string GunId;
        internal string Tool;
        internal string Chip;
        internal int Level;
    }

    // Surveying, run from the uses in Repair.cs.
    internal static class Survey
    {
        private const string FirstLevelTool = "magnifier";
        private const string HigherLevelTool = "xray_scanner";
        internal const string SurveyedChipTag = "GSE_SURVEYED_CHIP_TAG";
        internal const string SurveyedGunTag = "GSE_SURVEYED_GUN_TAG";
        internal const string SurveyedOriginTag = "GSE_SURVEYED_ORIGIN_TAG";
        internal const string PrecisionPrintTag = "GSE_PRECISION_PRINT_TAG";
        internal static Action<GameItem, GameItem, int> OnGunSurveyed = null;

        internal static SurveyPlan Sample(GameItem source, GameItem target)
        {
            if (source == null || target == null || Production.BlankLevel(source) <= 0 || source.forceDisableUse)
                return null;
            SurveyPlan plan = null;
            if (Faults.IsModGun(target))
            {
                GunDef d = RepairOrders.Find(target.identifier);
                if (Production.HasChip(d))
                    plan = new SurveyPlan { GunId = d.Id, Level = Production.Level(d), Chip = Production.ChipId(d) };
            }
            else
            {
                string chip = GameGunChips.ChipFor(target.identifier);
                if (chip != null)
                    plan = new SurveyPlan { GunId = target.identifier, Level = GameGunLevels.Find(target.identifier).Level, Chip = chip };
            }
            if (plan == null || !GeneralHelper.IsItemEffectivelyOwned(source) || !GeneralHelper.IsItemEffectivelyOwned(target))
                return null;
            plan.Tool = plan.Level == 1 ? FirstLevelTool : HigherLevelTool;
            return plan;
        }

        internal static bool HasTool(SurveyPlan plan, GameItem blank)
        {
            return Repair.FindOwned(plan.Tool, blank) != null;
        }

        // The blank chip of the gun's level, and the tool in the store.
        internal static bool CanDo(SurveyPlan plan, GameItem blank)
        {
            return Production.BlankLevel(blank) == plan.Level && HasTool(plan, blank);
        }

        internal static void Do(GameItem blank, GameItem gun, SurveyPlan plan)
        {
            if (plan == null || blank?.parentInventory == null || gun?.identifier != plan.GunId ||
                !CanDo(plan, blank) || !GeneralHelper.IsItemEffectivelyOwned(gun) ||
                !GeneralHelper.IsItemEffectivelyOwned(blank) || !DirectoryMaster.Has<GameItem>(plan.Chip))
                return;
            GameItem chip = DirectoryMaster.Item(plan.Chip, true);
            if (chip == null)
                return;
            string resultId = Guid.NewGuid().ToString("N");
            chip.ModifyTag(SurveyedChipTag, s => s.Enable().SetString(resultId), false);
            chip.ModifyTag(SurveyedGunTag, s => s.Enable().SetString(plan.GunId), false);
            GameInventory parent = blank.parentInventory;
            GameItem tool = Repair.FindOwned(plan.Tool, blank);
            blank.Destroy();
            GraphUtils.EmporiumTryAdd(parent, chip);
            if (chip.parentInventory == null)
                return;
            try
            {
                OnGunSurveyed?.Invoke(gun, chip, plan.Level);
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("survey callback: " + e.Message);
            }
            if (tool != null && AudioManager.Instance != null && !string.IsNullOrEmpty(tool.soundUse))
                AudioManager.Instance.TryPlayOne(new[] { tool.soundUse });
            if (OverlayHandler.current != null)
                OverlayHandler.current.UpdateInventoryStateUI();
            GunsmithMod.Log("surveyed " + plan.GunId + " with " + plan.Tool + " into " + plan.Chip);
        }

        // The line over a gun the blank chip can survey. A survey it cannot do (CanDo) is refused (Repair.Allow) with no line: the game writes no line over a target it
        // refuses (ItemMouseDragHandler.Drag, game 1.0.0.12), so the gray lines written here until 0.7 did not show (VVittgenstein 2026-11-07 20:06, current/T-006 quote 20).
        internal static string UseLine(SurveyPlan plan, GameItem gun, GameItem blank, out RenderHandler.ColorPalette color)
        {
            color = RenderHandler.ColorPalette.LightGreen;
            if (!CanDo(plan, blank))
                return null;
            string gunName = "<u>" + gun.GetDisplayName(true) + "</u>";
            return string.Format(Text.Pick("<b>测绘</b>{0}，得到{1}", "<b>Survey</b> {0} into a {1}"), gunName, DirectoryMaster.Item(plan.Chip, false).name);
        }
    }

    // On load vanilla clears a missing active blueprint. Also remove retired
    // recipes from the stored selection list, preserving other mods' entries.
    [HarmonyPatch(typeof(ProgrammableChipHelper), "DropUnknownActiveRecipe")]
    internal static class RetiredRecipePatch
    {
        private static void Postfix(GameItem chip)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (chip == null)
                return;
            var memory = ProgrammableChipHelper.GetMemory(chip);
            if (memory.RemoveAll(id => G009Data.TryGetRetiredItem(id, out _)
                && !DirectoryMaster.Has<GameItem>(id)) > 0)
                ModReflect.CallStatic(typeof(ProgrammableChipHelper), "SetMemory", chip, memory);
        }
    }

    // Both the native printer and the overflow path call this method. Programmable
    // chips copy a recipe by id and do not carry the original survey receipt.
    [HarmonyPatch(typeof(MachinePrinter), nameof(MachinePrinter.StampPrintMaterials))]
    internal static class SurveyPrintPatch
    {
        private static void Postfix(GameItem chip, List<GameItem> printedItems)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (chip == null || printedItems == null || !chip.IsTag(Survey.SurveyedChipTag)
                || ProgrammableChipHelper.IsProgrammableChip(chip))
                return;
            string result = chip.GetTagReadonly(Survey.SurveyedChipTag).GetString();
            string model = chip.GetTagReadonly(Survey.SurveyedGunTag).GetString();
            if (string.IsNullOrEmpty(result) || string.IsNullOrEmpty(model))
                return;
            foreach (GameItem item in printedItems)
            {
                if (item != null && (item.identifier == model || (item.IsTag("GUN_FRAME_TAG") &&
                    item.GetTagReadonly("GUN_FRAME_GUN_ID_STRING").GetString() == model)))
                    item.ModifyTag(Survey.SurveyedOriginTag, s => s.Enable().SetString(result), false);
            }
        }
    }

    [HarmonyPatch(typeof(MachinePrinter), nameof(MachinePrinter.HandlePrintedItemQuality))]
    internal static class PrecisionReceiptPatch
    {
        private static void Postfix(GameItem printedItem, GameItem printer, GameGridInventory moduleInv)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (printedItem == null || printer == null || !printedItem.IsTag("GUN_FRAME_TAG") ||
                !printer.IsTag("PRINTER_INGOT_QUALITY_BONUS_INT") ||
                printer.GetTagReadonly("PRINTER_INGOT_QUALITY_BONUS_INT").GetInt() < 20 ||
                !Precision.HasQualityModule(printer, moduleInv))
                return;
            string model = printedItem.GetTagReadonly("GUN_FRAME_GUN_ID_STRING").GetString();
            if (G009Data.TryGetHost(model, out var host) && host.HighIngotCost > 0)
                printedItem.EnableTag(Survey.PrecisionPrintTag, false);
        }
    }

    // GunFrameHelper.Finish passes both instances here before destroying the frame.
    [HarmonyPatch(typeof(MachinePrinter), nameof(MachinePrinter.CopyPrintMaterials))]
    internal static class FrameOriginPatch
    {
        private static void Postfix(GameItem from, GameItem to)
        {
            if (GunsmithMod.VanillaReplaceOnlyMode) return;
            if (from == null || to == null || !from.IsTag("GUN_FRAME_TAG") ||
                from.GetTagReadonly("GUN_FRAME_GUN_ID_STRING").GetString() != to.identifier)
                return;
            if (from.IsTag(Survey.SurveyedOriginTag))
            {
                string result = from.GetTagReadonly(Survey.SurveyedOriginTag).GetString();
                to.ModifyTag(Survey.SurveyedOriginTag, s => s.Enable().SetString(result), false);
            }
            if (from.IsTag(Survey.PrecisionPrintTag))
                to.EnableTag(Survey.PrecisionPrintTag, false);
        }
    }
}
