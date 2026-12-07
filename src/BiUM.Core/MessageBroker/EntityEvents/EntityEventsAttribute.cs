using System;

namespace BiUM.Core.MessageBroker.EntityEvents;

[AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
public sealed class EntityEventsAttribute : Attribute
{
    public EntityEventsAttribute(EntityEventKinds kinds)
    {
        Kinds = kinds;
    }

    public EntityEventKinds Kinds { get; }
}