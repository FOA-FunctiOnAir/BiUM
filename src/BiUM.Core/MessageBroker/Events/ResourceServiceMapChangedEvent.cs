using MemoryPack;
using System;

namespace BiUM.Core.MessageBroker.Events;

[Event(Exchange = "configuration", Broadcast = true)]
[MemoryPackable]
public partial class ResourceServiceMapChangedEvent : BaseEvent
{
    public Guid ResourceId { get; set; }
}