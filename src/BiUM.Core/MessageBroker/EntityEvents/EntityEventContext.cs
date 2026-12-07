using System;
using System.Collections.Generic;
using System.Text.Json;

namespace BiUM.Core.MessageBroker.EntityEvents;

public sealed class EntityEventContext<TModel>
    where TModel : class, new()
{
    public EntityEventContext(EntityEvent @event, TModel data, IReadOnlyDictionary<string, JsonElement> fields)
    {
        Event = @event;
        Data = data;
        Fields = fields;
    }

    public EntityEvent Event { get; }

    public TModel Data { get; }

    public IReadOnlyDictionary<string, JsonElement> Fields { get; }

    public Guid Id => Event.Id;

    public Guid? TenantId => Event.TenantId;

    public bool Active => Event.Active;

    public bool Deleted => Event.Deleted;

    public bool Test => Event.Test;

    public Guid CorrelationId => Event.CorrelationId;

    public DateOnly Created => Event.Created;

    public TimeOnly CreatedTime => Event.CreatedTime;

    public Guid? CreatedBy => Event.CreatedBy;

    public DateOnly? Updated => Event.Updated;

    public TimeOnly? UpdatedTime => Event.UpdatedTime;

    public Guid? UpdatedBy => Event.UpdatedBy;

    public string Domain => Event.Domain;

    public string Entity => Event.Entity;

    public EntityEventKinds Kind => Event.Kind;

    public IReadOnlyList<string> ChangedFields => Event.ChangedFields;

    public bool IsChanged(string fieldName)
    {
        foreach (var changedField in Event.ChangedFields)
        {
            if (string.Equals(changedField, fieldName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}