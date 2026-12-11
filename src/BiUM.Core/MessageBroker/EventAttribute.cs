using System;

namespace BiUM.Core.MessageBroker;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public class EventAttribute : Attribute
{
    public string? Exchange { get; init; }

    public bool Broadcast { get; init; }

    public ushort ConsumerConcurrency { get; init; } = 1;

    public ushort PrefetchCount { get; init; }

    public int BatchSize { get; init; } = 500;

    public int BatchWindowMs { get; init; } = 1000;
}