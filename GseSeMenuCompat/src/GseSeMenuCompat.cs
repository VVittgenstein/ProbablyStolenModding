// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

// 枪匠拓展（预览版）0.8.10 的“改装”右键菜单修复。
//
// GSE 自己的 ModificationMenu.Attach 只接受原版 1x8 菜单，并且要求
// window.childElement 直接就是按钮网格。只要其他 MOD 给物品右键菜单多加了
// 一行（例如 Station Economy 的“拆分”或其他 mod 的额外操作），或者
// 把菜单包了一层容器，Attach 就会安全地直接返回，于是“改装”按钮不会出现。
//
// 本 mod 不改任何其他 mod 文件。它给 ModificationMenu.Attach 加一个最后执行
// 的 postfix：如果这次没有挂上改装按钮、而当前菜单仍是一个能定位到父窗口的
// 单列网格，就把原菜单的所有行（包括其他 mod 追加的行）保留下来，在最上面
// 补一行“改装”，再把新网格放回原来的位置。
//
// 不再依赖 Station Economy，也不再调用它的专有兼容代码；无论有没有安装
// Station Economy，只要菜单里仍有原来的按钮，就都能补上改装入口。
public class GseSeMenuCompatMod : IMod
{
    internal const string Version = "1.1.0";
    internal static ModLog Log;
    internal static string ModId = "gse_se_menu_compat";

    static Harmony harmony;
    static bool installed;
    static Type modMenuType;
    static Type gseTextsType;
    static bool warnedAttach;
    static bool warnedInstall;
    static bool warnedStructure;

    public void Init(ModManifest manifest)
    {
        Log = new ModLog(manifest);
        if (manifest != null && !string.IsNullOrEmpty(manifest.ID))
            ModId = manifest.ID;
        Log.Log("initialised v" + Version);
    }

    public void OnEnable()
    {
        // OnEnable 阶段前置 mod 还没全部登记进 ModLoader.Mods；等
        // OnModAssetsLoaded / OnGameLoadedLate 再访问 ModReflect。
        ModHook.OnModAssetsLoaded += OnModAssetsLoaded;
        ModHook.OnGameLoadedLate += OnGameLoadedLate;
        TryInstall("enable");
    }

    public void OnDisable()
    {
        ModHook.OnModAssetsLoaded -= OnModAssetsLoaded;
        ModHook.OnGameLoadedLate -= OnGameLoadedLate;
        if (harmony != null)
        {
            try { harmony.UnpatchAll(ModId); }
            catch { }
            harmony = null;
        }
        installed = false;
        modMenuType = null;
        gseTextsType = null;
        warnedAttach = false;
        warnedInstall = false;
        warnedStructure = false;
    }

    static void OnModAssetsLoaded(LoadedMod mod) { TryInstall("mod assets loaded"); }
    static void OnGameLoadedLate() { TryInstall("game loaded"); }

