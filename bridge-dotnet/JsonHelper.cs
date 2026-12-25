using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Civil3DMcpBridge
{
    internal static class JsonHelper
    {
        private static JavaScriptSerializer CreateSerializer()
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = int.MaxValue;
            serializer.RecursionLimit = 128;
            return serializer;
        }

        public static string Serialize(object obj)
        {
            object sanitized = SanitizeValue(obj);
            return CreateSerializer().Serialize(sanitized);
        }

        public static Dictionary<string, object> DeserializeDict(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return new Dictionary<string, object>();
            }
            object parsed = CreateSerializer().DeserializeObject(json);
            Dictionary<string, object> dict = parsed as Dictionary<string, object>;
            if (dict == null)
            {
                throw new ArgumentException("JSON root must be an object.");
            }
            return dict;
        }

        private static object SanitizeValue(object value)
        {
            if (value == null)
            {
                return null;
            }
            if (value is double)
            {
                double d = (double)value;
                if (double.IsNaN(d) || double.IsInfinity(d))
                {
                    return null;
                }
                return d;
            }
            if (value is float)
            {
                float f = (float)value;
                if (float.IsNaN(f) || float.IsInfinity(f))
                {
                    return null;
                }
                return f;
            }
            IDictionary dict = value as IDictionary;
            if (dict != null)
            {
                Dictionary<string, object> cleanDict = new Dictionary<string, object>();
                foreach (DictionaryEntry entry in dict)
                {
                    string key = entry.Key == null ? "" : entry.Key.ToString();
                    cleanDict[key] = SanitizeValue(entry.Value);
                }
                return cleanDict;
            }
            if (!(value is string))
            {
                IEnumerable list = value as IEnumerable;
                if (list != null)
                {
                    List<object> cleanList = new List<object>();
                    foreach (object item in list)
                    {
                        cleanList.Add(SanitizeValue(item));
                    }
                    return cleanList;
                }
            }
            return value;
        }

        public static object SafeDouble(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return null;
            }
            return value;
        }

        public static string GetString(Dictionary<string, object> dict, string key, string defaultValue)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
            {
                return defaultValue;
            }
            return Convert.ToString(dict[key], CultureInfo.InvariantCulture);
        }

        public static string RequireString(Dictionary<string, object> dict, string key)
        {
            string val = GetString(dict, key, null);
            if (string.IsNullOrWhiteSpace(val))
            {
                throw new ArgumentException(string.Format("Missing required string parameter '{0}'.", key));
            }
            return val;
        }

        public static int GetInt(Dictionary<string, object> dict, string key, int defaultValue)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
            {
                return defaultValue;
            }
            return Convert.ToInt32(dict[key], CultureInfo.InvariantCulture);
        }

        public static double GetDouble(Dictionary<string, object> dict, string key, double defaultValue)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
            {
                return defaultValue;
            }
            return Convert.ToDouble(dict[key], CultureInfo.InvariantCulture);
        }

        public static double? GetNullableDouble(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
            {
                return null;
            }
            return Convert.ToDouble(dict[key], CultureInfo.InvariantCulture);
        }

        public static bool GetBool(Dictionary<string, object> dict, string key, bool defaultValue)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
            {
                return defaultValue;
            }
            return Convert.ToBoolean(dict[key], CultureInfo.InvariantCulture);
        }

        public static Dictionary<string, object> GetDict(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
            {
                return null;
            }
            return dict[key] as Dictionary<string, object>;
        }

        public static List<object> GetList(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
            {
                return null;
            }
            object raw = dict[key];
            object[] arr = raw as object[];
            if (arr != null)
            {
                return new List<object>(arr);
            }
            ArrayList al = raw as ArrayList;
            if (al != null)
            {
                List<object> res = new List<object>();
                foreach (object item in al)
                {
                    res.Add(item);
                }
                return res;
            }
            List<object> list = raw as List<object>;
            if (list != null)
            {
                return list;
            }
            return null;
        }

        public static List<string> GetStringList(Dictionary<string, object> dict, string key)
        {
            List<object> items = GetList(dict, key);
            if (items == null)
            {
                return null;
            }
            List<string> result = new List<string>();
            foreach (object item in items)
            {
                if (item != null)
                {
                    result.Add(Convert.ToString(item, CultureInfo.InvariantCulture));
                }
            }
            return result;
        }

        public static Point3d ParsePoint3d(object raw, double defaultZ)
        {
            if (raw == null)
            {
                throw new ArgumentException("Point value cannot be null.");
            }
            Dictionary<string, object> d = raw as Dictionary<string, object>;
            if (d != null)
            {
                double x = GetDouble(d, "x", GetDouble(d, "X", GetDouble(d, "easting", 0.0)));
                double y = GetDouble(d, "y", GetDouble(d, "Y", GetDouble(d, "northing", 0.0)));
                double z = GetDouble(d, "z", GetDouble(d, "Z", GetDouble(d, "elevation", defaultZ)));
                return new Point3d(x, y, z);
            }
            object[] arr = raw as object[];
            if (arr != null && arr.Length >= 2)
            {
                double x = Convert.ToDouble(arr[0], CultureInfo.InvariantCulture);
                double y = Convert.ToDouble(arr[1], CultureInfo.InvariantCulture);
                double z = arr.Length >= 3 ? Convert.ToDouble(arr[2], CultureInfo.InvariantCulture) : defaultZ;
                return new Point3d(x, y, z);
            }
            throw new ArgumentException("Invalid point format. Expected [x, y, z?] or {x, y, z?}.");
        }

        public static Point2d ParsePoint2d(object raw)
        {
            Point3d p = ParsePoint3d(raw, 0.0);
            return new Point2d(p.X, p.Y);
        }

        public static Dictionary<string, object> PointToDict(Point3d p)
        {
            return new Dictionary<string, object>
            {
                { "x", SafeDouble(p.X) },
                { "y", SafeDouble(p.Y) },
                { "z", SafeDouble(p.Z) }
            };
        }

        public static Dictionary<string, object> Point2dToDict(Point2d p)
        {
            return new Dictionary<string, object>
            {
                { "x", SafeDouble(p.X) },
                { "y", SafeDouble(p.Y) }
            };
        }

        public static bool TryParseHandle(Database db, string handleHex, out ObjectId id)
        {
            id = ObjectId.Null;
            if (db == null || string.IsNullOrWhiteSpace(handleHex))
            {
                return false;
            }
            try
            {
                string trimmed = handleHex.Trim();
                if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    trimmed = trimmed.Substring(2);
                }
                long value = Convert.ToInt64(trimmed, 16);
                Handle h = new Handle(value);
                return db.TryGetObjectId(h, out id) && !id.IsNull && !id.IsErased;
            }
            catch
            {
                return false;
            }
        }
    }
}
