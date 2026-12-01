using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Entry = System.Collections.Generic.KeyValuePair<string, string>;

namespace JsonXmlDiff
{
    /// <summary>Turns a JSON or XML document into ordered (path, leaf value) entries.</summary>
    public static class Flatten
    {
        // Same-tag XML siblings are matched by the first of these attributes they carry
        // (<add key="X"/> in appSettings, <add name="X"/> in connectionStrings), else by position.
        static readonly string[] IdAttrs = { "key", "name", "id" };

        public static bool IsXml(string text) { return text.TrimStart().StartsWith("<"); }

        public static IEnumerable<Entry> Parse(string text)
        {
            if (IsXml(text))
            {
                var root = XDocument.Parse(text).Root;
                return Xml(root, "/" + root.Name.LocalName);
            }

            using (var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None })
            {
                var settings = new JsonLoadSettings { CommentHandling = CommentHandling.Ignore };
                return Json(JToken.Load(reader, settings), "$");
            }
        }

        // JSON: $.a.b[0].c = value. Strings keep their quotes, so "1" differs from 1.
        static IEnumerable<Entry> Json(JToken token, string path)
        {
            var obj = token as JObject;
            var arr = token as JArray;
            if (obj != null && obj.Count > 0)
                return obj.Properties().SelectMany(p => Json(p.Value, path + Member(p.Name)));
            if (arr != null && arr.Count > 0)
                return arr.SelectMany((child, i) => Json(child, path + "[" + i + "]"));
            return One(path, obj != null ? "{}" : arr != null ? "[]" : token.ToString(Formatting.None));
        }

        static string Member(string name)
        {
            return name.IndexOfAny(new[] { '.', '[', ']', ' ' }) >= 0 ? "['" + name + "']" : "." + name;
        }

        // XML: /root/section/add[@key='X']/@value
        static IEnumerable<Entry> Xml(XElement e, string path)
        {
            var attrs = e.Attributes().Where(a => !a.IsNamespaceDeclaration).ToList();
            var own = attrs.Select(a => new Entry(path + "/@" + a.Name.LocalName, a.Value));

            if (e.HasElements) return own.Concat(Children(e, path));

            string text = e.Value.Trim();
            return text.Length > 0 || attrs.Count == 0 ? own.Concat(One(path, text)) : own;
        }

        static IEnumerable<Entry> Children(XElement parent, string path)
        {
            foreach (var group in parent.Elements().GroupBy(c => c.Name.LocalName))
            {
                var siblings = group.ToList();
                var usedIds = new HashSet<string>();
                for (int i = 0; i < siblings.Count; i++)
                {
                    string segment = Segment(group.Key, siblings[i], i, siblings.Count, usedIds);
                    foreach (var entry in Xml(siblings[i], path + "/" + segment))
                        yield return entry;
                }
            }
        }

        static string Segment(string tag, XElement e, int index, int count, HashSet<string> usedIds)
        {
            var id = IdAttrs.Select(n => e.Attribute(n)).FirstOrDefault(a => a != null);
            if (id != null && usedIds.Add(id.Name.LocalName + "=" + id.Value))
                return tag + "[@" + id.Name.LocalName + "='" + id.Value + "']";
            return count > 1 ? tag + "[" + (index + 1) + "]" : tag;
        }

        static IEnumerable<Entry> One(string path, string value) { return new[] { new Entry(path, value) }; }
    }
}
