using System;
using System.Collections.Generic;
using UnityEngine;

namespace F5ForceSave
{
    // Identifies mod data that could not be stored and displays the compatibility notice.
    internal static class IncompatibleNotice
    {
        internal const string WorkshopPage = "https://steamcommunity.com/sharedfiles/filedetails/?id=3828962908";
        private const string WindowId = "f5forcesave_incompatible";
        // The mods named in a window since the game started.
        private static readonly HashSet<string> named = new HashSet<string>();

        // saved: false when this save was refused, so nothing is recreated on load.
        internal static void After(List<string> mods, bool saved)
        {
            if (mods == null || mods.Count == 0)
                return;
            var ids = new List<string>();
            foreach (string id in mods)
            {
                if (!string.IsNullOrEmpty(id) && id != F5ForceSaveMod.ModId && !named.Contains(id) && !ids.Contains(id))
                    ids.Add(id);
            }
            if (ids.Count == 0)
                return;
            var names = new List<string>();
            foreach (string id in ids)
                names.Add(Plain(DisplayName(id)));
            try
            {
                Show(names, saved);
                foreach (string id in ids)
                    named.Add(id);
                Debug.Log(F5ForceSaveMod.LogPrefix + "incompatible mods named in a window: " + string.Join(", ", ids.ToArray()));
            }
            catch (Exception e)
            {
                Debug.LogWarning(F5ForceSaveMod.LogPrefix + "the window naming incompatible mods could not be shown: " + e);
            }
        }

        // The name in the mod's manifest, as the Mods panel shows it; the ID when there is none.
        internal static string DisplayName(string id)
        {
            try
            {
                if (ModLoader.Mods != null)
                {
                    foreach (LoadedMod mod in ModLoader.Mods)
                    {
                        if (mod != null && mod.Manifest != null && mod.Manifest.ID == id && !string.IsNullOrEmpty(mod.Manifest.Name))
                            return mod.Manifest.Name;
                    }
                }
            }
            catch (Exception)
            {
            }
            return id;
        }

        // A name is shown as written: rich text tags in it are not applied.
        private static string Plain(string name)
        {
            return name.IndexOf('<') < 0 ? name : "<noparse>" + name.Replace("</noparse>", "") + "</noparse>";
        }

        private static void Show(List<string> names, bool saved)
        {
            CustomUIManager manager = CustomUIManager.Instance;
            if (manager == null)
                throw new InvalidOperationException("no CustomUIManager");
            if (manager.IsOpen(WindowId))
                manager.CloseWindow(WindowId);
            // The layer of this mod's settings windows (SaveSettingsControls.ShowQuestion): the store has a StoreUIManager.
            string layer = StoreUIManager.Instance != null ? "meta" : "menu";
            CustomUIBuilder b = manager.CreateWindow(WindowId, Text.IncompatibleTitle(), layer);
            b.SetSize(860f, 420f).Center().SetCloseOnEscape(true);
            b.AddLabel(Text.IncompatibleBody(names, WorkshopPage, saved), "body");
            if (b.Last != null && b.Last.text != null)
                b.Last.text.enableWordWrapping = true;
            b.Last.SetPreferredSize(800f, 260f);
            b.AddSpace(8f);
            b.BeginRow(12f, TextAnchor.MiddleCenter);
            b.AddFlexibleSpace();
            b.AddButton(Text.CopyLinkButton(), CopyLink, "copy");
            b.Last.SetFixedWidth(240f);
            b.AddButton(Text.GotItButton(), Close, "ok");
            b.Last.SetFixedWidth(180f);
            b.AddFlexibleSpace();
            b.End();
            CustomUIWindow window = b.Show();
            window.BringToFront();
        }

        private static void CopyLink()
        {
            try
            {
                GUIUtility.systemCopyBuffer = WorkshopPage;
                Debug.Log(F5ForceSaveMod.LogPrefix + "copied the address of the Workshop page");
            }
            catch (Exception e)
            {
                Debug.LogWarning(F5ForceSaveMod.LogPrefix + "copying the address failed: " + e);
            }
        }

        private static void Close()
        {
            CustomUIManager manager = CustomUIManager.Instance;
            if (manager != null && manager.IsOpen(WindowId))
                manager.CloseWindow(WindowId);
        }
    }
}
