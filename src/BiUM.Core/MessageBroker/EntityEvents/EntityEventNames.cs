using System;

namespace BiUM.Core.MessageBroker.EntityEvents;

public static class EntityEventNames
{
    public static string GetMessageKey(string entity, EntityEventKinds kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entity);

        var kindSegment = kind switch
        {
            EntityEventKinds.Created => "created",
            EntityEventKinds.Updated => "updated",
            EntityEventKinds.Deleted => "deleted",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Entity event kind must be a single value.")
        };

        return $"entity.{entity.ToSnakeCase()}.{kindSegment}";
    }
}