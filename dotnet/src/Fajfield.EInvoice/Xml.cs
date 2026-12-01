using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Fajfield.EInvoice
{
    /// <summary>A tiny indented XML writer, enough for UBL. Empty values are left out.</summary>
    public sealed class XmlOut
    {
        readonly StringBuilder sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
        int depth;
        static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        static string Attrs(IEnumerable<KeyValuePair<string, string>> a) =>
            a == null ? "" : string.Concat(a.Where(x => !string.IsNullOrEmpty(x.Value)).Select(x => $" {x.Key}=\"{Esc(x.Value)}\""));
        string Pad => new string(' ', depth * 2);
        public XmlOut Open(string name, params (string, string)[] a) { sb.Append(Pad).Append('<').Append(name).Append(Attrs(a.Select(x => new KeyValuePair<string, string>(x.Item1, x.Item2)))).Append(">\n"); depth++; return this; }
        public XmlOut Close(string name) { depth--; sb.Append(Pad).Append("</").Append(name).Append(">\n"); return this; }
        public XmlOut El(string name, string value, params (string, string)[] a)
        {
            if (string.IsNullOrEmpty(value)) return this;
            sb.Append(Pad).Append('<').Append(name).Append(Attrs(a.Select(x => new KeyValuePair<string, string>(x.Item1, x.Item2)))).Append('>').Append(Esc(value)).Append("</").Append(name).Append(">\n");
            return this;
        }
        public XmlOut Group(string name, Action body, bool when = true) { if (!when) return this; Open(name); body(); return Close(name); }
        public override string ToString() => sb.ToString();
    }

    /// <summary>Namespace-agnostic lookups on parsed XML.</summary>
    internal static class X
    {
        public static XElement Find(XElement n, params string[] path)
        {
            var cur = n;
            foreach (var p in path) { if (cur == null) return null; cur = cur.Elements().FirstOrDefault(e => e.Name.LocalName == p); }
            return cur;
        }
        public static List<XElement> All(XElement n, string name) => n == null ? new List<XElement>() : n.Elements().Where(e => e.Name.LocalName == name).ToList();
        public static string Text(XElement n, params string[] path) { var f = Find(n, path); return f?.Value.Trim(); }
        public static string Attr(XElement n, string name) => n?.Attribute(name)?.Value;
    }
}
