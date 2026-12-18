using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Obj = UnityEngine.Object;

namespace GunsmithExpansion
{
    // Station Economy 4.0.5 changes the first grid to 1x9 before either init postfix runs.
    // Attach also runs at the start of GSE's conditions postfix, after both init postfixes.
    [HarmonyPatch(typeof(ModificationMenu), "Attach")]
    internal static class StationEconomyCompat
    {
        private const string ModId = "suoer.stationeconomy";
        private static readonly string[] Native = {
            "buttonOpen", "buttonUse", "buttonEquip", "buttonActivate",
            "buttonConfigure", "buttonToggle", "buttonUnload", "buttonPin"
        };

        private static void Postfix(ItemContextHandler handler, PixelWindow window, ref GridPixelElement buttons,
            ref ItemContextHandler ___owner, ref GridPixelElement ___grid, ref RichTextElement ___modify)
        {
            if (buttons == null || buttons == ___grid || buttons.gridHeight != 9 || !G009UISystems.Active) return;
            var mod = ModLoader.Mods.Find(m => m.Manifest?.ID == ModId);
            if (mod?.Instance == null || !mod.IsEnabled || mod.Manifest.ModVersion != "4.0.5") return;

            // CtxSplit.P_Trig is its only TriggerButton prefix. Prepare reads the startup setting.
            // The saved preference can already refer to the next restart.
            var patches = Harmony.GetPatchInfo(AccessTools.Method(typeof(ItemContextHandler), "TriggerButton"));
            if (patches == null || !patches.Prefixes.Any(p => p.owner == "mod." + ModId)) return;
            AttachSplitMenu(handler, window, ref buttons, ref ___owner, ref ___grid, ref ___modify);
        }

        internal static void AttachSplitMenu(ItemContextHandler handler, PixelWindow window, ref GridPixelElement buttons,
            ref ItemContextHandler owner, ref GridPixelElement grid, ref RichTextElement modify)
        {
            if (handler == null || window == null || buttons == null || buttons == grid ||
                buttons.gridWidth != 1 || buttons.gridHeight != 9) return;
            var split = buttons.GetElement(0, 8) as RichTextElement;
            if (split?.handler == null || split.handler.name != "nodeButtonSplit" ||
                !split.handler.CompareTag("ContextMenuNode")) return;

            // Vanilla Gun Expansion can temporarily put the menu in cell (0,0) of its own grid.
            GridPixelElement outer = null;
            if (window.childElement != buttons)
            {
                outer = window.childElement as GridPixelElement;
                if (outer == null || outer.gridWidth != 1 || outer.gridHeight < 2 ||
                    outer.GetElement(0, 0) != buttons) return;
                for (int i = 1; i < outer.gridHeight; ++i)
                {
                    var action = outer.GetElement(0, i) as RichTextElement;
                    if (action?.handler == null || action.handler.name == "nodeButtonModify" ||
                        action.handler.name == "nodeButtonSplit") return;
                }
            }
            var rows = new RichTextElement[9];
            for (int i = 0; i < Native.Length; ++i)
            {
                rows[i] = ModReflect.Get<RichTextElement>(handler, Native[i]);
                if (rows[i]?.handler == null || rows[i] == split || buttons.GetElement(0, i) != rows[i]) return;
            }
            rows[8] = split;

            var original = buttons;
            var replacement = new GridPixelElement(1, 10, false);
            var extra = new RichTextElement(false, -1, -1, true);
            try
            {
                extra.handler.gameObject.name = "nodeButtonModify";
                extra.SetText(G009Texts.UI("modding", "改装", "Modify"));
                extra.handler.gameObject.SetActive(false);
                if (!replacement.AttachPos(extra, 0, 9)) throw new InvalidOperationException("Modify row");
                foreach (var t in replacement.handler.GetComponentsInChildren<Transform>(true))
                    t.gameObject.tag = "ContextMenuNode";
                if (!(outer == null ? window.Detach(original) : outer.Detach(original)))
                    throw new InvalidOperationException("Menu detach");
                for (int i = 0; i < rows.Length; ++i)
                    if (!original.Detach(rows[i]) || !replacement.AttachPos(rows[i], 0, i))
                        throw new InvalidOperationException("Menu row " + i);
                if (!(outer == null ? window.Attach(replacement) : outer.AttachPos(replacement, 0, 0)))
                    throw new InvalidOperationException("Menu attach");
                replacement.Validate();
                window.Validate();
            }
            catch (Exception error)
            {
                if (outer != null) outer.Detach(replacement);
                else if (window.childElement == replacement) window.Detach(replacement);
                for (int i = 0; i < rows.Length; ++i)
                {
                    if (original.GetElement(0, i) == rows[i]) continue;
                    replacement.Detach(rows[i]);
                    original.AttachPos(rows[i], 0, i);
                }
                if (outer != null && outer.GetElement(0, 0) == null) outer.AttachPos(original, 0, 0);
                else if (window.childElement == null) window.Attach(original);
                Obj.Destroy(extra.handler.gameObject);
                Obj.Destroy(replacement.handler.gameObject);
                GunsmithMod.Warn("Station Economy menu: " + error.Message);
                return;
            }
            // Leave selection, permission checks, sizing, reset and click dispatch to ModificationMenu.
            owner = handler;
            buttons = grid = replacement;
            modify = extra;
            ModificationMenu.Reset();
            Obj.Destroy(original.handler.gameObject);
        }
    }
}
