using System;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace PetitPlanetMap
{
    // .NET Framework 4.8 不含 System.Text.Json，这里用系统自带的 JavaScriptSerializer
    // 做一层最小封装，保持原先读取配置/目录/接口响应的用法。
    internal static class Json
    {
        private static readonly JavaScriptSerializer Ser = new JavaScriptSerializer
        {
            MaxJsonLength = int.MaxValue,
            RecursionLimit = 100
        };

        public static Dictionary<string, object> Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return new Dictionary<string, object>();
            return Ser.DeserializeObject(text) as Dictionary<string, object>;
        }

        public static T Deserialize<T>(string text)
        {
            return Ser.Deserialize<T>(text);
        }

        public static string Stringify(object value)
        {
            return Ser.Serialize(value);
        }

        public static bool TryGet(object node, string name, out object value)
        {
            value = null;
            var dict = node as Dictionary<string, object>;
            return dict != null && dict.TryGetValue(name, out value);
        }

        public static string GetString(object node, string name)
        {
            object v;
            if (TryGet(node, name, out v) && v is string) return (string)v;
            return null;
        }

        public static string GetScalar(object node, string name)
        {
            object v;
            if (!TryGet(node, name, out v) || v == null) return null;
            if (v is string) return (string)v;
            var c = v as IConvertible;
            if (c != null) return c.ToString(CultureInfo.InvariantCulture);
            return null;
        }

        public static bool GetBool(object node, string name)
        {
            object v;
            return TryGet(node, name, out v) && v is bool && (bool)v;
        }

        public static double GetDouble(object node, string name, double def)
        {
            object v;
            if (!TryGet(node, name, out v) || v == null) return def;
            try
            {
                if (v is string) return double.Parse((string)v, CultureInfo.InvariantCulture);
                if (v is bool) return def;
                return Convert.ToDouble(v, CultureInfo.InvariantCulture);
            }
            catch
            {
                return def;
            }
        }

        public static int GetInt(object node, string name, int def = 0)
        {
            object v;
            if (!TryGet(node, name, out v) || v == null) return def;
            try
            {
                if (v is string) return int.Parse((string)v, CultureInfo.InvariantCulture);
                if (v is bool) return def;
                return Convert.ToInt32(v, CultureInfo.InvariantCulture);
            }
            catch
            {
                return def;
            }
        }

        public static Dictionary<string, object> GetObject(object node, string name)
        {
            object v;
            if (TryGet(node, name, out v)) return v as Dictionary<string, object>;
            return null;
        }

        public static object[] GetArray(object node, string name)
        {
            object v;
            if (TryGet(node, name, out v)) return v as object[];
            return null;
        }
    }
}
