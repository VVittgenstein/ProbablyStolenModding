using System.Collections.Generic;

namespace F5ForceSave
{
    internal sealed class SlotKeys
    {
        private readonly PlayerStore store;
        private readonly bool hadDictionary;
        private readonly List<string> keys = new List<string>();
        private readonly Dictionary<string, string> present = new Dictionary<string, string>();

        internal SlotKeys(PlayerStore store, string owner, string[] names)
        {
            this.store = store;
            hadDictionary = store.modData != null;
            Capture(owner, names);
        }

        internal void Capture(string owner, string[] names)
        {
            foreach (string name in names)
            {
                string key = owner + ":" + name;
                keys.Add(key);
                if (store.modData != null && store.modData.TryGetValue(key, out string value))
                    present.Add(key, value);
            }
        }

        internal void Clear()
        {
            var data = store.modData;
            if (data != null)
                foreach (string key in keys) data.Remove(key);
        }

        internal void Restore()
        {
            var data = store.modData;
            foreach (string key in keys)
            {
                if (present.TryGetValue(key, out string value))
                {
                    if (data == null) data = store.ModData();
                    data[key] = value;
                }
                else data?.Remove(key);
            }
            if (!hadDictionary && data != null && data.Count == 0) store.modData = null;
        }
    }
}
