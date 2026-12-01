using BiUM.Core.Common.Attributes;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;

namespace BiUM.Bolt.Database;

public static class BoltLocalProperties
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> PropertiesCache = new();

    private static readonly MethodInfo MemberwiseCloneMethod = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!;

    public static PropertyInfo[] Get(Type clrType)
    {
        return PropertiesCache.GetOrAdd(clrType, static type => type
            .GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(p => p.CanRead && p.CanWrite && p.GetCustomAttribute<BoltLocalAttribute>(true) is not null)
            .ToArray());
    }

    public static TEntity ForBolt<TEntity>(DbContext dbContext, TEntity entity)
    {
        var properties = Get(entity!.GetType());

        if (properties.Length == 0)
        {
            return entity;
        }

        var clone = (TEntity)MemberwiseCloneMethod.Invoke(entity, null)!;
        var entityType = dbContext.Model.FindEntityType(entity.GetType());

        foreach (var property in properties)
        {
            property.SetValue(clone, GetEmptyValue(entityType?.FindProperty(property.Name)?.IsNullable, property.PropertyType));
        }

        return clone;
    }

    public static void KeepLocalValues(object source, object target)
    {
        foreach (var property in Get(target.GetType()))
        {
            property.SetValue(target, property.GetValue(source));
        }
    }

    private static object? GetEmptyValue(bool? isNullable, Type propertyType)
    {
        if (Nullable.GetUnderlyingType(propertyType) is not null)
        {
            return null;
        }

        if (propertyType == typeof(string))
        {
            return isNullable == false ? string.Empty : null;
        }

        return propertyType.IsValueType ? Activator.CreateInstance(propertyType) : null;
    }
}