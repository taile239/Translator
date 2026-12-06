using System;
using System.Collections;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace Translator.Core
{
    /// <summary>
    /// Minimal JSON helpers over JavaScriptSerializer (System.Web.Extensions, part of .NET Framework).
    /// Objects are Dictionary&lt;string, object&gt;, arrays are object[] / ArrayList.
    /// </summary>
    internal static class Json
    {
        public static string Serialize(object value)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = int.MaxValue;
            return serializer.Serialize(value);
        }

        /// <summary>Parses JSON; returns null when the text is not valid JSON.</summary>
        public static object Parse(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return null;
            }
            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = int.MaxValue;
                return serializer.DeserializeObject(json);
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        /// <summary>Returns obj[name] when obj is a JSON object, else null.</summary>
        public static object Get(object obj, string name)
        {
            IDictionary<string, object> dictionary = obj as IDictionary<string, object>;
            object value;
            if (dictionary != null && dictionary.TryGetValue(name, out value))
            {
                return value;
            }
            return null;
        }

        /// <summary>Follows a path of property names, e.g. Path(root, "error", "message").</summary>
        public static object Path(object obj, params string[] names)
        {
            object current = obj;
            foreach (string name in names)
            {
                current = Get(current, name);
                if (current == null)
                {
                    return null;
                }
            }
            return current;
        }

        public static string GetString(object obj, string name)
        {
            return Get(obj, name) as string;
        }

        /// <summary>Returns the items when value is a JSON array, else an empty list.</summary>
        public static IEnumerable<object> Items(object value)
        {
            IEnumerable list = value as IEnumerable;
            if (list == null || value is string || value is IDictionary)
            {
                yield break;
            }
            foreach (object item in list)
            {
                yield return item;
            }
        }

        /// <summary>A JSON object literal: Obj("a", 1, "b", "x").</summary>
        public static Dictionary<string, object> Obj(params object[] keyValues)
        {
            Dictionary<string, object> result = new Dictionary<string, object>();
            for (int i = 0; i + 1 < keyValues.Length; i += 2)
            {
                result[(string)keyValues[i]] = keyValues[i + 1];
            }
            return result;
        }
    }
}
