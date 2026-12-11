using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

namespace F5SnapshotSave
{
    // The visible stock is already saved by the game's back counter and Legacy's front counter.
    // A page grid can still hold items even when it is the selected page.
    internal sealed class StockPages : IDisposable
    {
        [Serializable]
        private sealed class Layout
        {
            public int current;
            public List<Page> pages = new List<Page>();
        }

        [Serializable]
        private sealed class Page
        {
            public int width;
            public int height;
            public string inventory;
            public int[] ids;
        }

        internal readonly List<GameGridInventory> Grids = new List<GameGridInventory>();
        private readonly List<GameItem> carriers = new List<GameItem>();
        private int current;
        private static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings
        {
            TypeNameHandling = TypeNameHandling.None, MetadataPropertyHandling = MetadataPropertyHandling.Ignore
        };

        private static List<GameGridInventory> GamePages()
        {
            return ModReflect.GetStatic<List<GameGridInventory>>(typeof(StockPageHelper), "pages");
        }

        internal static StockPages Active(StoreClient client)
        {
            int count = StockPageHelper.GetPageCount(client);
            if (count == 0) return null;
            var stock = new StockPages { current = StockPageHelper.GetCurrentPage(client) };
            stock.Grids.AddRange(GamePages());
            if (stock.Grids.Count != count || count > StockPageHelper.MAX_PAGES || stock.current < 0 || stock.current >= count)
                throw new InvalidOperationException("Inconsistent seller stock pages.");
            return stock;
        }

        private static int[] ItemIds(GameGridInventory grid)
        {
            var items = GraphUtils.FindAllChildrenType<GameItem>(grid, null, null);
            var ids = new int[items.Count];
            for (int i = 0; i < items.Count; i++) ids[i] = items[i].GetUniqueID();
            Array.Sort(ids);
            return ids;
        }

        internal string Encode()
        {
            var layout = new Layout { current = current };
            GameItem carrier = DirectoryMaster.Item("save_bag", true);
            try
            {
                PixelWindow window = carrier.contentWindow;
                PixelElement original = window.childElement;
                foreach (var grid in Grids)
                {
                    if (grid == null || grid.parent != null)
                        throw new InvalidOperationException("Unexpected parent of a seller page.");
                    var page = new Page { width = grid.inventoryShape.width, height = grid.inventoryShape.height, ids = ItemIds(grid) };
                    if (page.ids.Length > 0)
                    {
                        try
                        {
                            if (!window.Attach(grid)) throw new InvalidOperationException("Cannot encode seller page.");
                            var nodes = SaveManager.EncodeNodes(carrier);
                            if (nodes.Count != page.ids.Length + 1) throw new InvalidOperationException("Incomplete seller page encoding.");
                            page.inventory = JsonUtility.ToJson(new SaveState { saveItems = nodes });
                        }
                        finally { window.Attach(original); }
                    }
                    layout.pages.Add(page);
                }
                return JsonConvert.SerializeObject(layout, JsonSettings);
            }
            finally { carrier.Destroy(); }
        }

        // Decode away from both the counters and the game's static pages. The snapshot graph can
        // now resolve references to the actual decoded items, including items inside containers.
        internal static StockPages Decode(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var layout = JsonConvert.DeserializeObject<Layout>(text, JsonSettings);
            if (layout == null || layout.pages == null || layout.pages.Count == 0 || layout.pages.Count > StockPageHelper.MAX_PAGES
                || layout.current < 0 || layout.current >= layout.pages.Count)
                throw new InvalidOperationException("Invalid saved seller page count or selection.");
            var stock = new StockPages { current = layout.current };
            try
            {
                foreach (Page page in layout.pages)
                {
                    if (page == null || page.ids == null || page.width <= 0 || page.height <= 0
                        || (long)page.width * page.height > 1048576 || (page.ids.Length == 0) != string.IsNullOrEmpty(page.inventory))
                        throw new InvalidOperationException("Invalid saved seller page.");
                    GameItem holder = DirectoryMaster.Item("save_bag", true);
                    stock.carriers.Add(holder);
                    var grid = holder.contentWindow.child as GameGridInventory;
                    if (grid == null) throw new InvalidOperationException("Missing native save bag inventory.");
                    grid.SetShape(page.width, page.height);
                    stock.Grids.Add(grid);
                    if (page.ids.Length == 0) continue;
                    PlayerStore.Instance.DecodeSaveItem(page.inventory, grid);
                    var ids = ItemIds(grid);
                    if (ids.Length != page.ids.Length) throw new InvalidOperationException("Incomplete seller page.");
                    for (int i = 0; i < ids.Length; i++)
                        if (ids[i] != page.ids[i]) throw new InvalidOperationException("Seller item identity changed.");
                }
                return stock;
            }
            catch { stock.Dispose(); throw; }
        }

        internal void Install(StoreClient client)
        {
            StockPageHelper.Clear();
            try
            {
                ModReflect.CallStatic(typeof(StockPageHelper), "Sync", client);
                var pages = GamePages();
                foreach (var source in Grids)
                {
                    var target = (GameGridInventory)ModReflect.CallStatic(typeof(StockPageHelper), "TakeGrid");
                    pages.Add(target);
                    if (target.inventoryShape.width != source.inventoryShape.width || target.inventoryShape.height != source.inventoryShape.height)
                        target.SetShape(source.inventoryShape.width, source.inventoryShape.height);
                    foreach (var item in source.childItems)
                    {
                        if (!source.Expel(item)) throw new InvalidOperationException("Cannot release staged seller stock.");
                        try
                        {
                            if (!target.UncheckedAccept(item)) throw new InvalidOperationException("Cannot place restored seller stock.");
                        }
                        catch
                        {
                            if (item.parentInventory == null) item.Destroy();
                            throw;
                        }
                    }
                }
                ModReflect.SetStatic(typeof(StockPageHelper), "current", current);
            }
            catch { StockPageHelper.Clear(); throw; }
            finally { Dispose(); }
        }

        public void Dispose()
        {
            foreach (var holder in carriers) holder.Destroy();
            carriers.Clear();
        }
    }
}
