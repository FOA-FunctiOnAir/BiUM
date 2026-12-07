using MemoryPack;
using System;
using System.Collections.Generic;

namespace BiUM.Core.MessageBroker.EntityEvents;

[MemoryPackable]
public partial class EntityEvent : BaseEvent
{
    public string Domain { get; set; } = string.Empty;

    public string Entity { get; set; } = string.Empty;

    public EntityEventKinds Kind { get; set; }

    public Guid? TenantId { get; set; }

    public bool Test { get; set; }

    public List<string> ChangedFields { get; set; } = [];

    public string Fields { get; set; } = "{}";
}