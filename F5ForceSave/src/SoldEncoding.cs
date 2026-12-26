using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace F5ForceSave
{
    internal static class SoldEncoding
    {
        private sealed class Frame
        {
            internal Frame Previous;
            internal PixelWindow Bag;
            internal PixelElement OldChild;
            internal bool Fast, Compact;
        }
        [ThreadStatic] private static Frame current;

        private static void Prefix(string __0, PixelElement __1, PixelWindow __2, bool __runOriginal, out Frame __state)
        {
            bool sold = __runOriginal && __0 == "sold_save_bag" && __1 != null &&
                ReferenceEquals(__1, EmporiumEntry.Instance?.soldElement);
            __state = current = new Frame {
                Previous = current,
                Fast = __runOriginal && __1?.GetType() == typeof(GameGridInventory) &&
                    (sold || (__2 != null && ReferenceEquals(__2.childElement, __1))) &&
                    PerfCoordinator.Enabled(PerfCoordinator.Encode),
                Compact = sold && PerfCoordinator.Enabled(PerfCoordinator.SoldCompact)
            };
        }

        // ChildStorage reads childElement. EncodeNodes descends from that pointer
        // and uses each item's own parentInventory for slot references. Leave the
        // live grid, rendering hierarchy and original window in place.
        private static bool Attach(PixelWindow bag, PixelElement child)
        {
            var f = current;
            if (f != null && f.Fast && bag != null)
            {
                f.OldChild = bag.childElement;
                try
                {
                    ModReflect.Set(bag, "childElement", child);
                    f.Bag = bag;
                    return true;
                }
                catch (Exception) { f.Fast = false; }
            }
            return bag.Attach(child);
        }

        private static bool Reattach(PixelWindow original, PixelElement child)
        {
            return current?.Bag != null || original.Attach(child);
        }

        private static void Finalizer(Frame __state)
        {
            if (__state == null) return;
            current = __state.Previous;
            if (__state.Bag != null) ModReflect.Set(__state.Bag, "childElement", __state.OldChild);
        }

        private static string Serialize(object data)
        {
            if (current != null && current.Compact && data is SaveState state && state.saveItems.Count >= 17)
            {
                try
                {
                    string result = TagEncoding.Pack(state);
                    if (result != null) return result;
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogWarning(F5ForceSaveMod.LogPrefix + "using original sold data: " + e.Message);
                }
            }
            return JsonUtility.ToJson(data);
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            return PerfCoordinator.Convert(original, instructions, code =>
            {
                var attach = AccessTools.DeclaredMethod(typeof(PixelWindow), "Attach", new[] { typeof(PixelElement) });
                var encode = new Func<GraphNodeStorage, List<SaveItemNode>>(SaveManager.EncodeNodes).Method;
                var json = new Func<object, string>(JsonUtility.ToJson).Method;
                var calls = code.Where(c => c.Calls(attach) || c.Calls(encode) || c.Calls(json)).ToList();
                if (calls.Count != 4 || !calls[0].Calls(attach) || !calls[1].Calls(encode) ||
                    !calls[2].Calls(json) || !calls[3].Calls(attach)) return null;
                calls[0].opcode = calls[3].opcode = OpCodes.Call;
                calls[0].operand = new Func<PixelWindow, PixelElement, bool>(Attach).Method;
                calls[2].operand = new Func<object, string>(Serialize).Method;
                calls[3].operand = new Func<PixelWindow, PixelElement, bool>(Reattach).Method;
                return code;
            });
        }
    }

    // Cache only within this EncodeSaveItem invocation. Use the exact predicate
    // and order of SaveItemNode.OnBeforeSerialize, checked at installation.
    internal sealed class TagEncoding : IEqualityComparer<TagState>
    {
        [Serializable] private sealed class Keys { public List<string> keys; }
        [Serializable] private sealed class Values { public List<TagState> tags = null; }
        private const string Empty = "\"_keys\":[],\"_values\":[]";
        private static readonly bool KnownFields = AccessTools.GetDeclaredFields(typeof(TagState)).Count(f => !f.IsStatic) == 9;
        private readonly Dictionary<TagState, string> cache;
        private readonly StringBuilder full = new StringBuilder("{\"tags\":[");
        private readonly StringBuilder reduced = new StringBuilder("{\"tags\":[");

        private TagEncoding() { cache = new Dictionary<TagState, string>(this); }

        public bool Equals(TagState x, TagState y)
        {
            return x.identifier == y.identifier && x.identifierName == y.identifierName && x.valueString == y.valueString &&
                x.valueEnabled == y.valueEnabled && x.valueInt == y.valueInt && x.valueLong == y.valueLong &&
                x.valueBool == y.valueBool && BitConverter.SingleToInt32Bits(x.valueFloat) == BitConverter.SingleToInt32Bits(y.valueFloat) &&
                BitConverter.DoubleToInt64Bits(x.valueDouble) == BitConverter.DoubleToInt64Bits(y.valueDouble);
        }

        public int GetHashCode(TagState t)
        {
            return (t.identifier?.GetHashCode() ?? 0) ^ (t.valueString?.GetHashCode() ?? 0) ^ t.valueInt ^
                t.valueLong.GetHashCode() ^ t.valueDouble.GetHashCode() ^ t.valueFloat.GetHashCode();
        }

        private string Tag(TagState tag)
        {
            if (cache.TryGetValue(tag, out string text)) return text;
            // These are complete property/value pairs in Unity's output. Quoted
            // text inside a value has escaped quotation marks and cannot match.
            string raw = JsonUtility.ToJson(tag);
            text = raw.Replace(",\"valueInt\":0,", ",")
                .Replace(",\"valueFloat\":0.0,", ",").Replace(",\"valueLong\":0,", ",")
                .Replace(",\"valueDouble\":0.0,", ",").Replace(",\"valueBool\":false}", "}");
            if (cache.Count > 0) { full.Append(','); reduced.Append(','); }
            full.Append(raw);
            reduced.Append(text);
            cache.Add(tag, text);
            return text;
        }

        internal static string Pack(SaveState state)
        {
            if (!KnownFields) return null;
            var nodes = state.saveItems;
            // Only the freshly encoded nodes are touched, never a live item's tags.
            var states = nodes.Select(n => n.itemState).ToArray();
            var empty = new TagSystem();
            string skeleton;
            try
            {
                foreach (var node in nodes) node.itemState = empty;
                skeleton = JsonUtility.ToJson(state);
            }
            finally
            {
                for (int i = 0; i < nodes.Count; i++) nodes[i].itemState = states[i];
            }

            var encoder = new TagEncoding();
            var output = new StringBuilder(skeleton.Length);
            var keys = new Keys { keys = new List<string>() };
            var values = new List<TagState>();
            int start = 0;
            foreach (var node in nodes)
            {
                int at = skeleton.IndexOf(Empty, start, StringComparison.Ordinal);
                if (at < 0) return null;
                output.Append(skeleton, start, at - start);
                start = at + Empty.Length;
                keys.keys.Clear();
                values.Clear();
                foreach (var pair in node.itemState.dict)
                {
                    var v = pair.Value;
                    if (v?.GetType() != typeof(TagState)) return null;
                    if (!v.valueEnabled && v.valueInt == 0 && v.valueLong == 0 && v.valueFloat == 0f &&
                        v.valueDouble == 0d && !v.valueBool && string.IsNullOrEmpty(v.GetString())) continue;
                    keys.keys.Add(pair.Key);
                    values.Add(v);
                }
                string names = JsonUtility.ToJson(keys);
                if (!names.StartsWith("{\"keys\":[", StringComparison.Ordinal) || !names.EndsWith("]}", StringComparison.Ordinal)) return null;
                output.Append("\"_keys\":").Append(names, 8, names.Length - 9).Append(",\"_values\":[");
                for (int j = 0; j < values.Count; j++)
                {
                    if (j != 0) output.Append(',');
                    output.Append(encoder.Tag(values[j]));
                }
                output.Append(']');
            }
            if (skeleton.IndexOf(Empty, start, StringComparison.Ordinal) >= 0) return null;
            // Compare both representations after the same native parse, including
            // the exact float and double bits. An unsupported layout uses ToJson.
            var original = JsonUtility.FromJson<Values>(encoder.full.Append("]}").ToString());
            var compact = JsonUtility.FromJson<Values>(encoder.reduced.Append("]}").ToString());
            if (original.tags.Count != encoder.cache.Count || !original.tags.SequenceEqual(compact.tags, encoder)) return null;
            return output.Append(skeleton, start, skeleton.Length - start).ToString();
        }
    }
}
