using System;
using System.Collections.Generic;
using System.Reflection;

namespace BadScoutWatcher.Detectors
{
    /// <summary>
    /// Cached reflection reads for PEAK members. Every read fails soft (returns the fallback), so a game
    /// update that renames a field makes a detector quieter instead of throwing or raising false flags.
    /// </summary>
    internal static class GameFields
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Dictionary<string, MemberInfo?> Cache = new Dictionary<string, MemberInfo?>();

        public static bool Alive(object? value)
        {
            if (value == null) return false;
            if (value is UnityEngine.Object unityObject && unityObject == null) return false;
            return true;
        }

        public static object? Get(object? target, string name)
        {
            if (target == null) return null;
            try
            {
                Type type = target.GetType();
                string key = type.FullName + "." + name;
                if (!Cache.TryGetValue(key, out MemberInfo? member))
                {
                    member = (MemberInfo?)type.GetField(name, Any) ?? type.GetProperty(name, Any);
                    Cache[key] = member;
                }
                if (member is FieldInfo field) return field.GetValue(target);
                if (member is PropertyInfo property && property.CanRead && property.GetIndexParameters().Length == 0)
                    return property.GetValue(target);
            }
            catch { }
            return null;
        }

        public static bool Bool(object? target, string name, bool fallback = false)
        {
            return Get(target, name) is bool value ? value : fallback;
        }

        public static float Float(object? target, string name, float fallback = 0f)
        {
            object? value = Get(target, name);
            if (value is float f) return f;
            if (value is int i) return i;
            if (value is double d) return (float)d;
            return fallback;
        }

        public static bool Has(object? target, string name)
        {
            return Alive(Get(target, name));
        }
    }
}
