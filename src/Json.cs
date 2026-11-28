// Small JSON helpers over the JavaScriptSerializer built into .NET Framework.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace FmDxAccessible
{
    static class Json
    {
        static JavaScriptSerializer NewSerializer() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 };

        public static object Parse(string s) => NewSerializer().DeserializeObject(s);

        public static Dictionary<string, object> ParseObject(string s) => Parse(s) as Dictionary<string, object>;

        public static string Serialize(object o) => NewSerializer().Serialize(o);

        public static object Get(this Dictionary<string, object> d, string key)
        {
            if (d == null) return null;
            return d.TryGetValue(key, out var v) ? v : null;
        }

        public static Dictionary<string, object> Obj(this Dictionary<string, object> d, string key) => d.Get(key) as Dictionary<string, object>;

        public static IList Arr(this Dictionary<string, object> d, string key) => d.Get(key) as IList;

        public static string Str(this Dictionary<string, object> d, string key) => ToStr(d.Get(key));

        public static string ToStr(object v)
        {
            if (v == null) return "";
            if (v is string s) return s;
            if (v is bool b) return b ? "true" : "false";
            if (v is IFormattable f) return f.ToString(null, CultureInfo.InvariantCulture);
            return v.ToString();
        }

        // JS-style number conversion: null/"" -> null, "98.5" -> 98.5, true -> 1.
        public static double? Num(this Dictionary<string, object> d, string key) => ToNum(d.Get(key));

        public static double? ToNum(object v)
        {
            switch (v)
            {
                case null: return null;
                case bool b: return b ? 1 : 0;
                case int i: return i;
                case long l: return l;
                case decimal m: return (double)m;
                case double x: return x;
                case float x: return x;
                case string s:
                    if (s.Trim() == "") return null;
                    return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : (double?)null;
                default: return null;
            }
        }

        // JS truthiness for the flags the server sends as 0/1, "0"/"1", true/false.
        public static bool Truthy(this Dictionary<string, object> d, string key) => IsTruthy(d.Get(key));

        public static bool IsTruthy(object v)
        {
            switch (v)
            {
                case null: return false;
                case bool b: return b;
                case string s: return s != "" && s != "0" && s != "false";
                default:
                    var n = ToNum(v);
                    return n.HasValue && n.Value != 0;
            }
        }
    }
}
