using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace F5SnapshotSave
{
    [HarmonyPatch(typeof(PerfCoordinator), nameof(PerfCoordinator.ResolveYieldMask))]
    internal static class PerfModCompat
    {
        private const string WindowId = "f5_performance_overlap";
        private const string Shown = "VVittgenstein.F5.perf.v1.notice";
        private static readonly string[] Ids = {
            "SaveOptimizer", "sold_stock_optimizer", "agy.sleep_lag_optimizer", "ps_qol_hub", "perf_tuner", "chiqingsan.BetterPerformance",
            "perf.shop-optimizer", "local.LateGameTurbo"
        };
        private static readonly int[] Overlap = {
            PerfCoordinator.SoldLoad | PerfCoordinator.SoldCompact, PerfCoordinator.SoldLoad | PerfCoordinator.SoldCompact,
            PerfCoordinator.SoldLoad, PerfCoordinator.SoldLoad,
            PerfCoordinator.SoldLoad | PerfCoordinator.GridSlots, PerfCoordinator.SoldLoad | PerfCoordinator.GridSlots,
            PerfCoordinator.SoldLoad, PerfCoordinator.SoldLoad | PerfCoordinator.SoldCompact | PerfCoordinator.GridSlots
        };
        private static float nextMenuCheck;
        private static int lastYield;
        private static readonly LoadedMod[] records = new LoadedMod[Ids.Length];
        private static readonly bool[] running = new bool[Ids.Length];
        private static readonly Func<bool> changed = RunningChanged;
        private static bool RunningChanged()
        {
            for (int i=0;i<records.Length;i++)
                if (records[i] != null && records[i].IsEnabled != running[i]) return true;
            return false;
        }

        private static int Detect(int enabledMask, List<string> names)
        {
            int yield = 0;
            for (int i = 0; i < Ids.Length; i++)
            {
                if ((enabledMask & Overlap[i]) == 0 || !ModHelper.IsModRunning(Ids[i])) continue;
                yield |= Overlap[i];
                if (names != null) names.Add(DisplayName(Ids[i]));
            }
            return enabledMask & yield;
        }

        private static void Prefix() { }

        [HarmonyPostfix]
        private static void Postfix(int enabledMask, ref int __result, bool __runOriginal)
        {
            if (!__runOriginal) return;
            lastYield = Detect(enabledMask, null);
            __result |= lastYield;
            var mods = ModLoader.Mods;
            Array.Clear(records,0,records.Length);
            bool tracked = false;
            foreach (var mod in mods)
            {
                int index = mod?.Manifest == null ? -1 : Array.IndexOf(Ids,mod.Manifest.ID);
                if (index < 0 || records[index] != null || (enabledMask & Overlap[index]) == 0) continue;
                records[index] = mod;
                running[index] = mod.IsEnabled;
                tracked = true;
            }
            PerfCoordinator.CompatibilityChanged = tracked ? changed : null;
        }

        private static string DisplayName(string id)
        {
            foreach (var mod in ModLoader.Mods)
                if (mod?.Manifest?.ID == id && !string.IsNullOrEmpty(mod.Manifest.Name)) return mod.Manifest.Name;
            return id;
        }

        private static string Plain(string name)
        {
            int i;
            while ((i = name.IndexOf("</noparse>", StringComparison.OrdinalIgnoreCase)) >= 0) name = name.Remove(i, 10);
            return "<noparse>" + name + "</noparse>";
        }

        internal static void CheckMenu()
        {
            if (Time.unscaledTime < nextMenuCheck) return;
            nextMenuCheck = Time.unscaledTime + 1f;
            Check(true);
        }

        internal static void Check(bool menu)
        {
            var domain = AppDomain.CurrentDomain;
            try
            {
                int mask = PerfCoordinator.Settings();
                int overlap = Detect(mask, null);
                if (overlap != lastYield)
                {
                    lastYield = overlap;
                    PerfCoordinator.Refresh();
                }
                if (overlap == 0 || domain.GetData(Shown) != null || (menu && CustomUIManager.Instance == null)) return;
                if (!PerfCoordinator.IsProvider) return;
                var names = new List<string>();
                if (Detect(mask, names) == 0) return;
                lock (typeof(MainMenuUIController))
                {
                    if (domain.GetData(Shown) != null) return;
                    domain.SetData(Shown, true);
                }
                bool shown = false;
                try { shown = Show(names); }
                finally { if (!shown) domain.SetData(Shown, null); }
                if (!shown) return;
                UnityEngine.Debug.Log(F5SnapshotSaveMod.LogPrefix + "performance overlap: " + string.Join(", ", names.ToArray()));
            }
            catch (Exception e) { UnityEngine.Debug.LogWarning(F5SnapshotSaveMod.LogPrefix + "performance notice: " + e.Message); }
        }

        private static bool Show(List<string> names)
        {
            string sep = Text.T("、",
            ", ",
            ", ");
            string list = string.Join(sep, names.ConvertAll(Plain).ToArray());
            var manager = CustomUIManager.Instance;
            if (manager != null)
            {
                var layer = StoreUIManager.Instance != null ? "meta" : "menu";
                if (manager.IsOpen(WindowId)) manager.CloseWindow(WindowId);
                var b = manager.CreateWindow(WindowId, Text.T("检测到同类性能优化 Mod",
            "Similar performance mod detected",
            "Обнаружен похожий мод оптимизации"), layer);
                b.SetSize(940f, 560f).Center().SetCloseOnEscape(true);
                string body = Text.T("检测到以下同类性能优化 Mod 已启用：{mods}。\n\n为避免重复补丁冲突，本 Mod 已自动避让与其重叠的优化子项。如有冲突或需要单独调整，请前往主菜单 Mod 面板中“{modName}”设置的“性能优化”分组，单独开启或关闭 4 项性能优化设置。",
            "The following similar performance mod(s) are enabled: {mods}.\n\nTo avoid overlapping patch conflicts, this mod has automatically yielded its overlapping optimization items. If you encounter any conflict or want to adjust them, open the Mods panel in the main menu, open \"{modName}\" settings, and toggle the 4 options under the \"Performance\" section.",
            "Обнаружены включённые моды оптимизации со схожими функциями: {mods}.\n\nВо избежание конфликта дублирующих патчей этот мод автоматически уступил пересекающиеся пункты оптимизации. При возникновении конфликта или необходимости настройки откройте панель модов в главном меню, зайдите в настройки «{modName}» и в разделе «Производительность» включите или отключите нужные из 4 параметров.");
                b.AddLabel(body.Replace("{mods}", list).Replace("{modName}", Text.T("F5 存档加强版",
            "F5 Quick Save Plus",
            "F5 Quick Save Plus")), "body");
                b.Last.text.enableWordWrapping = true;
                b.Last.SetPreferredSize(860f, 380f);
                b.Last.SetFlexible(1f, 1f);
                b.AddSpace(8f);
                b.BeginRow(8f, TextAnchor.MiddleCenter);
                b.AddFlexibleSpace();
                b.AddButton(Text.T("知道了",
            "OK",
            "Понятно"), () => manager.CloseWindow(WindowId), "ok");
                b.Last.SetFixedWidth(180f);
                b.AddFlexibleSpace();
                b.End();
                b.Show().BringToFront();
            }
            else
            {
                var storeUI = StoreUIManager.Instance;
                if (storeUI == null) return false;
                storeUI.Notify((Text.T("检测到同类优化 Mod（{mods}），已自动避让重叠项；可在主菜单 Mod 设置的“性能优化”分组单独开关。",
            "Detected similar performance mod(s) ({mods}); overlapping items yielded automatically. Adjust the 4 toggles under Performance in mod settings.",
            "Обнаружены похожие моды оптимизации ({mods}); пересекающиеся пункты уступили автоматически. Настройте 4 переключателя в разделе «Производительность».")).Replace("{mods}", list), "default");
            }
            return true;
        }

    }

    [HarmonyPatch(typeof(MainMenuUIController), "Update")]
    internal static class PerfNoticeMenu
    {
        private static void Prefix() { }
        private static void Postfix(bool __runOriginal) { if (__runOriginal) PerfModCompat.CheckMenu(); }
    }

    [HarmonyPatch(typeof(EmporiumEntry), "Start")]
    internal static class PerfNoticeEntry
    {
        private static void Prefix() { }
        private static void Finalizer(Exception __exception, bool __runOriginal)
        {
            if (__runOriginal && __exception == null) PerfModCompat.Check(false);
        }
    }
}