    static void TryInstall(string why)
    {
        if (installed) return;
        try
        {
            modMenuType = ModReflect.FindType("GunsmithExpansion.ModificationMenu");
            gseTextsType = ModReflect.FindType("GunsmithExpansion.G009Texts");
            if (modMenuType == null)
                return;

            Type[] signature = new Type[]
            {
                typeof(ItemContextHandler),
                typeof(PixelWindow),
                typeof(GridPixelElement).MakeByRefType()
            };
            MethodBase attach = ModReflect.Target(modMenuType, "Attach", signature);
            if (attach == null)
                return;

            MethodInfo postfix = typeof(GseSeMenuCompatMod).GetMethod(
                "AttachPostfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (postfix == null)
                return;

            harmony = new Harmony(ModId);
            HarmonyMethod postfixMethod = new HarmonyMethod(postfix);
            // Harmony 2.4.x 中数值越大越先执行；Priority.Last(0) 让本补丁在所有
            // 普通 postfix（GSE 原生兼容层也属于普通 postfix）之后检查菜单。
            postfixMethod.priority = Priority.Last;
            harmony.Patch(attach, null, postfixMethod, null, null);
            installed = true;
            Log.Log("menu fix installed (" + why + "): GunsmithExpansion.ModificationMenu.Attach patched; " +
                "Station Economy prerequisite removed");
        }
        catch (Exception e)
        {
            // 前置还没加载好时 FindType/Target 可能失败；由后续钩子重试。
            if (!warnedInstall && Log != null)
            {
                warnedInstall = true;
                Log.Warning("install failed (" + why + "): " + e.GetType().Name + ": " + e.Message);
            }
        }
    }

    // 参数名与 GunsmithExpansion 0.8.10 的
    // ModificationMenu.Attach(ItemContextHandler handler, PixelWindow window,
    // ref GridPixelElement buttons) 对齐。
    static void AttachPostfix(ItemContextHandler handler, PixelWindow window, ref GridPixelElement buttons)
    {
        try
        {
            if (!installed || handler == null || window == null || buttons == null)
                return;

            // 原版 Attach 已成功处理（菜单已经是 8 行，或由其他兼容层处理过）
            // 时，不要再加第二个改装按钮。
            GridPixelElement currentGrid = ModReflect.GetStatic<GridPixelElement>(modMenuType, "grid");
            RichTextElement currentModify = ModReflect.GetStatic<RichTextElement>(modMenuType, "modify");
            if (ReferenceEquals(buttons, currentGrid) && currentModify != null)
                return;

            GridPixelElement target = buttons;
            if (target.gridWidth != 1 || target.gridHeight < 1)
            {
                if (!warnedStructure && Log != null)
                {
                    warnedStructure = true;
                    Log.Warning("menu fix skipped: unexpected grid " +
                        target.gridWidth + "x" + target.gridHeight);
                }
                return;
            }

            // 如果菜单里已经有 nodeButtonModify（例如 GSE 原生 Attach 已成功，
            // 后来又被另一个 mod 包进外层容器），不要重复添加。
            if (ContainsModifyButton(target, currentModify, 0))
                return;

            bool directWindow = ReferenceEquals(window.childElement, target);
            GridPixelElement parentGrid = null;
            int parentX = -1;
            int parentY = -1;
            if (!directWindow)
            {
                if (!FindParentGrid(window.childElement, target, 0,
                        out parentGrid, out parentX, out parentY))
                {
                    if (!warnedStructure && Log != null)
                    {
                        warnedStructure = true;
                        Log.Warning("menu fix skipped: context menu grid is not attached " +
                            "to a window or wrapper grid");
                    }
                    return;
                }
            }

            int rowCount = target.gridHeight;
            PixelElement[] rows = new PixelElement[rowCount];
            for (int i = 0; i < rowCount; i++)
            {
                rows[i] = target.GetElement(0, i);
                if (rows[i] == null)
                {
                    if (!warnedStructure && Log != null)
                    {
                        warnedStructure = true;
                        Log.Warning("menu fix skipped: context menu has an empty row");
                    }
                    return;
                }
            }

            GridPixelElement newGrid = new GridPixelElement(1, rowCount + 1, false);
            RichTextElement modify = new RichTextElement(false, -1, -1, true);
            bool oldDetached = false;
            bool newAttached = false;
            try
            {
                Component modifyHandler = modify.handler as Component;
                if (modifyHandler != null)
                    modifyHandler.gameObject.name = "nodeButtonModify";
                modify.SetText(LocalizedModifyText(), 10000, (RenderHandler.ColorPalette)8624059);
                if (modifyHandler != null)
                    modifyHandler.gameObject.SetActive(false);

                if (!newGrid.AttachPos(modify, 0, 0))
                    throw new Exception("modify row");
                bool detached = directWindow ? window.Detach(target) : parentGrid.Detach(target);
                if (!detached)
                    throw new Exception("menu detach");
                oldDetached = true;

                for (int i = 0; i < rowCount; i++)
                {
                    if (!target.Detach(rows[i]))
                        throw new Exception("row detach " + i);
                    if (!newGrid.AttachPos(rows[i], 0, i + 1))
                        throw new Exception("row attach " + i);
                }

                bool attached = directWindow
                    ? window.Attach(newGrid)
                    : parentGrid.AttachPos(newGrid, parentX, parentY);
                if (!attached)
                    throw new Exception("menu attach");
                newAttached = true;

                TagContextMenu(newGrid);
                newGrid.Validate();
                window.Validate();
                if (parentGrid != null)
                    parentGrid.Validate();
            }
            catch (Exception e)
            {
                if (newAttached)
                {
                    if (directWindow)
                        window.Detach(newGrid);
                    else if (parentGrid != null)
                        parentGrid.Detach(newGrid);
                }
                for (int i = 0; i < rowCount; i++)
                {
                    if (ReferenceEquals(newGrid.GetElement(0, i + 1), rows[i]))
                        newGrid.Detach(rows[i]);
                    if (!ReferenceEquals(target.GetElement(0, i), rows[i]))
                        target.AttachPos(rows[i], 0, i);
                }
                if (oldDetached)
                {
                    if (directWindow)
                    {
                        if (!ReferenceEquals(window.childElement, target))
                            window.Attach(target);
                    }
                    else if (parentGrid != null)
                    {
                        if (!ReferenceEquals(parentGrid.GetElement(parentX, parentY), target))
                            parentGrid.AttachPos(target, parentX, parentY);
                    }
                }
                // 新网格已经解开并放回原行，销毁它；它上面的 modify 也会随之销毁，
                // 但单独再销毁一次避免残留 GameObject。
                DestroyElement(newGrid);
                DestroyElement(modify);
                if (!warnedAttach && Log != null)
                {
                    warnedAttach = true;
                    Log.Warning("menu fix failed: " + e.GetType().Name + ": " + e.Message);
                }
                return;
            }

            ModReflect.SetStatic(modMenuType, "owner", handler);
            buttons = newGrid;
            ModReflect.SetStatic(modMenuType, "grid", newGrid);
            ModReflect.SetStatic(modMenuType, "modify", modify);
            try { ModReflect.CallStatic(modMenuType, "Reset"); }
            catch { }

            DestroyElement(target);
            if (Log != null)
                Log.Log("menu fix: added 改装 row (" + rowCount + " -> " +
                    (rowCount + 1) + " rows, " + (directWindow ? "direct" : "wrapped") + ")");
        }
        catch (Exception e)
        {
            if (!warnedAttach && Log != null)
            {
                warnedAttach = true;
                Log.Warning("menu fix failed: " + e.GetType().Name + ": " + e.Message);
            }
        }
    }

    static bool ContainsModifyButton(GridPixelElement grid, RichTextElement currentModify, int depth)
    {
        if (grid == null || depth > 8) return false;
        for (int row = 0; row < grid.gridHeight; row++)
        {
            PixelElement element = grid.GetElement(0, row);
            if (element == null) continue;
            if (ReferenceEquals(element, currentModify)) return true;
            GridPixelElement sub = element as GridPixelElement;
            if (sub != null)
            {
                if (ContainsModifyButton(sub, currentModify, depth + 1)) return true;
                continue;
            }
            RichTextElement rich = element as RichTextElement;
            if (rich == null) continue;
            Component handler = rich.handler as Component;
            if (handler != null && handler.gameObject != null &&
                handler.gameObject.name == "nodeButtonModify")
                return true;
        }
        return false;
    }

    static bool FindParentGrid(PixelElement root, GridPixelElement target, int depth,
        out GridPixelElement parent, out int x, out int y)
    {
        parent = null;
        x = -1;
        y = -1;
        if (root == null || depth > 8) return false;
        if (ReferenceEquals(root, target)) return false;

        PixelWindow innerWindow = root as PixelWindow;
        if (innerWindow != null)
            return FindParentGrid(innerWindow.childElement, target, depth + 1,
                out parent, out x, out y);

        GridPixelElement grid = root as GridPixelElement;
        if (grid == null) return false;

        for (int row = 0; row < grid.gridHeight; row++)
        {
            for (int col = 0; col < grid.gridWidth; col++)
            {
                if (ReferenceEquals(grid.GetElement(col, row), target))
                {
                    parent = grid;
                    x = col;
                    y = row;
                    return true;
                }
            }
        }

        for (int row = 0; row < grid.gridHeight; row++)
        {
            for (int col = 0; col < grid.gridWidth; col++)
            {
                GridPixelElement sub = grid.GetElement(col, row) as GridPixelElement;
                if (sub != null && FindParentGrid(sub, target, depth + 1,
                        out parent, out x, out y))
                    return true;
            }
        }
        return false;
    }

    static void TagContextMenu(GridPixelElement grid)
    {
        try
        {
            Component handler = grid.handler as Component;
            if (handler == null) return;
            Transform[] transforms = handler.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
                transforms[i].gameObject.tag = "ContextMenuNode";
        }
        catch { }
    }

    static void DestroyElement(PixelElement element)
    {
        if (element == null) return;
        try
        {
            Component handler = element.handler as Component;
            if (handler != null && handler.gameObject != null)
                UnityEngine.Object.Destroy(handler.gameObject);
        }
        catch { }
    }

    static string LocalizedModifyText()
    {
        if (gseTextsType != null)
        {
            try
            {
                object result = ModReflect.CallStatic(gseTextsType, "UI",
                    new object[] { "modding", "改装", "Modify" });
                string text = result as string;
                if (!string.IsNullOrEmpty(text)) return text;
            }
            catch { }
        }
        return "改装";
    }
}
