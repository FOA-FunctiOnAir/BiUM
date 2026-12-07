using System;

namespace BiUM.Core.MessageBroker.EntityEvents;

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class EntityEventSourceAttribute : Attribute
{
    public EntityEventSourceAttribute(string domain, string entity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);
        ArgumentException.ThrowIfNullOrWhiteSpace(entity);

        Domain = domain;
        Entity = entity;
    }

    public string Domain { get; }

    public string Entity { get; }

    public ushort ConsumerConcurrency { get; init; } = 1;
}