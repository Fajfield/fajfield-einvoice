using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;

namespace Fajfield.EInvoice
{
    /// <summary>Minimal JSON reader/writer mapping camelCase JSON to the model classes. No dependencies.</summary>
    public static class JsonMap
    {
        public static T FromJson<T>(string json) where T : new() => (T)To(typeof(T), Read(json));
        /// <summary>Parses JSON into dictionaries, lists, strings, doubles, bools and nulls.</summary>
        public static object ReadRaw(string json) => Read(json);
        public static string ToJson(object o) { var sb = new StringBuilder(); W(sb, o, 0); return sb.ToString(); }

        static string Camel(string n) => char.ToLowerInvariant(n[0]) + n.Substring(1);

        static object To(Type t, object v)
        {
            var u = Nullable.GetUnderlyingType(t) ?? t;
            if (v == null) return null;
            if (u == typeof(string)) return v is string s ? s : Convert.ToString(v, CultureInfo.InvariantCulture);
            if (u == typeof(double)) return v is double d ? d : double.Parse(Convert.ToString(v, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            if (u == typeof(bool)) return v is bool b && b;
            if (u.IsGenericType && u.GetGenericTypeDefinition() == typeof(List<>))
            {
                var list = (IList)Activator.CreateInstance(u);
                foreach (var x in (List<object>)v) list.Add(To(u.GetGenericArguments()[0], x));
                return list;
            }
            if (u == typeof(object)) return v;
            var o = Activator.CreateInstance(u);
            var d2 = v as Dictionary<string, object>;
            if (d2 == null) throw new FormatException($"Expected an object for {u.Name}.");
            foreach (var p in u.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite))
                if (d2.TryGetValue(Camel(p.Name), out var x)) p.SetValue(o, To(p.PropertyType, x));
            return o;
        }

        static void W(StringBuilder sb, object v, int depth)
        {
            if (depth > 64) throw new ArgumentException("Data is nested too deeply (or refers to itself).");
            switch (v)
            {
                case DateTime dt: WriteString(sb, dt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)); return;
                case Enum en: WriteString(sb, en.ToString().ToLowerInvariant()); return;
                case long lg: sb.Append(lg.ToString(CultureInfo.InvariantCulture)); return;
                case float fl: sb.Append(Num.G(fl)); return;
                case decimal de: sb.Append(de.ToString(CultureInfo.InvariantCulture)); return;
                case null: sb.Append("null"); return;
                case string s: WriteString(sb, s); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case double d: sb.Append(Num.G(d)); return;
                case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); return;
                case IDictionary dict:
                    sb.Append('{'); var f = true;
                    foreach (DictionaryEntry kv in dict) { if (kv.Value == null) continue; if (!f) sb.Append(','); f = false; WriteString(sb, (string)kv.Key); sb.Append(':'); W(sb, kv.Value, depth + 1); }
                    sb.Append('}'); return;
                case IEnumerable list:
                    sb.Append('['); var n = 0;
                    foreach (var x in list) { if (n++ > 0) sb.Append(','); W(sb, x, depth + 1); }
                    sb.Append(']'); return;
            }
            sb.Append('{'); var first = true;
            foreach (var p in v.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.GetIndexParameters().Length == 0))
            {
                var x = p.GetValue(v, null);
                if (x == null || (x is bool bb && !bb && p.DeclaringType == typeof(TransactionFlags))) continue;
                if (!first) sb.Append(','); first = false;
                WriteString(sb, Camel(p.Name)); sb.Append(':'); W(sb, x, depth + 1);
            }
            sb.Append('}');
        }

        internal static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture)); else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        /// <summary>Parses JSON into Dictionary&lt;string, object&gt;, List&lt;object&gt;, string, double, bool or null.</summary>
        internal static object Read(string s)
        {
            var i = 0;
            var v = ReadValue(s, ref i);
            return v;
        }

        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object ReadValue(string s, ref int i)
        {
            Ws(s, ref i);
            if (i >= s.Length) throw new FormatException("Unexpected end of JSON.");
            var c = s[i];
            if (c == '{')
            {
                var o = new Dictionary<string, object>(); i++; Ws(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return o; }
                while (true)
                {
                    Ws(s, ref i); var k = ReadString(s, ref i); Ws(s, ref i);
                    if (i >= s.Length || s[i] != ':') throw new FormatException("Expected ':' in JSON.");
                    i++; o[k] = ReadValue(s, ref i); Ws(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == '}') { i++; return o; }
                    throw new FormatException("Expected ',' or '}' in JSON.");
                }
            }
            if (c == '[')
            {
                var a = new List<object>(); i++; Ws(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return a; }
                while (true)
                {
                    a.Add(ReadValue(s, ref i)); Ws(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == ']') { i++; return a; }
                    throw new FormatException("Expected ',' or ']' in JSON.");
                }
            }
            if (c == '"') return ReadString(s, ref i);
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            var start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (start == i) throw new FormatException($"Unexpected '{c}' in JSON.");
            return double.Parse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        static string ReadString(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') throw new FormatException("Expected a string in JSON.");
            var sb = new StringBuilder(); i++;
            while (i < s.Length && s[i] != '"')
            {
                var c = s[i++];
                if (c != '\\') { sb.Append(c); continue; }
                var e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u': sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); i += 4; break;
                    default: sb.Append(e); break;
                }
            }
            i++;
            return sb.ToString();
        }
    }
}
