using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using Newtonsoft.Json;
using Entry = System.Collections.Generic.KeyValuePair<string, string>;

namespace JsonXmlDiff
{
    public static class Differ
    {
        /// <exception cref="FormatException">Empty input, parse failure, or JSON-vs-XML mismatch.</exception>
        public static DiffResult Compare(string left, string right, bool keysOnly)
        {
            var l = Load(left, "Left", keysOnly);
            var r = Load(right, "Right", keysOnly);
            if (Flatten.IsXml(left) != Flatten.IsXml(right))
                throw new FormatException("Left and right are different formats (one JSON, one XML).");

            var lm = l.ToDictionary(e => e.Key, e => e.Value);
            var rm = r.ToDictionary(e => e.Key, e => e.Value);
            var rows = MergeOrder(l, r).Select(path => new DiffRow(path, Get(lm, path), Get(rm, path)));
            return new DiffResult(rows, keysOnly);
        }

        // With keysOnly the values are blanked, so every shared key compares equal.
        static List<Entry> Load(string text, string side, bool keysOnly)
        {
            if (string.IsNullOrWhiteSpace(text)) throw new FormatException(side + " side is empty.");
            try
            {
                var entries = Flatten.Parse(text);
                return (keysOnly ? entries.Select(e => new Entry(e.Key, "")) : entries).ToList();
            }
            catch (Exception ex) when (ex is JsonException || ex is XmlException)
            {
                throw new FormatException(side + ": " + ex.Message, ex);
            }
        }

        // Left order; right-only paths slot in after their predecessor on the right.
        static List<string> MergeOrder(List<Entry> left, List<Entry> right)
        {
            var order = left.Select(e => e.Key).ToList();
            var known = new HashSet<string>(order);
            int pos = 0;
            foreach (var e in right)
            {
                if (known.Add(e.Key)) order.Insert(pos++, e.Key);
                else pos = order.IndexOf(e.Key) + 1;
            }
            return order;
        }

        static string Get(Dictionary<string, string> map, string path)
        {
            string value;
            return map.TryGetValue(path, out value) ? value : null;
        }
    }
}
