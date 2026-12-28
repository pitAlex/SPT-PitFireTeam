using System;
using System.Collections.Generic;

namespace pitTeam.Utils
{
    internal static class GameInterop
    {
        internal static T? AsNullable<T>(this Il2CppSystem.Nullable<T> value) where T : struct =>
            value != null && value.HasValue ? value.Value : null;

        internal static Il2CppSystem.Collections.Generic.List<T> ToNativeList<T>(this IEnumerable<T> items)
        {
            var result = new Il2CppSystem.Collections.Generic.List<T>();
            foreach (var item in items) result.Add(item);
            return result;
        }

        internal static Il2CppSystem.Collections.Generic.Dictionary<TKey, TValue> ToNativeDictionary<TKey, TValue>(
            this IEnumerable<KeyValuePair<TKey, TValue>> entries)
        {
            var result = new Il2CppSystem.Collections.Generic.Dictionary<TKey, TValue>();
            foreach (var entry in entries) result.Add(entry.Key, entry.Value);
            return result;
        }
    }
}
