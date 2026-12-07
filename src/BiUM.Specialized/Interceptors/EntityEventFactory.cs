using BiUM.Core.Common.Attributes;
using BiUM.Core.MessageBroker.EntityEvents;
using BiUM.Infrastructure.Common.Models;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace BiUM.Specialized.Interceptors;

public static class EntityEventFactory
{
    private static readonly HashSet<string> BookkeepingFields = new(StringComparer.Ordinal)
    {
        nameof(IBaseEntity.CorrelationId),
        nameof(IBaseEntity.Updated),
        nameof(IBaseEntity.UpdatedTime),
        nameof(IBaseEntity.UpdatedBy)
    };

    private static readonly JsonSerializerOptions ValueSerializerOptions = new()
    {
        PropertyNamingPolicy = null
    };

    private static readonly HashSet<string> BiUMEntityAssemblies = new(StringComparer.Ordinal)
    {
        "BiUM.Bolt",
        "BiUM.Core",
        "BiUM.Infrastructure",
        "BiUM.Specialized"
    };

    private static readonly ConcurrentDictionary<Type, EntityEventKinds> EnabledKindsCache = new();

    private static readonly ConcurrentDictionary<(Type ClrType, IEntityType EntityType), EntityEventShape> ShapeCache = new();

    public static EntityEventKinds GetEnabledKinds(Type entityType)
    {
        return EnabledKindsCache.GetOrAdd(entityType, static type =>
        {
            var assemblyName = type.Assembly.GetName().Name;

            if (assemblyName is not null && BiUMEntityAssemblies.Contains(assemblyName))
            {
                return EntityEventKinds.None;
            }

            var attribute = type.GetCustomAttribute<EntityEventsAttribute>(inherit: true);

            return attribute?.Kinds ?? EntityEventKinds.All;
        });
    }

    public static EntityEvent Create(EntityEntry entry, EntityEventKinds kind, string domain)
    {
        var entity = (IBaseEntity)entry.Entity;
        var clrType = entity.GetType();

        var shape = ShapeCache.GetOrAdd((clrType, entry.Metadata), static key => BuildShape(key.ClrType, key.EntityType));

        var entityEvent = new EntityEvent
        {
            Id = entity.Id,
            Active = entity.Active,
            Deleted = entity.Deleted,
            CorrelationId = entity.CorrelationId,
            Created = entity.Created,
            CreatedTime = entity.CreatedTime,
            CreatedBy = entity.CreatedBy,
            Updated = entity.Updated,
            UpdatedTime = entity.UpdatedTime,
            UpdatedBy = entity.UpdatedBy,
            Test = entity.Test,
            TenantId = entity is ITenantBaseEntity tenantEntity ? tenantEntity.TenantId : null,
            Domain = domain,
            Entity = clrType.Name,
            Kind = kind,
            Fields = SerializeFields(entry, entity, shape)
        };

        if (kind == EntityEventKinds.Updated)
        {
            entityEvent.ChangedFields = [.. entry.Properties
                .Where(p => p.IsModified && shape.PropertyNames.Contains(p.Metadata.Name) && !BookkeepingFields.Contains(p.Metadata.Name))
                .Select(p => p.Metadata.Name)];
        }

        return entityEvent;
    }

    private static string SerializeFields(EntityEntry entry, object entity, EntityEventShape shape)
    {
        using var stream = new MemoryStream();

        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();

            foreach (var propertyName in shape.EfProperties)
            {
                WriteValue(writer, propertyName, entry.Property(propertyName).CurrentValue);
            }

            foreach (var property in shape.EventFieldProperties)
            {
                WriteValue(writer, property.Name, property.GetValue(entity));
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteValue(Utf8JsonWriter writer, string name, object? value)
    {
        writer.WritePropertyName(name);

        if (value is null)
        {
            writer.WriteNullValue();

            return;
        }

        JsonSerializer.Serialize(writer, value, value.GetType(), ValueSerializerOptions);
    }

    private static EntityEventShape BuildShape(Type clrType, IEntityType entityType)
    {
        var efProperties = new List<string>();

        foreach (var property in entityType.GetProperties())
        {
            if (property.IsShadowProperty() || property.PropertyInfo is null)
            {
                continue;
            }

            if (!IsIncluded(property.PropertyInfo, property.ClrType))
            {
                continue;
            }

            efProperties.Add(property.Name);
        }

        var eventFieldProperties = clrType
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<EventFieldAttribute>(inherit: true) is not null)
            .Where(p => !efProperties.Contains(p.Name) && IsIncluded(p, p.PropertyType))
            .ToList();

        var names = new HashSet<string>(efProperties, StringComparer.Ordinal);

        foreach (var property in eventFieldProperties)
        {
            names.Add(property.Name);
        }

        return new EntityEventShape(efProperties, eventFieldProperties, names);
    }

    private static bool IsIncluded(PropertyInfo propertyInfo, Type propertyType)
    {
        var underlyingType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;

        if (underlyingType == typeof(byte[]))
        {
            return false;
        }

        if (propertyInfo.GetCustomAttribute<EncryptedDataAttribute>(inherit: true) is not null)
        {
            return false;
        }

        if (propertyInfo.GetCustomAttribute<BoltLocalAttribute>(inherit: true) is not null)
        {
            return false;
        }

        return true;
    }

    private sealed record EntityEventShape(
        IReadOnlyList<string> EfProperties,
        IReadOnlyList<PropertyInfo> EventFieldProperties,
        HashSet<string> PropertyNames);
}