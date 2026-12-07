using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace BiUM.Specialized.Mapping;

public static class IgnoreMapMembers
{
    private static readonly ConcurrentDictionary<Type, IReadOnlyList<string>> Cache = new();

    public static IReadOnlyList<string> Get(Type destinationType)
    {
        return Cache.GetOrAdd(destinationType, static type =>
        [
            .. type.GetMembers(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m is PropertyInfo or FieldInfo)
                .Where(m => m.GetCustomAttributes(inherit: true).Any(a => a.GetType().Name == "IgnoreMapAttribute"))
                .Select(m => m.Name)
                .Distinct(StringComparer.Ordinal)
        ]);
    }
}