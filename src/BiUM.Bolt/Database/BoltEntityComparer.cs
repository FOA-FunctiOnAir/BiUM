using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace BiUM.Bolt.Database;

public static class BoltEntityComparer
{
    private static readonly HashSet<string> IgnoredProperties =
    [
        "CorrelationId",
        "Created",
        "CreatedTime",
        "CreatedBy",
        "Updated",
        "UpdatedTime",
        "UpdatedBy"
    ];

    private static readonly ConcurrentDictionary<(Type, Type), PropertyInfo[]> ComparablePropertiesCache = new();

    public static bool AreEqual(DbContext dbContext, object source, object target)
    {
        if (source.GetType() != target.GetType())
        {
            return false;
        }

        var properties = ComparablePropertiesCache.GetOrAdd((dbContext.GetType(), source.GetType()), key => GetComparableProperties(dbContext, key.Item2));

        foreach (var property in properties)
        {
            if (!ValuesEqual(property.GetValue(source), property.GetValue(target)))
            {
                return false;
            }
        }

        return true;
    }

    private static PropertyInfo[] GetComparableProperties(DbContext dbContext, Type clrType)
    {
        var entityType = dbContext.Model.FindEntityType(clrType);

        if (entityType is null)
        {
            return [];
        }

        return entityType
            .GetProperties()
            .Where(p => p.PropertyInfo is not null && !p.IsShadowProperty() && !IgnoredProperties.Contains(p.Name) && !BoltLocalProperties.Get(clrType).Contains(p.PropertyInfo))
            .Select(p => p.PropertyInfo!)
            .ToArray();
    }

    private static bool ValuesEqual(object? left, object? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        if (left is byte[] leftBytes && right is byte[] rightBytes)
        {
            return leftBytes.AsSpan().SequenceEqual(rightBytes);
        }

        return left.Equals(right);
    }
}