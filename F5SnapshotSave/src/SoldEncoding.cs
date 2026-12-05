using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace F5SnapshotSave
{
    internal sealed class Wire
    {
        private readonly string source;
        private readonly Func<string, string, bool> verify;
        private readonly List<string> output = new List<string>();
        private readonly Dictionary<string, string> tags = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly HashSet<string> verifiedShapes;
        private readonly char[] shapeBuffer = new char[2 * Names.Length];
        private readonly List<Block> keyBlocks = new List<Block>(), valueBlocks = new List<Block>();
        // Up to 128 Mi UTF-16 units of input, 64 Ki output fragments and 512 MiB
        // of conservative UTF-16 output and cache charges per compaction.
        internal const int MaxInputChars = 128 * 1024 * 1024;
        private const int MaxPieces = 65536, MaxArrayChars = 1024 * 1024, MaxArrayEntries = 8192;
        private const long MaxTemporaryBytes = 512L * 1024 * 1024;
        private int p, retained;
        private long temporaryBytes;
        private readonly long temporaryLimit;
        private void Charge(int characters)
        {
            temporaryBytes = checked(temporaryBytes + 6L * characters + 96L);
            if (temporaryBytes > temporaryLimit) throw new FormatException("sold data staging budget");
        }
        private const int MaxBlock = 32768, MaxBlocks = 32, MaxTag = 4096;
        private const int MaxCachedTags = 2048, MaxVerifiedShapes = 512;
        private static readonly string[] Names =
        {
            "\"<identifier>k__BackingField\"",
            "\"<identifierName>k__BackingField\"",
            "\"valueEnabled\"",
            "\"internalValueString\"",
            "\"valueInt\"",
            "\"valueFloat\"",
            "\"valueLong\"",
            "\"valueDouble\"",
            "\"valueBool\""
        };
        private struct Block
        {
            public int Start, Length, Count;
            public string Replacement;
        }

        public Wire(string text, Func<string, string, bool> check) : this(text, check, MaxTemporaryBytes) {}
        internal Wire(string text, Func<string, string, bool> check, long temporaryLimit)
        {
            this.temporaryLimit = temporaryLimit;
            source = text;
            verify = check;
            if (SoldEncoding.UsesNativeVerifier(check))
                verifiedShapes = new HashSet<string>(StringComparer.Ordinal);
        }

        public static bool Native(string a, string b)
        {
            TagState left = Read(a), right = Read(b);
            return left != null && right != null && left.identifier == right.identifier && left.identifierName == right.identifierName && left.valueString == right.valueString && left.valueEnabled == right.valueEnabled && left.valueInt == right.valueInt && left.valueLong == right.valueLong && left.valueBool == right.valueBool && BitConverter.ToInt32(BitConverter.GetBytes(left.valueFloat), 0) == BitConverter.ToInt32(BitConverter.GetBytes(right.valueFloat), 0) && BitConverter.DoubleToInt64Bits(left.valueDouble) == BitConverter.DoubleToInt64Bits(right.valueDouble) && string.Equals(JsonUtility.ToJson(left), JsonUtility.ToJson(right), StringComparison.Ordinal);
        }

        private static TagState Read(string raw)
        {
            var state = JsonUtility.FromJson<SaveState>("{\"saveItems\":[{\"_keys\":[\"probe\"],\"_values\":[" + raw + "]}]}");
            var node = state.saveItems[0];
            node.OnAfterDeserialize();
            return node.itemState.dict["probe"];
        }

        public string Run()
        {
            try
            {
                if (source == null || source.Length > MaxInputChars || verify == null) return source;
                p = retained = 0;
                temporaryBytes = 0;
                output.Clear();
                tags.Clear();
                keyBlocks.Clear();
                valueBlocks.Clear();
                verifiedShapes?.Clear();
                Need('{');
                Literal("\"saveItems\"");
                Need(':');
                Need('[');
                if (!Eat(']'))
                {
                    do
                    {
                        Node();
                    }
                    while (Eat(','));
                    Need(']');
                }

                Need('}');
                if (p != source.Length || output.Count == 0)
                    return source;
                Charge(source.Length - retained);
                output.Add(source.Substring(retained));
                return string.Concat(output.ToArray());
            }
            catch (Exception)
            {
                return source;
            }
        }

        private void Node()
        {
            Need('{');
            int keys = -1, values = -1;
            do
            {
                int start = p;
                StringToken();
                int length = p - start;
                if (source.IndexOf('\\', start, length) >= 0)
                    throw new FormatException();
                Need(':');
                if (Equal(source, start, length, "\"_keys\""))
                {
                    if (keys >= 0)
                        throw new FormatException();
                    keys = ArrayBlock(true);
                }
                else if (Equal(source, start, length, "\"_values\""))
                {
                    if (values >= 0)
                        throw new FormatException();
                    values = ArrayBlock(false);
                }
                else
                    Value(0);
            }
            while (Eat(','));
            Need('}');
            if (keys < 0 || keys != values)
                throw new FormatException();
        }

        private int ArrayBlock(bool keys)
        {
            var blocks = keys ? keyBlocks : valueBlocks;
            int start = p;
            foreach (var previous in blocks)
            {
                if (previous.Length > source.Length - p || source[p + previous.Length - 1] != ']' ||
                    string.CompareOrdinal(source, p, source, previous.Start, previous.Length) != 0)
                    continue;
                p += previous.Length;
                if (previous.Replacement != null)
                    Splice(start, previous.Replacement);
                return previous.Count;
            }

            Need('[');
            int count = 0, last = start;
            StringBuilder changes = null;
            HashSet<string> uniqueKeys = keys ? new HashSet<string>(StringComparer.Ordinal) : null;
            if (!Eat(']'))
            {
                do
                {
                    if (count >= MaxArrayEntries || p - start > MaxArrayChars) throw new FormatException();
                    if (keys)
                    {
                        int member = p;
                        StringToken();
                        if (p - start > MaxArrayChars) throw new FormatException();
                        string k = source.Substring(member, p - member);
                        // Noncanonical escapes in keys could represent the same decoded name. Preserve the whole input.
                        if (k.IndexOf('\\') >= 0 || !uniqueKeys.Add(k))
                            throw new FormatException();
                    }
                    else
                    {
                        int member = p;
                        string raw = ReadTag();
                        string shorter;
                        if (!tags.TryGetValue(raw, out shorter))
                        {
                            string shape;
                            shorter = Reduce(raw, out shape);
                            if (verifiedShapes == null || !verifiedShapes.Contains(shape))
                            {
                                if (!verify(raw, shorter ?? raw)) throw new FormatException();
                                if (verifiedShapes != null && verifiedShapes.Count < MaxVerifiedShapes)
                                {
                                    Charge(shape.Length);
                                    verifiedShapes.Add(shape);
                                }
                            }
                            if (tags.Count < MaxCachedTags)
                            {
                                Charge(raw.Length + (shorter == null ? 0 : shorter.Length));
                                tags.Add(raw, shorter);
                            }
                        }

                        if (shorter != null)
                        {
                            if (changes == null)
                                changes = new StringBuilder();
                            changes.Append(source, last, member - last).Append(shorter);
                            last = p;
                        }
                    }

                    ++count;
                }
                while (Eat(','));
                Need(']');
            }

            if (p - start > MaxArrayChars) throw new FormatException();
            string replacement = changes == null ? null : changes.Append(source, last, p - last).ToString();
            if (replacement != null)
                Splice(start, replacement);
            if (blocks.Count < MaxBlocks && p - start <= MaxBlock)
                blocks.Add(new Block { Start = start, Length = p - start, Count = count, Replacement = replacement });
            return count;
        }

        private void Splice(int start, string replacement)
        {
            if (output.Count + 3 > MaxPieces) throw new FormatException("sold output fragments");
            Charge(checked(start - retained + replacement.Length));
            output.Add(source.Substring(retained, start - retained));
            output.Add(replacement);
            retained = p;
        }

        // Locate the bounded raw object for the exact-cache lookup. A miss must pass
        // the complete field and scalar grammar in Reduce before any result is reused.
        private string ReadTag()
        {
            int start = p;
            int end = p + Math.Min(MaxTag, source.Length - p);
            Need('{');
            bool quoted = false;
            while (p < end)
            {
                char c = source[p++];
                if (quoted && c == '\\')
                {
                    if (p == end) break;
                    ++p;
                }
                else if (c == '"') quoted = !quoted;
                else if (!quoted)
                {
                    if (c == '}') return source.Substring(start, p - start);
                    if (c == '{' || c == '[') break;
                }
            }
            throw new FormatException();
        }

        private string Reduce(string tag, out string shape)
        {
            int pos = 0, mask = 0, kept = 0, shapeLength = 0;
            if (tag.Length < 2 || tag[pos++] != '{') throw new FormatException();
            StringBuilder result = null;
            if (tag[pos] != '}')
            {
                while (true)
                {
                    int property = pos;
                    pos = StringEnd(tag, pos);
                    int id = 0;
                    while (id < Names.Length && !Equal(tag, property, pos - property, Names[id])) id++;
                    if (id == Names.Length || (mask & (1 << id)) != 0) throw new FormatException();
                    mask |= 1 << id;
                    if (pos >= tag.Length || tag[pos++] != ':') throw new FormatException();
                    int value = pos;
                    pos = ScalarEnd(tag, pos);
                    char kind = FieldCode(tag, id, value, pos - value);
                    shapeBuffer[shapeLength++] = (char)('0' + id);
                    shapeBuffer[shapeLength++] = kind;
                    if (kind == 'z' || kind == 'd' || kind == 'f')
                    {
                        if (result == null)
                        {
                            result = new StringBuilder(tag.Length);
                            result.Append(tag, 0, kept == 0 ? 1 : property - 1);
                        }
                    }
                    else
                    {
                        if (result != null)
                        {
                            if (kept != 0) result.Append(',');
                            result.Append(tag, property, pos - property);
                        }
                        kept++;
                    }
                    if (pos >= tag.Length) throw new FormatException();
                    if (tag[pos] == '}') break;
                    if (tag[pos++] != ',') throw new FormatException();
                }
            }
            if (pos != tag.Length - 1 || tag[pos] != '}') throw new FormatException();
            shape = new string(shapeBuffer, 0, shapeLength);
            return result == null ? null : result.Append('}').ToString();
        }

        // Lowercase codes identify the exact omitted literal. Uppercase codes
        // describe a retained scalar whose complete source slice is copied.
        private static char FieldCode(string tag, int id, int value, int length)
        {
            if (id >= 4 && id <= 7 && length == 1 && tag[value] == '0') return 'z';
            if ((id == 5 || id == 7) && Equal(tag, value, length, "0.0")) return 'd';
            if (id == 8 && Equal(tag, value, length, "false")) return 'f';
            switch (tag[value])
            {
                case '"': return 'S';
                case 't': case 'f': return 'B';
                case 'n': return 'U';
                default: return 'N';
            }
        }

        private static bool Equal(string text, int start, int length, string token)
        {
            return length == token.Length && string.CompareOrdinal(text, start, token, 0, length) == 0;
        }

        private bool Eat(char c)
        {
            if (p >= source.Length || source[p] != c)
                return false;
            ++p;
            return true;
        }

        private void Need(char c)
        {
            if (!Eat(c))
                throw new FormatException();
        }

        private void Literal(string token)
        {
            if (source.Length - p < token.Length || !Equal(source, p, token.Length, token))
                throw new FormatException();
            p += token.Length;
        }

        private static bool Digit(char c)
        {
            return c >= '0' && c <= '9';
        }

        private void StringToken() { p = StringEnd(source, p); }

        private static int StringEnd(string text, int pos)
        {
            if (pos >= text.Length || text[pos++] != '"') throw new FormatException();
            while (pos < text.Length)
            {
                char c = text[pos++];
                if (c == '"') return pos;
                if (c < ' ') throw new FormatException();
                if (c != '\\') continue;
                if (pos == text.Length) throw new FormatException();
                c = text[pos++];
                if (c != 'u')
                {
                    if ("\"\\/bfnrt".IndexOf(c) < 0) throw new FormatException();
                    continue;
                }
                if (text.Length - pos < 4) throw new FormatException();
                for (int j = 0; j < 4; ++j)
                {
                    c = text[pos++];
                    if (!Digit(c) && (c < 'a' || c > 'f') && (c < 'A' || c > 'F')) throw new FormatException();
                }
            }
            throw new FormatException();
        }

        private static int DigitsEnd(string text, int pos)
        {
            int start = pos;
            while (pos < text.Length && Digit(text[pos])) pos++;
            if (pos == start) throw new FormatException();
            return pos;
        }

        private static int ScalarEnd(string text, int pos)
        {
            if (pos >= text.Length) throw new FormatException();
            char c = text[pos];
            if (c == '"') return StringEnd(text, pos);
            string literal = c == 't' ? "true" : c == 'f' ? "false" : c == 'n' ? "null" : null;
            if (literal != null)
            {
                if (text.Length - pos < literal.Length || !Equal(text, pos, literal.Length, literal)) throw new FormatException();
                return pos + literal.Length;
            }
            if (c == '-') pos++;
            if (pos < text.Length && text[pos] == '0') pos++;
            else pos = DigitsEnd(text, pos);
            if (pos < text.Length && text[pos] == '.') pos = DigitsEnd(text, pos + 1);
            if (pos < text.Length && (text[pos] == 'e' || text[pos] == 'E'))
            {
                pos++;
                if (pos < text.Length && (text[pos] == '+' || text[pos] == '-')) pos++;
                pos = DigitsEnd(text, pos);
            }
            return pos;
        }

        private void Value(int depth)
        {
            if (depth > 64)
                throw new FormatException();
            if (Eat('{'))
            {
                if (!Eat('}'))
                {
                    do
                    {
                        StringToken();
                        Need(':');
                        Value(depth + 1);
                    }
                    while (Eat(','));
                    Need('}');
                }

                return;
            }

            if (Eat('['))
            {
                if (!Eat(']'))
                {
                    do
                    {
                        Value(depth + 1);
                    }
                    while (Eat(','));
                    Need(']');
                }

                return;
            }

            p = ScalarEnd(source, p);
        }
    }

    internal static class SoldEncoding
    {
        private static readonly Func<string, string, bool> NativeVerify = Wire.Native;

        internal static bool UsesNativeVerifier(Func<string, string, bool> check)
        {
            return ReferenceEquals(check, NativeVerify);
        }

        private static void Prefix(string __0, PixelElement __1, bool __runOriginal, out bool __state)
        {
            __state = false;
            if (!__runOriginal || __0 != "sold_save_bag" || __1 == null)
                return;
            var entry = EmporiumEntry.Instance;
            __state = entry != null && ReferenceEquals(__1, entry.soldElement) && PerfCoordinator.Begin(PerfCoordinator.SoldCompact);
        }

        private static void Postfix(bool __runOriginal, bool __state, ref string __result)
        {
            if (__runOriginal && __state)
                __result = Compact(__result, NativeVerify);
        }

        internal static string Compact(string original, Func<string, string, bool> verify)
        {
            if (original == null || original.Length < 65536)
                return original;
            if (original.Length > Wire.MaxInputChars) return original;
            try { return new Wire(original, verify).Run(); }
            catch (Exception) { return original; }
        }
    }
}
